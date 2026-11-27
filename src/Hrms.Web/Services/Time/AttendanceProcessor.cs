using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Time;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Time;

/// <summary>
/// Rebuilds <see cref="AttendanceDay"/> rows from the source facts: punches, shifts, holidays and
/// approved leave. Idempotent — run it again after any change and the days come out right, which
/// is why every punch, leave decision and regularisation simply reprocesses the affected dates.
/// Works within the current tenant of the context it is given.
/// </summary>
public class AttendanceProcessor(HrmsDbContext db, TimeProvider time)
{
    public async Task ProcessAsync(DateOnly from, DateOnly to, IReadOnlyCollection<int>? employeeIds = null, CancellationToken ct = default)
    {
        var companyId = db.CurrentCompanyId ?? throw new InvalidOperationException("Attendance is processed within a company.");
        var company = await db.Companies.SingleAsync(c => c.Id == companyId, ct);
        var clock = new CompanyClock(company, time);
        var today = clock.Today;
        if (to > today) to = today;
        if (to < from) return;

        var employeeQuery = db.Employees.Where(e => e.DateOfJoining <= to && (e.DateOfLeaving == null || e.DateOfLeaving >= from));
        if (employeeIds is not null) employeeQuery = employeeQuery.Where(e => employeeIds.Contains(e.Id));
        var employees = await employeeQuery
            .Select(e => new { e.Id, e.ShiftId, e.BranchId, e.DateOfJoining, e.DateOfLeaving }).ToListAsync(ct);
        if (employees.Count == 0) return;
        var ids = employees.Select(e => e.Id).ToList();

        var shifts = await db.Shifts.ToDictionaryAsync(s => s.Id, ct);
        var defaultShift = shifts.Values.FirstOrDefault(s => s.IsDefault && s.IsActive);

        var holidays = await db.Holidays.Where(h => h.Date >= from && h.Date <= to).ToListAsync(ct);

        var leaves = await db.LeaveRequests
            .Where(l => ids.Contains(l.EmployeeId) && l.Status == RequestStatus.Approved && l.FromDate <= to && l.ToDate >= from)
            .Include(l => l.LeaveType).ToListAsync(ct);

        // Punch windows reach a few hours either side of the calendar day, so widen the fetch.
        var fromUtc = clock.ToUtc(from.ToDateTime(TimeOnly.MinValue).AddDays(-1));
        var toUtc = clock.ToUtc(to.ToDateTime(TimeOnly.MinValue).AddDays(2));
        var punches = (await db.AttendancePunches
                .Where(p => ids.Contains(p.EmployeeId) && p.PunchTimeUtc >= fromUtc && p.PunchTimeUtc < toUtc)
                .Select(p => new { p.EmployeeId, p.PunchTimeUtc }).ToListAsync(ct))
            .GroupBy(p => p.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Select(p => clock.ToLocal(p.PunchTimeUtc)).OrderBy(t => t).ToList());

        var existing = await db.AttendanceDays.Where(d => ids.Contains(d.EmployeeId) && d.Date >= from && d.Date <= to)
            .ToDictionaryAsync(d => (d.EmployeeId, d.Date), ct);

        var nowLocal = clock.NowLocal;
        var nowUtc = time.GetUtcNow().UtcDateTime;
        foreach (var e in employees)
        {
            var shift = e.ShiftId is { } sid && shifts.TryGetValue(sid, out var s) ? s : defaultShift;
            var own = punches.GetValueOrDefault(e.Id) ?? [];
            var first = e.DateOfJoining > from ? e.DateOfJoining : from;
            var last = e.DateOfLeaving is { } left && left < to ? left : to;

            for (var date = from; date <= to; date = date.AddDays(1))
            {
                existing.TryGetValue((e.Id, date), out var row);
                if (date < first || date > last)
                {
                    if (row is not null) db.AttendanceDays.Remove(row); // outside employment, e.g. joining date moved
                    continue;
                }

                var holiday = holidays.FirstOrDefault(h => h.Date == date && (h.BranchId == null || h.BranchId == e.BranchId));
                var leave = leaves.FirstOrDefault(l => l.EmployeeId == e.Id && l.FromDate <= date && l.ToDate >= date);
                var leaveDays = leave is null ? 0 : leave.IsHalfDay ? 0.5m : 1m;
                // A leave type that skips offs and holidays must not mark them as leave either.
                if (leave is not null && leave.LeaveType is { CountsNonWorkingDays: false }
                    && (holiday is not null || AttendanceCalculator.IsWeeklyOff(date, shift)))
                    (leave, leaveDays) = (null, 0);

                var (winFrom, winTo) = AttendanceCalculator.PunchWindow(date, shift);
                var dayPunches = own.Where(t => t >= winFrom && t < winTo).ToList();

                var result = AttendanceCalculator.Calculate(new DayInput(date, shift, holiday?.Name, leaveDays,
                    leave?.IsHalfDay == true ? leave.HalfDaySession : null, leave?.LeaveTypeId, dayPunches, nowLocal));

                if (row is null)
                {
                    row = new AttendanceDay { EmployeeId = e.Id, Date = date };
                    db.AttendanceDays.Add(row);
                }
                row.ShiftId = shift?.Id;
                row.Status = result.Status;
                row.FirstIn = result.FirstIn;
                row.LastOut = result.LastOut;
                row.PunchCount = result.PunchCount;
                row.WorkedMinutes = result.WorkedMinutes;
                row.LateMinutes = result.LateMinutes;
                row.EarlyLeaveMinutes = result.EarlyLeaveMinutes;
                row.OvertimeMinutes = result.OvertimeMinutes;
                row.AbsentDays = result.AbsentDays;
                row.LeaveDays = result.LeaveDays;
                row.LeaveTypeId = leaveDays > 0 ? leave?.LeaveTypeId : null;
                row.HolidayName = holiday?.Name;
                row.ProcessedAtUtc = nowUtc;
            }
        }
        await db.SaveChangesAsync(ct);
    }
}
