using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

/// <summary>
/// One expense paid back to an employee, recorded by HR from the slip they hand in (a fuel
/// receipt, a mobile bill). It counts against the employee's monthly limit for its head, and is
/// paid in the month's expense payout.
/// </summary>
public class Expense : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int ExpenseHeadId { get; set; }
    public ExpenseHead? ExpenseHead { get; set; }
    /// <summary>The month whose limit it counts against.</summary>
    public int Year { get; set; }
    public int Month { get; set; }
    /// <summary>The date on the slip.</summary>
    public DateOnly Date { get; set; }
    /// <summary>Litres, for heads counted in litres (fuel); null otherwise.</summary>
    public decimal? Quantity { get; set; }
    /// <summary>What the slip says was paid. Fuel prices change, so this is the figure paid back, not litres × a fixed rate.</summary>
    public decimal Amount { get; set; }
    /// <summary>Receipt or slip number.</summary>
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    /// <summary>Why it was accepted beyond the employee's monthly limit; set only when it went over.</summary>
    public string? OverLimitReason { get; set; }
    public string? RecordedBy { get; set; }
    /// <summary>The payout it was paid in; null while unpaid.</summary>
    public int? ExpensePayoutId { get; set; }
    public ExpensePayout? ExpensePayout { get; set; }
    /// <summary>The approved final settlement that paid it instead of an expense payout; null otherwise.</summary>
    public int? FinalSettlementId { get; set; }
    public FinalSettlement? FinalSettlement { get; set; }

    /// <summary>Price per litre, from the slip.</summary>
    public decimal? Rate => Quantity is > 0 ? Math.Round(Amount / Quantity.Value, 2) : null;
}

/// <summary>
/// Expenses paid out together, usually at the end of a month or the start of the next. The lines
/// keep each person's total and the account it went to, as they were when it was paid.
/// </summary>
public class ExpensePayout : TenantEntity
{
    /// <summary>The one expense head it pays (fuel, medical…): each head is paid on its own. Null for a payout made before that, which paid every head together.</summary>
    public int? ExpenseHeadId { get; set; }
    public ExpenseHead? ExpenseHead { get; set; }
    /// <summary>The month it pays: expenses of this month and any earlier ones still unpaid.</summary>
    public int Year { get; set; }
    public int Month { get; set; }
    public DateOnly PaidOn { get; set; }
    public decimal Total { get; set; }
    public string? Notes { get; set; }
    public string? PaidBy { get; set; }
    /// <summary>The cheque sent to the bank with the covering letter, for the accounts to be credited.</summary>
    public string? ChequeNo { get; set; }
    public DateOnly? ChequeDate { get; set; }
    public List<ExpensePayoutLine> Lines { get; set; } = [];
    public List<Expense> Expenses { get; set; } = [];
}

/// <summary>One employee's share of a payout.</summary>
public class ExpensePayoutLine : TenantEntity, IEmployeeRecord
{
    public int ExpensePayoutId { get; set; }
    public ExpensePayout? ExpensePayout { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountTitle { get; set; }
    public string? BankAccountNo { get; set; }
    public string? Iban { get; set; }
}

/// <summary>
/// Branch imprest: cash handed to an employee at a branch to run its day-to-day spending. The
/// branch is kept as it was when the imprest was given, so a later transfer doesn't move it.
/// </summary>
public class Imprest : TenantEntity, IEmployeeRecord
{
    public int BranchId { get; set; }
    public Branch? Branch { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public string Remarks { get; set; } = "";
    public string? RecordedBy { get; set; }
}
