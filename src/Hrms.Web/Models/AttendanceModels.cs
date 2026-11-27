using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Web.Models;

public class DailyAttendanceViewModel
{
    public DateOnly Date { get; init; }
    public bool IsToday { get; init; }
    public int? BranchId { get; init; }
    public int? DepartmentId { get; init; }
    public string? Status { get; init; }
    public List<(Employee Employee, AttendanceDay? Day)> Rows { get; init; } = [];
    public Dictionary<string, int> Counts { get; init; } = [];
}

public class MonthRegisterViewModel
{
    public int Year { get; init; }
    public int Month { get; init; }
    public int? BranchId { get; init; }
    public int? DepartmentId { get; init; }
    public DateOnly First => new(Year, Month, 1);
    public int DaysInMonth => DateTime.DaysInMonth(Year, Month);
    public List<Employee> Employees { get; init; } = [];
    public Dictionary<(int EmployeeId, DateOnly Date), AttendanceDay> Days { get; init; } = [];
}

public class EmployeeMonthViewModel
{
    public Employee Employee { get; init; } = null!;
    public int Year { get; init; }
    public int Month { get; init; }
    public DateOnly First => new(Year, Month, 1);
    public List<AttendanceDay> Days { get; init; } = [];
    public List<AttendancePunch> Punches { get; init; } = [];
    public Func<DateTime, DateTime> ToLocal { get; init; } = t => t;
    public bool SelfService { get; init; }
}

public static class AttendanceUi
{
    public static (string Code, string Css, string Label) Badge(AttendanceDay? d) => d?.Status switch
    {
        null => ("", "att-none", "Not processed"),
        AttendanceStatus.Present when d.IsLate => ("P", "att-late", $"Present, {d.LateMinutes} min late"),
        AttendanceStatus.Present => ("P", "att-present", "Present"),
        AttendanceStatus.HalfDay => ("½", "att-half", "Half day"),
        AttendanceStatus.Absent => ("A", "att-absent", "Absent"),
        AttendanceStatus.OnLeave => ("L", "att-leave", d.LeaveDays < 1 ? "Half-day leave" : $"On leave{(d.LeaveType is null ? "" : $" ({d.LeaveType.Name})")}"),
        AttendanceStatus.Holiday => ("H", "att-holiday", d.HolidayName ?? "Holiday"),
        AttendanceStatus.WeeklyOff => ("W", "att-off", "Weekly off"),
        AttendanceStatus.MissingPunch => ("M", "att-missing", "Missing punch"),
        AttendanceStatus.InProgress when d.PunchCount > 0 && d.PunchCount % 2 == 0 => ("•", "att-off", "Checked out for now"),
        AttendanceStatus.InProgress when d.PunchCount > 0 => ("•", d.IsLate ? "att-late" : "att-progress", d.IsLate ? $"At work, {d.LateMinutes} min late" : "At work"),
        AttendanceStatus.InProgress => ("–", "att-none", "Not in yet"),
        _ => ("?", "att-none", d.Status.ToString())
    };

    public static string Hours(int minutes) => minutes <= 0 ? "—" : $"{minutes / 60}:{minutes % 60:D2}";
    public static string Time(DateTime? t) => t?.ToString("HH:mm") ?? "—";
}
