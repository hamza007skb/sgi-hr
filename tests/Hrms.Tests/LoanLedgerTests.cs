using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Controllers;
using Hrms.Web.Models;
using S = Hrms.Web.Models.LoanLedger.RowStatus;

namespace Hrms.Tests;

/// <summary>A loan's instalment ledger, and which changes to a saved loan are allowed.</summary>
public class LoanLedgerTests
{
    private static readonly LoanType Salary = new() { Id = 1, Name = "Salary loan" };
    private static readonly LoanType Bike = new() { Id = 2, Name = "Bike loan" };
    private static readonly LoanType Pf = new() { Id = 3, Name = "P.Fund loan", FromProvidentFund = true };

    private static Loan NewLoan(decimal amount = 25_000, decimal instalment = 10_000) => new()
    {
        Id = 7, LoanTypeId = Salary.Id, LoanType = Salary, Amount = amount, InstallmentAmount = instalment,
        StartMonth = new DateOnly(2026, 9, 1), Reason = "Medical",
    };

    private static void Repay(Loan loan, DateOnly date, decimal amount, int? run = 1, string? note = null)
    {
        loan.Repayments.Add(new LoanRepayment { Id = loan.Repayments.Count + 1, LoanId = loan.Id, PayrollRunId = run, Date = date, Amount = amount, Note = note });
        loan.RecoveredAmount += amount;
    }

