using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Time;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Time;

public record NewPunch(int EmployeeId, DateTime PunchTimeUtc, PunchSource Source, PunchDirection Direction = PunchDirection.Unknown,
    int? DeviceId = null, string? Note = null, string? RecordedBy = null);

/// <summary>One record from a biometric device: its user number and the time on its clock (company local time).</summary>
public record DevicePunch(string UserId, DateTime LocalTime, PunchDirection Direction, string? UserName = null);

/// <summary>All punches enter through here, so de-duplication and reprocessing happen the same way for every source.</summary>
public class PunchService(HrmsDbContext db, AttendanceProcessor processor, TimeProvider time)
{
    /// <summary>GPS fixes worse than this are refused: a 500 m blur can't prove someone is inside a 150 m fence.</summary>
    public const double MaxAccuracyMeters = 100;
    /// <summary>A second tap within this window returns the first punch instead of recording another.</summary>
    public static readonly TimeSpan DoubleTapWindow = TimeSpan.FromMinutes(1);

    /// <summary>Check-in/out from the mobile app or the web self-service page. Location is verified here, never trusted from the client's verdict.</summary>
    public async Task<PunchResponse> LocationPunchAsync(int employeeId, PunchRequest request, PunchSource source, CancellationToken ct = default)
    {
        var employee = await db.Employees.Include(e => e.Branch).FirstOrDefaultAsync(e => e.Id == employeeId, ct);
        if (employee is null) return Refuse("Your employee record was not found.");
        var clock = await ClockAsync(ct);

        if (!employee.IsCurrent) return Refuse("Former employees cannot mark attendance.");
        if (!employee.AllowMobileAttendance) return Refuse("Mobile attendance is not enabled for you. Use the biometric device.");
        if (request.IsMockLocation) return Refuse("A mock-location app is active on this phone. Turn it off and try again.");
        if (request.AccuracyMeters is > MaxAccuracyMeters)
            return Refuse($"Location is too imprecise (±{request.AccuracyMeters:0} m). Move to open sky or turn on high-accuracy location.");

        double? distance = null;
        bool? within = null;
        var branch = employee.Branch;
        if (branch is { HasGeofence: true })
        {
            distance = Geo.DistanceMeters(request.Latitude, request.Longitude, branch.Latitude!.Value, branch.Longitude!.Value);
            within = distance <= branch.GeofenceRadiusMeters;
        }
        if (within != true && !employee.AllowRemoteCheckIn)
            return branch is { HasGeofence: true }
                ? Refuse($"You are {(distance >= 1000 ? $"{distance / 1000:0.#} km" : $"{distance:0} m")} from {branch.Name}. Check-in is allowed within {branch.GeofenceRadiusMeters} m.", distance)
                : Refuse("Your branch has no geofence set up yet. Ask HR to set its location.");

        var nowUtc = time.GetUtcNow().UtcDateTime;
        var recent = await db.AttendancePunches.Where(p => p.EmployeeId == employeeId && p.PunchTimeUtc > nowUtc - DoubleTapWindow)
            .OrderByDescending(p => p.PunchTimeUtc).FirstOrDefaultAsync(ct);
        if (recent is not null)
            return new PunchResponse(true, "Already recorded a moment ago.", recent.Direction, clock.ToLocal(recent.PunchTimeUtc), distance, await TodayAsync(employeeId, ct));

        var direction = await NextDirectionAsync(employeeId, clock, ct);
        db.AttendancePunches.Add(new AttendancePunch
        {
            EmployeeId = employeeId, PunchTimeUtc = nowUtc, Source = source, Direction = direction,
            Latitude = request.Latitude, Longitude = request.Longitude, AccuracyMeters = request.AccuracyMeters,
            DistanceMeters = distance, WithinGeofence = within,
            Note = within switch
            {
                true => null,
                false => "Outside geofence (remote check-in allowed)",
                null => "Remote check-in (branch has no geofence)"
            }
        });
        await db.SaveChangesAsync(ct);
        await ProcessAroundAsync(employeeId, clock.ToLocal(nowUtc), ct);

        var local = clock.ToLocal(nowUtc);
        var verb = direction == PunchDirection.In ? "Checked in" : "Checked out";
        return new PunchResponse(true, $"{verb} at {local:HH:mm}.", direction, local, distance, await TodayAsync(employeeId, ct));

        static PunchResponse Refuse(string message, double? distance = null) => new(false, message, PunchDirection.Unknown, null, distance, null);
    }

    /// <summary>
    /// A device's records, however they arrived (pushed or read from it): punches for employees whose
    /// biometric ID matches the user number, the rest kept until someone gets that number.
    /// </summary>
    public async Task<(int Added, int Kept)> RecordDevicePunchesAsync(BiometricDevice device, IReadOnlyCollection<DevicePunch> records, CancellationToken ct = default)
    {
        if (records.Count == 0) return (0, 0);
        var clock = await ClockAsync(ct);
        // Everyone, whatever the caller may see: a punch belongs to whoever has the number.
        var byPin = (await db.AllEmployees.Where(e => e.BiometricId != null).Select(e => new { e.Id, e.BiometricId }).ToListAsync(ct))
            .GroupBy(e => e.BiometricId!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        var matched = new List<NewPunch>();
        var unmatched = new List<(string, DateTime, PunchDirection, string?)>();
        foreach (var r in records)
        {
            var utc = clock.ToUtc(r.LocalTime);
            if (byPin.TryGetValue(r.UserId, out var employeeId))
                matched.Add(new NewPunch(employeeId, utc, PunchSource.Biometric, r.Direction, device.Id, RecordedBy: device.Name));
            else
                unmatched.Add((r.UserId, utc, r.Direction, r.UserName));
        }
        var added = await AddAsync(matched, ct);
        var kept = await HoldUnmatchedAsync(device.Id, unmatched, ct);
        return (added, kept);
    }

    /// <summary>
    /// Keeps device punches for user numbers no employee has yet, skipping ones already kept (devices
    /// resend). Returns how many were new.
    /// </summary>
    public async Task<int> HoldUnmatchedAsync(int deviceId, IReadOnlyCollection<(string UserId, DateTime Utc, PunchDirection Direction, string? Name)> punches, CancellationToken ct = default)
    {
        if (punches.Count == 0) return 0;
        var users = punches.Select(p => p.UserId).Distinct().ToList();
        var (from, to) = (punches.Min(p => p.Utc), punches.Max(p => p.Utc));
        var known = (await db.UnmatchedPunches.Where(x => users.Contains(x.DeviceUserId) && x.PunchTimeUtc >= from && x.PunchTimeUtc <= to)
                .Select(x => new { x.DeviceUserId, x.PunchTimeUtc }).ToListAsync(ct))
            .Select(x => (x.DeviceUserId.ToUpperInvariant(), x.PunchTimeUtc)).ToHashSet();
        var now = time.GetUtcNow().UtcDateTime;
        var added = 0;
        foreach (var p in punches)
        {
            var utc = DateTime.SpecifyKind(TruncateToSecond(p.Utc), DateTimeKind.Utc);
            if (!known.Add((p.UserId.ToUpperInvariant(), utc))) continue;
            db.UnmatchedPunches.Add(new UnmatchedPunch
            {
                DeviceId = deviceId, DeviceUserId = p.UserId, DeviceUserName = string.IsNullOrWhiteSpace(p.Name) ? null : p.Name.Trim()[..Math.Min(p.Name.Trim().Length, 100)],
                PunchTimeUtc = utc, Direction = p.Direction, ReceivedAtUtc = now
            });
            added++;
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>
    /// Turns the punches kept for the employee's biometric ID into their punches, once the ID is set.
    /// Returns how many were new.
    /// </summary>
    public async Task<int> ClaimUnmatchedAsync(Employee employee, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(employee.BiometricId)) return 0;
        var pin = employee.BiometricId.Trim();
        var kept = await db.UnmatchedPunches.Include(x => x.Device).Where(x => x.DeviceUserId == pin).ToListAsync(ct);
        if (kept.Count == 0) return 0;
        var added = await AddAsync(kept.Select(x => new NewPunch(employee.Id, x.PunchTimeUtc, PunchSource.Biometric, x.Direction, x.DeviceId, RecordedBy: x.Device?.Name)).ToList(), ct);
        db.UnmatchedPunches.RemoveRange(kept);
        await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>Claims kept punches for every employee whose biometric ID now matches, e.g. after an import.</summary>
    public async Task<int> ClaimAllUnmatchedAsync(CancellationToken ct = default)
    {
        var pins = await db.UnmatchedPunches.Select(x => x.DeviceUserId).Distinct().ToListAsync(ct);
        if (pins.Count == 0) return 0;
        var claimed = 0;
        foreach (var e in await db.AllEmployees.Where(e => e.BiometricId != null && pins.Contains(e.BiometricId)).ToListAsync(ct))
            claimed += await ClaimUnmatchedAsync(e, ct);
        return claimed;
    }

    /// <summary>Biometric, import, manual and regularisation punches. Returns how many were new.</summary>
    public async Task<int> AddAsync(IReadOnlyCollection<NewPunch> punches, CancellationToken ct = default)
    {
        if (punches.Count == 0) return 0;
        var clock = await ClockAsync(ct);
        var ids = punches.Select(p => p.EmployeeId).Distinct().ToList();
        var minUtc = punches.Min(p => p.PunchTimeUtc);
        var maxUtc = punches.Max(p => p.PunchTimeUtc);
        var known = (await db.AttendancePunches
                .Where(p => ids.Contains(p.EmployeeId) && p.PunchTimeUtc >= minUtc && p.PunchTimeUtc <= maxUtc)
                .Select(p => new { p.EmployeeId, p.PunchTimeUtc, p.Source }).ToListAsync(ct))
            .Select(p => (p.EmployeeId, p.PunchTimeUtc, p.Source)).ToHashSet();

        var added = 0;
        foreach (var p in punches)
        {
            var utc = DateTime.SpecifyKind(TruncateToSecond(p.PunchTimeUtc), DateTimeKind.Utc);
            if (!known.Add((p.EmployeeId, utc, p.Source))) continue; // resent by the device, or already imported
            db.AttendancePunches.Add(new AttendancePunch
            {
                EmployeeId = p.EmployeeId, PunchTimeUtc = utc, Source = p.Source, Direction = p.Direction,
                DeviceId = p.DeviceId, Note = p.Note, RecordedBy = p.RecordedBy
            });
            added++;
        }
        if (added == 0) return 0;
        await db.SaveChangesAsync(ct);

        foreach (var group in punches.GroupBy(p => p.EmployeeId))
        {
            var dates = group.Select(p => DateOnly.FromDateTime(clock.ToLocal(p.PunchTimeUtc))).ToList();
            // A day's punch window starts hours before midnight for early shifts, so take the day either side too.
            await processor.ProcessAsync(dates.Min().AddDays(-1), dates.Max().AddDays(1), [group.Key], ct);
        }
        return added;
    }

    public async Task<TodayAttendanceResponse> TodayAsync(int employeeId, CancellationToken ct = default)
    {
        var clock = await ClockAsync(ct);
        var employee = await db.Employees.Include(e => e.Branch).Include(e => e.Shift).SingleAsync(e => e.Id == employeeId, ct);
        var shift = employee.Shift ?? await db.Shifts.FirstOrDefaultAsync(s => s.IsDefault && s.IsActive, ct);
        var today = clock.Today;

        var (from, to) = AttendanceCalculator.PunchWindow(today, shift);
        var (fromUtc, toUtc) = (clock.ToUtc(from), clock.ToUtc(to));
        var punches = await db.AttendancePunches.Where(p => p.EmployeeId == employeeId && p.PunchTimeUtc >= fromUtc && p.PunchTimeUtc < toUtc)
            .OrderBy(p => p.PunchTimeUtc).ToListAsync(ct);
        var day = await db.AttendanceDays.Include(d => d.LeaveType).FirstOrDefaultAsync(d => d.EmployeeId == employeeId && d.Date == today, ct);

        string? reason = !employee.IsCurrent ? "Former employees cannot mark attendance."
            : !employee.AllowMobileAttendance ? "Mobile attendance is not enabled for you."
            : employee.Branch is not { HasGeofence: true } && !employee.AllowRemoteCheckIn ? "Your branch has no geofence set up yet."
            : null;
        var branch = employee.Branch;
        return new TodayAttendanceResponse(today, shift?.Name, shift?.StartTime, shift?.EndTime, reason is null, reason,
            employee.AllowRemoteCheckIn,
            punches.Count % 2 == 0 ? PunchDirection.In : PunchDirection.Out,
            branch is { HasGeofence: true } ? new GeofenceDto(branch.Name, branch.Latitude!.Value, branch.Longitude!.Value, branch.GeofenceRadiusMeters) : null,
            punches.Select((p, i) => new PunchDto(clock.ToLocal(p.PunchTimeUtc), ShownDirection(p.Direction, i), p.Source, p.WithinGeofence)).ToList(),
            day is null ? null : ToDto(day));
    }

    /// <summary>
    /// A punch with no in/out of its own (attendance machines whose users don't press the In/Out
    /// keys) takes it from its place in the day: first in, second out, and so on, the same rule the
    /// check-in button follows. Without this the app showed an evening machine punch as "In".
    /// </summary>
    public static PunchDirection ShownDirection(PunchDirection recorded, int indexInDay) =>
        recorded != PunchDirection.Unknown ? recorded : indexInDay % 2 == 0 ? PunchDirection.In : PunchDirection.Out;

    public static AttendanceDayDto ToDto(AttendanceDay d) => new(d.Date, d.Status, d.FirstIn, d.LastOut, d.WorkedMinutes,
        d.LateMinutes, d.EarlyLeaveMinutes, d.OvertimeMinutes, d.LeaveDays, d.LeaveType?.Name, d.HolidayName, d.PunchCount);

    /// <summary>Alternates in/out within the day's punch window, so the first punch of a day is always a check-in.</summary>
    private async Task<PunchDirection> NextDirectionAsync(int employeeId, CompanyClock clock, CancellationToken ct)
    {
        var shift = await db.Employees.Where(e => e.Id == employeeId).Select(e => e.Shift).FirstOrDefaultAsync(ct)
                    ?? await db.Shifts.FirstOrDefaultAsync(s => s.IsDefault && s.IsActive, ct);
        var (from, to) = AttendanceCalculator.PunchWindow(clock.Today, shift);
        // Before the window opens (e.g. 04:00 for a 09:00 shift) we're still in yesterday's window.
        if (clock.NowLocal < from) (from, to) = AttendanceCalculator.PunchWindow(clock.Today.AddDays(-1), shift);
        var (fromUtc, toUtc) = (clock.ToUtc(from), clock.ToUtc(to));
        var count = await db.AttendancePunches.CountAsync(p => p.EmployeeId == employeeId && p.PunchTimeUtc >= fromUtc && p.PunchTimeUtc < toUtc, ct);
        return count % 2 == 0 ? PunchDirection.In : PunchDirection.Out;
    }

    private Task ProcessAroundAsync(int employeeId, DateTime local, CancellationToken ct)
    {
        var date = DateOnly.FromDateTime(local);
        return processor.ProcessAsync(date.AddDays(-1), date, [employeeId], ct);
    }

    private async Task<CompanyClock> ClockAsync(CancellationToken ct)
    {
        var companyId = db.CurrentCompanyId ?? throw new InvalidOperationException("Punches are recorded within a company.");
        return new CompanyClock(await db.Companies.SingleAsync(c => c.Id == companyId, ct), time);
    }

    private static DateTime TruncateToSecond(DateTime t) => new(t.Ticks - t.Ticks % TimeSpan.TicksPerSecond, t.Kind);
}
