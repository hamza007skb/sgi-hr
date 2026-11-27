using Hrms.Core.Enums;

namespace Hrms.Core.Contracts;

/// <summary>How a day looks on the dashboard's leave calendar.</summary>
public enum CalendarMarkKind { Leave, PendingLeave, Absent, Holiday, WeeklyOff }

public record CalendarMarkDto(DateOnly Date, CalendarMarkKind Mark, string Title);

public enum CelebrationKind { Birthday, WorkAnniversary }

/// <summary>
/// A colleague (or the employee: <see cref="IsMe"/>) celebrating today, for the dashboard banners.
/// <see cref="Years"/> is the years with the company for an anniversary, 0 for a birthday (no ages are shared).
/// </summary>
public record CelebrationDto(int EmployeeId, string Name, string? Designation, CelebrationKind Kind, int Years, bool IsMe);

/// <summary>Provident fund totals: the balance is contributions and profit, less withdrawals and loans not yet repaid.</summary>
public record ProvidentFundSummaryDto(decimal Balance, decimal Employee, decimal Employer, decimal Profit, decimal Withdrawals, decimal LoansNet);

public record PayLineDto(string Name, ComponentKind Kind, decimal Amount);

/// <summary>A full month's pay at the current salary, with the loan instalments payroll would take.</summary>
public record SalaryEstimateDto(decimal Gross, decimal Deductions, decimal Net, bool OnHold, IReadOnlyList<PayLineDto> Lines);

/// <summary>
/// The employee's own dashboard for the app: the web's "My dashboard" in one answer. Amounts are in
/// <see cref="Currency"/> ("Rs." for rupees). <see cref="ProvidentFund"/> is null for someone not in
/// the fund; <see cref="Salary"/> is null without a salary (<see cref="SalaryNote"/> says why).
/// </summary>
public record MyDashboardDto(
    string FullName, string EmployeeCode, string? Department, string? Designation, string? Branch,
    string Currency, DateOnly Today,
    IReadOnlyList<LeaveBalanceDto> Balances,
    int Present, int Absent, int Late, decimal OnLeave,
    AttendanceDayDto? TodayAttendance,
    IReadOnlyList<AttendanceDayDto> RecentDays,
    IReadOnlyList<LeaveRequestDto> RecentLeave,
    DateOnly CalendarMonth, IReadOnlyList<CalendarMarkDto> Calendar,
    decimal SalaryLoans, decimal ProvidentFundLoans,
    ProvidentFundSummaryDto? ProvidentFund,
    SalaryEstimateDto? Salary, string? SalaryNote,
    string? CompanyName = null, IReadOnlyList<CelebrationDto>? Celebrations = null);