    [Fact]
    public void A_new_loan_lists_every_instalment_as_pending_with_a_smaller_last_one()
    {
        var rows = LoanLedger.Build(NewLoan(), []);
        Assert.Equal([1, 2, 3], rows.Select(r => r.Serial));
        Assert.Equal([new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 31), new DateOnly(2026, 11, 30)], rows.Select(r => r.Date));
        Assert.Equal([10_000m, 10_000m, 5_000m], rows.Select(r => r.Expected));
        Assert.All(rows, r => { Assert.Equal(S.Pending, r.Status); Assert.Equal(0, r.Received); });
    }

    [Fact]
    public void Recovered_instalments_come_first_and_a_short_one_pushes_the_rest_on()
    {
        var loan = NewLoan();
        Repay(loan, new DateOnly(2026, 9, 30), 10_000);
        Repay(loan, new DateOnly(2026, 10, 31), 4_000); // net pay couldn't cover it all

        var rows = LoanLedger.Build(loan, loan.Repayments);
        Assert.Equal([S.Received, S.PartlyReceived, S.Pending, S.Pending], rows.Select(r => r.Status));
        Assert.Equal([10_000m, 10_000m, 10_000m, 1_000m], rows.Select(r => r.Expected));
        Assert.Equal([10_000m, 4_000m, 0m, 0m], rows.Select(r => r.Received));
        Assert.Equal(new DateOnly(2026, 11, 30), rows[2].Date);
        Assert.Equal(loan.Amount, rows.Sum(r => r.Received) + rows.Where(r => r.Status == S.Pending).Sum(r => r.Expected));
    }

    [Fact]
    public void Lowering_the_instalment_keeps_what_was_taken_as_due_in_earlier_rows()
    {
        var loan = NewLoan(30_000);
        Repay(loan, new DateOnly(2026, 9, 30), 10_000);
        loan.InstallmentAmount = 8_000;
        var rows = LoanLedger.Build(loan, loan.Repayments);
        Assert.Equal([10_000m, 8_000m, 8_000m, 4_000m], rows.Select(r => r.Expected));
        Assert.Equal(S.Received, rows[0].Status);
    }

    [Fact]
    public void A_loan_settled_outside_payroll_shows_the_settlement_and_nothing_pending()
    {
        var loan = NewLoan();
        Repay(loan, new DateOnly(2026, 9, 30), 10_000);
        Repay(loan, new DateOnly(2026, 10, 15), 15_000, run: null, note: "Paid in cash");
        loan.Status = LoanStatus.Closed;

        var rows = LoanLedger.Build(loan, loan.Repayments);
        Assert.Equal([S.Received, S.Settled], rows.Select(r => r.Status));
        Assert.Equal("Paid in cash", rows[1].Note);
        Assert.Equal(15_000, rows[1].Expected);
    }

    [Fact]
    public void Pending_instalments_start_after_the_last_month_payroll_recovered()
    {
        var loan = NewLoan(30_000);
        loan.StartMonth = new DateOnly(2026, 8, 1);
        Repay(loan, new DateOnly(2026, 10, 31), 10_000); // August and September were skipped
        var rows = LoanLedger.Build(loan, loan.Repayments);
        Assert.Equal([new DateOnly(2026, 10, 31), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 31)], rows.Select(r => r.Date));
    }

    [Fact]
    public void A_loan_without_instalments_recovered_can_change_everything()
    {
        var loan = NewLoan();
        Assert.Null(LoansController.CheckEdit(loan, Pf, 40_000, 5_000, new DateOnly(2026, 12, 1), "Medical"));
    }

    [Fact]
    public void Recovered_instalments_limit_the_changes()
    {
        var loan = NewLoan();
        Repay(loan, new DateOnly(2026, 9, 30), 10_000);

        Assert.Null(LoansController.CheckEdit(loan, Bike, 30_000, 5_000, loan.StartMonth, "Bike"));
        Assert.Null(LoansController.CheckEdit(loan, Salary, 10_000, 5_000, loan.StartMonth, "Medical")); // exactly what was recovered
        Assert.Contains("already been recovered", LoansController.CheckEdit(loan, Salary, 9_000, 5_000, loan.StartMonth, "Medical"));
        Assert.Contains("first deduction month", LoansController.CheckEdit(loan, Salary, 25_000, 10_000, new DateOnly(2026, 10, 1), "Medical"));
        Assert.Contains("provident fund", LoansController.CheckEdit(loan, Pf, 25_000, 10_000, loan.StartMonth, "Medical"));
        Assert.Contains("no more than the amount", LoansController.CheckEdit(loan, Salary, 25_000, 30_000, loan.StartMonth, "Medical"));
        Assert.Contains("reason", LoansController.CheckEdit(loan, Salary, 25_000, 10_000, loan.StartMonth, " "));
    }

    private static readonly DateOnly Today = new(2026, 11, 12);

    [Fact]
    public void Settling_the_whole_balance_closes_the_loan_and_removes_the_pending_instalments()
    {
        var loan = NewLoan();
        Repay(loan, new DateOnly(2026, 9, 30), 10_000);
        Assert.Null(LoansController.CheckSettlement(loan, Today, "R-101", 15_000, Today));

        var receipt = LoansController.ApplySettlement(loan, Today, " R-101 ", 15_000, "HR");
        Assert.Equal(LoanStatus.Closed, loan.Status);
        Assert.Equal("R-101", receipt.ReceiptNumber);
        Assert.Null(receipt.PayrollRunId);

        var rows = LoanLedger.Build(loan, loan.Repayments);
        Assert.Equal([S.Received, S.Settled], rows.Select(r => r.Status));
        Assert.Equal("R-101", rows[1].ReceiptNumber);
        Assert.DoesNotContain(rows, r => r.Status == S.Pending);
    }

    [Fact]
    public void Settling_part_of_the_balance_replans_the_rest_at_the_same_instalment()
    {
        var loan = NewLoan(50_000);
        Repay(loan, new DateOnly(2026, 9, 30), 10_000);
        Repay(loan, new DateOnly(2026, 10, 31), 10_000);

        LoansController.ApplySettlement(loan, Today, "R-102", 12_000, null);
        Assert.Equal(LoanStatus.Active, loan.Status);
        Assert.Equal(18_000, loan.Balance);

        var rows = LoanLedger.Build(loan, loan.Repayments);
        Assert.Equal([S.Received, S.Received, S.PaidByReceipt, S.Pending, S.Pending], rows.Select(r => r.Status));
        Assert.Equal([new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 31)], rows.Where(r => r.Status == S.Pending).Select(r => r.Date));
        Assert.Equal([10_000m, 8_000m], rows.Where(r => r.Status == S.Pending).Select(r => r.Expected));
    }

    [Fact]
    public void A_receipt_needs_a_date_a_number_and_no_more_than_is_owed()
    {
        var loan = NewLoan();
        loan.DisbursedOn = new DateOnly(2026, 8, 20);
        Repay(loan, new DateOnly(2026, 9, 30), 10_000);

        Assert.Contains("receipt date", LoansController.CheckSettlement(loan, null, "R-1", 1_000, Today));
        Assert.Contains("future", LoansController.CheckSettlement(loan, Today.AddDays(1), "R-1", 1_000, Today));
        Assert.Contains("paid out", LoansController.CheckSettlement(loan, new DateOnly(2026, 8, 1), "R-1", 1_000, Today));
        Assert.Contains("receipt number", LoansController.CheckSettlement(loan, Today, " ", 1_000, Today));
        Assert.Contains("amount received", LoansController.CheckSettlement(loan, Today, "R-1", 0, Today));
        Assert.Contains("15,000", LoansController.CheckSettlement(loan, Today, "R-1", 15_001, Today));
        loan.Status = LoanStatus.Closed;
        Assert.Contains("closed", LoansController.CheckSettlement(loan, Today, "R-1", 1_000, Today));
    }

    [Fact]
    public void Closed_and_cancelled_loans_cant_be_changed()
    {
        var loan = NewLoan();
        loan.Status = LoanStatus.Cancelled;
        Assert.Contains("active", LoansController.CheckEdit(loan, Salary, 25_000, 10_000, loan.StartMonth, "Medical"));
    }
}
