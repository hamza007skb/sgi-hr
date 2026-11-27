using ClosedXML.Excel;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services;
using Hrms.Web.Services.Employees;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

public sealed class EmployeeImportTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company;

    public EmployeeImportTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using var platform = new HrmsDbContext(_options, new FixedTenantContext(null)) { AuditEnabled = false };
        platform.Database.EnsureCreated();
        var acme = new Company { Name = "Acme", Code = "acme", TimeZoneId = "UTC", MaxEmployees = 10 };
        platform.Companies.Add(acme);
        platform.SaveChanges();
        _company = acme.Id;

        using var db = Db();
        var branch = new Branch { Name = "Head Office", Code = "HO", IsHeadOffice = true };
        var finance = new Department { Name = "Finance", Code = "FIN" };
        var accountant = new Designation { Title = "Accountant" };
        db.AddRange(branch, finance, accountant, new Branch { Name = "Lahore" }, new Grade { Name = "G1", Level = 1 });
        db.SaveChanges();
        db.Employees.Add(new Employee { EmployeeCode = "00005", FirstName = "Nazim", LastName = "Nawaz", DateOfJoining = new DateOnly(1999, 7, 5),
            BranchId = branch.Id, DepartmentId = finance.Id, DesignationId = accountant.Id, BiometricId = "77", LegacyCode = "N-0005" });
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company)) { AuditEnabled = false };

    private static EmployeeImporter Importer(HrmsDbContext db) => new(db, new EmployeeNumberService(db), new SalaryService(db));

    /// <summary>What every employee must have (EmployeeForm.MissingRequired); a sheet gets these columns unless the test gives them.</summary>
    private static readonly (string Header, object Value)[] Required =
        [("Gender", "Male"), ("Date of birth", "01/01/1970"), ("CNIC", "35202-1234567-1"), ("CNIC expiry date", "01/01/2030"),
         ("Work email", "staff@acme.test"), ("Mobile", "0300-1234567"), ("Current address", "1 Mall Road, Lahore"), ("Bank", "HBL"), ("Account no", "0012345678901")];

    private static MemoryStream Sheet(string[] headers, params object?[][] rows)
    {
        var extra = Required.Where(x => !headers.Any(h => h.TrimEnd(' ', '*') == x.Header)).ToList();
        headers = [.. headers, .. extra.Select(x => x.Header)];
        rows = rows.Select(r => (object?[])[.. r, .. extra.Select(x => x.Value)]).ToArray();
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Employees");
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                ws.Cell(r + 2, c + 1).Value = rows[r][c] switch
                {
                    null => Blank.Value,
                    DateTime d => d,
                    double n => n,
                    var v => v.ToString(),
                };
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static readonly string[] Headers = ["Employee code *", "First name *", "Last name", "Department *", "Designation *", "Date of joining *", "Reports to", "Biometric ID", "Bank", "Account no", "Monthly gross"];

    [Fact]
    public async Task Rows_are_checked_like_the_employee_form_and_nothing_is_saved_until_import()
    {
        await using var db = Db();
        using var file = Sheet(Headers,
            ["00005", "Nazim", "Nawaz", "Finance", "Accountant", "05/07/1999", null, null, null, null, null],               // already in HRMS
            ["00100", "Sara", "Khan", "finance", "Accountant", new DateTime(2020, 3, 1), "00005", "101", "HBL", "0012345678901", 85000d],
            ["00101", "Ali", "Raza", "Audit", "Auditor", "1-Mar-2021", "00100", "102", "MCB", "PK36SCBL0000001123456702", null],                  // new department and designation; manager in the sheet
            ["00102", "Bad", "Date", "Finance", "Accountant", "31/02/2021", null, null, null, null, null],                 // no such date
            ["00103", "Dup", "Pin", "Finance", "Accountant", "01/01/2022", null, "101", null, null, null],                 // biometric ID used on row 3
            ["00104", "Lost", "Manager", "Finance", "Accountant", "01/01/2022", "00102", null, "HBL", "0012", null],       // manager row fails: imported without a manager
            ["00105", "No", "Bank", "Finance", "Accountant", "01/01/2022", null, null, "HBL", null, null]);                 // bank without a number

        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: true, createMissing: true);

        Assert.Empty(preview.FileErrors);
        Assert.Equal(7, preview.Rows.Count);
        Assert.True(preview.Rows[0].Exists);
        Assert.True(preview.Rows[1].Ok, string.Join("; ", preview.Rows[1].Errors));
        Assert.True(preview.Rows[2].Ok, string.Join("; ", preview.Rows[2].Errors));
        Assert.Contains(preview.Rows[3].Errors, e => e.Contains("as a date"));
        Assert.Contains(preview.Rows[4].Errors, e => e.Contains("Biometric ID 101 is used on row 3"));
        Assert.True(preview.Rows[5].Ok, string.Join("; ", preview.Rows[5].Errors));
        Assert.Contains(preview.Rows[5].Notes, n => n.Contains("Bad Date (row 5) isn't being imported. Left blank"));
        Assert.Contains(preview.Rows[6].Errors, e => e.Contains("account number or the IBAN"));
        Assert.Equal(["Audit"], preview.NewDepartments);
        Assert.Equal(["Auditor"], preview.NewDesignations);
        Assert.Equal(3, preview.ToAdd);
        Assert.Equal(1, preview.ManagersLeftBlank);
        Assert.Equal(1, await db.Employees.CountAsync());

        var added = await Importer(db).ImportAsync(preview, "staff.xlsx", _company, "Hana HR");

        Assert.Equal(3, added);
        await using var check = Db();
        var sara = await check.Employees.Include(e => e.BankAccounts).SingleAsync(e => e.EmployeeCode == "00100");
        var ali = await check.Employees.Include(e => e.Department).Include(e => e.Designation).SingleAsync(e => e.EmployeeCode == "00101");
        var nazim = await check.Employees.SingleAsync(e => e.EmployeeCode == "00005");
        Assert.Equal(nazim.Id, sara.ReportsToId);
        Assert.Equal(sara.Id, ali.ReportsToId);
        Assert.Null((await check.Employees.SingleAsync(e => e.EmployeeCode == "00104")).ReportsToId);
        Assert.Equal(("Audit", "Auditor"), (ali.Department!.Name, ali.Designation!.Title));
        Assert.Equal(new DateOnly(2021, 3, 1), ali.DateOfJoining);
        Assert.Equal(("HBL", "0012345678901", true), (sara.BankName, sara.BankAccountNo, Assert.Single(sara.BankAccounts).IsPrimary));
        var salary = await check.EmployeeSalaries.SingleAsync(s => s.EmployeeId == sara.Id);
        Assert.Equal((85000m, new DateOnly(2020, 3, 1), SalarySystem.Individual), (salary.GrossSalary, salary.EffectiveFrom, salary.Basis));
        Assert.Contains(await check.EmployeeEvents.Where(e => e.EmployeeId == ali.Id).ToListAsync(), e => e.Type == EmployeeEventType.Joined && e.Summary == "Joined as Auditor");
    }

    [Fact]
    public async Task A_code_that_Excel_stored_as_a_number_still_matches_its_employee()
    {
        await using var db = Db();
        using var file = Sheet(["Code", "First name", "Department", "Designation", "Date of joining", "Reports to"],
            [5d, "Nazim", "Finance", "Accountant", "05/07/1999", null],
            ["00300", "Sara", "Finance", "Accountant", "01/01/2024", 5d]);
        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: false);
        Assert.True(preview.Rows[0].Exists);
        Assert.True(preview.Rows[1].Ok, string.Join("; ", preview.Rows[1].Errors));
        Assert.Equal(("5", "ACM-7"), (EmployeeImporter.CodeKey("00005"), EmployeeImporter.CodeKey(" acm-7 ")));
    }

    [Fact]
    public async Task Managers_are_found_by_legacy_code_or_a_shortened_name_and_never_block_a_row()
    {
        await using var db = Db();
        using var file = Sheet(["Employee code", "Legacy code", "First name", "Last name", "Department", "Designation", "Date of joining", "Reports to"],
            ["S-80020", "80020", "MUHAMMAD AAMIR", "JAMIL", "Finance", "Accountant", "01/10/2012", "Mr. Nazim Nawaz"],   // in HRMS, title ignored
            ["S-00114", "00114", "SHAHZEB", "SABIH", "Finance", "Accountant", "03/05/2024", "n-0005"],               // HRMS legacy code
            ["S-00040", "00040", "Sikandar", "Mirza", "Finance", "Accountant", "23/02/2008", "Muhammad  Aamir"],     // shortened, extra space
            ["S-00020", "00020", "Ali", "Rashid", "Finance", "Accountant", "29/08/2005", "Syed Shahzeb Sabih"],      // longer than the sheet's name
            ["S-00021", "00021", "Qadeer", "Ahmed", "Finance", "Accountant", "13/06/2005", "Farrukh Aleem"],         // nobody
            ["S-00022", "00022", "Saqib", "Nawaz", "Finance", "Accountant", "20/11/2006", "Nawaz"],                  // one word: too little
            ["S-00023", "00023", "Umair", "Khan", "Finance", "Accountant", "08/01/2019", "00040"]);                  // legacy code in the sheet

        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: false);

        Assert.All(preview.Rows, r => Assert.True(r.Ok, string.Join("; ", r.Errors)));
        Assert.Equal("Nazim Nawaz (00005)", preview.Rows[0].ManagerName);
        Assert.Equal("Nazim Nawaz (00005)", preview.Rows[1].ManagerName);
        Assert.Same(preview.Rows[0], preview.Rows[2].ManagerRow);
        Assert.Contains("Reports to: 'Muhammad  Aamir' taken as MUHAMMAD AAMIR JAMIL (row 2).", preview.Rows[2].Notes);
        Assert.Same(preview.Rows[1], preview.Rows[3].ManagerRow);
        Assert.True(preview.Rows[4].ManagerLeftBlank);
        Assert.Contains(preview.Rows[4].Notes, n => n.Contains("no employee 'Farrukh Aleem'"));
        Assert.True(preview.Rows[5].ManagerLeftBlank);
        Assert.Same(preview.Rows[2], preview.Rows[6].ManagerRow);
        Assert.Equal(2, preview.ManagersLeftBlank);

        Assert.Equal(7, await Importer(db).ImportAsync(preview, "staff.xlsx", _company, "Hana HR"));
        await using var check = Db();
        var byLegacy = await check.Employees.Where(e => e.LegacyCode != null).ToDictionaryAsync(e => e.LegacyCode!, e => e);
        var nazim = await check.Employees.SingleAsync(e => e.EmployeeCode == "00005");
        Assert.Equal(nazim.Id, byLegacy["80020"].ReportsToId);
        Assert.Equal(byLegacy["80020"].Id, byLegacy["00040"].ReportsToId);
        Assert.Equal(byLegacy["00114"].Id, byLegacy["00020"].ReportsToId);
        Assert.Null(byLegacy["00021"].ReportsToId);
        Assert.Equal(byLegacy["00040"].Id, byLegacy["00023"].ReportsToId);
    }

    [Fact]
    public void A_shortened_name_that_fits_two_people_matches_nobody()
    {
        EmployeeImporter.Person P(string name) => new(1, null, "X", null, name, false);
        var (found, how) = EmployeeImporter.FindManager([P("Muhammad Ali Rashid"), P("Muhammad Ali Khan"), P("Usman Ali")], "Muhammad Ali");
        Assert.Equal((2, EmployeeImporter.ManagerMatch.Partly), (found.Count, how));
        (found, _) = EmployeeImporter.FindManager([P("Muhammad Ali Rashid"), P("Usman Ali")], "Muhammad Ali");
        Assert.Equal("Muhammad Ali Rashid", Assert.Single(found).Name);
    }

    [Fact]
    public async Task Unknown_departments_are_mistakes_unless_creating_them_is_allowed()
    {
        await using var db = Db();
        using var file = Sheet(["First name", "Department", "Designation", "Date of joining"], ["Sara", "Audit", "Accountant", "01/01/2024"]);
        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: false);
        Assert.Contains(preview.Rows[0].Errors, e => e.Contains("no department 'Audit'"));
        Assert.False(preview.CanImport);
    }

    [Fact]
    public async Task A_salary_starts_after_approved_payroll()
    {
        await using var db = Db();
        db.PayrollRuns.Add(new PayrollRun { Year = 2026, Month = 9, PeriodStart = new DateOnly(2026, 9, 1), PeriodEnd = new DateOnly(2026, 9, 30), Status = PayrollRunStatus.Paid });
        await db.SaveChangesAsync();
        using var file = Sheet(["Code", "Name", "Department", "Designation", "DOJ", "Gross salary", "Salary effective from"],
            ["00200", "Muhammad Ali Khan", "FIN", "Accountant", "05/07/1999", "120,000", null],
            ["00201", "Early Salary", "FIN", "Accountant", "05/07/1999", 90000d, "01/09/2026"]);

        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: true, createMissing: false);

        var first = preview.Rows[0];
        Assert.True(first.Ok, string.Join("; ", first.Errors));
        Assert.Equal(("Muhammad Ali", "Khan"), (first.Form.FirstName, first.Form.LastName)); // a full-name column, split on the last word
        Assert.Equal("Finance", first.Department); // matched on the department code
        Assert.Equal((120000m, new DateOnly(2026, 10, 1)), (first.Gross, first.SalaryFrom));
        Assert.Contains(preview.Rows[1].Errors, e => e.Contains("at the earliest"));
    }

    [Fact]
    public async Task Salary_columns_are_ignored_for_staff_who_cannot_see_pay()
    {
        await using var db = Db();
        using var file = Sheet(["First name", "Department", "Designation", "Date of joining", "Monthly gross"], ["Sara", "Finance", "Accountant", "01/01/2024", 50000d]);
        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: false);
        Assert.Contains("Monthly gross", preview.IgnoredColumns);
        Assert.Null(preview.Rows[0].Gross);
    }

    [Fact]
    public async Task The_subscription_limit_stops_the_whole_import()
    {
        await using var db = Db();
        var rows = Enumerable.Range(1, 10).Select(i => new object?[] { $"Person {i}", "Finance", "Accountant", "01/01/2024" }).ToArray();
        using var file = Sheet(["Name", "Department", "Designation", "Date of joining"], rows);
        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: false);
        Assert.Contains(preview.FileErrors, e => e.Contains("at most 9 can be added"));
        Assert.False(preview.CanImport);
    }

    [Fact]
    public async Task Every_employee_needs_the_required_details()
    {
        await using var db = Db();
        using var file = Sheet(["First name", "Department", "Designation", "Date of joining", "Mobile", "Bank", "Account no"],
            ["Sara", "Finance", "Accountant", "01/01/2024", null, null, null]);
        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: false);
        var errors = Assert.Single(preview.Rows).Errors;
        Assert.Contains("Mobile number is required.", errors);
        Assert.Contains(errors, e => e.StartsWith("At least one bank account"));
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public async Task A_legacy_code_belongs_to_one_employee()
    {
        await using var db = Db();
        using var file = Sheet(["First name", "Department", "Designation", "Date of joining", "Old code"],
            ["Sara", "Finance", "Accountant", "01/01/2024", "n-0005"],
            ["Ali", "Finance", "Accountant", "01/01/2024", "L-17"],
            ["Hina", "Finance", "Accountant", "01/01/2024", "L-17"]);
        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: false);
        Assert.Contains("Legacy code n-0005 is already given to Nazim Nawaz (00005).", preview.Rows[0].Errors);
        Assert.True(preview.Rows[1].Ok, string.Join("; ", preview.Rows[1].Errors));
        Assert.Equal("L-17", preview.Rows[1].Form.LegacyCode);
        Assert.Contains("Legacy code L-17 is used on row 3 too.", preview.Rows[2].Errors);
    }

    [Fact]
    public async Task A_sheet_without_the_required_columns_is_refused()
    {
        await using var db = Db();
        using var file = Sheet(["First name", "Department"], ["Sara", "Finance"]);
        var preview = await Importer(db).ReadAsync(file, _company, canSeePay: false, createMissing: true);
        Assert.Contains("There is no Designation column.", preview.FileErrors);
        Assert.Contains("There is no Date of joining column.", preview.FileErrors);
    }

    [Fact]
    public async Task The_template_reads_back_with_every_column_recognised()
    {
        await using var db = Db();
        using var wb = await Importer(db).TemplateAsync(canSeePay: true);
        var ws = wb.Worksheet("Employees");
        var headers = ws.Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        var col = (string h) => headers.FindIndex(x => x.StartsWith(h)) + 1;
        ws.Cell(2, col("First name")).Value = "Sara";
        ws.Cell(2, col("Department")).Value = "Finance";
        ws.Cell(2, col("Designation")).Value = "Accountant";
        ws.Cell(2, col("Date of joining")).Value = new DateTime(2024, 1, 1);
        ws.Cell(2, col("CNIC")).Value = "35202-1234567-1";
        foreach (var (header, value) in Required.Where(x => x.Header != "CNIC")) ws.Cell(2, col(header)).Value = value.ToString();
        Assert.Contains("Head Office", wb.Worksheet("Lists").Column(1).CellsUsed().Select(c => c.GetString()));
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var preview = await Importer(db).ReadAsync(ms, _company, canSeePay: true, createMissing: false);

        Assert.Empty(preview.IgnoredColumns);
        var row = Assert.Single(preview.Rows);
        Assert.True(row.Ok, string.Join("; ", row.Errors));
        Assert.Equal(("35202-1234567-1", "Head Office"), (row.Form.NationalId, row.Branch ?? "Head Office"));
    }

    [Theory]
    [InlineData("05/07/1999", 1999, 7, 5)]
    [InlineData("5-7-1999", 1999, 7, 5)]
    [InlineData("05-Jul-1999", 1999, 7, 5)]
    [InlineData("5 July 1999", 1999, 7, 5)]
    [InlineData("1999-07-05", 1999, 7, 5)]
    [InlineData("05.07.1999", 1999, 7, 5)]
    [InlineData("05/07/1999 00:00:00", 1999, 7, 5)]
    public void Dates_are_read_day_first(string text, int y, int m, int d)
    {
        Assert.True(EmployeeImporter.TryDate(text, out var date));
        Assert.Equal(new DateOnly(y, m, d), date);
    }

    [Theory]
    [InlineData("Part time", EmploymentType.PartTime)]
    [InlineData("daily-wage", EmploymentType.DailyWage)]
    [InlineData("PERMANENT", EmploymentType.Permanent)]
    public void Choices_ignore_case_and_spacing(string text, EmploymentType expected) =>
        Assert.Equal(expected, EmployeeImporter.ParseEnum<EmploymentType>(text));

    [Fact]
    public void Short_forms_are_understood()
    {
        Assert.Equal(Gender.Female, EmployeeImporter.ParseGender("F"));
        Assert.Equal(PaymentMode.BankTransfer, EmployeeImporter.ParsePaymentMode("Bank"));
        Assert.Equal(false, EmployeeImporter.ParseYesNo("n"));
        Assert.Null(EmployeeImporter.ParseYesNo("maybe"));
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("No", false, null)]
    [InlineData("N/A", false, null)]
    [InlineData("yes", true, null)]
    [InlineData(" Hearing impairment ", true, "Hearing impairment")]
    public void Disability_is_no_yes_or_its_nature(string text, bool? has, string? details) =>
        Assert.Equal((has, details), EmployeeImporter.ParseDisability(text));
}
