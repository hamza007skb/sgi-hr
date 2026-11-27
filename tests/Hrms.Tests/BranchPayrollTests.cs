using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>A month's payroll run for the whole company, or branch by branch.</summary>
public sealed class BranchPayrollTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _lahore, _karachi, _ali, _sara, _omar;
    private const int Year = 2026, Month = 9;

    public BranchPayrollTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            platform.Database.EnsureCreated();
            var c = new Company { Name = "A", Code = "a" };
            platform.Companies.Add(c);
            platform.SaveChanges();
            _company = c.Id;
        }
        using var db = Db();
        var lahore = new Branch { Name = "Lahore" };
        var karachi = new Branch { Name = "Karachi", Code = "KHI" };
        db.Branches.AddRange(lahore, karachi);
        db.PayComponents.Add(new PayComponent { Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 100, BaseCode = "GROSS", ProrateByAttendance = false });
        db.SaveChanges();
        Employee Hire(string code, string name, Branch b) => new() { EmployeeCode = code, FirstName = name, DateOfJoining = new DateOnly(2024, 1, 1), BranchId = b.Id };
        var (ali, sara, omar) = (Hire("E1", "Ali", lahore), Hire("E2", "Sara", lahore), Hire("E3", "Omar", karachi));
        db.Employees.AddRange(ali, sara, omar);
        db.SaveChanges();
        foreach (var e in new[] { ali, sara, omar })
            db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = e.Id, EffectiveFrom = new DateOnly(2024, 1, 1), GrossSalary = 100_000 });
        db.SaveChanges();
        (_lahore, _karachi, _ali, _sara, _omar) = (lahore.Id, karachi.Id, ali.Id, sara.Id, omar.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));
    private static PayrollService Service(HrmsDbContext db) => new(db, new AttendanceProcessor(db, TimeProvider.System), TimeProvider.System);

    /// <summary>Calculated with attendance deductions off, so only who is in the run matters here.</summary>
    private static async Task<PayrollRun> RunAsync(PayrollService p, int? branch, params EmploymentType[] types)
    {
        var (run, error) = await p.CreateRunAsync(Year, Month, branch, types.Length == 0 ? null : types);
        Assert.Null(error);
        Assert.Null(await p.SetDeductionsAsync(run!.Id, deduct: false, new Dictionary<int, decimal?>(), "HR"));
        Assert.Null(await p.CalculateAsync(run.Id, "HR"));
        return run;
    }

    [Fact]
    public async Task A_branch_run_pays_only_its_branch_and_the_month_is_run_one_way()
    {
        await using var db = Db();
        var p = Service(db);
        var lahore = await RunAsync(p, _lahore);
        Assert.Equal([_ali, _sara], (await db.Payslips.Where(s => s.PayrollRunId == lahore.Id).Select(s => s.EmployeeId).ToListAsync()).Order());

        // Branch by branch now: no company-wide run, and Lahore only once.
        Assert.Contains("already being run in parts (Lahore)", (await p.CreateRunAsync(Year, Month)).Error);
        Assert.Contains("already a payroll for Lahore", (await p.CreateRunAsync(Year, Month, _lahore)).Error);
        var karachi = await RunAsync(p, _karachi);
        Assert.Equal([_omar], await db.Payslips.Where(s => s.PayrollRunId == karachi.Id).Select(s => s.EmployeeId).ToListAsync());

        // A month run company-wide takes no branch runs.
        var (august, _) = await p.CreateRunAsync(Year, Month - 1);
        Assert.Null(august!.BranchId);
        Assert.Contains("already a payroll for all employees", (await p.CreateRunAsync(Year, Month - 1, _karachi)).Error);
    }

    [Fact]
    public async Task Someone_moved_after_their_branch_was_run_is_not_paid_twice()
    {
        await using var db = Db();
        var p = Service(db);
        var lahore = await RunAsync(p, _lahore);
        // Sara moves to Karachi before Karachi's payroll is calculated.
        (await db.Employees.SingleAsync(e => e.Id == _sara)).BranchId = _karachi;
        await db.SaveChangesAsync();
        var karachi = await RunAsync(p, _karachi);
        Assert.Equal([_omar], await db.Payslips.Where(s => s.PayrollRunId == karachi.Id).Select(s => s.EmployeeId).ToListAsync());
        Assert.Equal(2, await db.Payslips.CountAsync(s => s.PayrollRunId == lahore.Id));
    }

    [Fact]
    public async Task Approving_one_branch_fixes_only_its_own_peoples_pay()
    {
        await using var db = Db();
        var p = Service(db);
        var salaries = new SalaryService(db);
        var lahore = await RunAsync(p, _lahore);
        await RunAsync(p, _karachi);
        Assert.Null(await p.ApproveAsync(lahore.Id, "HR"));

        var september = new SalaryChange(new DateOnly(Year, Month, 1), SalarySystem.Individual, 120_000, null, null);
        var ali = await db.Employees.SingleAsync(e => e.Id == _ali);
        var omar = await db.Employees.SingleAsync(e => e.Id == _omar);
        Assert.Contains("already approved", await salaries.ReviseAsync(ali, september, null, "HR"));
        Assert.Null(await salaries.ReviseAsync(omar, september, null, "HR")); // Karachi isn't approved yet
        Assert.True(await PayrollService.PayLockedAsync(db, _ali, new DateOnly(Year, Month, 1)));
        Assert.False(await PayrollService.PayLockedAsync(db, _omar, new DateOnly(Year, Month, 1)));
    }

    private async Task MakeContractAsync(HrmsDbContext db, int employeeId)
    {
        (await db.Employees.SingleAsync(e => e.Id == employeeId)).EmploymentType = EmploymentType.Contract;
        await db.SaveChangesAsync();
    }

    private static async Task<List<int>> PaidAsync(HrmsDbContext db, PayrollRun run) =>
        (await db.Payslips.Where(s => s.PayrollRunId == run.Id).Select(s => s.EmployeeId).ToListAsync()).Order().ToList();

    [Fact]
    public async Task Permanent_and_contract_staff_can_be_paid_in_separate_runs()
    {
        await using var db = Db();
        await MakeContractAsync(db, _sara);
        var p = Service(db);

        var permanent = await RunAsync(p, null, EmploymentType.Permanent);
        Assert.Equal([_ali, _omar], await PaidAsync(db, permanent));
        Assert.Equal([EmploymentType.Permanent], permanent.Types);
        Assert.Contains("already a payroll for Permanent employees", (await p.CreateRunAsync(Year, Month, null, EmploymentType.Permanent)).Error);
        Assert.Contains("in parts (Permanent employees), so there can't also be one for all employees", (await p.CreateRunAsync(Year, Month)).Error);
        Assert.Contains("one for Lahore would pay some of the same people", (await p.CreateRunAsync(Year, Month, _lahore)).Error);

        var contract = await RunAsync(p, null, EmploymentType.Contract);
        Assert.Equal([_sara], await PaidAsync(db, contract));
        Assert.Equal("Contract employees", PayrollService.Scope(contract));
    }

    [Fact]
    public async Task Branch_and_type_combine_and_never_overlap()
    {
        await using var db = Db();
        await MakeContractAsync(db, _sara);
        var p = Service(db);

        var lahorePermanent = await RunAsync(p, _lahore, EmploymentType.Permanent);
        Assert.Equal([_ali], await PaidAsync(db, lahorePermanent));
        var lahoreContract = await RunAsync(p, _lahore, EmploymentType.Contract);
        Assert.Equal([_sara], await PaidAsync(db, lahoreContract));
        Assert.Contains("in parts (Permanent employees in Lahore, Contract employees in Lahore)", (await p.CreateRunAsync(Year, Month, _lahore)).Error);
        Assert.NotNull((await p.CreateRunAsync(Year, Month, null, EmploymentType.Contract)).Error); // would take in Lahore's contract staff
        var karachi = await RunAsync(p, _karachi);
        Assert.Equal([_omar], await PaidAsync(db, karachi));
    }

    [Fact]
    public async Task Someone_whose_type_changes_mid_month_is_not_paid_twice()
    {
        await using var db = Db();
        await MakeContractAsync(db, _sara);
        var p = Service(db);
        var contract = await RunAsync(p, null, EmploymentType.Contract);
        (await db.Employees.SingleAsync(e => e.Id == _sara)).EmploymentType = EmploymentType.Permanent; // confirmed before the permanent run
        await db.SaveChangesAsync();
        var permanent = await RunAsync(p, null, EmploymentType.Permanent);
        Assert.Equal([_sara], await PaidAsync(db, contract));
        Assert.Equal([_ali, _omar], await PaidAsync(db, permanent));
    }

    [Fact]
    public async Task Approving_the_contract_run_fixes_only_contract_staffs_pay()
    {
        await using var db = Db();
        await MakeContractAsync(db, _sara);
        var p = Service(db);
        var contract = await RunAsync(p, null, EmploymentType.Contract);
        await RunAsync(p, null, EmploymentType.Permanent);
        Assert.Null(await p.ApproveAsync(contract.Id, "HR"));

        var september = new SalaryChange(new DateOnly(Year, Month, 1), SalarySystem.Individual, 120_000, null, null);
        var salaries = new SalaryService(db);
        Assert.Contains("already approved", await salaries.ReviseAsync(await db.Employees.SingleAsync(e => e.Id == _sara), september, null, "HR"));
        Assert.Null(await salaries.ReviseAsync(await db.Employees.SingleAsync(e => e.Id == _ali), september, null, "HR"));
        // Someone new: locked only if an approved run would have covered their type.
        var newContract = new Employee { EmployeeCode = "E9", FirstName = "Nida", DateOfJoining = new DateOnly(2024, 1, 1), BranchId = _lahore, EmploymentType = EmploymentType.Contract };
        var newPermanent = new Employee { EmployeeCode = "E8", FirstName = "Bilal", DateOfJoining = new DateOnly(2024, 1, 1), BranchId = _lahore };
        Assert.Contains("already approved", await salaries.ReviseAsync(newContract, september, null, "HR"));
        Assert.Null(await salaries.ReviseAsync(newPermanent, september, null, "HR"));
    }

    [Theory]
    [InlineData(null, null, "all employees")]
    [InlineData("Lahore", null, "Lahore")]
    [InlineData(null, EmploymentType.PartTime, "Part time employees")]
    [InlineData("Lahore", EmploymentType.Contract, "Contract employees in Lahore")]
    public void A_run_is_described_by_who_it_pays(string? branch, EmploymentType? type, string expected) =>
        Assert.Equal(expected, PayrollService.Scope(branch, type));

    [Fact]
    public async Task One_run_can_pay_several_employment_types()
    {
        await using var db = Db();
        await MakeContractAsync(db, _sara);
        (await db.Employees.SingleAsync(e => e.Id == _omar)).EmploymentType = EmploymentType.Probation;
        await db.SaveChangesAsync();
        var p = Service(db);

        var confirmed = await RunAsync(p, null, EmploymentType.Permanent, EmploymentType.Probation);
        Assert.Equal([_ali, _omar], await PaidAsync(db, confirmed));
        Assert.Equal([EmploymentType.Permanent, EmploymentType.Probation], confirmed.Types);
        Assert.Equal("Permanent and Probation employees", PayrollService.Scope(confirmed));
        Assert.Contains("already a payroll for Permanent and Probation employees", (await p.CreateRunAsync(Year, Month, null, [EmploymentType.Probation, EmploymentType.Permanent])).Error);
        Assert.Contains("would pay some of the same people", (await p.CreateRunAsync(Year, Month, null, EmploymentType.Probation)).Error);
        Assert.Contains("would pay some of the same people", (await p.CreateRunAsync(Year, Month, null, [EmploymentType.Contract, EmploymentType.Probation])).Error);

        var contract = await RunAsync(p, null, EmploymentType.Contract);
        Assert.Equal([_sara], await PaidAsync(db, contract));
        Assert.Contains("already being run in parts", (await p.CreateRunAsync(Year, Month)).Error);
    }

    [Fact]
    public void Choosing_no_type_or_every_type_means_everyone()
    {
        Assert.Null(PayrollRun.Mask(null));
        Assert.Null(PayrollRun.Mask([]));
        Assert.Null(PayrollRun.Mask(Enum.GetValues<EmploymentType>()));
        var run = new PayrollRun { EmploymentTypes = PayrollRun.Mask([EmploymentType.Intern, EmploymentType.Contract, EmploymentType.Contract]) };
        Assert.Equal([EmploymentType.Contract, EmploymentType.Intern], run.Types);
        Assert.True(run.Pays(EmploymentType.Intern));
        Assert.False(run.Pays(EmploymentType.Permanent));
        Assert.Equal("Contract, Intern and Daily wage employees", PayrollService.Employees([EmploymentType.Contract, EmploymentType.Intern, EmploymentType.DailyWage]));
    }

    [Fact]
    public async Task A_salary_change_without_a_date_reaches_the_next_payroll()
    {
        await using var db = Db();
        var p = Service(db);
        var salaries = new SalaryService(db);
        var today = new DateOnly(2026, 11, 11);
        async Task<DateOnly> Default(int id) => await salaries.DefaultEffectiveFromAsync(
            await db.Employees.SingleAsync(e => e.Id == id), await db.EmployeeSalaries.Where(s => s.EmployeeId == id).OrderByDescending(s => s.EffectiveFrom).FirstAsync(), today);

        // Nothing approved yet: the change corrects the salary already on record, so September's payroll uses it.
        Assert.Equal(new DateOnly(2024, 1, 1), await Default(_ali));

        // Lahore's September approved: Ali's change starts in October; Karachi's Omar still corrects his.
        var lahore = await RunAsync(p, _lahore);
        Assert.Null(await p.ApproveAsync(lahore.Id, "HR"));
        Assert.Equal(new DateOnly(2026, 10, 1), await Default(_ali));
        Assert.Equal(new DateOnly(2024, 1, 1), await Default(_omar));

        // A raise already planned for January stays planned: the change starts today instead.
        db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = _omar, EffectiveFrom = new DateOnly(2027, 1, 1), GrossSalary = 150_000 });
        await db.SaveChangesAsync();
        Assert.Equal(today, await Default(_omar));
    }

    [Fact]
    public async Task An_own_income_tax_on_the_salary_replaces_the_tax_table_in_payroll()
    {
        await using var db = Db();
        var tax = new PayComponent { Code = "INCOME_TAX", Name = "Income tax", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.IncomeTax };
        db.PayComponents.Add(tax);
        await db.SaveChangesAsync();
        // As the employee form does with no date: Ali's own tax corrects the salary on record.
        var salaries = new SalaryService(db);
        var ali = await db.Employees.SingleAsync(e => e.Id == _ali);
        var latest = await db.EmployeeSalaries.Include(s => s.Lines).SingleAsync(s => s.EmployeeId == _ali);
        var on = await salaries.DefaultEffectiveFromAsync(ali, latest, new DateOnly(2026, 11, 11));
        Assert.Null(await salaries.ReviseAsync(ali, new SalaryChange(on, SalarySystem.Individual, 100_000, null, null), [new EmployeeSalaryLine { PayComponentId = tax.Id, Amount = 16_185 }], "HR"));
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.EmployeeSalaries.CountAsync(s => s.EmployeeId == _ali)); // corrected, not a second revision

        var run = await RunAsync(Service(db), _lahore);
        var line = await db.PayslipLines.SingleAsync(l => l.Payslip!.PayrollRunId == run.Id && l.Payslip.EmployeeId == _ali && l.Code == "INCOME_TAX");
        Assert.Equal(16_185m, line.Amount);
    }

    public void Dispose() => _connection.Dispose();
}
