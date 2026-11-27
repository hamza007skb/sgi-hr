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
/// Payroll → Final settlement: the last month's salary (left out of the monthly payroll), gratuity,
/// the provident fund and expenses, less notice not served and loans still owed.
/// </summary>
public sealed class FinalSettlementTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _ali, _sara, _loan, _expense;

    public FinalSettlementTests()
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
        var pf = new PayComponent { Code = "PF", Name = "Provident fund", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Fixed, DefaultAmount = 1_000,
            ProrateByAttendance = false, IsTaxable = false, AppliesTo = ComponentAppliesTo.ProvidentFundMembers };
        db.PayComponents.AddRange(pf,
            new PayComponent { Code = "BASIC", Name = "Basic", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.PercentOf, Percentage = 60, BaseCode = "GROSS" },
            new PayComponent { Code = "OTHER", Name = "Other", Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Formula, FormulaText = "GROSS - BASIC" },
            new PayComponent { Code = "PF_EMPLOYER", Name = "Provident fund (employer)", Kind = ComponentKind.EmployerContribution, Calculation = ComponentCalculation.Formula, FormulaText = "PF",
                ProrateByAttendance = false, IsTaxable = false, AppliesTo = ComponentAppliesTo.ProvidentFundMembers });
        // Ali joined 1 Jan 2020, resigned 1 June 2025 on 30 days' notice and left on the 15th: 15 days short.
        var ali = new Employee
        {
            EmployeeCode = "1001", FirstName = "Ali", DateOfJoining = new DateOnly(2020, 1, 1), DateOfLeaving = new DateOnly(2025, 6, 15),
            ResignationDate = new DateOnly(2025, 6, 1), ResignationNoticeDays = 30, SeparationType = SeparationType.Resignation, Status = EmployeeStatus.Separated,
        };
        var sara = new Employee { EmployeeCode = "1002", FirstName = "Sara", DateOfJoining = new DateOnly(2024, 1, 1) };
        db.Employees.AddRange(ali, sara);
        db.SaveChanges();
        foreach (var e in new[] { ali, sara })
            db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = e.Id, EffectiveFrom = new DateOnly(2024, 1, 1), GrossSalary = 90_000 });
        var type = new LoanType { Name = "Advance", PayslipText = "Advance" };
        var loan = new Loan { EmployeeId = ali.Id, LoanType = type, Amount = 20_000, InstallmentAmount = 5_000, RecoveredAmount = 5_000, StartMonth = new DateOnly(2025, 1, 1), Reason = "Car repair" };
        var head = new ExpenseHead { Name = "Fuel" };
        var expense = new Expense { EmployeeId = ali.Id, ExpenseHead = head, Year = 2025, Month = 6, Date = new DateOnly(2025, 6, 10), Amount = 3_000 };
        db.AddRange(loan, expense,
            // 20,000 in the fund from before.
            new ProvidentFundEntry { EmployeeId = ali.Id, Date = new DateOnly(2024, 12, 31), Kind = ProvidentFundEntryKind.History, EmployeeShare = 10_000, EmployerShare = 10_000 },
            new EmployeeAsset { EmployeeId = ali.Id, Category = "Mobile", Name = "Samsung A55" });
        db.SaveChanges();
        (_ali, _sara, _loan, _expense) = (ali.Id, sara.Id, loan.Id, expense.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));
    private static PayrollService Payroll(HrmsDbContext db) => new(db, new AttendanceProcessor(db, TimeProvider.System), TimeProvider.System);
    private static FinalSettlementService Service(HrmsDbContext db) => new(db, Payroll(db), new ProvidentFundService(db), TimeProvider.System);

    /// <summary>Worked out with no days unpaid, so the figures don't depend on attendance.</summary>
    private async Task<FinalSettlement> SettleAsync(HrmsDbContext db)
    {
        var service = Service(db);
        var (s, error) = await service.CreateAsync(_ali, "HR");
        Assert.Null(error);
        var asset = s!.Items.Single(i => i.Kind == SettlementItemKind.Asset);
        Assert.Null(await service.SaveAsync(s.Id, new SettlementEdits(0, 30, null, null, null,
            new Dictionary<int, (bool, decimal)> { [asset.Id] = (true, 0) }, []), "HR"));
        return await db.FinalSettlements.Include(x => x.Items).SingleAsync(x => x.Id == s.Id);
    }

    [Fact]
    public async Task Everything_owed_both_ways_is_worked_out()
    {
        await using var db = Db();
        var s = await SettleAsync(db);
        Assert.Null(s.SalaryMessage);
        // Half of June: 45,000 earned, less the 1,000 provident fund contribution.
        Assert.Equal(45_000m, s.Items.Where(i => i.Kind == SettlementItemKind.SalaryEarning).Sum(i => i.Amount));
        Assert.Equal(1_000m, s.Items.Where(i => i.Kind == SettlementItemKind.SalaryDeduction).Sum(i => i.Amount));
        // 5 years 5 months 15 days: 5 years × the 54,000 basic.
        Assert.Equal((5, 5, 15, true, 5m, 270_000m), (s.ServiceYears, s.ServiceMonths, s.ServiceDays, s.GratuityEligible, s.GratuityYears, s.Gratuity));
        // Served 15 of 30 days' notice: 15 × (90,000 ÷ 30).
        Assert.Equal((15, 15m, 3_000m, 45_000m), (s.NoticeServedDays!.Value, s.NoticeShortDays, s.NoticePerDay!.Value, s.NoticeDeduction));
        // The fund's 20,000 and June's 1,000 + 1,000.
        Assert.Equal((20_000m, 1_000m, 1_000m, 22_000m), (s.PfBalance, s.PfEmployeeShare, s.PfEmployerShare, s.PfPayout));
        Assert.Equal(15_000m, s.Items.Single(i => i.Kind == SettlementItemKind.Loan).Amount);
        Assert.Equal(3_000m, s.Items.Single(i => i.Kind == SettlementItemKind.Expense).Amount);
        Assert.True(s.Items.Single(i => i.Kind == SettlementItemKind.Asset).Returned);
        // 45,000 + 270,000 + 22,000 + 3,000 less 1,000 + 45,000 + 15,000.
        Assert.Equal((340_000m, 61_000m, 279_000m), (s.TotalEarnings, s.TotalDeductions, s.NetPayable));
    }

    [Fact]
    public async Task Approving_recovers_loans_pays_expenses_and_empties_the_fund_and_reopening_undoes_it()
    {
        await using var db = Db();
        var s = await SettleAsync(db);
        var service = Service(db);
        Assert.Null(await service.ApproveAsync(s.Id, "Boss"));

        var loan = await db.Loans.Include(l => l.Repayments).SingleAsync(l => l.Id == _loan);
        Assert.Equal((LoanStatus.Closed, 0m), (loan.Status, loan.Balance));
        Assert.Equal(s.Id, (await db.Expenses.SingleAsync(x => x.Id == _expense)).FinalSettlementId);
        Assert.Equal(0m, (await new ProvidentFundService(db).LedgerAsync(_ali)).Sum(r => r.Change));
        // An expense payout no longer pays it, and pay before the last day is fixed.
        Assert.Empty(await new Hrms.Web.Services.Expenses.ExpenseService(db, Payroll(db), TimeProvider.System).Unpaid(2025, 6).ToListAsync());
        Assert.True(await PayrollService.PayLockedAsync(db, _ali, new DateOnly(2025, 6, 1)));

        Assert.Null(await service.ReopenAsync(s.Id));
        loan = await db.Loans.Include(l => l.Repayments).SingleAsync(l => l.Id == _loan);
        Assert.Equal((LoanStatus.Active, 15_000m), (loan.Status, loan.Balance));
        Assert.DoesNotContain(loan.Repayments, r => r.Note == "Final settlement");
        Assert.Null((await db.Expenses.SingleAsync(x => x.Id == _expense)).FinalSettlementId);
        Assert.Equal(20_000m, (await new ProvidentFundService(db).LedgerAsync(_ali)).Sum(r => r.Change));
    }

    [Fact]
    public async Task The_monthly_payroll_leaves_out_a_leaver_the_settlement_pays()
    {
        await using var db = Db();
        var p = Payroll(db);
        // Worked out before the settlement: Ali is in it, so it can't be approved until recalculated.
        var (run, _) = await p.CreateRunAsync(2025, 6);
        Assert.Null(await p.SetDeductionsAsync(run!.Id, deduct: false, new Dictionary<int, decimal?>(), "HR"));
        Assert.Null(await p.CalculateAsync(run.Id, "HR"));
        Assert.Contains(_ali, await db.Payslips.Where(x => x.PayrollRunId == run.Id).Select(x => x.EmployeeId).ToListAsync());

        var s = await SettleAsync(db);
        Assert.Contains("payslip for Ali", await Service(db).ApproveAsync(s.Id, "Boss"));
        Assert.Contains("final settlement", await p.ApproveAsync(run.Id, "Boss"));

        Assert.Null(await p.CalculateAsync(run.Id, "HR"));
        Assert.Equal([_sara], await db.Payslips.Where(x => x.PayrollRunId == run.Id).Select(x => x.EmployeeId).ToListAsync());
        Assert.Null(await p.ApproveAsync(run.Id, "Boss"));
        Assert.Null(await Service(db).ApproveAsync(s.Id, "Boss"));
    }

    [Fact]
    public async Task Only_one_settlement_per_employee_and_only_for_someone_leaving()
    {
        await using var db = Db();
        await SettleAsync(db);
        Assert.Contains("already has", (await Service(db).CreateAsync(_ali, "HR")).Error);
        Assert.Contains("no last working day", (await Service(db).CreateAsync(_sara, "HR")).Error);
    }

    [Fact]
    public async Task Management_can_change_any_amount_and_it_survives_recalculating()
    {
        await using var db = Db();
        var s = await SettleAsync(db);
        var service = Service(db);
        var (basic, loan) = (s.Items.Single(i => i.Description == "Basic"), s.Items.Single(i => i.Kind == SettlementItemKind.Loan));
        var noAssets = new Dictionary<int, (bool, decimal)>();
        SettlementEdits Edits(decimal loanAmount, decimal? pf = null) => new(null, 30, null, null, null, noAssets,
            [(SettlementItemKind.OtherAddition, "Compensation approved by management", 50_000)])
        {
            Amounts = new Dictionary<int, decimal?> { [basic.Id] = 30_000, [loan.Id] = loanAmount },
            Gratuity = 300_000, NoticeDeduction = 0, PfPayout = pf,
        };

        // More than is owed on the loan, or more than the fund holds, is refused.
        Assert.Contains("no more than 15,000", await service.SaveAsync(s.Id, Edits(20_000), "HR"));
        Assert.Contains("no more can be paid out", await service.SaveAsync(s.Id, Edits(5_000, pf: 30_000), "HR"));

        Assert.Null(await service.SaveAsync(s.Id, Edits(5_000), "HR"));
        Assert.Null(await service.CalculateAsync(s.Id, "HR"));
        s = await db.FinalSettlements.Include(x => x.Items).SingleAsync(x => x.Id == s.Id);
        basic = s.Items.Single(i => i.Id == basic.Id);
        Assert.Equal((30_000m, 27_000m, true), (basic.Amount, basic.CalculatedAmount, basic.AmountChanged));
        Assert.Equal((300_000m, 270_000m, true), (s.Gratuity, s.GratuityCalculated, s.GratuityChanged));
        Assert.Equal((0m, 45_000m, true), (s.NoticeDeduction, s.NoticeDeductionCalculated, s.NoticeDeductionChanged));
        // 30,000 + 18,000 + 300,000 + 22,000 + 3,000 + 50,000 less 1,000 and 5,000.
        Assert.Equal((423_000m, 6_000m, 417_000m), (s.TotalEarnings, s.TotalDeductions, s.NetPayable));

        // Recovering 5,000 of the 15,000 owed leaves the loan open for the rest.
        Assert.Null(await service.ApproveAsync(s.Id, "Boss"));
        var after = await db.Loans.SingleAsync(l => l.Id == _loan);
        Assert.Equal((LoanStatus.Active, 10_000m), (after.Status, after.Balance));

        // Typing the worked-out figure back puts the line back to following it.
        Assert.Null(await service.ReopenAsync(s.Id));
        Assert.Null(await service.SaveAsync(s.Id, Edits(15_000) with { Amounts = new Dictionary<int, decimal?> { [basic.Id] = 27_000 } }, "HR"));
        Assert.False((await db.FinalSettlementItems.SingleAsync(i => i.Id == basic.Id)).AmountChanged);
    }

    [Theory]
    [InlineData("2020-03-01", "2024-02-29", 4, 0, 0, 4)]   // exactly four years: qualifies
    [InlineData("2020-03-02", "2024-02-29", 3, 11, 28, 0)] // a day short of four years: nothing
    [InlineData("2019-01-01", "2025-08-31", 6, 8, 0, 7)]   // eight months over counts as a year
    [InlineData("2019-01-01", "2025-06-30", 6, 6, 0, 7)]   // six months over too
    [InlineData("2019-01-01", "2025-06-29", 6, 5, 29, 6)]  // a day under six months doesn't
    public void Gratuity_years_need_four_years_and_round_from_six_months(string joined, string left, int years, int months, int days, int paid)
    {
        var (y, m, d) = FinalSettlementService.Service(DateOnly.Parse(joined), DateOnly.Parse(left));
        Assert.Equal((years, months, days), (y, m, d));
        var s = new FinalSettlement { ServiceYears = y, ServiceMonths = m, GratuityEligible = y >= FinalSettlementService.GratuityAfterYears };
        Assert.Equal(paid, FinalSettlementService.GratuityYearsFor(s));
    }

    public void Dispose() => _connection.Dispose();
}
