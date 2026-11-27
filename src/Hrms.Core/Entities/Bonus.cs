using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

/// <summary>
/// A bonus paid to everyone at once, worked out like a payroll run: each person's gross salary ×
/// the number of bonuses × their days in the year ÷ the days in the year (pro rata), less their
/// monthly income tax worked out the same way. The number and the days can be changed per person
/// before it is approved. Joiners and people who left during the year get it for their days only.
/// </summary>
public class BonusRun : TenantEntity
{
    /// <summary>What the bonus is for, e.g. "Eid ul Fitr bonus".</summary>
    public string Title { get; set; } = "";
    /// <summary>The year it is for: each person is paid pro rata to their days employed in it.</summary>
    public int Year { get; set; }
    /// <summary>Null: everyone in the company. Otherwise only that branch's employees.</summary>
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    /// <summary>Bonuses each employee gets unless changed: 1 is one month's gross salary.</summary>
    public decimal Bonuses { get; set; } = 1;
    /// <summary>Salaries are taken as they stood on this date (or on a leaver's last day, if earlier).</summary>
    public DateOnly SalaryOn { get; set; }
    public PayoutStatus Status { get; set; } = PayoutStatus.Draft;
    public string? CreatedBy { get; set; }
    public DateTime? CalculatedAtUtc { get; set; }
    public string? CalculatedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateOnly? PaidOn { get; set; }
    public string? Notes { get; set; }

    public int EmployeeCount { get; set; }
    public decimal TotalBonuses { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal TotalTax { get; set; }
    public decimal TotalNet { get; set; }

    public List<BonusLine> Lines { get; set; } = [];

    public bool IsLocked => Status != PayoutStatus.Draft;
}

/// <summary>One employee on a bonus run, with their details as they were when it was worked out.</summary>
public class BonusLine : TenantEntity, IEmployeeRecord
{
    public int BonusRunId { get; set; }
    public BonusRun? BonusRun { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string EmployeeCode { get; set; } = "";
    public string EmployeeName { get; set; } = "";
    public string? Designation { get; set; }
    public string? Department { get; set; }
    public string? Branch { get; set; }
    /// <summary>Last working day, for someone who left (or is leaving) during the year.</summary>
    public DateOnly? LeftOn { get; set; }
    /// <summary>Days employed in the year: from joining (or 1 January) to the last day (or 31 December).</summary>
    public int? DaysEmployed { get; set; }
    /// <summary>Days the bonus is paid for: <see cref="DaysEmployed"/> unless changed by hand.</summary>
    public decimal Days { get; set; }
    /// <summary>Days were set by hand, so recalculating keeps them.</summary>
    public bool DaysChanged { get; set; }
    /// <summary>What they get unless changed: the run's number of bonuses.</summary>
    public decimal Entitled { get; set; }
    /// <summary>Bonuses paid: <see cref="Entitled"/> unless changed by hand.</summary>
    public decimal Bonuses { get; set; }
    /// <summary>Bonuses were set by hand, so recalculating keeps them.</summary>
    public bool BonusesChanged { get; set; }
    /// <summary>The monthly gross salary; null when the employee had no salary to work from.</summary>
    public decimal? MonthlyAmount { get; set; }
    /// <summary>The employee's monthly income tax, as their salary in the employee record gives it.</summary>
    public decimal? MonthlyTax { get; set; }
    /// <summary>Gross salary × bonuses × days ÷ the days in the year.</summary>
    public decimal Amount { get; set; }
    /// <summary>Monthly income tax × bonuses × days ÷ the days in the year.</summary>
    public decimal Tax { get; set; }
    public decimal NetAmount { get; set; }
    /// <summary>Why the amount couldn't be worked out, e.g. no salary on the date.</summary>
    public string? Message { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountTitle { get; set; }
    public string? BankAccountNo { get; set; }
    public string? Iban { get; set; }
}
