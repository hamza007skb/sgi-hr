namespace Hrms.Core.Enums;

[Flags]
public enum WeekDays
{
    None = 0,
    Sunday = 1 << 0,
    Monday = 1 << 1,
    Tuesday = 1 << 2,
    Wednesday = 1 << 3,
    Thursday = 1 << 4,
    Friday = 1 << 5,
    Saturday = 1 << 6,
}

public static class WeekDaysExtensions
{
    public static WeekDays ToFlag(this DayOfWeek day) => (WeekDays)(1 << (int)day);
    public static bool Includes(this WeekDays days, DayOfWeek day) => (days & day.ToFlag()) != 0;
}

public enum PunchSource { Mobile = 1, Biometric = 2, Manual = 3, Regularization = 4, Web = 5, Import = 6 }

public enum PunchDirection { Unknown = 0, In = 1, Out = 2 }

/// <summary>How a biometric device's punches reach HRMS.</summary>
public enum DeviceConnection
{
    /// <summary>The device sends them (ZKTeco ADMS / "Cloud Server Setting").</summary>
    Push = 0,
    /// <summary>HRMS connects to the device (ZKTeco standalone protocol, TCP port 4370) and reads them.</summary>
    Pull = 1
}

/// <summary>What a processed attendance day shows. Pay effect is carried separately in AbsentDays and LeaveDays.</summary>
public enum AttendanceStatus
{
    Present = 1,
    HalfDay = 2,
    Absent = 3,
    OnLeave = 4,
    Holiday = 5,
    WeeklyOff = 6,
    /// <summary>Only one punch: the employee checked in but never out (or the reverse).</summary>
    MissingPunch = 7,
    /// <summary>Today, before the shift has ended: not yet decided.</summary>
    InProgress = 8,
}

public enum RequestStatus { Pending = 1, Approved = 2, Rejected = 3, Cancelled = 4 }

public enum LeaveAccrual
{
    /// <summary>The whole year's entitlement is available from the start of the year (pro-rated for joiners).</summary>
    Upfront = 1,
    /// <summary>One twelfth is credited each month.</summary>
    Monthly = 2,
    /// <summary>No fixed entitlement, e.g. unpaid leave.</summary>
    None = 3,
}

public enum HalfDaySession { FirstHalf = 1, SecondHalf = 2 }
