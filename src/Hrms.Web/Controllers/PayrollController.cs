using Hrms.Core.Common;
using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Payroll;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.PayrollView)]
[Route("payroll/{action=Index}/{id?}")]
public class PayrollController(HrmsDbContext db, PayrollService payroll, Services.Access.AccessService access) : AppController
{
    /// <summary>
    /// A run stores company-wide totals. Someone who sees only some employees gets totals of the
    /// payslips they can see instead (in memory only: the run is never saved from here).
    /// </summary>
    private async Task ScopeTotalsAsync(IReadOnlyCollection<PayrollRun> runs)
    {
        if (!access.Current.IsDataLimited) return;
        var ids = runs.Select(r => r.Id).ToList();
        var sums = await db.Payslips.Where(p => ids.Contains(p.PayrollRunId) && p.Status == PayslipStatus.Ok).GroupBy(p => p.PayrollRunId)
            .Select(g => new { g.Key, Count = g.Count(), Gross = g.Sum(p => p.TotalEarnings), Deductions = g.Sum(p => p.TotalDeductions), Net = g.Sum(p => p.NetPay), Employer = g.Sum(p => p.EmployerContributions) })
            .ToDictionaryAsync(x => x.Key);
        foreach (var r in runs)
        {
            var x = sums.GetValueOrDefault(r.Id);
            (r.EmployeeCount, r.TotalGross, r.TotalDeductions, r.TotalNet) = (x?.Count ?? 0, x?.Gross ?? 0, x?.Deductions ?? 0, x?.Net ?? 0);
            r.TotalEmployerCost = r.TotalGross + (x?.Employer ?? 0);
        }
        ViewBag.ScopedTotals = true;
    }

    public async Task<IActionResult> Index(int? year)
    {
        var runs = await db.PayrollRuns.AsNoTracking().Include(r => r.Branch).OrderByDescending(r => r.Year).ThenByDescending(r => r.Month)
            .ThenBy(r => r.Branch == null ? "" : r.Branch.Name).ThenBy(r => r.EmploymentTypes).Take(60).ToListAsync();
        await ScopeTotalsAsync(runs);
        var branches = await db.Branches.Where(b => b.IsActive).OrderByDescending(b => b.IsHeadOffice).ThenBy(b => b.Name).ToListAsync();
        ViewBag.Branches = branches;
        // Months being run in parts (by branch or employment type): who no run of the month pays yet.
        var gaps = new List<string>();
        var unfinished = new HashSet<(int Year, int Month)>();
        foreach (var month in runs.Where(r => r.BranchId != null || r.EmploymentTypes != null).GroupBy(r => (r.Year, r.Month)).Take(3))
        {
            var start = new DateOnly(month.Key.Year, month.Key.Month, 1);
            var end = start.AddMonths(1).AddDays(-1);
            var staffed = await db.Employees.Where(e => e.DateOfJoining <= end && (e.DateOfLeaving == null || e.DateOfLeaving >= start))
                .Select(e => new { e.Id, e.BranchId, Branch = e.Branch!.Name, e.EmploymentType }).ToListAsync();
            var paid = await db.Payslips.Where(p => p.PayrollRun!.Year == month.Key.Year && p.PayrollRun.Month == month.Key.Month).Select(p => p.EmployeeId).ToListAsync();
            var left = staffed.Where(e => !paid.Contains(e.Id) && !month.Any(r => PayrollService.Covers(r, e.BranchId, e.EmploymentType))).ToList();
            if (left.Count == 0) continue;
            unfinished.Add(month.Key);
            // Name the groups still to run the way the month is split: by type, by branch, or both.
            var byBranch = month.Any(r => r.BranchId != null);
            var byType = month.Any(r => r.EmploymentTypes != null);
            var groups = left.GroupBy(e => PayrollService.Scope(byBranch ? e.Branch ?? "no branch" : null, byType ? e.EmploymentType : null))
                .Select(g => $"{g.Key} ({g.Count()})");
            gaps.Add($"{start:MMMM yyyy}: no payroll yet for {string.Join(", ", groups)}.");
        }
        ViewBag.Gaps = gaps;
        ViewBag.Unfinished = unfinished;
        ViewBag.NoSalary = await db.Employees.CountAsync(e => e.Status != EmployeeStatus.Separated && !db.EmployeeSalaries.Any(s => s.EmployeeId == e.Id));
        ViewBag.HasTaxTable = await db.TaxTables.AnyAsync();
        return View(runs);
    }

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Create(int year, int month, int? branchId, List<EmploymentType>? employmentTypes)
    {
        // None ticked means every type.
        var (run, error) = await payroll.CreateRunAsync(year, month, branchId, employmentTypes is { Count: > 0 } ? employmentTypes : null);
        if (error is not null) { Error(error); return RedirectToAction(nameof(Index)); }
        Success($"Payroll for {RunName(run!)} started. Add any one-off amounts, then calculate.");
        return RedirectToAction(nameof(Run), new { id = run.Id });
    }

