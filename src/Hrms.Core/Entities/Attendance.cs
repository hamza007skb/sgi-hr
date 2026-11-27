using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

public class Shift : TenantEntity
{
    public string Name { get; set; } = "";
    public TimeOnly StartTime { get; set; } = new(9, 0);
    public TimeOnly EndTime { get; set; } = new(18, 0);
    /// <summary>Unpaid break deducted from time on site.</summary>
    public int BreakMinutes { get; set; } = 60;
    /// <summary>Arriving within this many minutes of the start is not late.</summary>
    public int LateGraceMinutes { get; set; } = 15;
    /// <summary>Leaving within this many minutes of the end is not early.</summary>
    public int EarlyLeaveGraceMinutes { get; set; } = 15;
    /// <summary>Worked time needed for a full day; below this but above <see cref="HalfDayMinutes"/> is a half day.</summary>
    public int FullDayMinutes { get; set; } = 7 * 60;
    public int HalfDayMinutes { get; set; } = 4 * 60;
    /// <summary>Overtime counts only once the extra time exceeds this.</summary>
    public int OvertimeThresholdMinutes { get; set; } = 30;
    public WeekDays WeeklyOffDays { get; set; } = WeekDays.Saturday | WeekDays.Sunday;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>A shift whose end is at or before its start runs past midnight.</summary>
    public bool CrossesMidnight => EndTime <= StartTime;

    public int ScheduledMinutes
    {
        get
        {
            var span = EndTime.ToTimeSpan() - StartTime.ToTimeSpan();
            if (span <= TimeSpan.Zero) span += TimeSpan.FromDays(1);
            return (int)span.TotalMinutes - BreakMinutes;
        }
    }
}

/// <summary>A public or company holiday. Null branch means every branch.</summary>
public class Holiday : TenantEntity
{
    public DateOnly Date { get; set; }
    public string Name { get; set; } = "";
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
}

/// <summary>A fingerprint/face terminal pushing punches over the ZKTeco ADMS ("iclock") protocol.</summary>
public class BiometricDevice : TenantEntity
{
    public string Name { get; set; } = "";
    /// <summary>The device's serial number; it identifies itself with this on every request. Unique across the platform.</summary>
    public string SerialNumber { get; set; } = "";
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? LastSeenUtc { get; set; }
    public DateTime? LastPunchUtc { get; set; }
    public string? FirmwareInfo { get; set; }
    /// <summary>
    /// The ADMS protocol has no real authentication: anyone who knows a serial number can post
    /// punches for it. When set, data from any other source address is refused.
    /// </summary>
    public string? AllowedIpAddress { get; set; }
    public string? LastSeenIp { get; set; }

    public DeviceConnection Connection { get; set; } = DeviceConnection.Push;
    /// <summary>Where HRMS reaches a <see cref="DeviceConnection.Pull"/> device.</summary>
    public string? IpAddress { get; set; }
    public int Port { get; set; } = 4370;
    /// <summary>The device's comm key (Comm. → PC Connection); 0 when none is set.</summary>
    public int CommKey { get; set; }
    /// <summary>Records older than this are left on the device, so history from before HRMS doesn't flood in.</summary>
    public DateOnly? PullFrom { get; set; }
    /// <summary>The newest record already read; later reads start a day before it.</summary>
    public DateTime? LastPulledPunchUtc { get; set; }
    /// <summary>Why the last read failed, cleared by the next one that works.</summary>
    public string? LastError { get; set; }
    public DateTime? LastErrorUtc { get; set; }
}

/// <summary>
/// A punch a device sent for a user number no employee has yet. Kept, rather than dropped, so it
/// becomes a real punch once someone's biometric ID is set to that number.
/// </summary>
public class UnmatchedPunch : TenantEntity
{
    public int DeviceId { get; set; }
    public BiometricDevice? Device { get; set; }
    /// <summary>The user number on the device (its "PIN").</summary>
    public string DeviceUserId { get; set; } = "";
    /// <summary>The name enrolled on the device, when it could be read: a hint for linking.</summary>
    public string? DeviceUserName { get; set; }
    public DateTime PunchTimeUtc { get; set; }
    public PunchDirection Direction { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
}

/// <summary>One raw clock event. Never edited: corrections arrive as new punches with their own source.</summary>
public class AttendancePunch : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateTime PunchTimeUtc { get; set; }
    public PunchSource Source { get; set; }
    public PunchDirection Direction { get; set; }

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? AccuracyMeters { get; set; }
    /// <summary>Distance from the branch centre when the punch was taken.</summary>
    public double? DistanceMeters { get; set; }
    public bool? WithinGeofence { get; set; }

    public int? DeviceId { get; set; }
    public BiometricDevice? Device { get; set; }
    public string? Note { get; set; }
    public string? RecordedBy { get; set; }
}

/// <summary>
/// The result of processing one employee's day: shift, punches, leave and holidays combined.
/// Rebuilt from punches whenever anything affecting the day changes; never edited by hand.
/// </summary>
public class AttendanceDay : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }

    public AttendanceStatus Status { get; set; }
    /// <summary>Local (company time zone) first and last punch.</summary>
    public DateTime? FirstIn { get; set; }
    public DateTime? LastOut { get; set; }
    public int PunchCount { get; set; }
    public int WorkedMinutes { get; set; }
    public int LateMinutes { get; set; }
    public int EarlyLeaveMinutes { get; set; }
    public int OvertimeMinutes { get; set; }

    /// <summary>0, 0.5 or 1. What payroll deducts as unpaid absence.</summary>
    public decimal AbsentDays { get; set; }
    /// <summary>0, 0.5 or 1 of approved leave on this day.</summary>
    public decimal LeaveDays { get; set; }
    public int? LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public string? HolidayName { get; set; }
    public DateTime ProcessedAtUtc { get; set; }

    public bool IsLate => LateMinutes > 0;
    public bool IsEarlyLeave => EarlyLeaveMinutes > 0;
}

/// <summary>An employee asking for a day's punches to be corrected, e.g. a forgotten check-out.</summary>
public class AttendanceRegularization : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly? CheckIn { get; set; }
    public TimeOnly? CheckOut { get; set; }
    public string Reason { get; set; } = "";
    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public string? DecisionNote { get; set; }
}
