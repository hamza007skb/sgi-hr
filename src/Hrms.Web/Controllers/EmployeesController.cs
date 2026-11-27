using ClosedXML.Excel;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Models;
using Hrms.Web.Services;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.EmployeesView)]
[Route("employees/{action=Index}/{id?}")]
public class EmployeesController(
    HrmsDbContext db,
    EmployeeNumberService numbers,
    FileStorage storage,
    UserManager<ApplicationUser> users,
    Services.Time.LeaveService leave,
    Services.Email.Notifier notifier,
    Services.Payroll.SalaryService salaries,
    Services.Payroll.PayrollService payroll,
    Services.Access.AccessService access,
    Services.Time.PunchService punches,
    Services.Expenses.ExpenseService expenses) : AppController
{
    private const int PageSize = 25;

    /// <summary>Pay is confidential: HR managers manage people, payroll staff and admins see what they earn.</summary>
    private bool CanSeePay => access.Current.Can(Permissions.SalariesView);
    /// <summary>Changing pay on the employee form (salary, Stop Salary, expense limits) needs more than seeing it.</summary>
    private bool CanEditPay => access.Current.Can(Permissions.SalariesManage);

    // ---- list --------------------------------------------------------------------------------

    public async Task<IActionResult> Index([FromQuery] EmployeeListQuery filter)
    {
        var query = Filter(filter);
        var total = await query.CountAsync();
        filter.Page = Math.Clamp(filter.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)PageSize)));
        var items = await Sorted(query.Include(e => e.Department).Include(e => e.Designation).Include(e => e.Branch), filter)
            .Skip((filter.Page - 1) * PageSize).Take(PageSize).ToListAsync();
        await ListLookups(filter);
        return View(new EmployeeListViewModel { Query = filter, Items = items, Total = total, PageSize = PageSize });
    }

    [Permission(Permissions.EmployeesExport)]
    public async Task<IActionResult> Export([FromQuery] EmployeeListQuery filter)
    {
        var rows = await Sorted(Filter(filter).Include(e => e.Department).Include(e => e.Designation).Include(e => e.Branch)
            .Include(e => e.Grade).Include(e => e.ReportsTo), filter).ToListAsync();

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Employees");
        string[] headers = ["Code", "Legacy code", "Name", "Father/Spouse", "Gender", "Date of birth", "National ID", "Mobile", "Work email",
            "Branch", "Department", "Designation", "Grade", "Reports to", "Type", "Status", "Joined", "Confirmed", "Left",
            "Payment mode", "Bank", "Account no.", "IBAN", "Biometric ID", "Qualification", "CNIC issued", "CNIC expires", "EOBI no.", "EOBI", "Provident fund", "Religion", "Disability", "Nature of disability"];
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        var r = 2;
        foreach (var e in rows)
        {
            object?[] values = [e.EmployeeCode, e.LegacyCode, e.FullName, e.FatherOrSpouseName, e.Gender.Humanize(), e.DateOfBirth?.ToDateTime(TimeOnly.MinValue),
                e.NationalId, e.Mobile, e.WorkEmail, e.Branch?.Name, e.Department?.Name, e.Designation?.Title, e.Grade?.Name,
                e.ReportsTo?.FullName, e.EmploymentType.Humanize(), e.Status.Humanize(), e.DateOfJoining.ToDateTime(TimeOnly.MinValue),
                e.ConfirmationDate?.ToDateTime(TimeOnly.MinValue), e.DateOfLeaving?.ToDateTime(TimeOnly.MinValue),
                e.PaymentMode.Humanize(), e.BankName, e.BankAccountNo, e.Iban, e.BiometricId, e.Qualification,
                e.NationalIdIssueDate?.ToDateTime(TimeOnly.MinValue), e.NationalIdExpiryDate?.ToDateTime(TimeOnly.MinValue),
                e.EobiNo, e.AllowEobi ? "Yes" : "No", e.AllowProvidentFund ? "Yes" : "No",
                e.Religion, e.HasDisability switch { true => "Yes", false => "No", null => null }, e.DisabilityDetails];
            for (var c = 0; c < values.Length; c++)
                ws.Cell(r, c + 1).Value = values[c] switch
                {
                    null => Blank.Value,
                    DateTime d => d,
                    var v => v.ToString()
                };
            r++;
        }
        var header = ws.Range(1, 1, 1, headers.Length);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF9");
        foreach (var col in new[] { 5, 16, 17, 18, 25, 26 }) ws.Column(col).Style.DateFormat.Format = "dd-mmm-yyyy";
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(r, 200));

        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        db.AddAuditEvent(AuditAction.Exported, $"Employee list, {rows.Count} employees (Excel)", CompanyId);
        await db.SaveChangesAsync();
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"employees-{DateTime.Today:yyyyMMdd}.xlsx");
    }

    /// <summary>The list's order: the chosen column, then the employee code so equal values stay in a stable order.</summary>
    private static IQueryable<Employee> Sorted(IQueryable<Employee> query, EmployeeListQuery q)
    {
        q.Sort = q.Sort?.ToLowerInvariant() switch
        {
            "name" or "department" or "branch" or "type" or "joined" or "status" => q.Sort.ToLowerInvariant(),
            _ => "code",
        };
        IOrderedQueryable<Employee> By<TKey>(System.Linq.Expressions.Expression<Func<Employee, TKey>> key) =>
            q.Desc ? query.OrderByDescending(key) : query.OrderBy(key);
        IOrderedQueryable<Employee> Then<TKey>(IOrderedQueryable<Employee> o, System.Linq.Expressions.Expression<Func<Employee, TKey>> key) =>
            q.Desc ? o.ThenByDescending(key) : o.ThenBy(key);
        var ordered = q.Sort switch
        {
            "name" => Then(By(e => e.FirstName), e => e.LastName),
            "department" => By(e => e.Department!.Name),
            "branch" => By(e => e.Branch!.Name),
            "type" => By(e => e.EmploymentType),
            "joined" => By(e => e.DateOfJoining),
            "status" => By(e => e.Status),
            _ => By(e => e.EmployeeCode),
        };
        return q.Sort == "code" ? ordered : ordered.ThenBy(e => e.EmployeeCode);
    }

    private IQueryable<Employee> Filter(EmployeeListQuery q)
    {
        var query = db.Employees.AsQueryable();
        query = q.Show switch
        {
            "separated" => query.Where(e => e.Status == EmployeeStatus.Separated),
            "all" => query,
            _ => query.Where(e => e.Status != EmployeeStatus.Separated)
        };
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var t = q.Q.Trim();
            query = query.Where(e => e.EmployeeCode.Contains(t) || (e.LegacyCode != null && e.LegacyCode.Contains(t)) || e.FirstName.Contains(t) || (e.LastName != null && e.LastName.Contains(t))
                || (e.FirstName + " " + e.LastName).Contains(t) || (e.NationalId != null && e.NationalId.Contains(t))
                || (e.Mobile != null && e.Mobile.Contains(t)) || (e.WorkEmail != null && e.WorkEmail.Contains(t)));
        }
        if (q.BranchId is { } b) query = query.Where(e => e.BranchId == b);
        if (q.DepartmentId is { } d) query = query.Where(e => e.DepartmentId == d);
        if (q.DesignationId is { } g) query = query.Where(e => e.DesignationId == g);
        if (q.Type is { } type) query = query.Where(e => e.EmploymentType == type);
        return query;
    }

    // ---- view --------------------------------------------------------------------------------

    public async Task<IActionResult> Details(int id)
    {
        var e = await db.Employees
            .Include(x => x.Branch).Include(x => x.Department).Include(x => x.Designation).Include(x => x.Grade).Include(x => x.ReportsTo)
            .Include(x => x.Documents.OrderByDescending(d => d.CreatedAtUtc))
            .Include(x => x.BankAccounts.OrderByDescending(a => a.IsPrimary).ThenBy(a => a.Id))
            .Include(x => x.Assets.OrderBy(a => a.Category).ThenBy(a => a.Id))
            .Include(x => x.Qualifications.OrderByDescending(q => q.IsHighest).ThenByDescending(q => q.YearPassed).ThenBy(q => q.Id))
            .Include(x => x.Events.OrderByDescending(ev => ev.EffectiveDate).ThenByDescending(ev => ev.Id))
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        ViewBag.DirectReports = await db.Employees.Where(x => x.ReportsToId == id && x.Status != EmployeeStatus.Separated)
            .Include(x => x.Designation).OrderBy(x => x.FirstName).ToListAsync();
        ViewBag.Login = e.UserId is null ? null : await users.FindByIdAsync(e.UserId);
        ViewBag.Balances = await leave.BalancesAsync(id, DateTime.Today.Year);
        ViewBag.RecentDays = await db.AttendanceDays.Include(d => d.LeaveType).Where(d => d.EmployeeId == id).OrderByDescending(d => d.Date).Take(14).ToListAsync();
        if (CanSeePay)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var current = await salaries.CurrentAsync(id, today);
            ViewBag.Salary = current;
            // Each expense limit and what's used of it: this month, or this financial year for yearly heads such as medical.
            ViewBag.ExpenseUsage = await expenses.UsageAsync(id, today.Year, today.Month);
            ViewBag.UpcomingSalary = await db.EmployeeSalaries.Include(s => s.Grade).Where(s => s.EmployeeId == id && s.EffectiveFrom > today)
                .OrderBy(s => s.EffectiveFrom).FirstOrDefaultAsync();
            if (current is not null)
            {
                var (preview, error) = await payroll.PreviewAsync(current, e.GradeId, e.AllowEobi, e.AllowProvidentFund);
                (ViewBag.SalaryPreview, ViewBag.SalaryPreviewError) = (preview, error);
            }
        }
        return View(e);
    }

    // ---- import ------------------------------------------------------------------------------
    // Upload → preview (nothing saved) → confirm. The file waits in storage between the two steps
    // and is read again on confirm, so what is imported is exactly what was checked.

    [HttpGet, Permission(Permissions.EmployeesImport)]
    public IActionResult Import()
    {
        ViewBag.CanSeePay = CanSeePay;
        ViewBag.CanEditPay = CanEditPay;
        return View();
    }

    [HttpGet, Permission(Permissions.EmployeesImport)]
    public async Task<IActionResult> ImportTemplate([FromServices] Services.Employees.EmployeeImporter importer)
    {
        using var wb = await importer.TemplateAsync(CanEditPay);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Employee import template.xlsx");
    }

    [HttpPost, Permission(Permissions.EmployeesImport)]
    public async Task<IActionResult> Import(IFormFile? file, bool createMissing, [FromServices] Services.Employees.EmployeeImporter importer)
    {
        if (file is null || file.Length == 0) { Error("Choose the Excel file to upload."); return RedirectToAction(nameof(Import)); }
        if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
        { Error("Upload an Excel workbook (.xlsx). In Excel: File → Save As → Excel Workbook."); return RedirectToAction(nameof(Import)); }
        if (file.Length > FileStorage.MaxBytes) { Error($"The file must be {FileStorage.MaxBytes / 1024 / 1024} MB or smaller."); return RedirectToAction(nameof(Import)); }

        var path = await storage.SaveAsync(CompanyId, "imports", file);
        Services.Employees.ImportPreview preview;
        await using (var stream = storage.Open(path)!)
            preview = await importer.ReadAsync(stream, CompanyId, CanEditPay, createMissing);
        if (!preview.CanImport) storage.Delete(path);
        ViewBag.Token = Path.GetFileNameWithoutExtension(path);
        ViewBag.FileName = ImportFileName(file.FileName);
        return View("ImportPreview", preview);
    }

    [HttpPost, Permission(Permissions.EmployeesImport)]
    public async Task<IActionResult> ImportConfirm(string token, string? fileName, bool createMissing, [FromServices] Services.Employees.EmployeeImporter importer)
    {
        if (!Guid.TryParseExact(token, "N", out _)) return BadRequest();
        var path = $"{CompanyId}/imports/{token}.xlsx";
        fileName = ImportFileName(fileName);
        Services.Employees.ImportPreview preview;
        await using (var stream = storage.Open(path))
        {
            if (stream is null) { Error("That upload is no longer available. Upload the file again."); return RedirectToAction(nameof(Import)); }
            preview = await importer.ReadAsync(stream, CompanyId, CanEditPay, createMissing);
        }
        // Someone may have added employees since the preview; show the up-to-date result instead.
        if (!preview.CanImport)
        {
            storage.Delete(path);
            Error("The file can no longer be imported as it is. See the problems below.");
            ViewBag.FileName = fileName;
            return View("ImportPreview", preview);
        }

        int added;
        try { added = await importer.ImportAsync(preview, fileName, CompanyId, CurrentUserName); }
        catch (InvalidOperationException ex)
        {
            Error($"Nothing was imported. {ex.Message}");
            return RedirectToAction(nameof(Import));
        }
        storage.Delete(path);
        var claimed = await punches.ClaimAllUnmatchedAsync();
        var skipped = preview.Rows.Count - added;
        Success($"{added} employee{(added == 1 ? "" : "s")} imported from {fileName}." + (skipped > 0 ? $" {skipped} row{(skipped == 1 ? " was" : "s were")} skipped." : "") + Claimed(claimed));
        return RedirectToAction(nameof(Index));
    }

    private static string ImportFileName(string? name)
    {
        var clean = Path.GetFileName(name ?? "");
        return string.IsNullOrWhiteSpace(clean) ? "the uploaded file" : clean.Length > 100 ? clean[..100] : clean;
    }

    // ---- create / edit -----------------------------------------------------------------------

    [HttpGet, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Create()
    {
        var headOffice = await db.Branches.Where(b => b.IsActive).OrderByDescending(b => b.IsHeadOffice).Select(b => (int?)b.Id).FirstOrDefaultAsync();
        await FormLookups();
        return View("Form", new EmployeeForm { BranchId = headOffice, DateOfJoining = DateOnly.FromDateTime(DateTime.Today) });
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Create(EmployeeForm f)
    {
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        var headcount = await db.AllEmployees.CountAsync(e => e.Status != EmployeeStatus.Separated);
        if (headcount >= company.MaxEmployees)
            ModelState.AddModelError("", $"Your subscription covers {company.MaxEmployees} employees and all are in use. Contact the platform administrator to raise the limit.");
        await ValidateAsync(f);
        if (!ModelState.IsValid) { await FormLookups(); return View("Form", f); }

        var e = new Employee();
        f.ApplyTo(e);
        await ApplyBankAccountsAsync(e, f);
        await ApplyAssetsAsync(e, f);
        await ApplyQualificationsAsync(e, f);
        if (!await ApplySalaryAsync(e, f)) { await FormLookups(); return View("Form", f); }
        if (!string.IsNullOrWhiteSpace(f.EmployeeCode)) e.EmployeeCode = f.EmployeeCode.Trim();
        else
            do e.EmployeeCode = await numbers.NextCodeAsync(CompanyId); // skip numbers HR already typed in by hand
            while (await db.AllEmployees.AnyAsync(x => x.EmployeeCode == e.EmployeeCode));
        e.ProbationEndDate ??= e.EmploymentType == EmploymentType.Probation ? e.DateOfJoining.AddMonths(3) : null;
        db.Employees.Add(e);
        var designation = await db.Designations.Where(d => d.Id == e.DesignationId).Select(d => d.Title).FirstOrDefaultAsync();
        db.EmployeeEvents.Add(new EmployeeEvent { Employee = e, Type = EmployeeEventType.Joined, EffectiveDate = e.DateOfJoining, Summary = $"Joined as {designation}", RecordedBy = CurrentUserName });
        await db.SaveChangesAsync();
        var claimed = await punches.ClaimUnmatchedAsync(e);

        Success($"{e.FullName} added as {e.EmployeeCode}." + (CanEditPay && !f.HasSalary ? " No salary is set yet." : "") + Claimed(claimed));
        return RedirectToAction(nameof(Details), new { id = e.Id });
    }

    [HttpGet, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var e = await db.Employees.FindAsync(id);
        if (e is null) return NotFound();
        await FormLookups(id);
        var f = EmployeeForm.From(e);
        (f.BankAccounts, f.SalaryAccount) = await BankAccountsForAsync(e);
        f.Assets = (await db.EmployeeAssets.Where(a => a.EmployeeId == id).OrderBy(a => a.Category).ThenBy(a => a.Id).ToListAsync()).Select(AssetInput.From).ToList();
        (f.Qualifications, f.HighestQualification) = await QualificationsForAsync(e);
        if (ViewBag.CurrentSalary is EmployeeSalary s)
        {
            (f.SalaryBasis, f.GrossSalary, f.SalaryStage) = (s.Basis, s.Basis == SalarySystem.Individual ? s.GrossSalary : null, s.Stage);
            f.SalaryAmounts = s.Lines.ToDictionary(l => l.PayComponentId, l => (decimal?)l.Amount);
        }
        if (CanSeePay)
            f.ExpenseLimits = await db.EmployeeExpenseLimits.Where(l => l.EmployeeId == id).ToDictionaryAsync(l => l.ExpenseHeadId, l => (decimal?)l.MonthlyLimit);
        return View("Form", f);
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Edit(int id, EmployeeForm f)
    {
        f.Id = id;
        var e = await db.Employees.Include(x => x.Branch).Include(x => x.Department).Include(x => x.Designation).Include(x => x.Grade)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        if (string.IsNullOrWhiteSpace(f.EmployeeCode)) ModelState.AddModelError(nameof(f.EmployeeCode), "An existing employee must keep a code.");
        f.IsSeparated = !e.IsCurrent;
        await ValidateAsync(f);
        if (!ModelState.IsValid) { await FormLookups(id); return View("Form", f); }

        var before = (e.BranchId, e.DepartmentId, e.DesignationId, e.GradeId, e.ConfirmationDate,
            Branch: e.Branch?.Name, Department: e.Department?.Name, Designation: e.Designation?.Title, Grade: e.Grade?.Name);
        f.ApplyTo(e);
        await ApplyBankAccountsAsync(e, f);
        await ApplyAssetsAsync(e, f);
        await ApplyQualificationsAsync(e, f);
        e.EmployeeCode = f.EmployeeCode!.Trim();
        await RecordJobChangesAsync(e, before);
        if (!await ApplySalaryAsync(e, f)) { f.IsSeparated = !e.IsCurrent; await FormLookups(id); return View("Form", f); }
        var wasCurrent = e.IsCurrent;
        await ApplyResignationAsync(e, f);
        await db.SaveChangesAsync();
        var claimed = await punches.ClaimUnmatchedAsync(e);

        Success((wasCurrent && !e.IsCurrent ? $"{e.FullName} saved and marked as separated from {Ui.Date(e.DateOfLeaving)}." : $"{e.FullName} saved.") + Claimed(claimed));
        return RedirectToAction(nameof(Details), new { id });
    }

    private static string Claimed(int count) => count == 0 ? "" : $" {count} punch{(count == 1 ? "" : "es")} the attendance device had sent earlier were added for their biometric ID.";

    /// <summary>Moves between branches, departments, designations and grades write themselves into the service history.</summary>
    private async Task RecordJobChangesAsync(Employee e,
        (int? BranchId, int? DepartmentId, int? DesignationId, int? GradeId, DateOnly? ConfirmationDate, string? Branch, string? Department, string? Designation, string? Grade) before)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        void Add(EmployeeEventType type, string summary) =>
            db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = e.Id, Type = type, EffectiveDate = today, Summary = summary, RecordedBy = CurrentUserName });

        if (before.BranchId != e.BranchId)
            Add(EmployeeEventType.Transfer, $"Transferred from {before.Branch ?? "—"} to {await db.Branches.Where(x => x.Id == e.BranchId).Select(x => x.Name).FirstOrDefaultAsync()}");
        if (before.DepartmentId != e.DepartmentId)
            Add(EmployeeEventType.Transfer, $"Moved from {before.Department ?? "—"} to {await db.Departments.Where(x => x.Id == e.DepartmentId).Select(x => x.Name).FirstOrDefaultAsync()}");
        if (before.DesignationId != e.DesignationId)
            Add(EmployeeEventType.Promotion, $"Designation changed from {before.Designation ?? "—"} to {await db.Designations.Where(x => x.Id == e.DesignationId).Select(x => x.Title).FirstOrDefaultAsync()}");
        if (before.GradeId != e.GradeId)
            Add(EmployeeEventType.Promotion, $"Grade changed from {before.Grade ?? "—"} to {await db.Grades.Where(x => x.Id == e.GradeId).Select(x => x.Name).FirstOrDefaultAsync() ?? "—"}");
        if (before.ConfirmationDate is null && e.ConfirmationDate is { } confirmed)
        {
            db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = e.Id, Type = EmployeeEventType.Confirmation, EffectiveDate = confirmed, Summary = "Confirmed in service", RecordedBy = CurrentUserName });
            if (e.EmploymentType == EmploymentType.Probation) e.EmploymentType = EmploymentType.Permanent;
        }
    }

    private async Task ValidateAsync(EmployeeForm f)
    {
        if (!f.IsSeparated)
            foreach (var (member, message) in f.MissingRequired())
                if (ModelState[member]?.Errors.Count is null or 0) ModelState.AddModelError(member, message);
        if (!string.IsNullOrWhiteSpace(f.EmployeeCode) && await db.AllEmployees.AnyAsync(e => e.EmployeeCode == f.EmployeeCode.Trim() && e.Id != f.Id))
            ModelState.AddModelError(nameof(f.EmployeeCode), "Another employee already has this code.");
        if (!string.IsNullOrWhiteSpace(f.BiometricId) && await db.AllEmployees.AnyAsync(e => e.BiometricId == f.BiometricId.Trim() && e.Id != f.Id))
            ModelState.AddModelError(nameof(f.BiometricId), "This biometric ID is assigned to another employee.");
        if (!string.IsNullOrWhiteSpace(f.LegacyCode) && await db.AllEmployees.Where(e => e.LegacyCode == f.LegacyCode.Trim() && e.Id != f.Id)
                .Select(e => e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")").FirstOrDefaultAsync() is { } holder)
            ModelState.AddModelError(nameof(f.LegacyCode), $"{holder} already has this legacy code.");
        if (f.ReportsToId is { } manager && manager == f.Id && f.Id != 0)
            ModelState.AddModelError(nameof(f.ReportsToId), "An employee cannot report to themselves.");
        if (f.DateOfBirth is { } dob && f.DateOfJoining is { } doj && dob.AddYears(14) > doj)
            ModelState.AddModelError(nameof(f.DateOfBirth), "Date of birth must be at least 14 years before joining.");
        if (f.ProbationEndDate is { } p && f.DateOfJoining is { } j && p < j)
            ModelState.AddModelError(nameof(f.ProbationEndDate), "Probation cannot end before the joining date.");
        for (var i = 0; i < f.Qualifications.Count; i++)
        {
            var q = f.Qualifications[i];
            if (q.IsBlank) continue;
            if (string.IsNullOrWhiteSpace(q.Degree))
                ModelState.AddModelError($"{nameof(f.Qualifications)}[{i}].{nameof(q.Degree)}", "Enter the qualification, e.g. MBA.");
            if (q.YearPassed is { } year && (year < 1940 || year > DateTime.Today.Year + 5))
                ModelState.AddModelError($"{nameof(f.Qualifications)}[{i}].{nameof(q.YearPassed)}", $"Enter a year from 1940 to {DateTime.Today.Year + 5}.");
        }
        for (var i = 0; i < f.BankAccounts.Count; i++)
        {
            var a = f.BankAccounts[i];
            if (a.IsBlank) continue;
            if (string.IsNullOrWhiteSpace(a.BankName))
                ModelState.AddModelError($"{nameof(f.BankAccounts)}[{i}].{nameof(a.BankName)}", "Enter the bank's name.");
            if (string.IsNullOrWhiteSpace(a.AccountNo) && string.IsNullOrWhiteSpace(a.Iban))
                ModelState.AddModelError($"{nameof(f.BankAccounts)}[{i}].{nameof(a.AccountNo)}", "Enter the account number or the IBAN.");
            if (a.Iban is { } iban && iban.Replace(" ", "").Length is < 15 or > 34)
                ModelState.AddModelError($"{nameof(f.BankAccounts)}[{i}].{nameof(a.Iban)}", "An IBAN is 15 to 34 characters (24 in Pakistan).");
        }
        // An account row that already says what it's missing is enough.
        if (ModelState.Any(x => x.Key.StartsWith($"{nameof(f.BankAccounts)}[") && x.Value.Errors.Count > 0)) ModelState.Remove(nameof(f.BankAccounts));
        // An asset code is one physical item, so it can be with one person at a time.
        var codes = f.Assets.Where(a => !a.IsBlank && !string.IsNullOrWhiteSpace(a.AssetCode)).Select(a => a.AssetCode!.Trim()).ToList();
        var heldElsewhere = codes.Count == 0 ? [] : await db.EmployeeAssets.Where(a => a.EmployeeId != f.Id && codes.Contains(a.AssetCode!))
            .Select(a => new { a.AssetCode, Holder = a.Employee!.FirstName + " " + a.Employee.LastName + " (" + a.Employee.EmployeeCode + ")" }).ToListAsync();
        for (var i = 0; i < f.Assets.Count; i++)
        {
            var a = f.Assets[i];
            if (a.IsBlank) continue;
            var key = $"{nameof(f.Assets)}[{i}].";
            if (string.IsNullOrWhiteSpace(a.Category)) ModelState.AddModelError(key + nameof(a.Category), "Say what the asset is, e.g. Mobile.");
            if (string.IsNullOrWhiteSpace(a.Name)) ModelState.AddModelError(key + nameof(a.Name), "Enter the make and model.");
            if (a.PurchaseDate is { } bought && a.DueDate is { } due && due < bought)
                ModelState.AddModelError(key + nameof(a.DueDate), "The due date can't be before the purchase date.");
            if (string.IsNullOrWhiteSpace(a.AssetCode)) continue;
            var code = a.AssetCode.Trim();
            if (heldElsewhere.FirstOrDefault(h => string.Equals(h.AssetCode, code, StringComparison.OrdinalIgnoreCase)) is { } other)
                ModelState.AddModelError(key + nameof(a.AssetCode), $"Asset {code} is recorded against {other.Holder}. Remove it from them first.");
            else if (f.Assets.Take(i).Any(x => !x.IsBlank && string.Equals(x.AssetCode?.Trim(), code, StringComparison.OrdinalIgnoreCase)))
                ModelState.AddModelError(key + nameof(a.AssetCode), $"Asset {code} is listed twice.");
        }
        foreach (var (component, amount) in f.SalaryAmounts)
            if (amount is < 0 or > 1_000_000_000) ModelState.AddModelError($"{nameof(f.SalaryAmounts)}[{component}]", "Enter an amount of 0 or more.");
        foreach (var (head, limit) in f.ExpenseLimits)
            if (limit is < 0 or > 1_000_000_000) ModelState.AddModelError($"{nameof(f.ExpenseLimits)}[{head}]", "Enter a limit of 0 or more.");
        if (f.NationalIdIssueDate is { } issued && issued > DateOnly.FromDateTime(DateTime.Today))
            ModelState.AddModelError(nameof(f.NationalIdIssueDate), "The issue date can't be in the future.");
        if (f.NationalIdIssueDate is { } from && f.NationalIdExpiryDate is { } until && until <= from)
            ModelState.AddModelError(nameof(f.NationalIdExpiryDate), "The expiry date must be after the issue date.");

        // Resignation tab (existing employees only).
        if (f.Id != 0)
        {
            // The tick box decides: unticked means no resignation, whatever the hidden fields still hold.
            if (!f.Resigned) (f.ResignationDate, f.ResignationNoticeDays, f.ResignationRemarks) = (null, null, null);
            else if (f.ResignationDate is null) ModelState.AddModelError(nameof(f.ResignationDate), "Enter the resign date.");
            var leaver = await db.Employees.Where(e => e.Id == f.Id).Select(e => e.Status == EmployeeStatus.Separated).FirstOrDefaultAsync();
            if (f.ResignationDate is { } resigned && resigned > DateOnly.FromDateTime(DateTime.Today))
                ModelState.AddModelError(nameof(f.ResignationDate), "The resignation can't be received in the future.");
            if (f.DateOfLeaving is { } last && f.DateOfJoining is { } joined && last < joined)
                ModelState.AddModelError(nameof(f.DateOfLeaving), "The last working day can't be before the joining date.");
            if (f.DateOfLeaving is { } lastDay && f.ResignationDate is { } letter && lastDay < letter)
                ModelState.AddModelError(nameof(f.DateOfLeaving), "The last working day can't be before the resignation was received.");
            if ((f.SeparateNow || leaver) && f.DateOfLeaving is null)
                ModelState.AddModelError(nameof(f.DateOfLeaving), "Enter the last working day.");
            if ((f.SeparateNow || leaver) && f.SeparationType is null && f.ResignationDate is null)
                ModelState.AddModelError(nameof(f.SeparationType), "Choose the separation type.");
            if (f.SeparateNow && string.IsNullOrWhiteSpace(f.SeparationReason))
                ModelState.AddModelError(nameof(f.SeparationReason), "Give the reason for leaving.");
        }
        // Foreign keys are checked through the tenant filter, so another company's ids are rejected here.
        if (f.BranchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b)) ModelState.AddModelError(nameof(f.BranchId), "Unknown branch.");
        if (f.DepartmentId is { } d && !await db.Departments.AnyAsync(x => x.Id == d)) ModelState.AddModelError(nameof(f.DepartmentId), "Unknown department.");
        if (f.DesignationId is { } g && !await db.Designations.AnyAsync(x => x.Id == g)) ModelState.AddModelError(nameof(f.DesignationId), "Unknown designation.");
        if (f.GradeId is { } gr && !await db.Grades.AnyAsync(x => x.Id == gr)) ModelState.AddModelError(nameof(f.GradeId), "Unknown grade.");
        if (f.ReportsToId is { } r && !await db.AllEmployees.AnyAsync(x => x.Id == r)) ModelState.AddModelError(nameof(f.ReportsToId), "Unknown manager.");
        if (f.ShiftId is { } s && !await db.Shifts.AnyAsync(x => x.Id == s)) ModelState.AddModelError(nameof(f.ShiftId), "Unknown shift.");
    }

    // ---- photo & documents -------------------------------------------------------------------

    // Open to any signed-in colleague (avatars on approvals, the dashboard…). Not a security gap: the
    // company filter returns nothing outside the viewer's company, and the data-access filter applies.
    [HttpGet, AllowAnonymous]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Client)]
    public async Task<IActionResult> Photo(int id, [FromServices] TimeProvider time, [FromServices] Services.SelfService.CelebrationService celebrations)
    {
        var path = await db.Employees.Where(e => e.Id == id).Select(e => e.PhotoPath).FirstOrDefaultAsync();
        // Someone with a birthday or work anniversary today is on everyone's dashboard, photo included.
        if (path is null && User.CompanyId() is { } companyId && await db.Companies.FirstOrDefaultAsync(c => c.Id == companyId) is { } company
            && (await celebrations.TodayAsync(new Services.Time.CompanyClock(company, time).Today)).Any(c => c.Employee.Id == id))
            path = await db.AllEmployees.Where(e => e.Id == id).Select(e => e.PhotoPath).FirstOrDefaultAsync();
        if (path is null || storage.Open(path) is not { } stream) return NotFound();
        return File(stream, CompanySettingsController.ContentTypeFor(path));
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> UploadPhoto(int id, IFormFile? photo, bool remove, [FromServices] EmployeePhotos photos)
    {
        var e = await db.Employees.FindAsync(id);
        if (e is null) return NotFound();
        if (remove) { await photos.RemoveAsync(e); Success("Photo removed."); }
        else if (await photos.SetAsync(e, photo) is { } problem) Error(problem);
        else Success("Photo updated.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> UploadDocument(int id, string title, string? documentType, DateOnly? expiryDate, IFormFile? file)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == id)) return NotFound();
        if (string.IsNullOrWhiteSpace(title)) Error("Give the document a title.");
        else if (FileStorage.Validate(file) is { } problem) Error(problem);
        else
        {
            db.EmployeeDocuments.Add(new EmployeeDocument
            {
                EmployeeId = id, Title = title.Trim(), DocumentType = documentType, ExpiryDate = expiryDate,
                FileName = Path.GetFileName(file!.FileName), ContentType = CompanySettingsController.ContentTypeFor(file.FileName),
                SizeBytes = file.Length, StoragePath = await storage.SaveAsync(CompanyId, "documents", file), UploadedBy = CurrentUserName
            });
            await db.SaveChangesAsync();
            Success($"'{title}' uploaded.");
        }
        return RedirectToAction(nameof(Details), new { id, tab = "documents" });
    }

    [HttpGet]
    public async Task<IActionResult> Document(int id)
    {
        var d = await db.EmployeeDocuments.FindAsync(id);
        if (d is null || storage.Open(d.StoragePath) is not { } stream) return NotFound();
        return File(stream, d.ContentType, d.FileName);
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> DeleteDocument(int id)
    {
        var d = await db.EmployeeDocuments.FindAsync(id);
        if (d is null) return NotFound();
        db.EmployeeDocuments.Remove(d);
        db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = d.EmployeeId, Type = EmployeeEventType.Note, EffectiveDate = DateOnly.FromDateTime(DateTime.Today), Summary = $"Document deleted: {d.Title}", Details = d.FileName, RecordedBy = CurrentUserName });
        await db.SaveChangesAsync();
        storage.Delete(d.StoragePath);
        Success($"'{d.Title}' deleted.");
        return RedirectToAction(nameof(Details), new { id = d.EmployeeId, tab = "documents" });
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> AddNote(int id, string summary, string? details)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == id)) return NotFound();
        if (string.IsNullOrWhiteSpace(summary)) Error("Write a note first.");
        else
        {
            db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = id, Type = EmployeeEventType.Note, EffectiveDate = DateOnly.FromDateTime(DateTime.Today), Summary = summary.Trim(), Details = details, RecordedBy = CurrentUserName });
            await db.SaveChangesAsync();
            Success("Note added.");
        }
        return RedirectToAction(nameof(Details), new { id, tab = "history" });
    }

    // ---- lifecycle ---------------------------------------------------------------------------

    [HttpGet, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Separate(int id)
    {
        var e = await db.Employees.FindAsync(id);
        if (e is null) return NotFound();
        if (!e.IsCurrent) { Error($"{e.FullName} has already left."); return RedirectToAction(nameof(Details), new { id }); }
        ViewBag.Employee = e;
        return View(new SeparationForm { EmployeeId = id, DateOfLeaving = DateOnly.FromDateTime(DateTime.Today) });
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Separate(int id, SeparationForm f)
    {
        var e = await db.Employees.FindAsync(id);
        if (e is null) return NotFound();
        if (f.DateOfLeaving < e.DateOfJoining) ModelState.AddModelError(nameof(f.DateOfLeaving), "The last day cannot be before the joining date.");
        if (!ModelState.IsValid) { ViewBag.Employee = e; return View(f); }

        await SeparateAsync(e, f.DateOfLeaving!.Value, f.SeparationType!.Value, f.Reason);
        await db.SaveChangesAsync();
        Success($"{e.FullName} marked as separated from {Ui.Date(f.DateOfLeaving)}.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>The one way someone leaves, from the separate page or the form's Resignation tab.</summary>
    private async Task SeparateAsync(Employee e, DateOnly lastDay, SeparationType type, string reason)
    {
        e.Status = EmployeeStatus.Separated;
        e.DateOfLeaving = lastDay;
        e.SeparationType = type;
        e.SeparationReason = reason.Trim();
        db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = e.Id, Type = EmployeeEventType.Separation, EffectiveDate = lastDay, Summary = type.Humanize(), Details = e.SeparationReason, RecordedBy = CurrentUserName });

        // A leaver keeps no access: their self-service login is switched off with them.
        if (e.UserId is not null && await users.FindByIdAsync(e.UserId) is { } login && login.IsActive)
        {
            login.IsActive = false;
            await users.UpdateAsync(login);
            await users.UpdateSecurityStampAsync(login);
        }
    }

    /// <summary>
    /// The form's Resignation tab. A resignation date puts an active employee on notice; clearing it
    /// withdraws the resignation; "separate now" completes it. For someone who has already left, the
    /// fields are simply corrected.
    /// </summary>
    private async Task ApplyResignationAsync(Employee e, EmployeeForm f)
    {
        var reason = string.IsNullOrWhiteSpace(f.SeparationReason) ? null : f.SeparationReason.Trim();
        var remarks = string.IsNullOrWhiteSpace(f.ResignationRemarks) ? null : f.ResignationRemarks.Trim();
        (e.ResignationNoticeDays, e.ResignationRemarks) = (f.ResignationNoticeDays, remarks);
        if (!e.IsCurrent)
        {
            (e.ResignationDate, e.DateOfLeaving, e.SeparationType, e.SeparationReason) = (f.ResignationDate, f.DateOfLeaving, f.SeparationType, reason);
            return;
        }
        var resignedBefore = e.ResignationDate is not null;
        (e.ResignationDate, e.DateOfLeaving, e.SeparationReason) = (f.ResignationDate, f.DateOfLeaving, reason);
        e.SeparationType = f.SeparationType ?? (f.ResignationDate is not null ? SeparationType.Resignation : null);

        if (f.SeparateNow)
        {
            await SeparateAsync(e, f.DateOfLeaving!.Value, e.SeparationType ?? SeparationType.Resignation, reason ?? "");
            return;
        }
        void Note(string summary) => db.EmployeeEvents.Add(new EmployeeEvent
            { EmployeeId = e.Id, Type = EmployeeEventType.Note, EffectiveDate = f.ResignationDate ?? DateOnly.FromDateTime(DateTime.Today), Summary = summary, Details = reason, RecordedBy = CurrentUserName });
        if (!resignedBefore && f.ResignationDate is { } resigned)
        {
            if (e.Status == EmployeeStatus.Active) e.Status = EmployeeStatus.OnNotice;
            Note($"Resigned on {Ui.Date(resigned)}" + (f.ResignationNoticeDays is { } notice ? $", {notice} days' notice" : "")
                 + (f.DateOfLeaving is { } last ? $"; last working day {Ui.Date(last)}" : ""));
        }
        else if (resignedBefore && f.ResignationDate is null)
        {
            // Withdrawn: the notice period goes with it, or payroll would still stop on the old last day.
            (e.DateOfLeaving, e.SeparationType, e.SeparationReason, e.ResignationNoticeDays, e.ResignationRemarks) = (null, null, null, null, null);
            if (e.Status == EmployeeStatus.OnNotice) e.Status = EmployeeStatus.Active;
            Note("Resignation withdrawn");
        }
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> Rejoin(int id, DateOnly? rejoinDate)
    {
        var e = await db.Employees.FindAsync(id);
        if (e is null) return NotFound();
        if (e.IsCurrent) return RedirectToAction(nameof(Details), new { id });
        var date = rejoinDate ?? DateOnly.FromDateTime(DateTime.Today);
        e.Status = EmployeeStatus.Active;
        e.DateOfLeaving = null;
        e.SeparationType = null;
        e.SeparationReason = null;
        (e.ResignationDate, e.ResignationNoticeDays, e.ResignationRemarks) = (null, null, null);
        db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = id, Type = EmployeeEventType.Rejoined, EffectiveDate = date, Summary = "Rejoined", RecordedBy = CurrentUserName });
        await db.SaveChangesAsync();
        Success($"{e.FullName} is active again. Their login, if any, stays disabled until an administrator re-enables it.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> SetStatus(int id, EmployeeStatus status)
    {
        var e = await db.Employees.FindAsync(id);
        if (e is null) return NotFound();
        if (status == EmployeeStatus.Separated || !e.IsCurrent) { Error("Use Separate / Rejoin to change whether someone is employed."); return RedirectToAction(nameof(Details), new { id }); }
        if (e.Status != status)
        {
            db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = id, Type = EmployeeEventType.Note, EffectiveDate = DateOnly.FromDateTime(DateTime.Today), Summary = $"Status changed from {e.Status.Humanize()} to {status.Humanize()}", RecordedBy = CurrentUserName });
            e.Status = status;
            await db.SaveChangesAsync();
            Success($"{e.FullName} is now {status.Humanize().ToLowerInvariant()}.");
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Gives the employee a self-service login (web and mobile app).</summary>
    [HttpPost, Permission(Permissions.EmployeesManage)]
    public async Task<IActionResult> CreateLogin(int id, string email, string? password)
    {
        var e = await db.Employees.FindAsync(id);
        if (e is null) return NotFound();
        if (e.UserId is not null) { Error("This employee already has a login."); return RedirectToAction(nameof(Details), new { id }); }
        if (!e.IsCurrent) { Error("Separated employees cannot be given a login."); return RedirectToAction(nameof(Details), new { id }); }
        if (string.IsNullOrWhiteSpace(email) || await users.FindByEmailAsync(email.Trim()) is not null)
        {
            Error("Enter an email address that no other login uses.");
            return RedirectToAction(nameof(Details), new { id });
        }

        var user = new ApplicationUser { UserName = email.Trim(), Email = email.Trim(), EmailConfirmed = true, FullName = e.FullName, CompanyId = CompanyId, EmployeeId = e.Id };
        // No password typed: one is made up. Either way it is emailed and they replace it at first sign-in.
        password = string.IsNullOrWhiteSpace(password) ? Services.Email.AccountLinks.TemporaryPassword() : password;
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            Error(string.Join(" ", result.Errors.Select(x => x.Description)));
            return RedirectToAction(nameof(Details), new { id });
        }
        await Services.Access.AccessSeeder.GrantAsync(db, user.Id, Roles.Employee);
        e.UserId = user.Id;
        e.WorkEmail ??= user.Email;
        await db.SaveChangesAsync();
        Success($"Login created for {e.FullName}. {await Services.Email.AccountLinks.SendSignInDetailsAsync(users, notifier, user, password, isNew: true)}");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---- lookups -----------------------------------------------------------------------------

    private async Task ListLookups(EmployeeListQuery f)
    {
        ViewBag.Branches = new SelectList(await db.Branches.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", f.BranchId);
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", f.DepartmentId);
        ViewBag.Designations = new SelectList(await db.Designations.OrderBy(x => x.Title).ToListAsync(), "Id", "Title");
    }

    private async Task FormLookups(int excludeEmployeeId = 0)
    {
        ViewBag.Branches = new SelectList(await db.Branches.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
        ViewBag.Departments = new SelectList(await db.Departments.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
        ViewBag.Designations = new SelectList(await db.Designations.Where(x => x.IsActive).OrderBy(x => x.Title).ToListAsync(), "Id", "Title");
        ViewBag.Grades = new SelectList(await db.Grades.Where(x => x.IsActive).OrderBy(x => x.Level).ToListAsync(), "Id", "Name");
        ViewBag.Shifts = new SelectList(await db.Shifts.Where(x => x.IsActive).OrderBy(x => x.StartTime).ToListAsync(), "Id", "Name");
        ViewBag.Managers = new SelectList(await db.AllEmployees.Where(x => x.Status != EmployeeStatus.Separated && x.Id != excludeEmployeeId)
            .OrderBy(x => x.FirstName).Select(x => new { x.Id, Name = x.FirstName + " " + x.LastName + " (" + x.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
        ViewBag.CanSeePay = CanSeePay;
        ViewBag.CanEditPay = CanEditPay;
        // Suggestions for the asset type: the usual ones plus whatever the company already records.
        ViewBag.AssetCategories = new[] { "Mobile", "Vehicle", "Laptop" }
            .Union(await db.EmployeeAssets.Select(a => a.Category).Distinct().ToListAsync(), StringComparer.OrdinalIgnoreCase).Order().ToList();
        if (CanSeePay)
        {
            ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
            ViewBag.SalaryGrades = await SalariesController.GradeOptionsAsync(db);
            ViewBag.CurrentSalary = excludeEmployeeId == 0 ? null : await LatestSalaryAsync(excludeEmployeeId);
            // Every earning and deduction the payslip can show; the ones that can take the employee's own figure are editable.
            var components = await db.PayComponents.Where(c => c.IsActive && c.Kind != ComponentKind.EmployerContribution)
                .OrderBy(c => c.Kind).ThenBy(c => c.DisplayOrder).ThenBy(c => c.Code).ToListAsync();
            ViewBag.SalaryComponents = components;
            // Basic, house rent and the like: editing one of them sets the gross to what they add up to.
            ViewBag.GrossSplit = Hrms.Core.Payroll.PayrollEngine.GrossSplit(components);
            ViewBag.ExpenseHeads = await db.ExpenseHeads.Where(h => h.IsActive).OrderBy(h => h.DisplayOrder).ThenBy(h => h.Name).ToListAsync();
        }
    }

    /// <summary>
    /// The accounts for the form, salary account first. An employee saved before accounts were a list
    /// (or seeded) has only the single set of bank fields; that becomes the first row.
    /// </summary>
    private async Task<(List<BankAccountInput> Rows, int? Salary)> BankAccountsForAsync(Employee e)
    {
        var rows = (await db.EmployeeBankAccounts.Where(a => a.EmployeeId == e.Id).OrderByDescending(a => a.IsPrimary).ThenBy(a => a.Id).ToListAsync())
            .Select(BankAccountInput.From).ToList();
        if (rows.Count == 0 && (e.BankName ?? e.BankAccountNo ?? e.Iban) is not null)
            rows.Add(new BankAccountInput { BankName = e.BankName, BankBranch = e.BankBranch, AccountTitle = e.BankAccountTitle, AccountNo = e.BankAccountNo, Iban = e.Iban });
        return (rows, rows.Count > 0 ? 0 : null);
    }

    /// <summary>
    /// Adds, updates and removes the employee's accounts to match the form, then copies the salary
    /// account onto the employee, where payslips and the bank file read it.
    /// </summary>
    private async Task ApplyBankAccountsAsync(Employee e, EmployeeForm f)
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var rows = f.BankAccounts.Select((Row, Index) => (Row, Index)).Where(x => !x.Row.IsBlank).ToList();
        var salaryIndex = rows.Any(x => x.Index == f.SalaryAccount) ? f.SalaryAccount : rows.Select(x => (int?)x.Index).FirstOrDefault();
        var existing = e.Id == 0 ? [] : await db.EmployeeBankAccounts.Where(a => a.EmployeeId == e.Id).ToListAsync();

        var kept = new List<EmployeeBankAccount>();
        foreach (var (row, index) in rows)
        {
            var account = existing.FirstOrDefault(a => a.Id == row.Id && row.Id != 0);
            if (account is null) { account = new EmployeeBankAccount(); e.BankAccounts.Add(account); }
            account.BankName = Clean(row.BankName) ?? "";
            account.BankBranch = Clean(row.BankBranch);
            account.AccountTitle = Clean(row.AccountTitle);
            account.AccountNo = Clean(row.AccountNo);
            account.Iban = Clean(row.Iban)?.Replace(" ", "").ToUpperInvariant();
            account.IsPrimary = index == salaryIndex;
            kept.Add(account);
        }
        db.EmployeeBankAccounts.RemoveRange(existing.Where(a => !kept.Contains(a)));

        var salary = kept.FirstOrDefault(a => a.IsPrimary);
        (e.BankName, e.BankBranch, e.BankAccountTitle, e.BankAccountNo, e.Iban) =
            (salary?.BankName, salary?.BankBranch, salary?.AccountTitle, salary?.AccountNo, salary?.Iban);
    }

    /// <summary>The qualifications for the form, highest first, then the most recent.</summary>
    private async Task<(List<QualificationInput> Rows, int? Highest)> QualificationsForAsync(Employee e)
    {
        var saved = await db.EmployeeQualifications.Where(q => q.EmployeeId == e.Id)
            .OrderByDescending(q => q.IsHighest).ThenByDescending(q => q.YearPassed).ThenBy(q => q.Id).ToListAsync();
        var rows = saved.Select(QualificationInput.From).ToList();
        return (rows, rows.Count > 0 ? 0 : null);
    }

    /// <summary>
    /// Adds, updates and removes the employee's qualifications to match the form, then copies the
    /// highest onto the employee, where lists and exports read it. With none marked, the most recent is the highest.
    /// </summary>
    private async Task ApplyQualificationsAsync(Employee e, EmployeeForm f)
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var rows = f.Qualifications.Select((Row, Index) => (Row, Index)).Where(x => !x.Row.IsBlank).ToList();
        var highestIndex = rows.Any(x => x.Index == f.HighestQualification) ? f.HighestQualification
            : rows.OrderByDescending(x => x.Row.YearPassed ?? 0).Select(x => (int?)x.Index).FirstOrDefault();
        var existing = e.Id == 0 ? [] : await db.EmployeeQualifications.Where(q => q.EmployeeId == e.Id).ToListAsync();

        var kept = new List<EmployeeQualification>();
        foreach (var (row, index) in rows)
        {
            var q = existing.FirstOrDefault(x => x.Id == row.Id && row.Id != 0);
            if (q is null) { q = new EmployeeQualification(); e.Qualifications.Add(q); }
            q.Degree = Clean(row.Degree) ?? "";
            q.Major = Clean(row.Major);
            q.Institute = Clean(row.Institute);
            q.YearPassed = row.YearPassed;
            q.Result = Clean(row.Result);
            q.IsHighest = index == highestIndex;
            kept.Add(q);
        }
        db.EmployeeQualifications.RemoveRange(existing.Where(q => !kept.Contains(q)));
        var highest = kept.FirstOrDefault(q => q.IsHighest);
        var text = highest is null ? null : QualificationInput.Describe(highest.Degree, highest.Major);
        e.Qualification = text is { Length: > 150 } ? text[..150] : text;
    }

    /// <summary>Adds, updates and removes the employee's assets to match the Benefits tab; blank rows are ignored.</summary>
    private async Task ApplyAssetsAsync(Employee e, EmployeeForm f)
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var existing = e.Id == 0 ? [] : await db.EmployeeAssets.Where(a => a.EmployeeId == e.Id).ToListAsync();
        var kept = new List<EmployeeAsset>();
        foreach (var row in f.Assets.Where(a => !a.IsBlank))
        {
            var asset = existing.FirstOrDefault(a => a.Id == row.Id && row.Id != 0);
            if (asset is null) { asset = new EmployeeAsset(); e.Assets.Add(asset); }
            asset.Category = Clean(row.Category) ?? "";
            asset.Name = Clean(row.Name) ?? "";
            asset.AssetCode = Clean(row.AssetCode);
            asset.PurchaseDate = row.PurchaseDate;
            asset.DueDate = row.DueDate;
            kept.Add(asset);
        }
        db.EmployeeAssets.RemoveRange(existing.Where(a => !kept.Contains(a)));
    }

    /// <summary>The newest revision, even a future-dated one: it's what the next change replaces.</summary>
    private Task<EmployeeSalary?> LatestSalaryAsync(int employeeId) =>
        db.EmployeeSalaries.Include(s => s.Grade).Include(s => s.Lines).Where(s => s.EmployeeId == employeeId).OrderByDescending(s => s.EffectiveFrom).FirstOrDefaultAsync();

    /// <summary>
    /// Saves the salary part of the employee form as a revision when it differs from the latest one.
    /// Returns false, with the reason in ModelState, when the change can't be made.
    /// </summary>
    private async Task<bool> ApplySalaryAsync(Employee e, EmployeeForm f)
    {
        // Staff who can't see pay never get these fields, so leave what's saved alone.
        if (!CanEditPay) return true;
        if (e.StopSalary != f.StopSalary && e.Id != 0)
            db.EmployeeEvents.Add(new EmployeeEvent { EmployeeId = e.Id, Type = EmployeeEventType.Note, EffectiveDate = DateOnly.FromDateTime(DateTime.Today),
                Summary = f.StopSalary ? "Salary stopped" : "Salary released", RecordedBy = CurrentUserName });
        e.StopSalary = f.StopSalary;
        await ApplyExpenseLimitsAsync(e, f);
        if (!f.HasSalary) return true;

        var basis = f.SalaryBasis ?? SalarySystem.Individual;
        var latest = e.Id == 0 ? null : await LatestSalaryAsync(e.Id);
        var lines = await SalariesController.OwnAmountLinesAsync(db, f.SalaryAmounts);
        var sameAmounts = latest is not null && latest.Lines.Count == lines.Count
            && lines.All(l => latest.Lines.Any(x => x.PayComponentId == l.PayComponentId && x.Amount == l.Amount));
        var unchanged = latest is not null && sameAmounts && latest.Basis == basis && (basis == SalarySystem.PayScale
            ? latest.GradeId == f.GradeId && latest.Stage == f.SalaryStage
            : latest.GrossSalary == f.GrossSalary);
        if (unchanged) return true;

        // No date given: from when the next payroll can still use it, never a day the payroll being run has already passed.
        var effective = f.SalaryEffectiveFrom ?? await salaries.DefaultEffectiveFromAsync(e, latest, DateOnly.FromDateTime(DateTime.Today));
        var change = new Services.Payroll.SalaryChange(effective, basis, f.GrossSalary, f.GradeId, f.SalaryStage,
            latest is null ? null : "Changed on the employee record");
        if (await salaries.ReviseAsync(e, change, lines, CurrentUserName) is { } error)
        {
            ModelState.AddModelError(nameof(f.SalaryEffectiveFrom), error);
            return false;
        }
        return true;
    }

    /// <summary>
    /// One row per active expense head with a limit above zero; clearing a box removes the limit.
    /// Gross-salary heads (medical) have no box: their limit comes from the salary.
    /// </summary>
    private async Task ApplyExpenseLimitsAsync(Employee e, EmployeeForm f)
    {
        var heads = await db.ExpenseHeads.Where(h => h.IsActive && !h.LimitIsGrossSalary).Select(h => h.Id).ToListAsync();
        var existing = e.Id == 0 ? [] : await db.EmployeeExpenseLimits.Where(l => l.EmployeeId == e.Id).ToListAsync();
        foreach (var head in heads)
        {
            var limit = f.ExpenseLimits.GetValueOrDefault(head);
            var row = existing.FirstOrDefault(l => l.ExpenseHeadId == head);
            if (limit is not > 0) { if (row is not null) db.EmployeeExpenseLimits.Remove(row); continue; }
            if (row is null)
            {
                row = new EmployeeExpenseLimit { ExpenseHeadId = head };
                if (e.Id == 0) row.Employee = e; else row.EmployeeId = e.Id;
                db.EmployeeExpenseLimits.Add(row);
            }
            row.MonthlyLimit = limit.Value;
        }
    }
}
