using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Hrms.Web.Models;
using Hrms.Web.Services.Payroll;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Employees;

/// <summary>A column the import understands. Headers are matched loosely: case, spaces, punctuation and a trailing * don't matter.</summary>
public sealed record ImportColumn(string Key, string Header, string Help, bool Required = false, bool Pay = false, bool IsDate = false, params string[] Aliases);

/// <summary>One sheet row, read and checked. Nothing is saved until the import is confirmed.</summary>
public sealed class ImportRow
{
    public int RowNumber { get; init; }
    public EmployeeForm Form { get; } = new();
    public BankAccountInput Bank { get; } = new();
    public string? Branch { get; set; }
    public string? Department { get; set; }
    public string? Designation { get; set; }
    public string? ReportsTo { get; set; }
    /// <summary>The manager <see cref="ReportsTo"/> was matched to: an employee already in HRMS, or another row of the sheet.</summary>
    public int? ManagerId { get; set; }
    public ImportRow? ManagerRow { get; set; }
    /// <summary>The matched manager as shown in the preview, e.g. "Nazim Nawaz (00005)".</summary>
    public string? ManagerName { get; set; }
    /// <summary>A manager was named but not found: the row is still imported, reporting to nobody until someone is chosen.</summary>
    public bool ManagerLeftBlank => ReportsTo is not null && ManagerId is null && ManagerRow is null;
    /// <summary>Becomes the employee's one (and highest) qualification.</summary>
    public string? Qualification { get; set; }
    public decimal? Gross { get; set; }
    public int? Stage { get; set; }
    public DateOnly? SalaryFrom { get; set; }
    /// <summary>The employee code is already in HRMS: the row is left out, not an error.</summary>
    public bool Exists { get; set; }
    public List<string> Errors { get; } = [];
    public List<string> Notes { get; } = [];
    public bool Ok => !Exists && Errors.Count == 0;
    public string Name => $"{Form.FirstName} {Form.LastName}".Trim();
}

public sealed class ImportPreview
{
    public List<ImportRow> Rows { get; } = [];
    /// <summary>Problems with the file as a whole; any of these stops the import.</summary>
    public List<string> FileErrors { get; } = [];
    public List<string> IgnoredColumns { get; } = [];
    public List<string> NewDepartments { get; } = [];
    public List<string> NewDesignations { get; } = [];
    public bool CreateMissing { get; init; }
    public int ToAdd => Rows.Count(r => r.Ok);
    /// <summary>Rows being imported whose Reports to couldn't be matched; their manager is chosen on the employee afterwards.</summary>
    public int ManagersLeftBlank => Rows.Count(r => r.Ok && r.ManagerLeftBlank);
    public bool CanImport => FileErrors.Count == 0 && ToAdd > 0;
}

/// <summary>
/// Adds existing staff in bulk from an Excel sheet. Reading checks every row the way the employee
/// form would and saves nothing; importing re-reads the same file and adds the rows that passed.
/// Employee codes already in HRMS are left alone, so a corrected file can be uploaded again.
/// </summary>
public class EmployeeImporter(HrmsDbContext db, EmployeeNumberService numbers, SalaryService salaries)
{
    public const int MaxRows = 3000;
    private const string Yes = "Yes", No = "No";

