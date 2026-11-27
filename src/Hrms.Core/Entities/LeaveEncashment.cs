using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

/// <summary>
/// Unused leave of one leave year paid out in cash, worked out for everyone at once like a payroll
/// run: each person's remaining days × one day's gross salary, less the same days' income tax.
/// Days can be changed per person before it is approved; approving takes the days off their leave
/// balances. People who left during the year are on it too, on leave earned pro rata to the days they worked.
/// </summary>
public class LeaveEncashmentRun : TenantEntity
{
    /// <summary>The leave year whose unused days are encashed.</summary>
    public int Year { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    /// <summary>Null: everyone in the company. Otherwise only that branch's employees.</summary>
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    /// <summary>One day's pay is the monthly gross salary divided by this, e.g. 30.</summary>
    public decimal DaysInMonth { get; set; } = 30;
    /// <summary>Salaries are taken as they stood on this date (or on a leaver's last day, if earlier).</summary>
    public DateOnly SalaryOn { get; set; }
    /// <summary>Most days one person can encash; null for their whole remaining balance.</summary>
    public decimal? MaxDays { get; set; }
    public PayoutStatus Status { get; set; } = PayoutStatus.Draft;
    public string? CreatedBy { get; set; }
    public DateTime? CalculatedAtUtc { get; set; }
    public string? CalculatedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateOnly? PaidOn { get; set; }
    public string? Notes { get; set; }

    public int EmployeeCount { get; set; }
    public decimal TotalDays { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal TotalTax { get; set; }
    public decimal TotalNet { get; set; }

    public List<LeaveEncashmentLine> Lines { get; set; } = [];

    public bool IsLocked => Status != PayoutStatus.Draft;
}

/// <summary>One employee on an encashment, with their details as they were when it was worked out.</summary>
public class LeaveEncashmentLine : TenantEntity, IEmployeeRecord
{
    public int LeaveEncashmentRunId { get; set; }
    public LeaveEncashmentRun? LeaveEncashmentRun { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string EmployeeCode { get; set; } = "";
    public string EmployeeName { get; set; } = "";
    public string? Designation { get; set; }
    public string? Department { get; set; }
    public string? Branch { get; set; }
    /// <summary>Last working day, for someone who left (or is leaving) during the year.</summary>
    public DateOnly? LeftOn { get; set; }
    /// <summary>Leave earned in the year: for a leaver, the type's days pro rata to <see cref="DaysEmployed"/>.</summary>
    public decimal Entitled { get; set; }
    /// <summary>A leaver's days in the year that count towards leave (from joining, or eligibility, to the last day).</summary>
    public int? DaysEmployed { get; set; }
    /// <summary>Unused days left in the year, less any already carried into the next year.</summary>
    public decimal Balance { get; set; }
    /// <summary>Days encashed: the balance (up to the run's maximum) unless changed by hand.</summary>
    public decimal Days { get; set; }
    /// <summary>Days were set by hand, so recalculating keeps them (within the balance).</summary>
    public bool DaysChanged { get; set; }
    /// <summary>The monthly gross salary a day's pay comes from; null when the employee had no salary to work from.</summary>
    public decimal? MonthlyAmount { get; set; }
    public decimal? PerDay { get; set; }
    /// <summary>Days × one day's pay, before tax.</summary>
    public decimal Amount { get; set; }
    /// <summary>
    /// The employee's monthly income tax, as their salary in the employee record gives it: their own
    /// fixed figure if they have one, otherwise the tax table's.
    /// </summary>
    public decimal? MonthlyTax { get; set; }
    /// <summary>Income tax on the encashment: the monthly income tax for the same days, like the amount.</summary>
    public decimal Tax { get; set; }
    public decimal NetAmount { get; set; }
    /// <summary>Why the amount couldn't be worked out, e.g. no salary on the date.</summary>
    public string? Message { get; set; }
    public PaymentMode PaymentMode { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountTitle { get; set; }
    public string? BankAccountNo { get; set; }
    public string? Iban { get; set; }
    /// <summary>The balance deduction made when the encashment was approved.</summary>
    public int? LeaveAdjustmentId { get; set; }
    public LeaveAdjustment? LeaveAdjustment { get; set; }
}
