using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Expenses;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

public sealed class ExpenseTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _maooz, _sara, _fuel, _mobile;

    public ExpenseTests()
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
        var maooz = new Employee { EmployeeCode = "E1", FirstName = "Maooz", DateOfJoining = new DateOnly(2020, 1, 1), BankName = "HBL", BankAccountNo = "123" };
        var sara = new Employee { EmployeeCode = "E2", FirstName = "Sara", DateOfJoining = new DateOnly(2021, 1, 1), PaymentMode = PaymentMode.Cash };
        var fuel = new ExpenseHead { Name = "Fuel", Unit = ExpenseUnit.Litres };
        var mobile = new ExpenseHead { Name = "Mobile" };
        db.AddRange(maooz, sara, fuel, mobile);
        db.SaveChanges();
        db.EmployeeExpenseLimits.AddRange(
            new EmployeeExpenseLimit { EmployeeId = maooz.Id, ExpenseHeadId = fuel.Id, MonthlyLimit = 200 },
            new EmployeeExpenseLimit { EmployeeId = sara.Id, ExpenseHeadId = mobile.Id, MonthlyLimit = 3000 });
        db.SaveChanges();
        (_maooz, _sara, _fuel, _mobile) = (maooz.Id, sara.Id, fuel.Id, mobile.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));
    private static ExpenseService Service(HrmsDbContext db) => new(db, new PayrollService(db, new AttendanceProcessor(db, TimeProvider.System), TimeProvider.System), TimeProvider.System);

    private static ExpenseInput Slip(int employee, int head, int month, int day, decimal? litres, decimal amount, string? reason = null) =>
        new(employee, head, 2026, month, new DateOnly(2026, month, day), litres, amount, null, null, reason);

    [Fact]
    public async Task Fuel_counts_litres_against_the_limit_and_pays_what_the_slip_says()
    {
        await using var db = Db();
        var s = Service(db);
        // Prices change between fill-ups: each slip keeps its own amount.
        var first = await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 3, 30, 8_100), "HR");
        var second = await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 20, 25, 6_900), "HR");
        Assert.Null(second.Error);
        Assert.Equal((55m, 15_000m, 145m), (second.Usage!.Used, second.Usage.Amount, second.Usage.Left!.Value));
        Assert.Equal((270m, 276m), (first.Expense!.Rate!.Value, second.Expense!.Rate!.Value));

        // 150 more litres would make 205 of 200: refused until a reason is given.
        var over = await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 28, 150, 41_000), "HR");
        Assert.True(over.NeedsReason);
        Assert.Null(over.Expense);
        Assert.Equal(2, await db.Expenses.CountAsync());
        var accepted = await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 28, 150, 41_000, "Lahore visit, approved by the CEO"), "HR");
        Assert.Equal(("Lahore visit, approved by the CEO", true), (accepted.Expense!.OverLimitReason, accepted.Usage!.Over));

        // Another month starts afresh.
        Assert.Equal(0m, (await s.UsageAsync(_maooz, 2026, 10)).Single().Used);
    }

    [Fact]
    public async Task Changing_a_slip_doesnt_count_it_twice_and_a_reason_is_dropped_once_it_fits()
    {
        await using var db = Db();
        var s = Service(db);
        var x = (await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 3, 210, 56_000, "Long trip"), "HR")).Expense!;
        Assert.Equal("Long trip", x.OverLimitReason);
        var saved = await s.SaveAsync(x, Slip(_maooz, _fuel, 9, 3, 200, 54_000), "HR");
        Assert.Null(saved.Error);
        Assert.Null(x.OverLimitReason);
        Assert.Equal(200m, saved.Usage!.Used);
    }

    [Fact]
    public async Task Money_heads_count_the_amount_and_heads_without_a_limit_are_open()
    {
        await using var db = Db();
        var s = Service(db);
        Assert.True((await s.SaveAsync(null, Slip(_sara, _mobile, 9, 5, null, 3_500), "HR")).NeedsReason);
        var bill = await s.SaveAsync(null, Slip(_sara, _mobile, 9, 5, 4, 2_500), "HR");
        Assert.Null(bill.Expense!.Quantity); // litres mean nothing on a mobile bill
        Assert.Equal(500m, bill.Usage!.Left);
        // Maooz has no mobile limit: anything goes, and it shows next to his fuel.
        Assert.Null((await s.SaveAsync(null, Slip(_maooz, _mobile, 9, 5, null, 9_000), "HR")).Error);
        Assert.Equal(["Fuel", "Mobile"], (await s.UsageAsync(_maooz, 2026, 9)).Select(u => u.Head.Name));
    }

    [Theory]
    [InlineData(9, 30, 8, null, 100, "can't count against August")] // slip dated after the month
    [InlineData(9, 3, 9, null, 100, "litres")]                       // fuel needs litres
    [InlineData(9, 3, 9, 10.0, 0, "amount")]
    [InlineData(1, 3, 1, 10.0, 100, null)]
    public async Task A_slip_is_checked_before_it_is_saved(int slipMonth, int day, int month, double? litres, double amount, string? error)
    {
        await using var db = Db();
        var input = new ExpenseInput(_maooz, _fuel, 2026, month, new DateOnly(2026, slipMonth, day), (decimal?)litres, (decimal)amount, null, null, null);
        var saved = await Service(db).SaveAsync(null, input, "HR");
        if (error is null) Assert.Null(saved.Error);
        else Assert.Contains(error, saved.Error);
    }

    [Fact]
    public async Task A_slip_cant_be_dated_in_the_future()
    {
        await using var db = Db();
        var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        var saved = await Service(db).SaveAsync(null, new ExpenseInput(_sara, _mobile, tomorrow.Year, tomorrow.Month, tomorrow, null, 100, null, null, null), "HR");
        Assert.Contains("future", saved.Error);
    }

    [Fact]
    public async Task A_payout_pays_the_month_and_earlier_leftovers_then_locks_them()
    {
        await using var db = Db();
        var s = Service(db);
        var august = (await s.SaveAsync(null, Slip(_maooz, _fuel, 8, 20, 50, 13_000), "HR")).Expense!;
        await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 3, 55, 15_000), "HR");
        await s.SaveAsync(null, Slip(_sara, _mobile, 9, 5, null, 2_500), "HR");
        var october = (await s.SaveAsync(null, Slip(_sara, _mobile, 10, 2, null, 1_000), "HR")).Expense!;

        var preview = await s.PreviewAsync(2026, 9);
        Assert.Equal([("Maooz", 2, 28_000m, true), ("Sara", 1, 2_500m, false)], preview.Select(r => (r.Employee.FirstName, r.Slips, r.Amount, r.InBankFile)));
        // Each head is paid on its own.
        Assert.Equal([("Fuel", 2, 28_000m), ("Mobile", 1, 2_500m)], (await s.PendingByHeadAsync(2026, 9)).Select(h => (h.Head.Name, h.Slips, h.Amount)));
        Assert.Equal(["Maooz"], (await s.PreviewAsync(2026, 9, _fuel)).Select(r => r.Employee.FirstName));

        // What HR saw must still be what is paid.
        Assert.Contains("changed since", (await s.PayAsync(2026, 9, _fuel, new DateOnly(2026, 10, 1), 3, 30_500, null, "Finance")).Error);
        var (payout, error) = await s.PayAsync(2026, 9, _fuel, new DateOnly(2026, 10, 1), 2, 28_000, "Batch 77", "Finance");
        Assert.Null(error);
        Assert.Equal((28_000m, _fuel), (payout!.Total, payout.ExpenseHeadId));
        var line = payout.Lines.Single();
        Assert.Equal((_maooz, 28_000m, "HBL", "123"), (line.EmployeeId, line.Amount, line.BankName, line.BankAccountNo));
        Assert.Null(october.ExpensePayoutId);
        // Mobile is still waiting, and gets a payout of its own.
        Assert.Equal([("Fuel", 0, 0m), ("Mobile", 1, 2_500m)], (await s.PendingByHeadAsync(2026, 9)).Select(h => (h.Head.Name, h.Slips, h.Amount)));
        var (mobile, _) = await s.PayAsync(2026, 9, _mobile, new DateOnly(2026, 10, 2), 1, 2_500, null, "Finance");
        Assert.Equal((2_500m, _mobile), (mobile!.Total, mobile.ExpenseHeadId));

        // Paid slips are fixed; a later account change doesn't rewrite where the money went.
        Assert.Contains("has been paid", (await s.SaveAsync(august, Slip(_maooz, _fuel, 8, 20, 10, 2_600), "HR")).Error);
        Assert.Contains("has been paid", await s.DeleteAsync(august));
        Assert.Empty(await s.PreviewAsync(2026, 9));
        Assert.Contains("Nothing", (await s.PayAsync(2026, 9, _fuel, new DateOnly(2026, 10, 1), 0, 0, null, "Finance")).Error);
        Assert.Contains("Choose", (await s.PayAsync(2026, 9, 9999, new DateOnly(2026, 10, 1), 0, 0, null, "Finance")).Error);

        await s.UndoAsync(payout);
        await s.UndoAsync(mobile);
        Assert.Equal(3, await s.Unpaid(2026, 9).CountAsync());
        Assert.Empty(await db.ExpensePayoutLines.ToListAsync());
        Assert.Null(await s.DeleteAsync(august));
    }

    [Fact]
    public async Task The_month_lists_staff_with_limits_and_anyone_who_claimed()
    {
        await using var db = Db();
        var s = Service(db);
        var left = new Employee { EmployeeCode = "E3", FirstName = "Zain", DateOfJoining = new DateOnly(2020, 1, 1) };
        db.Employees.Add(left);
        await db.SaveChangesAsync();
        await s.SaveAsync(null, Slip(left.Id, _mobile, 9, 1, null, 700), "HR");
        left.Status = EmployeeStatus.Separated;
        await db.SaveChangesAsync();

        var month = await s.MonthAsync(2026, 9);
        Assert.Equal(["Maooz", "Sara", "Zain"], month.Select(r => r.Employee.FirstName));
        Assert.Equal(700m, month.Single(r => r.Employee.Id == left.Id).Unpaid);
        Assert.Equal(["Maooz", "Sara"], (await s.MonthAsync(2026, 10)).Select(r => r.Employee.FirstName));
    }

    /// <summary>Medical as the starter set has it, and pay components that split a gross salary in full.</summary>
    private static async Task<ExpenseHead> MedicalAsync(HrmsDbContext db)
    {
        var medical = new ExpenseHead { Name = "Medical", LimitPeriod = ExpenseLimitPeriod.Year, LimitIsGrossSalary = true, StrictLimit = true };
        db.ExpenseHeads.Add(medical);
        db.PayComponents.AddRange(
            new PayComponent { Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 60, BaseCode = "GROSS" },
            new PayComponent { Code = "HOUSE_RENT", Name = "House rent", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 50, BaseCode = "BASIC" },
            new PayComponent { Code = "UTILITIES", Name = "Utilities", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "GROSS - BASIC - HOUSE_RENT" });
        await db.SaveChangesAsync();
        return medical;
    }

    [Fact]
    public async Task Medical_is_one_gross_salary_a_calendar_year_and_never_more()
    {
        await using var db = Db();
        var medical = await MedicalAsync(db);
        db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = _maooz, EffectiveFrom = new DateOnly(2025, 1, 1), GrossSalary = 100_000 });
        await db.SaveChangesAsync();
        var s = Service(db);
        ExpenseInput Bill(int year, int month, decimal amount, string? reason = null) =>
            new(_maooz, medical.Id, year, month, new DateOnly(year, month, 10), null, amount, null, null, reason);

        // January to December is one year, whatever the company's financial year (July here).
        var first = await s.SaveAsync(null, Bill(2025, 2, 60_000), "HR");
        Assert.Equal((100_000m, 40_000m, "2025"), (first.Usage!.Limit!.Value, first.Usage.Left!.Value, first.Usage.Period));
        Assert.Null((await s.SaveAsync(null, Bill(2025, 11, 40_000), "HR")).Error);

        // Nothing more that year, not even with a reason.
        var refused = await s.SaveAsync(null, Bill(2025, 12, 1, "Surgery"), "HR");
        Assert.Contains("can't go over its limit", refused.Error);
        Assert.False(refused.NeedsReason);

        // The limit follows the salary: after an increment to 120,000, 20,000 more is allowed.
        db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = _maooz, EffectiveFrom = new DateOnly(2025, 12, 1), GrossSalary = 120_000 });
        await db.SaveChangesAsync();
        Assert.Null((await s.SaveAsync(null, Bill(2025, 12, 20_000), "HR")).Error);
        Assert.NotNull((await s.SaveAsync(null, Bill(2025, 12, 1), "HR")).Error);

        // A new year starts afresh in January.
        var january = await s.SaveAsync(null, Bill(2026, 1, 5_000), "HR");
        Assert.Equal((5_000m, 115_000m, "2026"), (january.Usage!.Used, january.Usage.Left!.Value, january.Usage.Period));
        // Medical shows for him without any limit set on his record; his month total is only that month's slips.
        var row = (await s.MonthAsync(2026, 1)).Single(r => r.Employee.Id == _maooz);
        Assert.Equal((5_000m, 120_000m), (row.Amount, row.Heads.Single(u => u.Head.Id == medical.Id).Limit!.Value));
    }

    [Fact]
    public async Task A_fuel_ledger_runs_month_by_month_against_the_monthly_limit()
    {
        await using var db = Db();
        var s = Service(db);
        await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 3, 120, 32_000), "HR");
        await s.SaveAsync(null, Slip(_maooz, _fuel, 9, 20, 100, 27_000, "Site visits"), "HR");
        await s.SaveAsync(null, Slip(_maooz, _fuel, 10, 5, 40, 11_000), "HR");
        await s.SaveAsync(null, Slip(_maooz, _fuel, 6, 5, 10, 2_500), "HR");
        Assert.Null((await s.PayAsync(2026, 9, _fuel, new DateOnly(2026, 10, 1), 3, 61_500, null, "Finance")).Error); // June's leftover too

        // January up to October 2026: June, September and October, each starting afresh at 200 litres.
        var ledger = Assert.Single(await s.LedgersAsync(_fuel, 2026, 10, _maooz));
        Assert.Equal(("January – October 2026", 200m), (ledger.PeriodName, ledger.Limit!.Value));
        Assert.Equal(["June 2026", "September 2026", "October 2026"], ledger.Periods.Select(p => p.Name));
        Assert.Equal([(10m, 190m), (120m, 80m), (220m, -20m), (40m, 160m)], ledger.Lines.Select(l => (l.UsedAfter, l.LeftAfter!.Value)));
        Assert.Equal((4, 270m, 72_500m, 11_000m), (ledger.Slips, ledger.Litres, ledger.Amount, ledger.Unpaid));

        // Everyone's fuel ledgers: Maooz, who has a limit and claimed; Sara has neither.
        Assert.Equal(["Maooz"], (await s.LedgersAsync(_fuel, 2026, 10)).Select(l => l.Employee.FirstName));
        // Up to an earlier month leaves out what came after it.
        Assert.Equal(["June 2026"], (await s.LedgersAsync(_fuel, 2026, 8, _maooz)).Single().Periods.Select(p => p.Name));
    }

    [Fact]
    public async Task A_medical_ledger_is_the_whole_year_against_one_gross_salary()
    {
        await using var db = Db();
        var medical = await MedicalAsync(db);
        db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = _maooz, EffectiveFrom = new DateOnly(2025, 1, 1), GrossSalary = 100_000 });
        await db.SaveChangesAsync();
        var s = Service(db);
        foreach (var (y, m, amount) in new[] { (2025, 1, 19_840m), (2025, 3, 12_312m), (2025, 10, 30_586m), (2026, 3, 15_000m) })
            Assert.Null((await s.SaveAsync(null, new ExpenseInput(_maooz, medical.Id, y, m, new DateOnly(y, m, 10), null, amount, $"M-{m}", "Family", null), "HR")).Error);

        // January to October 2025, like the register on paper: each slip and the balance after it.
        var ledger = Assert.Single(await s.LedgersAsync(medical.Id, 2025, 10, _maooz));
        var year = Assert.Single(ledger.Periods);
        Assert.Equal((100_000m, "January – October 2025"), (year.Limit!.Value, year.Name));
        Assert.Equal([80_160m, 67_848m, 37_262m], ledger.Lines.Select(l => l.LeftAfter!.Value));
        Assert.Equal((62_738m, 37_262m), (ledger.Amount, ledger.Left!.Value));
        // Up to March: only what was counted by then.
        Assert.Equal(2, Assert.Single(await s.LedgersAsync(medical.Id, 2025, 3, _maooz)).Slips);
        // A new year starts again in January; a month with nothing claimed yet still shows the limit.
        var next = Assert.Single(await s.LedgersAsync(medical.Id, 2026, 2, _maooz));
        Assert.Equal(("January – February 2026", 0, 100_000m), (next.PeriodName, next.Slips, next.Left!.Value));
        Assert.Equal(85_000m, Assert.Single(await s.LedgersAsync(medical.Id, 2026, 3, _maooz)).Left!.Value);
    }

    [Fact]
    public async Task Medical_needs_a_salary_to_work_out_the_limit()
    {
        await using var db = Db();
        var medical = await MedicalAsync(db);
        var saved = await Service(db).SaveAsync(null, new ExpenseInput(_sara, medical.Id, 2026, 9, new DateOnly(2026, 9, 1), null, 500, null, null, null), "HR");
        Assert.Contains("has no salary", saved.Error);
    }

    public void Dispose() => _connection.Dispose();
}