    public static readonly IReadOnlyList<ImportColumn> Columns =
    [
        new("Code", "Employee code", "Leave blank to number automatically.", Aliases: ["Code", "Emp code", "Employee no", "Emp no", "Employee number", "Emp ID", "Employee ID"]),
        new("LegacyCode", "Legacy code", "The employee's code in the old system, to match records with it.", Aliases: ["Old code", "Old employee code", "Legacy employee code", "Previous code", "Legacy ID"]),
        new("FirstName", "First name", "Or use one Name column with the full name.", Required: true),
        new("LastName", "Last name", ""),
        new("Name", "Name", "Full name, used when there are no First name / Last name columns. The last word becomes the last name.", Aliases: ["Full name", "Employee name"]),
        new("Father", "Father / spouse name", "", Aliases: ["Father name", "Father/Spouse", "Father or spouse", "Husband name"]),
        new("Gender", "Gender", "Male, Female or Other.", Required: true),
        new("DateOfBirth", "Date of birth", "", Required: true, IsDate: true, Aliases: ["DOB", "Birth date"]),
        new("MaritalStatus", "Marital status", "Single, Married, Divorced or Widowed.", Aliases: ["Marital"]),
        new("NationalId", "CNIC", "e.g. 35202-1234567-1", Required: true, Aliases: ["CNIC no", "National ID", "CNIC / national ID", "NIC"]),
        new("NationalIdIssued", "CNIC issue date", "", IsDate: true, Aliases: ["CNIC issued"]),
        new("NationalIdExpiry", "CNIC expiry date", "", Required: true, IsDate: true, Aliases: ["CNIC expires", "CNIC expiry"]),
        new("Nationality", "Nationality", ""),
        new("BloodGroup", "Blood group", "e.g. B+"),
        new("Religion", "Religion", "e.g. Islam"),
        new("Disability", "Disability", "No, Yes, or the nature of the disability (e.g. hearing impairment). Blank: not recorded.", Aliases: ["Disabled", "Disability details"]),
        new("WorkEmail", "Work email", "", Required: true, Aliases: ["Email", "Official email"]),
        new("PersonalEmail", "Personal email", ""),
        new("Mobile", "Mobile", "", Required: true, Aliases: ["Phone", "Cell", "Mobile no", "Contact no"]),
        new("City", "City", ""),
        new("CurrentAddress", "Current address", "", Required: true, Aliases: ["Address"]),
        new("PermanentAddress", "Permanent address", ""),
        new("EmergencyName", "Emergency contact", "", Aliases: ["Emergency contact name"]),
        new("EmergencyRelation", "Emergency relation", "", Aliases: ["Relation"]),
        new("EmergencyPhone", "Emergency phone", ""),
        new("Branch", "Branch", "Name or code of a branch set up in HRMS. Blank means the head office."),
        new("Department", "Department", "Name or code. A new one can be created by the import.", Required: true),
        new("Designation", "Designation", "Title or code. A new one can be created by the import.", Required: true),
        new("Grade", "Grade", "Name of a grade set up in HRMS."),
        new("ReportsTo", "Reports to", "Employee code, legacy code or full name of the manager, already in HRMS or elsewhere in this sheet. If it can't be matched the employee is still imported, and the manager is chosen on the employee afterwards.", Aliases: ["Manager", "Supervisor", "Line manager"]),
        new("EmploymentType", "Employment type", "Permanent, Contract, Probation, Intern, Part time or Daily wage. Blank means Permanent.", Aliases: ["Type"]),
        new("DateOfJoining", "Date of joining", "", Required: true, IsDate: true, Aliases: ["Joining date", "Joined", "DOJ", "Date joined"]),
        new("ProbationEnd", "Probation ends", "", IsDate: true, Aliases: ["Probation end date"]),
        new("Confirmation", "Confirmation date", "", IsDate: true, Aliases: ["Confirmed"]),
        new("ContractEnd", "Contract ends", "", IsDate: true, Aliases: ["Contract end date"]),
        new("Qualification", "Qualification", "The highest qualification, e.g. MBA. Add the others on the employee's Qualifications tab.", Aliases: ["Highest qualification", "Education"]),
        new("PaymentMode", "Payment mode", "Bank transfer, Cash or Cheque. Blank means bank transfer."),
        new("Bank", "Bank", "", Aliases: ["Bank name"]),
        new("BankBranch", "Bank branch", ""),
        new("AccountTitle", "Account title", ""),
        new("AccountNo", "Account no", "The account number or the IBAN is required.", Aliases: ["Account number", "Bank account no", "Bank account"]),
        new("Iban", "IBAN", "The account number or the IBAN is required."),
        new("TaxNo", "Tax no", "", Aliases: ["NTN", "Tax number"]),
        new("SocialSecurityNo", "Social security no", "", Aliases: ["SESSI no", "PESSI no"]),
        new("EobiNo", "EOBI no", ""),
        new("AllowEobi", "EOBI", "Yes or No. Blank means Yes.", Aliases: ["EOBI member", "Allow EOBI"]),
        new("AllowPf", "Provident fund", "Yes or No. Blank means Yes.", Aliases: ["PF", "PF member", "Allow provident fund"]),
        new("BiometricId", "Biometric ID", "The user number on the attendance device.", Aliases: ["Biometric", "Machine ID", "Device ID"]),
        new("Shift", "Shift", "Name of a shift set up in HRMS. Blank means the company default."),
        new("Gross", "Monthly gross", "Lump-sum monthly gross salary.", Pay: true, Aliases: ["Gross salary", "Gross", "Salary"]),
        new("Stage", "Pay scale stage", "For staff paid on their grade's pay scale: the stage, 0 = minimum.", Pay: true, Aliases: ["Stage"]),
        new("SalaryFrom", "Salary effective from", "Blank means the joining date, or the day after the last approved payroll month if that is later.", Pay: true, IsDate: true),
    ];

