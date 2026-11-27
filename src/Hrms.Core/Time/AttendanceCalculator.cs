using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Core.Time;

/// <summary>Everything that decides one employee's day. Times are company-local.</summary>
public record DayInput(
    DateOnly Date,
    Shift? Shift,
    string? HolidayName,
    /// <summary>0, 0.5 or 1 day of approved leave.</summary>
    decimal LeaveDays,
    HalfDaySession? HalfDayLeaveSession,
    int? LeaveTypeId,
    IReadOnlyList<DateTime> Punches,
    DateTime NowLocal);

public record DayResult(
    AttendanceStatus Status,
    DateTime? FirstIn,
    DateTime? LastOut,
    int PunchCount,
    int WorkedMinutes,
    int LateMinutes,
    int EarlyLeaveMinutes,
    int OvertimeMinutes,
    decimal AbsentDays,
    decimal LeaveDays);

/// <summary>
/// Turns a day's punches into a status, worked time, lateness and overtime. Pure and
/// deterministic: the processor calls it again whenever anything about the day changes.
/// </summary>
public static class AttendanceCalculator
{
    /// <summary>Punches this long before the shift start still count for that day (early arrivals).</summary>
    public static readonly TimeSpan EarlyWindow = TimeSpan.FromHours(4);

    /// <summary>The span of local time whose punches belong to <paramref name="date"/>. Always 24 hours, so days never overlap.</summary>
    public static (DateTime From, DateTime To) PunchWindow(DateOnly date, Shift? shift)
    {
        if (shift is null)
        {
            var midnight = date.ToDateTime(TimeOnly.MinValue);
            return (midnight, midnight.AddDays(1));
        }
        var start = date.ToDateTime(shift.StartTime) - EarlyWindow;
        return (start, start.AddDays(1));
    }

    public static (DateTime Start, DateTime End) ShiftSpan(DateOnly date, Shift shift)
    {
        var start = date.ToDateTime(shift.StartTime);
        var end = date.ToDateTime(shift.EndTime);
        if (shift.CrossesMidnight) end = end.AddDays(1);
        return (start, end);
    }

    public static bool IsWeeklyOff(DateOnly date, Shift? shift) =>
        shift is not null && shift.WeeklyOffDays.Includes(date.DayOfWeek);

    public static DayResult Calculate(DayInput d)
    {
        var punches = d.Punches.OrderBy(p => p).ToList();
        DateTime? first = punches.Count > 0 ? punches[0] : null;
        DateTime? last = punches.Count > 1 ? punches[^1] : null;
        var worked = WorkedMinutes(first, last, d.Shift);
        var leave = Math.Clamp(d.LeaveDays, 0m, 1m);

        DayResult Result(AttendanceStatus s, decimal absent, int late = 0, int early = 0, int ot = 0) =>
            new(s, first, last, punches.Count, worked, late, early, ot, absent, leave);

        // Non-working days: nobody is absent; coming in anyway is all overtime.
        var nonWorking = d.HolidayName is not null || IsWeeklyOff(d.Date, d.Shift);
        if (nonWorking)
        {
            if (last is not null) return Result(AttendanceStatus.Present, 0, ot: worked);
            return Result(d.HolidayName is not null ? AttendanceStatus.Holiday : AttendanceStatus.WeeklyOff, 0);
        }

        if (leave >= 1m) return Result(AttendanceStatus.OnLeave, 0);

        // Without a shift there is no schedule to be late for: any attendance is a present day.
        if (d.Shift is null)
        {
            if (d.Date >= DateOnly.FromDateTime(d.NowLocal) && last is null) return Result(AttendanceStatus.InProgress, 0);
            if (first is null) return Result(leave > 0 ? AttendanceStatus.OnLeave : AttendanceStatus.Absent, 1 - leave);
            return Result(last is null ? AttendanceStatus.MissingPunch : AttendanceStatus.Present, 0);
        }

        var (start, end) = ShiftSpan(d.Date, d.Shift);
        var shiftOver = d.NowLocal >= end;

        if (first is null)
            return shiftOver
                ? Result(leave > 0 ? AttendanceStatus.OnLeave : AttendanceStatus.Absent, 1 - leave)
                : Result(AttendanceStatus.InProgress, 0);

        // Half-day leave moves the expected arrival or departure, so don't call that late or early.
        var late = d.HalfDayLeaveSession == HalfDaySession.FirstHalf ? 0 : Lateness(first.Value, start, d.Shift.LateGraceMinutes);

        if (last is null)
            // Checked in, never out. Present in person, but flagged until a regularisation fixes it.
            return Result(shiftOver ? AttendanceStatus.MissingPunch : AttendanceStatus.InProgress, 0, late);

        var early = d.HalfDayLeaveSession == HalfDaySession.SecondHalf ? 0 : Lateness(end, last.Value, d.Shift.EarlyLeaveGraceMinutes);

        if (leave > 0)
            return worked >= d.Shift.HalfDayMinutes
                ? Result(AttendanceStatus.Present, 0, late, early)
                : Result(AttendanceStatus.HalfDay, 1 - leave, late, early);

        var extra = worked - d.Shift.ScheduledMinutes;
        var ot = extra > d.Shift.OvertimeThresholdMinutes ? extra : 0;

        if (worked >= d.Shift.FullDayMinutes) return Result(AttendanceStatus.Present, 0, late, early, ot);
        // Still at work when the day is processed mid-shift: too early to judge the hours.
        if (!shiftOver) return Result(AttendanceStatus.InProgress, 0, late, early);
        if (worked >= d.Shift.HalfDayMinutes) return Result(AttendanceStatus.HalfDay, 0.5m, late, early);
        return Result(AttendanceStatus.Absent, 1, late, early);
    }

    private static int WorkedMinutes(DateTime? first, DateTime? last, Shift? shift)
    {
        if (first is null || last is null) return 0;
        var span = (int)(last.Value - first.Value).TotalMinutes;
        // The unpaid break only comes off a span long enough to hold a half day *and* the break;
        // a half day worked around a half-day leave usually skips the break altogether.
        if (shift is not null && span > shift.HalfDayMinutes + shift.BreakMinutes) span -= shift.BreakMinutes;
        return Math.Max(0, span);
    }

    /// <summary>Minutes <paramref name="actual"/> is past <paramref name="expected"/>, or 0 if within the grace.</summary>
    private static int Lateness(DateTime actual, DateTime expected, int graceMinutes)
    {
        var minutes = (int)(actual - expected).TotalMinutes;
        return minutes > graceMinutes ? minutes : 0;
    }
}
