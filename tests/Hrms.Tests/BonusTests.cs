using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>Payroll → Bonuses: gross × bonuses × days ÷ the days in the year, less monthly income tax the same way.</summary>
public sealed class BonusTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _ali, _sara, _bilal;
    private static readonly DateOnly SalaryOn = new(2025, 12, 31);

    public BonusTests()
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
        var incomeTax = new PayComponent { Code = "INCOME_TAX", Name = "Income tax", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.IncomeTax };
        db.AddRange(incomeTax,
            new PayComponent { Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 60, BaseCode = "GROSS" },
            new PayComponent { Code = "OTHER", Name = "Other", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "GROSS - BASIC" },
            // Nothing up to 600,000 a year, then 5% of the excess.
            new TaxTable { Name = "2025", EffectiveFrom = new DateOnly(2025, 1, 1), Brackets =
            [
                new TaxBracket { From = 0, To = 600_000, RatePercent = 0 },
                new TaxBracket { From = 600_000, RatePercent = 5 },
            ] });
        var ali = new Employee { EmployeeCode = "1001", FirstName = "Ali", DateOfJoining = new DateOnly(2020, 1, 1) };
        var sara = new Employee { EmployeeCode = "1002", FirstName = "Sara", DateOfJoining = new DateOnly(2021, 1, 1) };
        // Left on 30 June 2025: 181 days of the year worked.
        var bilal = new Employee { EmployeeCode = "1003", FirstName = "Bilal", DateOfJoining = new DateOnly(2019, 1, 1), DateOfLeaving = new DateOnly(2025, 6, 30), Status = EmployeeStatus.Separated };
        var gone = new Employee { EmployeeCode = "1004", FirstName = "Gone", DateOfJoining = new DateOnly(2019, 1, 1), DateOfLeaving = new DateOnly(2024, 5, 31), Status = EmployeeStatus.Separated };
        db.Employees.AddRange(ali, sara, bilal, gone);
        db.SaveChanges();
        // Ali: 90,000, taxed by the table (2,000 a month). Bilal: 60,000 with his own 1,500 a month. Sara: no salary yet.
        db.EmployeeSalaries.AddRange(
            new EmployeeSalary { EmployeeId = ali.Id, EffectiveFrom = new DateOnly(2025, 1, 1), GrossSalary = 90_000 },
            new EmployeeSalary { EmployeeId = bilal.Id, EffectiveFrom = new DateOnly(2025, 1, 1), GrossSalary = 60_000, Lines = [new EmployeeSalaryLine { PayComponent = incomeTax, Amount = 1_500 }] },
            new EmployeeSalary { EmployeeId = gone.Id, EffectiveFrom = new DateOnly(2023, 1, 1), GrossSalary = 50_000 });
        db.SaveChanges();
        (_ali, _sara, _bilal) = (ali.Id, sara.Id, bilal.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    private static BonusService Service(HrmsDbContext db) => new(db, new PayrollService(db, new AttendanceProcessor(db, TimeProvider.System), TimeProvider.System));

    private static BonusInput Input(decimal bonuses = 2, string title = "Eid bonus") => new(title, 2025, null, bonuses, SalaryOn, null);

    [Fact]
    public async Task A_bonus_is_gross_times_the_number_less_monthly_tax_times_the_number()
    {
        await using var db = Db();
        var (run, error) = await Service(db).CreateAsync(Input(), "HR");
        Assert.Null(error);
        var ali = run!.Lines.Single(l => l.EmployeeId == _ali);
        Assert.Equal((2m, 180_000m, 2_000m, 4_000m, 176_000m), (ali.Bonuses, ali.Amount, ali.MonthlyTax!.Value, ali.Tax, ali.NetAmount));
        var sara = run.Lines.Single(l => l.EmployeeId == _sara);
        Assert.Equal(0m, sara.Amount);
        Assert.Contains("No salary", sara.Message);
        // Gone left the year before.
        Assert.Equal(3, run.Lines.Count);
    }

    [Fact]
    public async Task Someone_who_left_in_the_year_gets_the_bonuses_pro_rata()
    {
        await using var db = Db();
        var (run, _) = await Service(db).CreateAsync(Input(), "HR");
        var bilal = run!.Lines.Single(l => l.EmployeeId == _bilal);
        // 2 bonuses for 181 of 365 days, and his own 1,500 tax the same way.
        Assert.Equal((181, 181m, 2m), (bilal.DaysEmployed!.Value, bilal.Days, bilal.Bonuses));
        Assert.Equal((59_507m, 1_488m, 58_019m), (bilal.Amount, bilal.Tax, bilal.NetAmount));
    }

    [Fact]
    public async Task Changing_someones_number_survives_recalculating_and_approval_needs_a_salary_for_everyone_paid()
    {
        int id;
        await using (var db = Db()) id = (await Service(db).CreateAsync(Input(), "HR")).Run!.Id;
        await using (var db = Db())
        {
            var service = Service(db);
            Assert.Contains("0 to 24", await service.SetBonusesAsync(id, new Dictionary<int, decimal?> { [_ali] = 25 }));
            Assert.Null(await service.SetBonusesAsync(id, new Dictionary<int, decimal?> { [_ali] = 1.5m }));
            Assert.Null(await service.CalculateAsync(id, "HR"));
            Assert.Contains("Sara", await service.ApproveAsync(id, "HR"));
            Assert.Null(await service.SetBonusesAsync(id, new Dictionary<int, decimal?> { [_sara] = 0 }));
            Assert.Null(await service.ApproveAsync(id, "HR"));
            Assert.Contains("approved", await service.SetBonusesAsync(id, new Dictionary<int, decimal?> { [_ali] = 1 }));
        }
        await using (var db = Db())
        {
            var run = await db.BonusRuns.Include(r => r.Lines).SingleAsync();
            var ali = run.Lines.Single(l => l.EmployeeId == _ali);
            Assert.Equal((1.5m, true, 135_000m, 3_000m), (ali.Bonuses, ali.BonusesChanged, ali.Amount, ali.Tax));
            Assert.Equal((2, 135_000m + 59_507m, 3_000m + 1_488m), (run.EmployeeCount, run.TotalAmount, run.TotalTax));
            Assert.Null(await Service(db).ReopenAsync(id));
            Assert.Null(await Service(db).ApproveAsync(id, "HR"));
            Assert.Null(await Service(db).MarkPaidAsync(id, new DateOnly(2026, 1, 10)));
            Assert.Contains("paid", await Service(db).ReopenAsync(id));
        }
    }

    [Fact]
    public async Task A_joiner_gets_the_bonus_for_their_days_and_days_can_be_changed_by_hand()
    {
        await using var db = Db();
        // Joined 1 October 2025: 92 days of the year.
        var zara = new Employee { EmployeeCode = "1005", FirstName = "Zara", DateOfJoining = new DateOnly(2025, 10, 1) };
        db.Employees.Add(zara);
        await db.SaveChangesAsync();
        db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = zara.Id, EffectiveFrom = zara.DateOfJoining, GrossSalary = 73_000 });
        await db.SaveChangesAsync();
        var service = Service(db);
        var (run, _) = await service.CreateAsync(Input(), "HR");
        var z = run!.Lines.Single(l => l.EmployeeId == zara.Id);
        // 73,000 × 2 × 92 ÷ 365.
        Assert.Equal((92m, 36_800m), (z.Days, z.Amount));

        Assert.Contains("0 to 365 days", await service.SetBonusesAsync(run.Id, new Dictionary<int, decimal?>(), new Dictionary<int, decimal?> { [_ali] = 400 }));
        Assert.Contains("whole days", await service.SetBonusesAsync(run.Id, new Dictionary<int, decimal?>(), new Dictionary<int, decimal?> { [_ali] = 10.5m }));
        Assert.Null(await service.SetBonusesAsync(run.Id, new Dictionary<int, decimal?>(), new Dictionary<int, decimal?> { [_ali] = 100 }));
        Assert.Null(await service.CalculateAsync(run.Id, "HR"));
        var ali = await db.BonusLines.SingleAsync(l => l.EmployeeId == _ali);
        // 90,000 × 2 × 100 ÷ 365, and 2,000 tax the same way; kept through recalculating.
        Assert.Equal((100m, true, 49_315m, 1_096m), (ali.Days, ali.DaysChanged, ali.Amount, ali.Tax));
    }

    [Fact]
    public async Task The_same_bonus_twice_over_the_same_people_is_refused()
    {
        await using var db = Db();
        var service = Service(db);
        Assert.Null((await service.CreateAsync(Input(), "HR")).Error);
        Assert.Contains("already covers", (await service.CreateAsync(Input(title: "EID BONUS"), "HR")).Error);
        Assert.Null((await service.CreateAsync(Input(title: "Eid ul Adha bonus"), "HR")).Error);
        Assert.Contains("more than 0", (await service.CreateAsync(Input(bonuses: 0, title: "Other"), "HR")).Error);
    }

    public void Dispose() => _connection.Dispose();
}