    private static readonly string[] DateFormats =
        ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "yyyy-M-d", "yyyy/M/d", "d-MMM-yyyy", "d MMM yyyy", "d-MMM-yy", "d MMM yy", "d MMMM yyyy", "d-MMMM-yyyy", "MMM d, yyyy", "MMMM d, yyyy", "d/M/yy"];

    public static string Normalize(string header) => Regex.Replace(header.ToLowerInvariant(), "[^a-z0-9]", "");

    // ---- template ------------------------------------------------------------------------

    /// <summary>A blank sheet with every column, dropdowns where the answer comes from a list, and an instructions sheet.</summary>
    public async Task<XLWorkbook> TemplateAsync(bool canSeePay)
    {
        var columns = Columns.Where(c => c.Key != "Name" && (canSeePay || !c.Pay)).ToList();
        var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Employees");
        var help = wb.Worksheets.Add("Instructions");
        var lists = wb.Worksheets.Add("Lists");

        // Lists the dropdowns read from.
        var listValues = new Dictionary<string, List<string>>
        {
            ["Branch"] = await db.Branches.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => x.Name).ToListAsync(),
            ["Department"] = await db.Departments.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => x.Name).ToListAsync(),
            ["Designation"] = await db.Designations.Where(x => x.IsActive).OrderBy(x => x.Title).Select(x => x.Title).ToListAsync(),
            ["Grade"] = await db.Grades.Where(x => x.IsActive).OrderBy(x => x.Level).Select(x => x.Name).ToListAsync(),
            ["Shift"] = await db.Shifts.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => x.Name).ToListAsync(),
            ["Gender"] = ["Male", "Female", "Other"],
            ["MaritalStatus"] = ["Single", "Married", "Divorced", "Widowed"],
            ["EmploymentType"] = ["Permanent", "Contract", "Probation", "Intern", "Part time", "Daily wage"],
            ["PaymentMode"] = ["Bank transfer", "Cash", "Cheque"],
            ["AllowEobi"] = [Yes, No],
            ["AllowPf"] = [Yes, No],
        };
        var listRanges = new Dictionary<string, IXLRange>();
        var lc = 1;
        foreach (var (key, values) in listValues)
        {
            lists.Cell(1, lc).Value = Columns.First(c => c.Key == key).Header;
            for (var i = 0; i < values.Count; i++) lists.Cell(i + 2, lc).Value = values[i];
            if (values.Count > 0) listRanges[key] = lists.Range(2, lc, values.Count + 1, lc);
            lc++;
        }
        lists.Row(1).Style.Font.Bold = true;
        lists.Columns().AdjustToContents();

        const int lastRow = MaxRows + 1;
        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            var cell = ws.Cell(1, i + 1);
            cell.Value = c.Required ? c.Header + " *" : c.Header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml(c.Required ? "#FDE7C8" : "#E8EEF9");
            var body = ws.Range(2, i + 1, lastRow, i + 1);
            if (c.IsDate) body.Style.NumberFormat.Format = "dd/mm/yyyy";
            else if (c.Key is "Gross" or "Stage") body.Style.NumberFormat.Format = "#,##0";
            else body.Style.NumberFormat.Format = "@"; // text, so CNICs, phone numbers and codes keep their leading zeros
            if (listRanges.TryGetValue(c.Key, out var source))
            {
                var dv = body.CreateDataValidation();
                dv.List(source, true);
                // Departments and designations may be new; the import can create them.
                dv.ErrorStyle = c.Key is "Department" or "Designation" ? XLErrorStyle.Information : XLErrorStyle.Stop;
                dv.ErrorTitle = c.Header;
                dv.ErrorMessage = c.Key is "Department" or "Designation" ? "Not in HRMS yet. The import can create it." : "Choose from the list.";
            }
            ws.Column(i + 1).Width = Math.Max(14, c.Header.Length + 4);
        }
        ws.SheetView.FreezeRows(1);

        help.Cell(1, 1).Value = "Import of employees";
        help.Cell(1, 1).Style.Font.Bold = true;
        help.Cell(1, 1).Style.Font.FontSize = 14;
        string[] intro =
        [
            "Fill in one employee per row on the Employees sheet, starting at row 2. Columns marked * are required.",
            "Columns can be in any order, and columns the import doesn't know are ignored, so an export from another system works too.",
            "Dates: day first, e.g. 05/07/1999 or 05-Jul-1999, or real Excel dates.",
            "Employees whose code is already in HRMS are skipped, so you can fix a file and upload it again.",
            "Nothing is saved until you have checked the preview and confirmed.",
        ];
        for (var i = 0; i < intro.Length; i++) help.Cell(i + 2, 1).Value = intro[i];
        var hr = intro.Length + 3;
        help.Cell(hr, 1).Value = "Column";
        help.Cell(hr, 2).Value = "Required";
        help.Cell(hr, 3).Value = "What to enter";
        help.Range(hr, 1, hr, 3).Style.Font.Bold = true;
        help.Range(hr, 1, hr, 3).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF9");
        foreach (var c in Columns.Where(c => canSeePay || !c.Pay))
        {
            hr++;
            help.Cell(hr, 1).Value = c.Header;
            help.Cell(hr, 2).Value = c.Required ? Yes : "";
            help.Cell(hr, 3).Value = c.Help;
        }
        help.Column(1).Width = 24;
        help.Column(2).Width = 10;
        help.Column(3).Width = 100;
        ws.SetTabActive();
        return wb;
    }

    // ---- read and check ------------------------------------------------------------------

    public async Task<ImportPreview> ReadAsync(Stream file, int companyId, bool canSeePay, bool createMissing)
    {
        var preview = new ImportPreview { CreateMissing = createMissing };
        XLWorkbook wb;
        try { wb = new XLWorkbook(file); }
        catch (Exception) { preview.FileErrors.Add("This file can't be read as an Excel workbook. Save it as .xlsx and try again."); return preview; }
        using var _ = wb;
        var ws = wb.Worksheets.FirstOrDefault(w => Normalize(w.Name) == "employees") ?? wb.Worksheet(1);

        // Header row → column numbers.
        var byName = new Dictionary<string, ImportColumn>();
        foreach (var c in Columns)
            foreach (var name in c.Aliases.Prepend(c.Header))
                byName.TryAdd(Normalize(name), c);
        var at = new Dictionary<string, int>();
        var lastColumn = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        for (var col = 1; col <= lastColumn; col++)
        {
            var header = ws.Cell(1, col).GetString().Trim();
            if (header.Length == 0) continue;
            if (byName.TryGetValue(Normalize(header), out var c) && !at.ContainsKey(c.Key) && (canSeePay || !c.Pay)) at[c.Key] = col;
            else preview.IgnoredColumns.Add(header);
        }
        if (!at.ContainsKey("FirstName") && !at.ContainsKey("Name")) preview.FileErrors.Add("There is no First name (or Name) column. Download the template to see the expected headings.");
        foreach (var c in Columns.Where(c => c.Required && c.Key != "FirstName" && !at.ContainsKey(c.Key)))
            preview.FileErrors.Add($"There is no {c.Header} column.");
        if (preview.FileErrors.Count > 0) return preview;

        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow - 1 > MaxRows) { preview.FileErrors.Add($"The sheet has {lastRow - 1:N0} rows; import at most {MaxRows:N0} at a time."); return preview; }

        // What's already in HRMS.
        var branches = await db.Branches.Where(x => x.IsActive).ToListAsync();
        var departments = await db.Departments.ToListAsync();
        var designations = await db.Designations.ToListAsync();
        var grades = await db.Grades.ToListAsync();
        var shifts = await db.Shifts.Where(x => x.IsActive).ToListAsync();
        var existing = await db.AllEmployees.Select(e => new { e.Id, e.EmployeeCode, e.FirstName, e.LastName, e.BiometricId, e.LegacyCode, e.Status }).ToListAsync();
        var codes = existing.Select(e => CodeKey(e.EmployeeCode)).ToHashSet();
        var biometrics = existing.Where(e => e.BiometricId != null).Select(e => e.BiometricId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var headOffice = branches.OrderByDescending(b => b.IsHeadOffice).ThenBy(b => b.Name).FirstOrDefault();
        var salaryFloor = await SalaryFloorAsync();

        static bool Match(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        static bool SameCode(string? a, string? b) => a is not null && b is not null && CodeKey(a) == CodeKey(b);
        var newDepartments = new List<string>();
        var newDesignations = new List<string>();

        for (var r = 2; r <= lastRow; r++)
        {
            var xlRow = ws.Row(r);
            if (at.Values.All(col => xlRow.Cell(col).Value.IsBlank || string.IsNullOrWhiteSpace(Text(xlRow.Cell(col))))) continue;
            var row = new ImportRow { RowNumber = r };
            var f = row.Form;
            var reported = new HashSet<string>();
            string? Get(string key) => at.TryGetValue(key, out var col) ? Text(xlRow.Cell(col)) : null;
            void Problem(string member, string message) { row.Errors.Add(message); reported.Add(member); }
            DateOnly? Date(string key, string member)
            {
                if (!at.TryGetValue(key, out var col)) return null;
                var cell = xlRow.Cell(col);
                if (string.IsNullOrWhiteSpace(Text(cell))) return null;
                if (TryDate(cell, out var d)) return d;
                Problem(member, $"{Columns.First(c => c.Key == key).Header}: can't read '{Text(cell)}' as a date.");
                return null;
            }
            T? Choice<T>(string key, string member, Func<string, T?> parse) where T : struct
            {
                var s = Get(key);
                if (s is null) return null;
                if (parse(s) is { } v) return v;
                Problem(member, $"{Columns.First(c => c.Key == key).Header}: '{s}' isn't one of the choices.");
                return null;
            }

            // Who
            f.EmployeeCode = Get("Code");
            f.LegacyCode = Get("LegacyCode");
            (f.FirstName, f.LastName) = (Get("FirstName") ?? "", Get("LastName"));
            if (f.FirstName.Length == 0 && Get("Name") is { } full) (f.FirstName, f.LastName) = SplitName(full);
            f.FatherOrSpouseName = Get("Father");
            f.Gender = Choice("Gender", nameof(f.Gender), ParseGender);
            f.DateOfBirth = Date("DateOfBirth", nameof(f.DateOfBirth));
            f.MaritalStatus = Choice("MaritalStatus", nameof(f.MaritalStatus), ParseEnum<MaritalStatus>);
            f.NationalId = Get("NationalId");
            f.NationalIdIssueDate = Date("NationalIdIssued", nameof(f.NationalIdIssueDate));
            f.NationalIdExpiryDate = Date("NationalIdExpiry", nameof(f.NationalIdExpiryDate));
            f.Nationality = Get("Nationality");
            f.BloodGroup = Get("BloodGroup")?.ToUpperInvariant().Replace(" ", "");
            f.Religion = Get("Religion");
            (f.HasDisability, f.DisabilityDetails) = ParseDisability(Get("Disability"));
            f.WorkEmail = Get("WorkEmail");
            f.PersonalEmail = Get("PersonalEmail");
            f.Mobile = Get("Mobile");
            f.City = Get("City");
            f.CurrentAddress = Get("CurrentAddress");
            f.PermanentAddress = Get("PermanentAddress");
            f.EmergencyContactName = Get("EmergencyName");
            f.EmergencyContactRelation = Get("EmergencyRelation");
            f.EmergencyContactPhone = Get("EmergencyPhone");

            // Job
            row.Branch = Get("Branch");
            if (row.Branch is null) { f.BranchId = headOffice?.Id; if (headOffice is null) Problem(nameof(f.BranchId), "No branch is set up in HRMS yet."); }
            else if (branches.FirstOrDefault(b => Match(b.Name, row.Branch) || Match(b.Code, row.Branch)) is { } branch) (f.BranchId, row.Branch) = (branch.Id, branch.Name);
            else Problem(nameof(f.BranchId), $"Branch: there is no branch '{row.Branch}'. Add it under Setup → Branches, or correct the name.");

            row.Department = Get("Department");
            if (row.Department is null) Problem(nameof(f.DepartmentId), "Department is required.");
            else if (departments.FirstOrDefault(d => Match(d.Name, row.Department) || Match(d.Code, row.Department)) is { } dept)
            {
                (f.DepartmentId, row.Department) = (dept.Id, dept.Name);
                if (!dept.IsActive) row.Notes.Add($"Department {dept.Name} is switched off.");
            }
            else if (!createMissing) Problem(nameof(f.DepartmentId), $"Department: there is no department '{row.Department}'.");
            else if (row.Department.Length > 150) Problem(nameof(f.DepartmentId), "Department: a name can be at most 150 characters.");
            else
            {
                f.DepartmentId = 0; // created on import
                if (!newDepartments.Any(n => Match(n, row.Department))) newDepartments.Add(row.Department);
                row.Department = newDepartments.First(n => Match(n, row.Department));
            }

            row.Designation = Get("Designation");
            if (row.Designation is null) Problem(nameof(f.DesignationId), "Designation is required.");
            else if (designations.FirstOrDefault(d => Match(d.Title, row.Designation) || Match(d.Code, row.Designation)) is { } desig)
            {
                (f.DesignationId, row.Designation) = (desig.Id, desig.Title);
                if (!desig.IsActive) row.Notes.Add($"Designation {desig.Title} is switched off.");
            }
            else if (!createMissing) Problem(nameof(f.DesignationId), $"Designation: there is no designation '{row.Designation}'.");
            else if (row.Designation.Length > 150) Problem(nameof(f.DesignationId), "Designation: a title can be at most 150 characters.");
            else
            {
                f.DesignationId = 0;
                if (!newDesignations.Any(n => Match(n, row.Designation))) newDesignations.Add(row.Designation);
                row.Designation = newDesignations.First(n => Match(n, row.Designation));
            }

            Grade? grade = null;
            if (Get("Grade") is { } gradeName)
            {
                grade = grades.FirstOrDefault(g => Match(g.Name, gradeName));
                if (grade is null) Problem(nameof(f.GradeId), $"Grade: there is no grade '{gradeName}'. Add it under Setup → Grades first.");
                else f.GradeId = grade.Id;
            }
            row.ReportsTo = Get("ReportsTo");
            f.EmploymentType = Choice("EmploymentType", nameof(f.EmploymentType), ParseEnum<EmploymentType>) ?? EmploymentType.Permanent;
            f.DateOfJoining = Date("DateOfJoining", nameof(f.DateOfJoining));
            if (f.DateOfJoining is null && !reported.Contains(nameof(f.DateOfJoining))) Problem(nameof(f.DateOfJoining), "Date of joining is required.");
            f.ProbationEndDate = Date("ProbationEnd", nameof(f.ProbationEndDate));
            f.ConfirmationDate = Date("Confirmation", nameof(f.ConfirmationDate));
            f.ContractEndDate = Date("ContractEnd", nameof(f.ContractEndDate));
            row.Qualification = Get("Qualification");
            if (row.Qualification is { Length: > 150 }) Problem("Qualification", "Qualification: at most 150 characters.");

            // Pay and bank
            f.PaymentMode = Choice("PaymentMode", nameof(f.PaymentMode), ParsePaymentMode) ?? PaymentMode.BankTransfer;
            row.Bank.BankName = Get("Bank");
            row.Bank.BankBranch = Get("BankBranch");
            row.Bank.AccountTitle = Get("AccountTitle");
            row.Bank.AccountNo = Get("AccountNo");
            row.Bank.Iban = Get("Iban")?.Replace(" ", "").ToUpperInvariant();
            if (!row.Bank.IsBlank)
            {
                if (string.IsNullOrWhiteSpace(row.Bank.BankName)) Problem("Bank", "Bank: enter the bank's name for the account.");
                if (row.Bank.AccountNo is null && row.Bank.Iban is null) Problem("Bank", "Bank: enter the account number or the IBAN.");
                if (row.Bank.Iban is { Length: < 15 or > 34 }) Problem("Bank", "IBAN: an IBAN is 15 to 34 characters (24 in Pakistan).");
                if (row.Bank.BankName is { Length: > 150 } || row.Bank.BankBranch is { Length: > 150 } || row.Bank.AccountTitle is { Length: > 150 } || row.Bank.AccountNo is { Length: > 50 })
                    Problem("Bank", "Bank: a bank detail is too long.");
            }
            f.TaxNo = Get("TaxNo");
            f.SocialSecurityNo = Get("SocialSecurityNo");
            f.EobiNo = Get("EobiNo");
            f.AllowEobi = Choice("AllowEobi", nameof(f.AllowEobi), ParseYesNo) ?? true;
            f.AllowProvidentFund = Choice("AllowPf", nameof(f.AllowProvidentFund), ParseYesNo) ?? true;
            f.BiometricId = Get("BiometricId");
            if (Get("Shift") is { } shiftName)
            {
                if (shifts.FirstOrDefault(s => Match(s.Name, shiftName)) is { } shift) f.ShiftId = shift.Id;
                else Problem(nameof(f.ShiftId), $"Shift: there is no shift '{shiftName}'.");
            }

            // Salary (payroll staff only; the columns are ignored for anyone else)
            if (Get("Gross") is { } grossText)
            {
                if (decimal.TryParse(grossText.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var gross) && gross is > 0 and <= 1_000_000_000) row.Gross = Math.Round(gross, 2);
                else Problem("Gross", $"Monthly gross: '{grossText}' isn't an amount above zero.");
            }
            if (Get("Stage") is { } stageText)
            {
                if (!int.TryParse(stageText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stage) || stage < 0) Problem("Stage", $"Pay scale stage: '{stageText}' isn't a stage number.");
                else if (grade is null) Problem("Stage", "Pay scale stage: give the grade whose scale it is on.");
                else if (PayScale.Of(grade) is not { } scale) Problem("Stage", $"Pay scale stage: grade {grade.Name} has no pay scale.");
                else if (stage > scale.Stages) Problem("Stage", $"Pay scale stage: {grade.Name} has stages 0 to {scale.Stages}.");
                else row.Stage = stage;
            }
            if (row.Gross is not null || row.Stage is not null)
            {
                var from = Date("SalaryFrom", "SalaryFrom");
                if (f.DateOfJoining is { } joined)
                {
                    if (from is { } given && given < joined) Problem("SalaryFrom", "Salary effective from: it can't be before the joining date.");
                    else if (from is { } early && salaryFloor is { } floor1 && early < floor1) Problem("SalaryFrom", $"Salary effective from: payroll is approved up to {floor1.AddDays(-1):dd MMM yyyy}, so the salary can start on {floor1:dd MMM yyyy} at the earliest.");
                    else row.SalaryFrom = from ?? (salaryFloor is { } floor2 && floor2 > joined ? floor2 : joined);
                    if (from is null && row.SalaryFrom > joined) row.Notes.Add($"Salary from {row.SalaryFrom:dd MMM yyyy}: payroll before that is already approved.");
                }
            }

            // The checks the employee form makes.
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(f, new ValidationContext(f), results, validateAllProperties: true);
            foreach (var v in results)
                if (!v.MemberNames.Any(reported.Contains)) row.Errors.Add(v.ErrorMessage ?? "Invalid value.");
            f.BankAccounts = row.Bank.IsBlank ? [] : [row.Bank];
            foreach (var (member, message) in f.MissingRequired())
                if (!reported.Contains(member) && !(member == nameof(f.BankAccounts) && reported.Contains("Bank"))) row.Errors.Add(message);
            if (f.Mobile is { Length: > 30 }) row.Errors.Add("Mobile: at most 30 characters.");
            if (f.BloodGroup is { Length: > 5 }) row.Errors.Add("Blood group: e.g. B+ or AB-.");
            if (f.DateOfBirth is { } dob && f.DateOfJoining is { } doj && dob.AddYears(14) > doj) row.Errors.Add("Date of birth must be at least 14 years before joining.");
            if (f.ProbationEndDate is { } pe && f.DateOfJoining is { } j1 && pe < j1) row.Errors.Add("Probation can't end before the joining date.");
            if (f.ConfirmationDate is { } cd && f.DateOfJoining is { } j2 && cd < j2) row.Errors.Add("The confirmation date can't be before the joining date.");
            if (f.NationalIdIssueDate is { } issued && issued > DateOnly.FromDateTime(DateTime.Today)) row.Errors.Add("CNIC issue date can't be in the future.");
            if (f.NationalIdIssueDate is { } iss && f.NationalIdExpiryDate is { } exp && exp <= iss) row.Errors.Add("CNIC expiry date must be after the issue date.");

            if (f.EmployeeCode is { } code)
            {
                if (codes.Contains(CodeKey(code))) row.Exists = true;
                else if (preview.Rows.Any(o => SameCode(o.Form.EmployeeCode, code))) row.Errors.Add($"Employee code {code} is used on another row too (row {preview.Rows.First(o => SameCode(o.Form.EmployeeCode, code)).RowNumber}).");
            }
            if (f.LegacyCode is { } legacy && !row.Exists)
            {
                if (existing.FirstOrDefault(e => SameCode(e.LegacyCode, legacy)) is { } holder) row.Errors.Add($"Legacy code {legacy} is already given to {holder.FirstName} {holder.LastName} ({holder.EmployeeCode}).");
                else if (preview.Rows.FirstOrDefault(o => !o.Exists && SameCode(o.Form.LegacyCode, legacy)) is { } other) row.Errors.Add($"Legacy code {legacy} is used on row {other.RowNumber} too.");
            }
            if (f.BiometricId is { } pin && !row.Exists)
            {
                if (biometrics.Contains(pin)) row.Errors.Add($"Biometric ID {pin} is already given to an employee in HRMS.");
                else if (preview.Rows.FirstOrDefault(o => !o.Exists && Match(o.Form.BiometricId, pin)) is { } other) row.Errors.Add($"Biometric ID {pin} is used on row {other.RowNumber} too.");
            }
            preview.Rows.Add(row);
        }

        // Managers: an employee already in HRMS, or another row being imported. Never a reason to refuse
        // a row: one that can't be matched is imported reporting to nobody, with a note, and the manager
        // is chosen on the employee's page afterwards.
        var people = existing.Select(e => new Person(e.Id, null, e.EmployeeCode, e.LegacyCode, $"{e.FirstName} {e.LastName}", e.Status == EmployeeStatus.Separated))
            .Concat(preview.Rows.Where(r => !r.Exists).Select(r => new Person(null, r, r.Form.EmployeeCode, r.Form.LegacyCode, r.Name, false)))
            .ToList();
        foreach (var row in preview.Rows.Where(r => r.Ok && r.ReportsTo is not null))
        {
            var key = row.ReportsTo!.Trim();
            var (found, how) = FindManager(people, key);
            string Blank(string why) => $"Reports to: {why} Left blank; choose the manager on the employee after the import.";
            if (found.Count > 1)
                row.Notes.Add(Blank($"'{key}' could be {string.Join(" or ", found.Take(3).Select(p => p.Describe()))}."));
            else if (found.Count == 0)
                row.Notes.Add(Blank($"no employee '{key}' in HRMS or in this sheet."));
            else if (found[0].Row == row)
                row.Notes.Add(Blank("an employee can't report to themselves."));
            else if (found[0].Left)
                row.Notes.Add(Blank($"{found[0].Describe()} has left."));
            else if (found[0].Row is { Ok: false })
                row.Notes.Add(Blank($"{found[0].Describe()} isn't being imported."));
            else
            {
                (row.ManagerId, row.ManagerRow, row.ManagerName) = (found[0].Id, found[0].Row, found[0].Describe());
                if (how == ManagerMatch.Partly) row.Notes.Add($"Reports to: '{key}' taken as {found[0].Describe()}.");
            }
        }

        // Only list what the rows that will be imported actually need.
        preview.NewDepartments.AddRange(newDepartments.Where(n => preview.Rows.Any(r => r.Ok && r.Form.DepartmentId == 0 && Match(r.Department, n))));
        preview.NewDesignations.AddRange(newDesignations.Where(n => preview.Rows.Any(r => r.Ok && r.Form.DesignationId == 0 && Match(r.Designation, n))));

        var company = await db.Companies.IgnoreQueryFilters().SingleAsync(c => c.Id == companyId);
        var headcount = existing.Count(e => e.Status != EmployeeStatus.Separated);
        if (headcount + preview.ToAdd > company.MaxEmployees)
            preview.FileErrors.Add($"Your subscription covers {company.MaxEmployees:N0} employees and {headcount:N0} are in use, so at most {Math.Max(0, company.MaxEmployees - headcount):N0} can be added; this sheet has {preview.ToAdd:N0}. Contact the platform administrator to raise the limit.");
        if (preview.Rows.Count == 0) preview.FileErrors.Add("The sheet has headings but no employees under them.");
        return preview;
    }

    // ---- import --------------------------------------------------------------------------

    /// <summary>Adds the rows that passed, all or nothing. Returns the number of employees added.</summary>
    public async Task<int> ImportAsync(ImportPreview preview, string fileName, int companyId, string by)
    {
        if (!preview.CanImport) return 0;
        var rows = preview.Rows.Where(r => r.Ok).ToList();
        await using var tx = await db.Database.BeginTransactionAsync();

        // New departments and designations first, so the employees can point at them.
        var departments = preview.NewDepartments.Select(n => new Department { Name = n }).ToList();
        var designations = preview.NewDesignations.Select(n => new Designation { Title = n }).ToList();
        db.Departments.AddRange(departments);
        db.Designations.AddRange(designations);
        await db.SaveChangesAsync();
        var designationTitles = await db.Designations.ToDictionaryAsync(d => d.Id, d => d.Title);

        var added = new List<(ImportRow Row, Employee Employee)>();
        var taken = rows.Where(r => r.Form.EmployeeCode is not null).Select(r => r.Form.EmployeeCode!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var f = row.Form;
            if (f.DepartmentId == 0) f.DepartmentId = departments.First(d => string.Equals(d.Name, row.Department, StringComparison.OrdinalIgnoreCase)).Id;
            if (f.DesignationId == 0) f.DesignationId = designations.First(d => string.Equals(d.Title, row.Designation, StringComparison.OrdinalIgnoreCase)).Id;

            var e = new Employee();
            f.ApplyTo(e);
            if (f.EmployeeCode is { } code) e.EmployeeCode = code.Trim();
            else
            {
                do e.EmployeeCode = await numbers.NextCodeAsync(companyId); // skip codes already used, in HRMS or in this sheet
                while (taken.Contains(e.EmployeeCode) || await db.AllEmployees.AnyAsync(x => x.EmployeeCode == e.EmployeeCode));
                taken.Add(e.EmployeeCode);
            }
            e.ProbationEndDate ??= e.EmploymentType == EmploymentType.Probation ? e.DateOfJoining.AddMonths(3) : null;
            if (row.Qualification is { } degree)
            {
                e.Qualifications.Add(new EmployeeQualification { Degree = degree, IsHighest = true });
                e.Qualification = degree;
            }
            if (!row.Bank.IsBlank)
            {
                var account = new EmployeeBankAccount
                {
                    BankName = row.Bank.BankName!, BankBranch = row.Bank.BankBranch, AccountTitle = row.Bank.AccountTitle,
                    AccountNo = row.Bank.AccountNo, Iban = row.Bank.Iban, IsPrimary = true,
                };
                e.BankAccounts.Add(account);
                (e.BankName, e.BankBranch, e.BankAccountTitle, e.BankAccountNo, e.Iban) = (account.BankName, account.BankBranch, account.AccountTitle, account.AccountNo, account.Iban);
            }
            db.Employees.Add(e);
            db.EmployeeEvents.Add(new EmployeeEvent { Employee = e, Type = EmployeeEventType.Joined, EffectiveDate = e.DateOfJoining,
                Summary = $"Joined as {designationTitles.GetValueOrDefault(e.DesignationId ?? 0)}", Details = $"Imported from {fileName}", RecordedBy = by });
            if (row.SalaryFrom is { } from)
            {
                var change = row.Stage is { } stage
                    ? new SalaryChange(from, SalarySystem.PayScale, null, e.GradeId, stage, "Imported")
                    : new SalaryChange(from, SalarySystem.Individual, row.Gross, null, null, "Imported");
                if (await salaries.ReviseAsync(e, change, null, by) is { } error)
                    throw new InvalidOperationException($"Row {row.RowNumber}: {error}");
            }
            added.Add((row, e));
        }
        await db.SaveChangesAsync();

        // Managers, as matched by the preview, now that everyone has an id. Unmatched ones stay blank.
        foreach (var (row, e) in added)
        {
            if (row.ManagerId is { } id) e.ReportsToId = id;
            else if (row.ManagerRow is { } boss && added.FirstOrDefault(a => a.Row == boss) is { Employee: { } manager }) e.ReportsToId = manager.Id;
        }
        db.AddAuditEvent(AuditAction.Imported, $"Employee file {fileName}: {added.Count} employees added", companyId);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return added.Count;
    }

    /// <summary>The first day a new salary may start: the day after the last approved or paid payroll month.</summary>
    private async Task<DateOnly?> SalaryFloorAsync()
    {
        var last = await db.PayrollRuns.Where(r => r.Status == PayrollRunStatus.Approved || r.Status == PayrollRunStatus.Paid)
            .MaxAsync(r => (DateOnly?)r.PeriodEnd);
        return last?.AddDays(1);
    }

    // ---- reading cells -------------------------------------------------------------------

    /// <summary>A cell as text. Whole numbers lose the ".0" Excel gives them, so codes and account numbers read correctly.</summary>
    public static string? Text(IXLCell cell)
    {
        var v = cell.Value;
        string s;
        if (v.IsBlank || v.IsError) return null;
        if (v.IsNumber)
        {
            var n = v.GetNumber();
            s = n == Math.Floor(n) && Math.Abs(n) < 1e15 ? ((long)n).ToString(CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture);
        }
        else if (v.IsDateTime) s = v.GetDateTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        else if (v.IsBoolean) s = v.GetBoolean() ? Yes : No;
        else s = cell.GetString();
        s = s.Trim();
        return s.Length == 0 ? null : s;
    }

    public static bool TryDate(IXLCell cell, out DateOnly date)
    {
        var v = cell.Value;
        date = default;
        if (v.IsDateTime) date = DateOnly.FromDateTime(v.GetDateTime());
        else if (v.IsNumber && v.GetNumber() is > 1 and < 2958466) date = DateOnly.FromDateTime(DateTime.FromOADate(v.GetNumber()));
        else if (!TryDate(Text(cell), out date)) return false;
        return date.Year is >= 1900 and <= 2100;
    }

    public static bool TryDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = Regex.Replace(text.Trim(), @"\s+", " ");
        if (DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt)
            // Excel sometimes stores a date as text with a midnight time after it.
            || DateTime.TryParseExact(t.Split(' ')[0], DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
        {
            date = DateOnly.FromDateTime(dt);
            return date.Year is >= 1900 and <= 2100;
        }
        return false;
    }

    /// <summary>
    /// How codes are compared: ignoring case and, for all-digit codes, leading zeros, because Excel
    /// turns a code typed as 00005 into the number 5.
    /// </summary>
    /// <summary>Someone a "Reports to" cell can point at: an employee in HRMS (<see cref="Id"/>) or a row of the sheet.</summary>
    public sealed record Person(int? Id, ImportRow? Row, string? Code, string? Legacy, string Name, bool Left)
    {
        public string Describe() => Row is null ? $"{Name} ({Code})" : $"{Name} (row {Row.RowNumber})";
    }

    public enum ManagerMatch { None, Exactly, Partly }

    private static readonly HashSet<string> Titles = ["mr", "mrs", "ms", "miss", "dr", "sb", "sahib", "sir"];

    private static string[] NameWords(string name) =>
        Regex.Split(name.ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0 && !Titles.Contains(w)).ToArray();

    /// <summary>
    /// Who a "Reports to" cell means: an employee code, then a legacy code, then the full name (case,
    /// spacing and titles such as Mr. or Sb. ignored), then a shorter or longer form of the name that
    /// fits one person only ("Muhammad Aamir" for Muhammad Aamir Jamil, "Syed Shahzeb Sabih" for
    /// Shahzeb Sabih). Someone who has left only counts when nobody current matches.
    /// </summary>
    public static (List<Person> Found, ManagerMatch How) FindManager(IReadOnlyList<Person> people, string key)
    {
        static List<Person> Current(List<Person> found) => found.Count > 1 && found.Any(p => !p.Left) ? found.Where(p => !p.Left).ToList() : found;
        var code = CodeKey(key);
        var found = people.Where(p => p.Code is not null && CodeKey(p.Code) == code).ToList();
        if (found.Count == 0) found = people.Where(p => p.Legacy is not null && CodeKey(p.Legacy) == code).ToList();
        var words = NameWords(key);
        if (found.Count == 0 && words.Length > 0) found = people.Where(p => NameWords(p.Name).SequenceEqual(words)).ToList();
        if (found.Count > 0) return (Current(found), ManagerMatch.Exactly);
        if (words.Length < 2) return ([], ManagerMatch.None); // one word ("Imran") is too little to go on
        found = people.Where(p => NameWords(p.Name) is { Length: >= 2 } n && (words.All(n.Contains) || n.All(words.Contains))).ToList();
        return (Current(found), found.Count > 0 ? ManagerMatch.Partly : ManagerMatch.None);
    }

    public static string CodeKey(string code)
    {
        var c = code.Trim().ToUpperInvariant();
        return c.Length > 0 && c.All(char.IsAsciiDigit) ? c.TrimStart('0') is { Length: > 0 } n ? n : "0" : c;
    }

    public static (string First, string? Last) SplitName(string full)
    {
        var parts = Regex.Split(full.Trim(), @"\s+");
        return parts.Length == 1 ? (parts[0], null) : (string.Join(' ', parts[..^1]), parts[^1]);
    }

    public static T? ParseEnum<T>(string text) where T : struct, Enum
    {
        var key = Normalize(text);
        foreach (var value in Enum.GetValues<T>())
            if (Normalize(value.ToString()) == key) return value;
        return null;
    }

    public static Gender? ParseGender(string text) => Normalize(text) switch
    {
        "m" => Gender.Male,
        "f" => Gender.Female,
        _ => ParseEnum<Gender>(text),
    };

    public static PaymentMode? ParsePaymentMode(string text) => Normalize(text) switch
    {
        "bank" or "transfer" or "banktransfer" or "online" => PaymentMode.BankTransfer,
        _ => ParseEnum<PaymentMode>(text),
    };

    /// <summary>"No" or "None" is none, "Yes" is one, and anything else is one of that nature.</summary>
    public static (bool? Has, string? Details) ParseDisability(string? text) =>
        string.IsNullOrWhiteSpace(text) ? (null, null)
        : Normalize(text) is "none" or "nil" or "na" ? (false, null)
        : ParseYesNo(text) is { } yesNo ? (yesNo, null)
        : (true, text.Trim());

    public static bool? ParseYesNo(string text) => Normalize(text) switch
    {
        "yes" or "y" or "true" or "1" => true,
        "no" or "n" or "false" or "0" => false,
        _ => null,
    };
}
