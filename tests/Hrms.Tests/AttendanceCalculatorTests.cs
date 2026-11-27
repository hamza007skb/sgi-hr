using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Time;

namespace Hrms.Tests;

public class AttendanceCalculatorTests
{
    // Monday 5 Oct 2026, 09:00–18:00, 60 min break, 15 min grace, full day 7 h, half day 4 h.
    private static readonly DateOnly Monday = new(2026, 10, 5);
    private static readonly Shift General = new() { Name = "General", StartTime = new(9, 0), EndTime = new(18, 0) };
    private static readonly DateTime NextWeek = new(2026, 10, 12, 12, 0, 0);

    private static DateTime At(int h, int m, DateOnly? date = null) => (date ?? Monday).ToDateTime(new TimeOnly(h, m));

    private static DayResult Day(params DateTime[] punches) => Calc(punches);

    private static DayResult Calc(DateTime[] punches, DateOnly? date = null, Shift? shift = null, string? holiday = null,
        decimal leave = 0, HalfDaySession? session = null, DateTime? now = null) =>
        AttendanceCalculator.Calculate(new DayInput(date ?? Monday, shift ?? General, holiday, leave, session, null, punches, now ?? NextWeek));

    [Fact]
    public void On_time_full_day_is_present_with_break_deducted()
    {
        var r = Day(At(8, 55), At(18, 5));
        Assert.Equal(AttendanceStatus.Present, r.Status);
        Assert.Equal(9 * 60 + 10 - 60, r.WorkedMinutes);
        Assert.Equal(0, r.LateMinutes);
        Assert.Equal(0m, r.AbsentDays);
    }

    [Fact]
    public void Within_grace_is_not_late_but_beyond_counts_from_shift_start()
    {
        Assert.Equal(0, Day(At(9, 15), At(18, 0)).LateMinutes);
        Assert.Equal(16, Day(At(9, 16), At(18, 0)).LateMinutes);
    }

    [Fact]
    public void Leaving_early_beyond_grace_is_recorded()
    {
        Assert.Equal(0, Day(At(9, 0), At(17, 45)).EarlyLeaveMinutes);
        Assert.Equal(30, Day(At(9, 0), At(17, 30)).EarlyLeaveMinutes);
    }

    [Fact]
    public void Short_days_become_half_days_then_absences()
    {
        var half = Day(At(9, 0), At(14, 30)); // 5.5 h on site, 4.5 h worked
        Assert.Equal(AttendanceStatus.HalfDay, half.Status);
        Assert.Equal(0.5m, half.AbsentDays);

        var tooShort = Day(At(9, 0), At(11, 0));
        Assert.Equal(AttendanceStatus.Absent, tooShort.Status);
        Assert.Equal(1m, tooShort.AbsentDays);
    }

    [Fact]
    public void Overtime_only_counts_past_the_threshold()
    {
        Assert.Equal(0, Day(At(9, 0), At(18, 25)).OvertimeMinutes);   // 25 min extra, threshold 30
        Assert.Equal(60, Day(At(9, 0), At(19, 0)).OvertimeMinutes);
    }

    [Fact]
    public void No_punches_after_the_shift_is_absent_but_during_it_is_in_progress()
    {
        Assert.Equal(AttendanceStatus.Absent, Day().Status);
        Assert.Equal(AttendanceStatus.InProgress, Calc([], now: At(11, 0)).Status);
        Assert.Equal(0m, Calc([], now: At(11, 0)).AbsentDays);
    }

    [Fact]
    public void A_single_punch_is_a_missing_punch_not_an_absence()
    {
        var r = Day(At(9, 40));
        Assert.Equal(AttendanceStatus.MissingPunch, r.Status);
        Assert.Equal(0m, r.AbsentDays);
        Assert.Equal(40, r.LateMinutes);
    }

    [Fact]
    public void Weekly_off_and_holiday_are_not_absences_and_work_on_them_is_overtime()
    {
        var saturday = Monday.AddDays(5);
        Assert.Equal(AttendanceStatus.WeeklyOff, Calc([], saturday).Status);
        Assert.Equal(AttendanceStatus.Holiday, Calc([], holiday: "Iqbal Day").Status);

        var worked = Calc([At(10, 0, saturday), At(14, 0, saturday)], saturday);
        Assert.Equal(AttendanceStatus.Present, worked.Status);
        Assert.Equal(240, worked.OvertimeMinutes);
    }

    [Fact]
    public void Full_day_leave_overrides_absence()
    {
        var r = Calc([], leave: 1);
        Assert.Equal(AttendanceStatus.OnLeave, r.Status);
        Assert.Equal(0m, r.AbsentDays);
        Assert.Equal(1m, r.LeaveDays);
    }

