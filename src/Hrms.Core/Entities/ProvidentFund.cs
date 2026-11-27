using Hrms.Core.Common;

namespace Hrms.Core.Entities;

public enum ProvidentFundEntryKind { History = 1, Profit = 2, Withdrawal = 3, Markup = 4, FinalSettlement = 5 }

/// <summary>
/// A line of an employee's provident fund ledger that doesn't come from payroll or the loans
/// module: history imported from the old system (any of the columns), the yearly profit, a cash
/// withdrawal, markup on a provident fund loan, or the payout of a final settlement (with the last
/// month's contributions, which no payroll made).
/// </summary>
public class ProvidentFundEntry : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    public ProvidentFundEntryKind Kind { get; set; }
    /// <summary>The month's salary, on contribution rows of imported history.</summary>
    public decimal? Salary { get; set; }
    public decimal EmployeeShare { get; set; }
    public decimal EmployerShare { get; set; }
    public decimal Profit { get; set; }
    public decimal Withdrawal { get; set; }
    /// <summary>A provident fund loan paid out (history only; new ones come from the loans module).</summary>
    public decimal Loan { get; set; }
    /// <summary>A loan instalment paid back into the fund (history only; new ones come from payroll).</summary>
    public decimal LoanRepayment { get; set; }
    public decimal Markup { get; set; }
    public string? Note { get; set; }
    public string? RecordedBy { get; set; }

    /// <summary>What the line does to the balance.</summary>
    public decimal Change => EmployeeShare + EmployerShare + Profit + LoanRepayment - Withdrawal - Loan - Markup;
}

/// <summary>How the company's provident fund ledger is put together. One per company.</summary>
public class ProvidentFundSettings : TenantEntity
{
    /// <summary>The payslip deduction that is the employee's contribution.</summary>
    public int? EmployeeComponentId { get; set; }
    public PayComponent? EmployeeComponent { get; set; }
    /// <summary>The employer contribution component; null: the company puts in the same as the employee.</summary>
    public int? EmployerComponentId { get; set; }
    public PayComponent? EmployerComponent { get; set; }
    /// <summary>The first month contributions come from HRMS payroll; months before it come from imported history.</summary>
    public DateOnly? PayrollFrom { get; set; }
    /// <summary>Who signs the printed ledger, one per line.</summary>
    public string Signatures { get; set; } = "Chief Financial Officer\nMIS Department\nManager F & A";
}