    public async Task<IActionResult> Run(int id, string? show)
    {
        var run = await db.PayrollRuns.AsNoTracking().Include(r => r.Branch).FirstOrDefaultAsync(r => r.Id == id);
        if (run is null) return NotFound();
        await ScopeTotalsAsync([run]);
        var slips = db.Payslips.Where(p => p.PayrollRunId == id);
        slips = show switch
        {
            "issues" => slips.Where(p => p.Status != PayslipStatus.Ok || p.Message != null),
            "hold" => slips.Where(p => p.Status == PayslipStatus.OnHold),
            _ => slips
        };
        ViewBag.Payslips = await slips.OrderBy(p => p.Status == PayslipStatus.Error ? 0 : 1).ThenBy(p => p.EmployeeName).ToListAsync();
        ViewBag.Counts = await db.Payslips.Where(p => p.PayrollRunId == id).GroupBy(p => p.Status).ToDictionaryAsync(g => g.Key, g => g.Count());
        ViewBag.Warnings = await db.Payslips.CountAsync(p => p.PayrollRunId == id && p.Status == PayslipStatus.Ok && p.Message != null);
        // Calculated, then someone's salary for the month was changed: the payslips show the old figures until it's calculated again.
        ViewBag.StaleSalaries = run.Status == PayrollRunStatus.Calculated && run.CalculatedAtUtc is { } calculated
            ? await db.EmployeeSalaries.Where(s => s.EffectiveFrom <= run.PeriodEnd && db.Payslips.Any(p => p.PayrollRunId == id && p.EmployeeId == s.EmployeeId)
                    && (s.CreatedAtUtc > calculated || s.UpdatedAtUtc > calculated || s.Lines.Any(l => l.CreatedAtUtc > calculated)))
                .Select(s => s.EmployeeId).Distinct().CountAsync()
            : 0;
        // A run of one branch or some types shows and takes one-off amounts for its own people: its payslips, or its group before calculating.
        var allTypes = run.EmploymentTypes == null;
        var types = run.Types ?? [];
        ViewBag.Adjustments = await db.PayrollAdjustments.Include(a => a.Employee).Where(a => a.Year == run.Year && a.Month == run.Month)
            .Where(a => ((run.BranchId == null || a.Employee!.BranchId == run.BranchId) && (allTypes || types.Contains(a.Employee!.EmploymentType)))
                || db.Payslips.Any(p => p.PayrollRunId == run.Id && p.EmployeeId == a.EmployeeId))
            .OrderBy(a => a.Employee!.FirstName).ToListAsync();
        ViewBag.Employees = new SelectList(await db.Employees.Where(e => e.Status != EmployeeStatus.Separated && (run.BranchId == null || e.BranchId == run.BranchId)
                && (allTypes || types.Contains(e.EmploymentType))).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
        ViewBag.Show = show;
        var payable = db.Payslips.Where(p => p.PayrollRunId == id && p.Status == PayslipStatus.Ok && p.NetPay > 0);
        ViewBag.OutsideBankFile = (await payable.Where(p => p.PaymentMode != PaymentMode.BankTransfer || ((p.BankAccountNo == null || p.BankAccountNo == "") && (p.Iban == null || p.Iban == "")))
                .Select(p => new { p.EmployeeName, p.PaymentMode }).ToListAsync())
            .Select(p => $"{p.EmployeeName} ({(p.PaymentMode == PaymentMode.BankTransfer ? "no account on file" : p.PaymentMode.Humanize().ToLowerInvariant())})").ToList();
        ViewBag.Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode;
        return View(run);
    }

    /// <summary>The step before calculating: whether to cut pay for attendance and, per employee, by how many days.</summary>
    [HttpGet, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Calculate(int id, bool all = false)
    {
        var (run, rows, error) = await payroll.DeductionsAsync(id);
        if (run is null) return NotFound();
        if (error is not null) { Error(error); return RedirectToAction(nameof(Run), new { id }); }
        ViewBag.All = all;
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == run.CompanyId);
        return View((run, rows));
    }

    /// <param name="days">Days to deduct per employee id; blank follows attendance. Not posted when deduction is off, so earlier figures are kept.</param>
    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Calculate(int id, bool deduct, Dictionary<int, decimal?>? days)
    {
        var error = await payroll.SetDeductionsAsync(id, deduct, days ?? [], CurrentUserName);
        if (error is not null) { Error(error); return RedirectToAction(nameof(Calculate), new { id }); }
        return Done(id, await payroll.CalculateAsync(id, CurrentUserName),
            deduct ? "Payroll calculated. Review the issues, then approve." : "Payroll calculated without attendance deductions. Review the issues, then approve.");
    }
    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees] public async Task<IActionResult> Approve(int id) => Done(id, await payroll.ApproveAsync(id, CurrentUserName), "Payroll approved. Payslips are now visible to employees.");
    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees] public async Task<IActionResult> Reopen(int id) => Done(id, await payroll.ReopenAsync(id), "Payroll reopened; loan recoveries from it were reversed.");
    [HttpPost, Permission(Permissions.PayrollPay), AllEmployees] public async Task<IActionResult> Paid(int id, DateOnly? paidOn) => Done(id, await payroll.MarkPaidAsync(id, paidOn ?? DateOnly.FromDateTime(DateTime.Today)), "Payroll marked as paid.");

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Delete(int id)
    {
        var error = await payroll.DeleteRunAsync(id);
        if (error is not null) return Done(id, error, "");
        Success("Payroll deleted.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.PayrollManage)]
    public async Task<IActionResult> Hold(int id, bool hold, int runId)
    {
        var error = await payroll.SetHoldAsync(id, hold);
        return Done(runId, error, hold ? "Payslip put on hold." : "Payslip released.");
    }

    [HttpPost, Permission(Permissions.PayrollManage)]
    public async Task<IActionResult> AddAdjustment(int runId, int employeeId, ComponentKind kind, string description, decimal amount, bool isTaxable)
    {
        var run = await db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == runId);
        if (run is null) return NotFound();
        if (run.IsLocked) return Done(runId, "The payroll is approved. Reopen it to add amounts.", "");
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId)) return Done(runId, "Choose an employee.", "");
        var types = run.Types ?? [];
        if ((run.BranchId is not null || run.EmploymentTypes is not null)
            && !await db.Employees.AnyAsync(e => e.Id == employeeId && (run.BranchId == null || e.BranchId == run.BranchId) && (run.EmploymentTypes == null || types.Contains(e.EmploymentType)))
            && !await db.Payslips.AnyAsync(p => p.PayrollRunId == runId && p.EmployeeId == employeeId))
            return Done(runId, $"That employee isn't in this payroll, which is for {PayrollService.Scope(await db.PayrollRuns.Include(r => r.Branch).SingleAsync(r => r.Id == runId))} only. Add the amount in the payroll that pays them.", "");
        if (string.IsNullOrWhiteSpace(description) || amount <= 0) return Done(runId, "Enter a description and a positive amount.", "");
        if (kind == ComponentKind.EmployerContribution) return Done(runId, "One-off amounts are earnings or deductions.", "");
        db.PayrollAdjustments.Add(new PayrollAdjustment { EmployeeId = employeeId, Year = run.Year, Month = run.Month, Kind = kind, Description = description.Trim(), Amount = amount, IsTaxable = kind == ComponentKind.Earning && isTaxable, RecordedBy = CurrentUserName });
        await db.SaveChangesAsync();
        return Done(runId, null, $"{description.Trim()} added. Recalculate to include it.");
    }

    [HttpPost, Permission(Permissions.PayrollManage)]
    public async Task<IActionResult> DeleteAdjustment(int id, int runId)
    {
        var a = await db.PayrollAdjustments.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        if (await PayrollService.PayLockedAsync(db, a.EmployeeId, new DateOnly(a.Year, a.Month, 1)))
            return Done(runId, "That month's payroll is approved. Reopen it first.", "");
        db.PayrollAdjustments.Remove(a);
        await db.SaveChangesAsync();
        return Done(runId, null, "Removed. Recalculate to update payslips.");
    }

    public async Task<IActionResult> Payslip(int id)
    {
        var slip = await LoadPayslip(db, id);
        return slip is null ? NotFound() : View("Payslip", slip);
    }

    /// <summary>
    /// The salary sheet to print or save as PDF: every payslip of the run with a column per earning
    /// and deduction, grouped by branch and department with subtotals. One branch or department on
    /// its own with <paramref name="branch"/> / <paramref name="department"/>.
    /// </summary>
    public async Task<IActionResult> SalarySheet(int id, string? branch, string? department)
    {
        var (run, slips, branches, departments) = await SheetPayslipsAsync(id, branch, department, includeHeld: true);
        if (run is null) return NotFound();
        if (run.Status == PayrollRunStatus.Draft) { Error("Calculate the payroll first."); return RedirectToAction(nameof(Run), new { id }); }
        var columns = slips.SelectMany(p => p.Lines).Where(l => l.Kind != ComponentKind.EmployerContribution)
            .GroupBy(Models.SalarySheet.KeyOf).Select(g => (g.Key.Kind, g.Key.Code, Name: g.Key.Name ?? g.First().Name, ByName: g.Key.Name is not null, Order: g.Min(l => l.DisplayOrder)))
            .OrderBy(c => c.Kind).ThenBy(c => c.Code == Models.SalarySheet.LoanCode).ThenBy(c => c.Order).ThenBy(c => c.Name)
            .Select(c => new Models.SalarySheet.Column(c.Kind, c.Code, c.Name, c.ByName)).ToList();
        return View(new Models.SalarySheet
        {
            Run = run, Company = await db.Companies.SingleAsync(c => c.Id == CompanyId), Payslips = slips, Columns = columns,
            Branch = branch, Department = department, Branches = branches, Departments = departments, Partial = access.Current.IsDataLimited,
        });
    }

    /// <summary>Every payslip of the run (not held ones: they aren't released), one to a printed page, in the salary sheet's order.</summary>
    public async Task<IActionResult> PrintPayslips(int id, string? branch, string? department)
    {
        var (run, slips, _, _) = await SheetPayslipsAsync(id, branch, department, includeHeld: false);
        if (run is null) return NotFound();
        if (run.Status == PayrollRunStatus.Draft) { Error("Calculate the payroll first."); return RedirectToAction(nameof(Run), new { id }); }
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        ViewBag.Filter = string.Join(", ", new[] { branch, department }.Where(x => !string.IsNullOrEmpty(x)));
        return View((run, slips.OrderBy(Models.SalarySheet.BranchOf).ThenBy(Models.SalarySheet.DepartmentOf).ThenBy(p => p.EmployeeCode).ToList()));
    }

    /// <summary>A run's payslips for the sheet, narrowed to a branch and department, with the branches and departments to choose from.</summary>
    private async Task<(PayrollRun? Run, List<Payslip> Slips, List<string> Branches, List<string> Departments)> SheetPayslipsAsync(int id, string? branch, string? department, bool includeHeld)
    {
        var run = await db.PayrollRuns.Include(r => r.Branch).FirstOrDefaultAsync(r => r.Id == id);
        if (run is null) return (null, [], [], []);
        var all = await db.Payslips.Include(p => p.Lines).Include(p => p.PayrollRun)
            .Where(p => p.PayrollRunId == id && (p.Status == PayslipStatus.Ok || (includeHeld && p.Status == PayslipStatus.OnHold))).ToListAsync();
        var branches = all.Select(Models.SalarySheet.BranchOf).Distinct().Order().ToList();
        var departments = all.Where(p => string.IsNullOrEmpty(branch) || Models.SalarySheet.BranchOf(p) == branch)
            .Select(Models.SalarySheet.DepartmentOf).Distinct().Order().ToList();
        var slips = all.Where(p => (string.IsNullOrEmpty(branch) || Models.SalarySheet.BranchOf(p) == branch)
            && (string.IsNullOrEmpty(department) || Models.SalarySheet.DepartmentOf(p) == department)).ToList();
        return (run, slips, branches, departments);
    }

    internal static Task<Payslip?> LoadPayslip(HrmsDbContext db, int id) =>
        db.Payslips.Include(p => p.PayrollRun).Include(p => p.Lines).Include(p => p.Employee).FirstOrDefaultAsync(p => p.Id == id);

    /// <summary>The payroll register: one row per employee, one column per pay line. What finance reconciles against.</summary>
    public async Task<IActionResult> Register(int id)
    {
        var run = await db.PayrollRuns.Include(r => r.Branch).FirstOrDefaultAsync(r => r.Id == id);
        if (run is null) return NotFound();
        var slips = await db.Payslips.Include(p => p.Lines).Where(p => p.PayrollRunId == id).OrderBy(p => p.EmployeeCode).ToListAsync();
        var columns = slips.SelectMany(s => s.Lines).Select(l => (l.Kind, l.Code, l.Name, l.DisplayOrder)).Distinct()
            .OrderBy(c => c.Kind).ThenBy(c => c.DisplayOrder).ThenBy(c => c.Name).Select(c => (c.Kind, c.Code, c.Name)).Distinct().ToList();

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add($"{run.PeriodStart:MMM yyyy}");
        string[] fixedHeads = ["Code", "Employee", "Department", "Designation", "Status", "Gross salary", "Days", "Payable days", "Absent", "Unpaid leave", "Late penalty", "OT hours"];
        var col = 1;
        foreach (var h in fixedHeads) ws.Cell(1, col++).Value = h;
        var firstLineCol = col;
        foreach (var c in columns) ws.Cell(1, col++).Value = c.Name;
        foreach (var h in new[] { "Total earnings", "Total deductions", "Net pay", "Employer contributions", "Payment mode", "Bank", "Account / IBAN", "Notes" }) ws.Cell(1, col++).Value = h;

        var row = 2;
        foreach (var s in slips)
        {
            col = 1;
            object?[] values = [s.EmployeeCode, s.EmployeeName, s.Department, s.Designation, s.Status.Humanize(), s.GrossSalary, s.DaysInPeriod, s.PayableDays, s.AbsentDays, s.UnpaidLeaveDays, s.LatePenaltyDays, s.OvertimeHours];
            foreach (var v in values) ws.Cell(row, col++).Value = v switch { decimal d => d, null => Blank.Value, _ => v.ToString() };
            foreach (var c in columns) ws.Cell(row, col++).Value = s.Lines.Where(l => l.Kind == c.Kind && l.Code == c.Code && l.Name == c.Name).Sum(l => l.Amount);
            ws.Cell(row, col++).Value = s.TotalEarnings;
            ws.Cell(row, col++).Value = s.TotalDeductions;
            ws.Cell(row, col++).Value = s.NetPay;
            ws.Cell(row, col++).Value = s.EmployerContributions;
            ws.Cell(row, col++).Value = s.PaymentMode.Humanize();
            ws.Cell(row, col++).Value = s.BankName;
            ws.Cell(row, col++).Value = s.Iban ?? s.BankAccountNo;
            ws.Cell(row, col).Value = s.Message;
            row++;
        }
        // Totals over payslips that are actually being paid.
        ws.Cell(row, 2).Value = "Total (excluding held / errors)";
        var lastMoneyCol = firstLineCol + columns.Count + 3;
        for (var c = firstLineCol; c <= lastMoneyCol; c++)
            ws.Cell(row, c).FormulaA1 = $"SUMIFS({ws.Cell(2, c).Address}:{ws.Cell(row - 1, c).Address},{ws.Cell(2, 5).Address}:{ws.Cell(row - 1, 5).Address},\"Ok\")";
        ws.Row(row).Style.Font.Bold = true;
        ws.Row(1).Style.Font.Bold = true;
        ws.Range(2, 6, row, lastMoneyCol).Style.NumberFormat.Format = "#,##0.##";
        ws.SheetView.FreezeRows(1);
        ws.SheetView.FreezeColumns(2);
        ws.Columns().AdjustToContents(1, Math.Min(row, 100));

        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        db.AddAuditEvent(AuditAction.Exported, $"Payroll register, {RunName(run)} (Excel)", CompanyId, entityType: nameof(PayrollRun), entityId: run.Id.ToString());
        await db.SaveChangesAsync();
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"payroll-register-{run.Year}-{run.Month:D2}{FileSuffix(run)}.xlsx");
    }

    /// <summary>
    /// Bank transfer list as CSV: approved runs only, bank-transfer employees, nothing held.
    /// A generic layout; most banks' bulk-upload templates can be filled from it.
    /// </summary>
    [Permission(Permissions.PayrollPay), AllEmployees]
    public async Task<IActionResult> BankFile(int id)
    {
        var run = await db.PayrollRuns.Include(r => r.Branch).FirstOrDefaultAsync(r => r.Id == id);
        if (run is null) return NotFound();
        if (!run.IsLocked) { Error("Approve the payroll before producing the bank file."); return RedirectToAction(nameof(Run), new { id }); }
        // Rows without an account would make the bank reject the whole upload; the run page lists them for manual payment.
        var slips = await BankTransferable(db.Payslips.Where(p => p.PayrollRunId == id))
            .OrderBy(p => p.EmployeeCode).ToListAsync();
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeCode,AccountTitle,BankName,AccountNumber,IBAN,Amount,Reference");
        foreach (var s in slips)
            sb.AppendLine(string.Join(",", Csv(s.EmployeeCode), Csv(s.BankAccountTitle ?? s.EmployeeName), Csv(s.BankName), Csv(s.BankAccountNo), Csv(s.Iban),
                s.NetPay.ToString("0.##", CultureInfo.InvariantCulture), Csv($"Salary {run.PeriodStart:MMM yyyy}")));
        db.AddAuditEvent(AuditAction.Exported, $"Bank transfer file, {RunName(run)}: {slips.Count} payments, {slips.Sum(s => s.NetPay):#,0.##} total", CompanyId, entityType: nameof(PayrollRun), entityId: run.Id.ToString());
        await db.SaveChangesAsync();
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"bank-transfer-{run.Year}-{run.Month:D2}{FileSuffix(run)}.csv");
    }

    /// <summary>"October 2026", or "October 2026, Karachi Office" / "October 2026, Contract employees" for a run of one group.</summary>
    internal static string RunName(PayrollRun run) =>
        $"{run.PeriodStart:MMMM yyyy}" + (run.BranchId is null && run.EmploymentTypes is null ? "" : $", {PayrollService.Scope(run)}");

    /// <summary>A partial run's files carry its branch and types, so two runs' downloads don't overwrite each other.</summary>
    private static string FileSuffix(PayrollRun run) =>
        string.Concat(new[] { run.Branch is { } b ? b.Code ?? b.Name : null, run.Types is { } ts ? string.Join("-", ts) : null }
            .Where(x => x is not null)
            .Select(x => "-" + string.Concat(x!.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-')).Trim('-')));

    internal static IQueryable<Payslip> BankTransferable(IQueryable<Payslip> q) =>
        q.Where(p => p.Status == PayslipStatus.Ok && p.PaymentMode == PaymentMode.BankTransfer && p.NetPay > 0
            && ((p.BankAccountNo != null && p.BankAccountNo != "") || (p.Iban != null && p.Iban != "")));

    /// <summary>Quotes a CSV field, and defuses values a spreadsheet would execute as a formula.</summary>
    internal static string Csv(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && "=+-@".Contains(v[0])) v = "'" + v;
        return $"\"{v.Replace("\"", "\"\"")}\"";
    }

    private IActionResult Done(int runId, string? error, string success)
    {
        if (error is null) Success(success); else Error(error);
        return RedirectToAction(nameof(Run), new { id = runId });
    }
}
