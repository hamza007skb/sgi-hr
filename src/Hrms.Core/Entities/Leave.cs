using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

public class LeaveType : TenantEntity
{
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    /// <summary>Days per leave year (calendar year).</summary>
    public decimal AnnualDays { get; set; }
    public LeaveAccrual Accrual { get; set; } = LeaveAccrual.Upfront;
    public bool IsPaid { get; set; } = true;
    /// <summary>Most unused days that may be carried into next year. 0 means none.</summary>
    public decimal MaxCarryForwardDays { get; set; }
    public bool AllowHalfDay { get; set; } = true;
    /// <summary>Lets the balance go below zero (e.g. unpaid leave, or advance annual leave).</summary>
    public bool AllowNegativeBalance { get; set; }
    /// <summary>When false, weekly offs and holidays inside a leave period are not counted.</summary>
    public bool CountsNonWorkingDays { get; set; }
    /// <summary>Months of service before the type can be used (e.g. annual leave after probation).</summary>
    public int MinServiceMonths { get; set; }
    /// <summary>Restricts the type to one gender (e.g. maternity).</summary>
    public Gender? OnlyForGender { get; set; }
    public string Color { get; set; } = "#4f46e5";
    /// <summary>
    /// Taken only now and then (annual, Hajj, Umrah, maternity…). On the employee's dashboard these
    /// are listed apart and left out of the leave balance total, which covers the everyday types.
    /// </summary>
    public bool IsOptional { get; set; }
    public bool IsActive { get; set; } = true;
}

public class LeaveRequest : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public bool IsHalfDay { get; set; }
    public HalfDaySession? HalfDaySession { get; set; }
    /// <summary>Chargeable days, after excluding offs and holidays where the type says so.</summary>
    public decimal Days { get; set; }
    public string Reason { get; set; } = "";
    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    public string? AppliedBy { get; set; }
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public string? DecisionNote { get; set; }
}

/// <summary>
/// Ledger entry changing a balance outside the entitlement rules: carry-forward from last year,
/// or a manual correction by HR. The balance is always entitlement + adjustments − requests.
/// </summary>
public class LeaveAdjustment : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public int Year { get; set; }
    public decimal Days { get; set; }
    public bool IsCarryForward { get; set; }
    public string Reason { get; set; } = "";
    public string? RecordedBy { get; set; }
}
