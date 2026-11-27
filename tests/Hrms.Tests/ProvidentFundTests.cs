using ClosedXML.Excel;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

public sealed class ProvidentFundTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _maooz, _pf;

    public ProvidentFundTests()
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
        var pf = new PayComponent { Code = "PF", Name = "Provident fund", Kind = ComponentKind.Deduction, Calculation = ComponentCalculation.Fixed };
        var maooz = new Employee { EmployeeCode = "00073", FirstName = "Maooz", DateOfJoining = new DateOnly(2016, 11, 16) };
        db.AddRange(pf, maooz);
        db.SaveChanges();
        (_maooz, _pf) = (maooz.Id, pf.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    /// <summary>A payroll month in which Maooz paid <paramref name="pf"/> into the fund.</summary>
    private async Task PaidAsync(HrmsDbContext db, int year, int month, decimal pf, PayrollRunStatus status = PayrollRunStatus.Approved)
    {
        var start = new DateOnly(year, month, 1);
        var run = new PayrollRun { Year = year, Month = month, PeriodStart = start, PeriodEnd = start.AddMonths(1).AddDays(-1), Status = status };
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync();
        db.Payslips.Add(new Payslip
        {
            PayrollRunId = run.Id, EmployeeId = _maooz, EmployeeCode = "00073", EmployeeName = "Maooz", GrossSalary = 135_000,
            Lines = [new PayslipLine { PayComponentId = _pf, Code = "PF", Name = "Provident fund", Kind = ComponentKind.Deduction, Amount = pf, FullAmount = pf }],
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Approved_payroll_puts_in_the_employees_share_and_the_company_matches_it()
    {
        await using var db = Db();
        await PaidAsync(db, 2026, 9, 9_000);
        await PaidAsync(db, 2026, 10, 9_000, PayrollRunStatus.Calculated); // not approved: not in the fund yet
        var ledger = await new ProvidentFundService(db).LedgerAsync(_maooz);
        var row = Assert.Single(ledger);
        Assert.Equal((new DateOnly(2026, 9, 1), 135_000m, 9_000m, 9_000m, 18_000m), (row.Date, row.Salary!.Value, row.Employee, row.Employer, row.Balance));
    }

    [Fact]
    public async Task Months_before_the_cut_over_come_from_history_not_payroll()
    {
        await using var db = Db();
        var fund = new ProvidentFundService(db);
        var settings = await fund.SettingsAsync();
        Assert.Equal(_pf, settings.EmployeeComponentId); // found by its code
        settings.PayrollFrom = new DateOnly(2026, 10, 1);
        await db.SaveChangesAsync();
        await PaidAsync(db, 2026, 9, 9_000);
        await PaidAsync(db, 2026, 10, 9_000);
        Assert.Equal([new DateOnly(2026, 10, 1)], (await fund.LedgerAsync(_maooz)).Select(r => r.Date));
    }

    [Fact]
    public async Task A_provident_fund_loan_comes_off_the_balance_and_its_instalments_go_back()
    {
        await using var db = Db();
        await PaidAsync(db, 2026, 8, 9_000);
        var type = new LoanType { Name = "Provident Fund Loan", FromProvidentFund = true };
        db.LoanTypes.Add(type);
        await db.SaveChangesAsync();
        var loan = new Loan { EmployeeId = _maooz, LoanTypeId = type.Id, Amount = 10_000, InstallmentAmount = 2_000, StartMonth = new DateOnly(2026, 9, 1), DisbursedOn = new DateOnly(2026, 8, 20), Reason = "Medical" };
        db.Loans.Add(loan);
        await db.SaveChangesAsync();
        db.LoanRepayments.Add(new LoanRepayment { LoanId = loan.Id, Date = new DateOnly(2026, 9, 30), Amount = 2_000 });
        await db.SaveChangesAsync();
        var ledger = await new ProvidentFundService(db).LedgerAsync(_maooz);
        Assert.Equal([18_000m, 8_000m, 10_000m], ledger.Select(r => r.Balance));
        Assert.Equal((10_000m, 2_000m), (ledger[1].Loan, ledger[2].LoanRepayment));
    }

    [Fact]
    public async Task A_withdrawal_is_limited_to_the_balance_then_and_now()
    {
        await using var db = Db();
        await PaidAsync(db, 2026, 8, 9_000);
        await PaidAsync(db, 2026, 9, 9_000);
        db.ProvidentFundEntries.Add(new ProvidentFundEntry { EmployeeId = _maooz, Kind = ProvidentFundEntryKind.Withdrawal, Date = new DateOnly(2026, 9, 20), Withdrawal = 30_000 });
        await db.SaveChangesAsync();
        var fund = new ProvidentFundService(db);
        // 18,000 at the end of August, but only 6,000 is left now, so a withdrawal dated back can't take more.
        Assert.Equal(6_000m, await fund.WithdrawableAsync(_maooz, new DateOnly(2026, 8, 31)));
        Assert.Equal(0m, await fund.WithdrawableAsync(_maooz, new DateOnly(2026, 7, 31)));
        var last = (await fund.LedgerAsync(_maooz))[^1];
        Assert.Equal((30_000m, 6_000m), (last.Withdrawal, last.Balance));
    }

    private static MemoryStream Workbook(params object?[][] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("PF");
        for (var c = 0; c < ProvidentFundImporter.Columns.Length; c++) ws.Cell(1, c + 1).Value = ProvidentFundImporter.Columns[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                ws.Cell(r + 2, c + 1).Value = rows[r][c] switch { null => Blank.Value, DateTime d => d, int i => i, double d => d, var v => v.ToString() };
        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task Imported_history_rebuilds_the_old_ledger()
    {
        await using var db = Db();
        var fund = new ProvidentFundService(db);
        (await fund.SettingsAsync()).PayrollFrom = new DateOnly(2026, 9, 1);
        await db.SaveChangesAsync();
        // The start of the old ledger: code typed as a number (Excel drops the zeros), "-" for nothing, profit on 30 June.
        using var file = Workbook(
            [73, new DateTime(2016, 12, 1), 20000, "-", "-"],
            [73, new DateTime(2017, 1, 1), 20000, "-", "-"],
            [73, new DateTime(2017, 2, 1), 23000, 1533, 1533],
            [73, new DateTime(2017, 3, 1), 23000, 1533, 1533],
            [73, new DateTime(2017, 6, 30), null, null, null, 1540, null, null, null, null, "Profit 2016-17"],
            [73, new DateTime(2018, 1, 13), null, null, null, null, 31000]);
        var result = await new ProvidentFundImporter(db, fund).ImportAsync(file, replace: true, "HR");
        Assert.Empty(result.Errors);
        Assert.Equal((4, 1), (result.Rows, result.Employees)); // the two empty months are skipped
        Assert.Equal([3_066m, 6_132m, 7_672m, -23_328m], (await fund.LedgerAsync(_maooz)).Select(r => r.Balance));
    }

    [Fact]
    public async Task A_file_with_a_problem_imports_nothing()
    {
        await using var db = Db();
        var fund = new ProvidentFundService(db);
        (await fund.SettingsAsync()).PayrollFrom = new DateOnly(2026, 9, 1);
        await db.SaveChangesAsync();
        using var file = Workbook(
            [73, new DateTime(2017, 2, 1), 23000, 1533, 1533],
            ["99999", new DateTime(2017, 2, 1), 23000, 1533, 1533],
            [73, new DateTime(2026, 9, 1), 135000, 9000, 9000],
            [73, "soon", 23000, 1533, 1533]);
        var result = await new ProvidentFundImporter(db, fund).ImportAsync(file, replace: true, "HR");
        Assert.Equal(3, result.Errors.Count);
        Assert.Contains("no employee with code \"99999\"", result.Errors[0]);
        Assert.Contains("months taken from payroll", result.Errors[1]);
        Assert.Contains("not a date", result.Errors[2]);
        Assert.Equal(0, await db.ProvidentFundEntries.CountAsync());
    }

    /// <summary>The old ledger: 50,000 paid in during 2025, a PF loan of 27,076 in August 2026 and 2,000 of it repaid there.</summary>
    private static MemoryStream HistoryWithLoan(bool withLoan = true) => Workbook(
        [73, new DateTime(2025, 1, 1), 100000, 25000, 25000],
        withLoan ? [73, new DateTime(2026, 8, 1), null, null, null, null, null, 27076] : [73, new DateTime(2026, 8, 2), null, null, null, 100],
        [73, new DateTime(2026, 8, 31), null, null, null, null, null, null, 2000]);

    [Fact]
    public async Task A_loan_in_the_history_asks_for_an_instalment_plan_and_is_counted_once()
    {
        await using var db = Db();
        var fund = new ProvidentFundService(db);
        (await fund.SettingsAsync()).PayrollFrom = new DateOnly(2026, 9, 1);
        var type = new LoanType { Name = "Provident Fund Loan", FromProvidentFund = true };
        db.LoanTypes.Add(type);
        await db.SaveChangesAsync();
        var importer = new ProvidentFundImporter(db, fund);
        var imported = await importer.ImportAsync(HistoryWithLoan(), replace: true, "HR");
        Assert.Equal([_maooz], imported.EmployeeIds);

        var waiting = Assert.Single(await fund.HistoryLoansWithoutPlanAsync());
        Assert.Equal((27_076m, 2_000m, 25_076m, new DateOnly(2026, 8, 1)), (waiting.Lent, waiting.Repaid, waiting.Outstanding, waiting.Entry.Date));
        Assert.Null(waiting.Unlinked);

        // Recorded by hand first: the ledger takes the loan out twice, and the plan offers to tie it.
        var loan = new Loan { EmployeeId = _maooz, LoanTypeId = type.Id, Amount = 25_076, InstallmentAmount = 1_000, StartMonth = new DateOnly(2026, 9, 1), DisbursedOn = new DateOnly(2026, 9, 5), Reason = "PF loan" };
        db.Loans.Add(loan);
        await db.SaveChangesAsync();
        Assert.Equal(-152m, (await fund.LedgerAsync(_maooz))[^1].Balance);
        Assert.Equal(loan.Id, Assert.Single(await fund.HistoryLoansWithoutPlanAsync()).Unlinked?.Id);

        loan.ProvidentFundEntryId = waiting.Entry.Id;
        db.LoanRepayments.Add(new LoanRepayment { LoanId = loan.Id, Date = new DateOnly(2026, 9, 30), Amount = 1_000 });
        await db.SaveChangesAsync();
        Assert.Empty(await fund.HistoryLoansWithoutPlanAsync());
        Assert.Equal(25_924m, (await fund.LedgerAsync(_maooz))[^1].Balance); // 50,000 − 27,076 + 2,000 + 1,000
        Assert.NotNull(await fund.DeleteEntryAsync(waiting.Entry.Id)); // the plan comes from that line

        // A corrected file loaded again: the plan moves to the same loan line in it.
        var again = await importer.ImportAsync(HistoryWithLoan(), replace: true, "HR");
        Assert.Empty(again.Warnings!);
        db.ChangeTracker.Clear();
        var moved = await db.Loans.SingleAsync();
        Assert.NotEqual(waiting.Entry.Id, moved.ProvidentFundEntryId);
        Assert.Equal(new DateOnly(2026, 8, 1), (await db.ProvidentFundEntries.SingleAsync(x => x.Id == moved.ProvidentFundEntryId)).Date);
        Assert.Empty(await fund.HistoryLoansWithoutPlanAsync());

        // A file without the loan: the plan's loan is counted on its own date again, and the import says so.
        var without = await importer.ImportAsync(HistoryWithLoan(withLoan: false), replace: true, "HR");
        Assert.Contains("isn't in this file any more", Assert.Single(without.Warnings!));
        db.ChangeTracker.Clear();
        Assert.Null((await db.Loans.SingleAsync()).ProvidentFundEntryId);
    }

    public void Dispose() => _connection.Dispose();
}
