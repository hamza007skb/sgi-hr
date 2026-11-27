using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Web.Models;

/// <summary>
/// One expense head's payout as printed for sign-off: a payout made (<see cref="PaidOn"/> set), or
/// what paying the month would pay now. Each head has its own sheet; fuel and medical never share one.
/// </summary>
public sealed record PayoutSheet(ExpenseHead Head, DateOnly Period, DateOnly? PaidOn, string? PaidBy, string? Notes, int? PayoutId, List<PayoutSheetRow> Rows)
{
    public bool InLitres => Head.Unit == ExpenseUnit.Litres;
    public decimal Total => Rows.Sum(r => r.Amount);
}

/// <summary>One employee on a payout sheet, and where the money goes (as paid, or as on file now for one not yet paid).</summary>
public sealed record PayoutSheetRow(Employee Employee, int Slips, decimal Litres, decimal Amount, PaymentMode Mode, string? Bank, string? Account);
