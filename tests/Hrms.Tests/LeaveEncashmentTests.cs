using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>
/// Payroll → Leave encashment: unused days × one day's gross salary less the same days' income tax, editable per person,
/// taken off balances on approval; leavers on leave earned pro rata.
/// </summary>
public sealed class LeaveEncashmentTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _annual, _ali, _sara, _bilal;
    private static readonly DateOnly SalaryOn = new(2025, 12, 31);

    public LeaveEncashmentTests()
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
        var annual = new LeaveType { Name = "Annual Leave", Code = "AL", AnnualDays = 20, MaxCarryForwardDays = 5 };
        var incomeTax = new PayComponent { Code = "INCOME_TAX", Name = "Income tax", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.IncomeTax };
        db.AddRange(annual, incomeTax,
            new PayComponent { Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 60, BaseCode = "GROSS" },
            new PayComponent { Code = "HOUSE_RENT", Name = "House rent", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 50, BaseCode = "BASIC" },
            new PayComponent { Code = "UTILITIES", Name = "Utilities", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "GROSS - BASIC - HOUSE_RENT" },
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
        // Left the year before: nothing to encash for 2025.
        var gone = new Employee { EmployeeCode = "1004", FirstName = "Gone", DateOfJoining = new DateOnly(2019, 1, 1), DateOfLeaving = new DateOnly(2024, 5, 31), Status = EmployeeStatus.Separated };
        db.Employees.AddRange(ali, sara, bilal, gone);
        db.SaveChanges();
        // Ali: 90,000 a month, taxed by the table (2,000 a month), and 5 of 20 days taken.
        // Bilal: 60,000 with his own income tax of 1,500 a month, and 2 days taken. Sara: no salary yet.
        db.EmployeeSalaries.AddRange(
            new EmployeeSalary { EmployeeId = ali.Id, EffectiveFrom = new DateOnly(2025, 1, 1), GrossSalary = 90_000 },
            new EmployeeSalary { EmployeeId = bilal.Id, EffectiveFrom = new DateOnly(2025, 1, 1), GrossSalary = 60_000, Lines = [new EmployeeSalaryLine { PayComponent = incomeTax, Amount = 1_500 }] },
            new EmployeeSalary { EmployeeId = gone.Id, EffectiveFrom = new DateOnly(2023, 1, 1), GrossSalary = 50_000 });
        db.LeaveRequests.AddRange(
            new LeaveRequest { EmployeeId = ali.Id, LeaveTypeId = annual.Id, FromDate = new DateOnly(2025, 3, 3), ToDate = new DateOnly(2025, 3, 7), Days = 5, Status = RequestStatus.Approved },
            new LeaveRequest { EmployeeId = bilal.Id, LeaveTypeId = annual.Id, FromDate = new DateOnly(2025, 2, 3), ToDate = new DateOnly(2025, 2, 4), Days = 2, Status = RequestStatus.Approved });
        db.SaveChanges();
        (_annual, _ali, _sara, _bilal) = (annual.Id, ali.Id, sara.Id, bilal.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    private static LeaveEncashmentService Service(HrmsDbContext db)
    {
        var attendance = new AttendanceProcessor(db, TimeProvider.System);
        return new(db, new LeaveService(db, attendance, TimeProvider.System), new PayrollService(db, attendance, TimeProvider.System));
    }

    private EncashmentInput Input(decimal? max = null) => new(2025, _annual, null, 30, SalaryOn, max, null);

    private async Task<decimal> AvailableAsync(HrmsDbContext db, int employeeId) =>
        (await new LeaveService(db, new AttendanceProcessor(db, TimeProvider.System), TimeProvider.System).BalancesAsync(employeeId, 2025)).Single(b => b.LeaveTypeId == _annual).Available;

    [Fact]
    public async Task Unused_days_are_paid_at_a_days_gross_salary_less_tax()
    {
        await using var db = Db();
        var (run, error) = await Service(db).CreateAsync(Input(), "HR");
        Assert.Null(error);
        var ali = run!.Lines.Single(l => l.EmployeeId == _ali);
        Assert.Equal((15m, 15m, 90_000m, 3_000m, 45_000m), (ali.Balance, ali.Days, ali.MonthlyAmount!.Value, ali.PerDay!.Value, ali.Amount));
        // A month's tax is 2,000 (5% of 480,000 over the threshold, ÷ 12): 15 days of it.
        Assert.Equal((2_000m, 1_000m, 44_000m), (ali.MonthlyTax!.Value, ali.Tax, ali.NetAmount));
        // Sara has days but nothing to work a day's pay out from.
        var sara = run.Lines.Single(l => l.EmployeeId == _sara);
        Assert.Equal((20m, 0m, 0m), (sara.Days, sara.Amount, sara.Tax));
        Assert.Contains("No salary", sara.Message);
        Assert.Equal(3, run.Lines.Count);
        Assert.Equal((1_000m + 396m, 44_000m + 15_444m), (run.TotalTax, run.TotalNet));
    }

    [Fact]
    public async Task Someone_who_left_in_the_year_encashes_leave_earned_pro_rata()
    {
        await using var db = Db();
        var (run, _) = await Service(db).CreateAsync(Input(), "HR");
        var bilal = run!.Lines.Single(l => l.EmployeeId == _bilal);
        // 20 days × 181 ÷ 365 = 9.92 earned, less 2 taken.
        Assert.Equal((new DateOnly(2025, 6, 30), 181, 9.92m, 7.92m, 7.92m), (bilal.LeftOn!.Value, bilal.DaysEmployed!.Value, bilal.Entitled, bilal.Balance, bilal.Days));
        // 60,000 ÷ 30 × 7.92, less his own 1,500 a month in tax for the same days.
        Assert.Equal((1_500m, 15_840m, 396m, 15_444m), (bilal.MonthlyTax!.Value, bilal.Amount, bilal.Tax, bilal.NetAmount));
    }

    [Fact]
    public async Task Changing_someones_days_changes_their_amount_and_tax_and_survives_recalculating()
    {
        int id;
        await using (var db = Db()) id = (await Service(db).CreateAsync(Input(), "HR")).Run!.Id;
        await using (var db = Db())
        {
            var service = Service(db);
            Assert.Contains("0 to 15", await service.SetDaysAsync(id, new Dictionary<int, decimal?> { [_ali] = 16 }));
            Assert.Contains("two decimals", await service.SetDaysAsync(id, new Dictionary<int, decimal?> { [_ali] = 2.333m }));
            Assert.Null(await service.SetDaysAsync(id, new Dictionary<int, decimal?> { [_ali] = 10.5m, [_sara] = 0, [_bilal] = 0 }));
            Assert.Null(await service.CalculateAsync(id, "HR"));
        }
        await using (var check = Db())
        {
            var run = await check.LeaveEncashmentRuns.Include(r => r.Lines).SingleAsync();
            var ali = run.Lines.Single(l => l.EmployeeId == _ali);
            Assert.Equal((10.5m, true, 31_500m, 700m, 30_800m), (ali.Days, ali.DaysChanged, ali.Amount, ali.Tax, ali.NetAmount));
            Assert.Equal((1, 10.5m, 31_500m, 30_800m), (run.EmployeeCount, run.TotalDays, run.TotalAmount, run.TotalNet));
        }
    }

    [Fact]
    public async Task Approving_takes_the_days_off_the_balance_and_reopening_puts_them_back()
    {
        int id;
        await using (var db = Db())
        {
            var service = Service(db);
            id = (await service.CreateAsync(Input(max: 12), "HR")).Run!.Id;
            // Sara can't be paid without a salary.
            Assert.Contains("Sara", await service.ApproveAsync(id, "HR"));
            Assert.Null(await service.SetDaysAsync(id, new Dictionary<int, decimal?> { [_sara] = 0 }));
            // A second draft over the same people is refused.
            Assert.Contains("covers the same people", (await service.CreateAsync(Input(), "HR")).Error);
            Assert.Null(await service.ApproveAsync(id, "HR"));
        }
        await using (var db = Db())
        {
            // At most 12 of Ali's 15 days; Bilal's 7.92 too, though he has left.
            Assert.Equal(3m, await AvailableAsync(db, _ali));
            Assert.Equal(new[] { -12m, -7.92m }, (await db.LeaveAdjustments.OrderBy(a => a.EmployeeId).Select(a => a.Days).ToListAsync()));
            Assert.Contains("approved", await Service(db).SetDaysAsync(id, new Dictionary<int, decimal?> { [_ali] = 1 }));
            Assert.Null(await Service(db).ReopenAsync(id));
            Assert.Equal(15m, await AvailableAsync(db, _ali));
            Assert.Empty(await db.LeaveAdjustments.ToListAsync());

            Assert.Null(await Service(db).ApproveAsync(id, "HR"));
            Assert.Null(await Service(db).MarkPaidAsync(id, new DateOnly(2026, 1, 10)));
            Assert.Contains("paid", await Service(db).ReopenAsync(id));
        }
    }

    [Fact]
    public async Task Days_carried_forward_are_not_encashed_too()
    {
        await using var db = Db();
        db.LeaveAdjustments.Add(new LeaveAdjustment { EmployeeId = _ali, LeaveTypeId = _annual, Year = 2026, Days = 5, IsCarryForward = true, Reason = "Carried forward from 2025" });
        await db.SaveChangesAsync();
        var (run, _) = await Service(db).CreateAsync(Input(), "HR");
        Assert.Equal((10m, 30_000m), (run!.Lines.Single(l => l.EmployeeId == _ali).Days, run.Lines.Single(l => l.EmployeeId == _ali).Amount));
    }

    [Fact]
    public async Task A_days_pay_is_rounded_and_the_amount_follows_it()
    {
        await using var db = Db();
        var (run, _) = await Service(db).CreateAsync(Input() with { DaysInMonth = 26 }, "HR");
        // 90,000 ÷ 26 = 3,461.54, so 3,462 a day × 15 days.
        var ali = run!.Lines.Single(l => l.EmployeeId == _ali);
        Assert.Equal((3_462m, 51_930m), (ali.PerDay!.Value, ali.Amount));
    }

    [Fact]
    public async Task Leave_earned_month_by_month_counts_the_whole_year_even_before_it_ends()
    {
        await using var db = Db();
        var monthly = new LeaveType { Name = "Earned Leave", Code = "EL", AnnualDays = 30, Accrual = LeaveAccrual.Monthly };
        db.LeaveTypes.Add(monthly);
        await db.SaveChangesAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (run, error) = await Service(db).CreateAsync(new EncashmentInput(today.Year, monthly.Id, null, 30, today, null, null), "HR");
        Assert.Null(error);
        // 30 days, not the 2.5 a month earned so far; 90,000 ÷ 30 a day.
        var ali = run!.Lines.Single(l => l.EmployeeId == _ali);
        Assert.Equal((30m, 30m, 30m, 90_000m), (ali.Entitled, ali.Balance, ali.Days, ali.Amount));
    }

    public void Dispose() => _connection.Dispose();
}
