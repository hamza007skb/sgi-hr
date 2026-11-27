using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Web.Models;

/// <summary>
/// A loan instalment by instalment: what has been recovered (from payroll, a final settlement or
/// by hand), then the instalments still to come, one a month from the next month payroll hasn't
/// recovered yet, the last one smaller if the balance doesn't divide evenly.
/// </summary>
public static class LoanLedger
{
    /// <summary>
    /// Received / PartlyReceived: a payroll instalment. PaidByReceipt: part of the balance paid outside
    /// payroll. Settled: paid outside payroll (or in a final settlement), clearing the loan.
    /// </summary>
    public enum RowStatus { Received, PartlyReceived, PaidByReceipt, Settled, Pending }

    /// <param name="Expected">The instalment due: the monthly instalment, or what was left if that was less.</param>
    public record Row(int Serial, DateOnly Date, decimal Expected, decimal Received, RowStatus Status, string? Note, string? ReceiptNumber = null);

    public static string Label(RowStatus s) => s switch
    {
        RowStatus.Received => "Received",
        RowStatus.PartlyReceived => "Partly received",
        RowStatus.PaidByReceipt => "Paid by receipt",
        RowStatus.Settled => "Settled",
        _ => "Pending",
    };

    public static List<Row> Build(Loan loan, IEnumerable<LoanRepayment> repayments)
    {
        var rows = new List<Row>();
        var owed = loan.Amount;
        var lastPayrollMonth = (DateOnly?)null;
        foreach (var r in repayments.OrderBy(r => r.Date).ThenBy(r => r.Id))
        {
            var fromPayroll = r.PayrollRunId is not null;
            // Recovered outside a payroll (final settlement, settled by hand): it clears what it pays. A
            // payroll instalment was due in full if it was taken in full, even if the instalment has
            // since been lowered; the instalment as it is now is all there is to go on for a short one.
            var expected = fromPayroll ? Math.Max(r.Amount, Math.Min(loan.InstallmentAmount, Math.Max(owed, 0))) : r.Amount;
            owed -= r.Amount;
            var status = !fromPayroll ? (owed <= 0 ? RowStatus.Settled : RowStatus.PaidByReceipt)
                : r.Amount >= expected ? RowStatus.Received : RowStatus.PartlyReceived;
            rows.Add(new Row(rows.Count + 1, r.Date, expected, r.Amount, status, r.Note, r.ReceiptNumber));
            if (fromPayroll) lastPayrollMonth = new DateOnly(r.Date.Year, r.Date.Month, 1);
        }

        if (loan.Status != LoanStatus.Active || loan.InstallmentAmount <= 0) return rows;
        var month = loan.StartMonth;
        if (lastPayrollMonth is { } last && last.AddMonths(1) > month) month = last.AddMonths(1);
        while (owed > 0)
        {
            var due = Math.Min(loan.InstallmentAmount, owed);
            rows.Add(new Row(rows.Count + 1, month.AddMonths(1).AddDays(-1), due, 0, RowStatus.Pending, null));
            owed -= due;
            month = month.AddMonths(1);
        }
        return rows;
    }
}