    [Fact]
    public void Half_day_leave_with_half_a_day_worked_is_fully_covered()
    {
        // Morning off, arrives 13:30: not late, because the first half was leave.
        var r = Calc([At(13, 30), At(18, 0)], leave: 0.5m, session: HalfDaySession.FirstHalf);
        Assert.Equal(AttendanceStatus.Present, r.Status);
        Assert.Equal(0, r.LateMinutes);
        Assert.Equal(0m, r.AbsentDays);
    }

    [Fact]
    public void Half_day_leave_and_no_show_is_half_absent()
    {
        var r = Calc([], leave: 0.5m, session: HalfDaySession.SecondHalf);
        Assert.Equal(0.5m, r.AbsentDays);
        Assert.Equal(0.5m, r.LeaveDays);
    }

    [Fact]
    public void Night_shift_punches_after_midnight_belong_to_the_start_date()
    {
        var night = new Shift { Name = "Night", StartTime = new(22, 0), EndTime = new(6, 0) };
        var (from, to) = AttendanceCalculator.PunchWindow(Monday, night);
        Assert.True(At(21, 50) >= from && At(21, 50) < to);
        var nextMorning = Monday.AddDays(1).ToDateTime(new TimeOnly(6, 10));
        Assert.True(nextMorning >= from && nextMorning < to);

        var r = Calc([At(21, 55), nextMorning], shift: night);
        Assert.Equal(AttendanceStatus.Present, r.Status);
        Assert.Equal(0, r.LateMinutes);
        Assert.Equal(8 * 60 + 15 - 60, r.WorkedMinutes);
    }

    [Fact]
    public void Punch_windows_of_consecutive_days_never_overlap()
    {
        var (_, mondayEnd) = AttendanceCalculator.PunchWindow(Monday, General);
        var (tuesdayStart, _) = AttendanceCalculator.PunchWindow(Monday.AddDays(1), General);
        Assert.Equal(mondayEnd, tuesdayStart);
    }
}

public class LeaveCalculatorTests
{
    private static readonly LeaveType Upfront = new() { Name = "Casual", AnnualDays = 10, Accrual = LeaveAccrual.Upfront };
    private static readonly LeaveType Monthly = new() { Name = "Annual", AnnualDays = 14, Accrual = LeaveAccrual.Monthly };

    [Fact]
    public void Upfront_gives_the_full_year_to_existing_staff() =>
        Assert.Equal(10m, LeaveCalculator.Entitlement(Upfront, new DateOnly(2020, 5, 1), 2026, new DateOnly(2026, 1, 2)));

    [Fact]
    public void Upfront_is_prorated_for_joiners_counting_the_joining_month() =>
        // Joined in October: Oct, Nov, Dec = 3/12 of 10 = 2.5
        Assert.Equal(2.5m, LeaveCalculator.Entitlement(Upfront, new DateOnly(2026, 10, 20), 2026, new DateOnly(2026, 10, 21)));

    [Fact]
    public void Monthly_accrues_up_to_the_current_month_rounded_down_to_half_days() =>
        // Jan..Oct = 10 months × 14/12 = 11.67 → 11.5
        Assert.Equal(11.5m, LeaveCalculator.Entitlement(Monthly, new DateOnly(2020, 1, 1), 2026, new DateOnly(2026, 10, 13)));

    [Fact]
    public void Minimum_service_delays_eligibility()
    {
        var afterProbation = new LeaveType { AnnualDays = 12, Accrual = LeaveAccrual.Monthly, MinServiceMonths = 3 };
        // Joined 15 Aug 2026 → eligible 15 Nov; by 13 Oct nothing has accrued.
        Assert.Equal(0m, LeaveCalculator.Entitlement(afterProbation, new DateOnly(2026, 8, 15), 2026, new DateOnly(2026, 10, 13)));
    }

    [Fact]
    public void Offs_and_holidays_are_free_unless_the_type_counts_them()
    {
        // Fri 9 Oct → Mon 12 Oct 2026, with Sat/Sun off.
        static bool weekend(DateOnly d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        Assert.Equal(2m, LeaveCalculator.ChargeableDays(new(2026, 10, 9), new(2026, 10, 12), false, false, weekend));
        Assert.Equal(4m, LeaveCalculator.ChargeableDays(new(2026, 10, 9), new(2026, 10, 12), false, true, weekend));
        Assert.Equal(0.5m, LeaveCalculator.ChargeableDays(new(2026, 10, 9), new(2026, 10, 9), true, false, weekend));
    }

    [Fact]
    public void Geofence_distance_is_accurate()
    {
        // Two points 0.001° of latitude apart are ~111 m apart anywhere on Earth.
        var d = Geo.DistanceMeters(31.5204, 74.3587, 31.5214, 74.3587);
        Assert.InRange(d, 110, 112);
    }
}
