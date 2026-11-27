using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Controllers.Api;
using Hrms.Web.Services.Payroll;

namespace Hrms.Tests;

/// <summary>The app's provident fund statement and loans screens.</summary>
public class FinanceApiTests
{
    private static readonly DateOnly Today = new(2026, 11, 7);

    /// <summary>A ledger with running balances, as <see cref="ProvidentFundService"/> builds it.</summary>
    private static List<PfRow> Ledger(params PfRow[] rows)
    {
        var balance = 0m;
        return rows.OrderBy(r => r.Date).ThenBy(r => r.Source).Select(r => r with { Balance = balance += r.Change }).ToList();
    }

    private static PfRow Payroll(DateOnly month, decimal each) => new(month, PfSource.Payroll, 50000, each, each, 0, 0, 0, 0, 0, null, null);

    private static readonly List<PfRow> Fund = Ledger(
        Payroll(new(2025, 8, 1), 1000),
        new(new(2026, 3, 10), PfSource.Loan, null, 0, 0, 0, 500, 0, 0, 0, "PF loan", null),
        Payroll(new(2026, 7, 1), 1000),
        new(new(2026, 8, 31), PfSource.LoanRepayment, null, 0, 0, 0, 0, 100, 0, 0, "Payroll Aug 2026", null));

    [Fact]
    public void The_statement_shows_this_fiscal_year_with_the_balance_brought_forward()
    {
        var s = ProvidentFundApiController.Statement(Fund, null, 7, Today, "Rs.", member: true);

        Assert.Equal((2026, "Jul 2026 – Jun 2027"), (s.Year, s.YearLabel));
        Assert.Equal((new DateOnly(2026, 7, 1), new DateOnly(2027, 6, 30)), (s.From, s.To));
        Assert.Equal(1500, s.Opening);   // 2,000 in last year, less the 500 loan
        Assert.Equal(3600, s.Closing);   // + 2,000 contributions + 100 repaid
        Assert.Equal(3600, s.Fund.Balance);
        Assert.Equal(["July 2026 contribution", "Loan instalment repaid"], s.Lines.Select(l => l.Title));
        Assert.Equal([PfLineKind.Contribution, PfLineKind.LoanRepaid], s.Lines.Select(l => l.Kind));
        Assert.Equal([2026, 2025], s.Years);
    }

    [Fact]
    public void An_earlier_year_starts_from_nothing_and_a_year_out_of_range_shows_this_one()
    {
        var last = ProvidentFundApiController.Statement(Fund, 2025, 7, Today, "Rs.", member: true);
        Assert.Equal((0m, 1500m), (last.Opening, last.Closing));
        Assert.Equal(["August 2025 contribution", "PF loan taken"], last.Lines.Select(l => l.Title));
        Assert.Null(last.Lines[1].Note); // the loan type is in the title already
        Assert.Equal(-500, last.Lines[1].Change);

        Assert.Equal(2026, ProvidentFundApiController.Statement(Fund, 2019, 7, Today, "Rs.", true).Year);
        Assert.Equal(2026, ProvidentFundApiController.Statement(Fund, 2030, 7, Today, "Rs.", true).Year);
    }

    [Fact]
    public void A_calendar_fiscal_year_is_named_by_its_year_and_non_members_are_told()
    {
        Assert.Equal("2026", ProvidentFundApiController.Statement(Fund, null, 1, Today, "Rs.", true).YearLabel);
        var none = ProvidentFundApiController.Statement([], null, 7, Today, "Rs.", member: false);
        Assert.False(none.Member);
        Assert.Equal([2026], none.Years);
        Assert.True(ProvidentFundApiController.Statement([], null, 7, Today, "Rs.", member: true).Member);
    }

    private static Loan MakeLoan(int id, decimal amount, decimal instalment, DateOnly start, LoanStatus status = LoanStatus.Active, bool fromFund = false, params LoanRepayment[] repayments) => new()
    {
        Id = id, Amount = amount, InstallmentAmount = instalment, StartMonth = start, Status = status, DisbursedOn = start.AddDays(-5),
        RecoveredAmount = repayments.Sum(r => r.Amount), Repayments = [.. repayments],
        LoanType = new LoanType { Name = fromFund ? "PF loan" : "Salary loan", FromProvidentFund = fromFund },
    };

    [Fact]
    public void Instalments_left_count_from_the_month_after_the_last_one_taken()
    {
        var loan = MakeLoan(1, 10000, 3000, new(2026, 9, 1), repayments:
            [new LoanRepayment { Id = 1, Date = new(2026, 9, 30), Amount = 3000, PayrollRunId = 1 }, new LoanRepayment { Id = 2, Date = new(2026, 10, 31), Amount = 1000, PayrollRunId = 2 }]);
        var dto = LoansApiController.ToDto(loan, Today);
        Assert.Equal((6000m, 2), (dto.Balance, dto.InstallmentsLeft));
        Assert.Equal(new DateOnly(2026, 12, 1), dto.LastInstallmentMonth); // November, then December
        Assert.Equal([new DateOnly(2026, 10, 31), new DateOnly(2026, 9, 30)], dto.Repayments.Select(r => r.Date));

        // November's payroll already took one: the next is December.
        loan.Repayments.Add(new LoanRepayment { Id = 3, Date = new(2026, 11, 30), Amount = 3000, PayrollRunId = 3 });
        loan.RecoveredAmount += 3000;
        Assert.Equal((1, new DateOnly(2026, 12, 1)), (LoansApiController.ToDto(loan, Today).InstallmentsLeft, LoansApiController.ToDto(loan, Today).LastInstallmentMonth));

        // A loan that starts later: from its first month.
        var later = LoansApiController.ToDto(MakeLoan(2, 5000, 2000, new(2027, 1, 1)), Today);
        Assert.Equal((3, new DateOnly(2027, 3, 1)), (later.InstallmentsLeft, later.LastInstallmentMonth));
    }

    [Fact]
    public void Loans_list_active_first_without_cancelled_ones_and_total_by_kind()
    {
        var loans = new[]
        {
            MakeLoan(1, 4000, 1000, new(2025, 1, 1), LoanStatus.Closed, repayments: [new LoanRepayment { Date = new(2025, 4, 30), Amount = 4000, PayrollRunId = 9 }]),
            MakeLoan(2, 10000, 2000, new(2026, 10, 1)),
            MakeLoan(3, 6000, 1000, new(2026, 6, 1), fromFund: true),
            MakeLoan(4, 9000, 1000, new(2026, 6, 1), LoanStatus.Cancelled),
        };
        var dto = LoansApiController.Build(loans, Today, "Rs.");
        Assert.Equal([2, 3, 1], dto.Loans.Select(l => l.Id));
        Assert.Equal((10000m, 6000m), (dto.SalaryOutstanding, dto.ProvidentFundOutstanding));
        var closed = dto.Loans.Single(l => l.Id == 1);
        Assert.Equal((0, (DateOnly?)null, 0m), (closed.InstallmentsLeft, closed.LastInstallmentMonth, closed.Balance));
        Assert.True(dto.Loans.Single(l => l.Id == 3).FromProvidentFund);
    }
}
