using Hrms.Core.Enums;

namespace Hrms.Core.Contracts;

// ---- attendance ------------------------------------------------------------------------------

/// <summary>Sent by the app on check-in/out. The server decides whether the location is acceptable; the app only reports it.</summary>
public record PunchRequest(double Latitude, double Longitude, double? AccuracyMeters, bool IsMockLocation);

public record PunchResponse(
    bool Accepted,
    string Message,
    PunchDirection Direction,
    DateTime? PunchTimeLocal,
    double? DistanceMeters,
    TodayAttendanceResponse? Today);

public record PunchDto(DateTime TimeLocal, PunchDirection Direction, PunchSource Source, bool? WithinGeofence);

public record GeofenceDto(string BranchName, double Latitude, double Longitude, int RadiusMeters);

public record TodayAttendanceResponse(
    DateOnly Date,
    string? ShiftName,
    TimeOnly? ShiftStart,
    TimeOnly? ShiftEnd,
    bool CanPunch,
    string? CannotPunchReason,
    bool RemoteAllowed,
    PunchDirection NextDirection,
    GeofenceDto? Geofence,
    IReadOnlyList<PunchDto> Punches,
    AttendanceDayDto? Day);

public record AttendanceDayDto(
    DateOnly Date,
    AttendanceStatus Status,
    DateTime? FirstIn,
    DateTime? LastOut,
    int WorkedMinutes,
    int LateMinutes,
    int EarlyLeaveMinutes,
    int OvertimeMinutes,
    decimal LeaveDays,
    string? LeaveType,
    string? HolidayName,
    int PunchCount = 0);

public record RegularizationRequestDto(DateOnly Date, TimeOnly? CheckIn, TimeOnly? CheckOut, string Reason);

// ---- leave -----------------------------------------------------------------------------------

public record LeaveBalanceDto(
    int LeaveTypeId,
    string LeaveType,
    string Code,
    string Color,
    bool IsPaid,
    bool AllowHalfDay,
    decimal Entitled,
    decimal Adjustments,
    decimal Used,
    decimal Pending,
    decimal Available,
    bool Unlimited,
    bool Optional = false);

public record LeaveRequestDto(
    int Id,
    int EmployeeId,
    string EmployeeName,
    string LeaveType,
    string Color,
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsHalfDay,
    HalfDaySession? HalfDaySession,
    decimal Days,
    string Reason,
    RequestStatus Status,
    string? DecidedBy,
    string? DecisionNote,
    DateTime AppliedAtUtc);

public record ApplyLeaveRequest(int LeaveTypeId, DateOnly FromDate, DateOnly ToDate, bool IsHalfDay, HalfDaySession? HalfDaySession, string Reason);

public record DecisionRequest(bool Approve, string? Note);

/// <summary>Uniform failure body for the app: one human-readable message.</summary>
/// <summary><see cref="TwoFactorRequired"/>: the password was right; ask for the code and send the login again.</summary>
public record ApiError(string Error, bool TwoFactorRequired = false, string? Code = null);
