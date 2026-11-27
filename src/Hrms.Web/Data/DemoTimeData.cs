using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Time;
using Hrms.Web.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Data;

/// <summary>Development-only: six weeks of punches, holidays, a device and some leave for the Acme demo company.</summary>
public static class DemoTimeData
{
    public static async Task<bool> SeedAsync(HrmsDbContext db, TimeProvider time)
    {
        if (await db.AttendancePunches.AnyAsync()) return false;

        var company = await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId);
        var clock = new CompanyClock(company, time);
        var today = clock.Today;
        var shift = await db.Shifts.SingleAsync(s => s.IsDefault);
        var headOffice = await db.Branches.SingleAsync(b => b.IsHeadOffice);
        var branches = await db.Branches.ToDictionaryAsync(b => b.Id);

        foreach (var year in new[] { today.Year, today.Year + 1 })
            db.Holidays.AddRange(
                new Holiday { Date = new DateOnly(year, 2, 5), Name = "Kashmir Solidarity Day" },
                new Holiday { Date = new DateOnly(year, 3, 23), Name = "Pakistan Day" },
                new Holiday { Date = new DateOnly(year, 5, 1), Name = "Labour Day" },
                new Holiday { Date = new DateOnly(year, 8, 14), Name = "Independence Day" },
                new Holiday { Date = new DateOnly(year, 11, 9), Name = "Iqbal Day" },
                new Holiday { Date = new DateOnly(year, 12, 25), Name = "Quaid-e-Azam Day" });
        // A branch-only holiday, to show they exist.
        db.Holidays.Add(new Holiday { Date = today.AddDays(-9), Name = "Local holiday (Karachi)", BranchId = branches.Values.First(b => b.City == "Karachi").Id });

        var device = new BiometricDevice { Name = "Head Office main door", SerialNumber = "DEMO-ZK-0001", BranchId = headOffice.Id, FirmwareInfo = "ZKTeco SpeedFace (demo)" };
        db.BiometricDevices.Add(device);
        await db.SaveChangesAsync();

        var employees = await db.Employees.Where(e => e.Status != EmployeeStatus.Separated).ToListAsync();
        var leaveTypes = await db.LeaveTypes.ToDictionaryAsync(t => t.Code);
        var holidays = await db.Holidays.ToListAsync();
        var rng = new Random(7);
        var from = today.AddDays(-45);

        // Leave first, so punches skip those days.
        var leaves = new List<LeaveRequest>();
        foreach (var e in employees.Where((_, i) => i % 4 == 1).Take(7))
        {
            var start = from.AddDays(rng.Next(5, 35));
            while (AttendanceCalculator.IsWeeklyOff(start, shift)) start = start.AddDays(1);
            var length = rng.Next(1, 3);
            var end = start.AddDays(length - 1);
            var code = rng.Next(3) switch { 0 => "SL", _ => "CL" };
            leaves.Add(new LeaveRequest
            {
                EmployeeId = e.Id, LeaveTypeId = leaveTypes[code].Id, FromDate = start, ToDate = end,
                Days = LeaveCalculator.ChargeableDays(start, end, false, false, d => AttendanceCalculator.IsWeeklyOff(d, shift)),
                Reason = code == "SL" ? "Fever" : "Family function", Status = RequestStatus.Approved,
                AppliedBy = e.FullName, DecidedBy = "Acme Administrator", DecidedAtUtc = clock.ToUtc(start.AddDays(-2).ToDateTime(new TimeOnly(11, 0)))
            });
        }
        // Pending requests, so the approvals inbox has work in it.
        foreach (var (e, offset, code) in new[] { (employees[3], 6, "CL"), (employees[8], 12, "AL"), (employees[14], 3, "SL") })
        {
            var start = today.AddDays(offset);
            while (AttendanceCalculator.IsWeeklyOff(start, shift)) start = start.AddDays(1);
            var end = code == "AL" ? start.AddDays(4) : start;
            leaves.Add(new LeaveRequest
            {
                EmployeeId = e.Id, LeaveTypeId = leaveTypes[code].Id, FromDate = start, ToDate = end,
                Days = LeaveCalculator.ChargeableDays(start, end, false, false, d => AttendanceCalculator.IsWeeklyOff(d, shift)),
                Reason = code switch { "AL" => "Annual vacation with family", "SL" => "Dental procedure", _ => "Personal errand" },
                AppliedBy = e.FullName
            });
        }
        db.LeaveRequests.AddRange(leaves);

        var punches = new List<AttendancePunch>();
        var forgotten = new List<(Employee, DateOnly)>();
        foreach (var e in employees)
        {
            var branch = e.BranchId is { } bid ? branches[bid] : headOffice;
            var biometric = branch.Id == headOffice.Id;
            for (var d = from; d <= today; d = d.AddDays(1))
            {
                if (d < e.DateOfJoining || AttendanceCalculator.IsWeeklyOff(d, shift)) continue;
                if (holidays.Any(h => h.Date == d && (h.BranchId == null || h.BranchId == branch.Id))) continue;
                if (leaves.Any(l => l.EmployeeId == e.Id && l.Status == RequestStatus.Approved && l.FromDate <= d && l.ToDate >= d)) continue;
                if (rng.NextDouble() < 0.05) continue; // absent

                var arrive = d.ToDateTime(new TimeOnly(8, 40)).AddMinutes(rng.Next(0, rng.NextDouble() < 0.2 ? 75 : 33));
                var leave = d.ToDateTime(new TimeOnly(17, 30)).AddMinutes(rng.Next(0, 120));
                if (d == today)
                {
                    if (clock.NowLocal < arrive) continue;
                    punches.Add(Punch(e, arrive, PunchDirection.In, biometric, branch, device, rng));
                    if (clock.NowLocal > leave) punches.Add(Punch(e, leave, PunchDirection.Out, biometric, branch, device, rng));
                    continue;
                }
                punches.Add(Punch(e, arrive, PunchDirection.In, biometric, branch, device, rng));
                if (rng.NextDouble() < 0.03) { forgotten.Add((e, d)); continue; } // forgot to check out
                punches.Add(Punch(e, leave, PunchDirection.Out, biometric, branch, device, rng));
            }
        }
        db.AttendancePunches.AddRange(punches.Select(p => { p.PunchTimeUtc = clock.ToUtc(p.PunchTimeUtc); return p; }));

        foreach (var (e, d) in forgotten.Take(3))
            db.AttendanceRegularizations.Add(new AttendanceRegularization { EmployeeId = e.Id, Date = d, CheckOut = new TimeOnly(18, 5), Reason = "Forgot to check out" });

        await db.SaveChangesAsync();
        await new AttendanceProcessor(db, time).ProcessAsync(from, today);
        return true;

        static AttendancePunch Punch(Employee e, DateTime local, PunchDirection dir, bool biometric, Branch branch, BiometricDevice device, Random rng) => biometric
            ? new AttendancePunch { EmployeeId = e.Id, PunchTimeUtc = local, Source = PunchSource.Biometric, Direction = dir, DeviceId = device.Id, RecordedBy = device.Name }
            : new AttendancePunch
            {
                EmployeeId = e.Id, PunchTimeUtc = local, Source = PunchSource.Mobile, Direction = dir,
                Latitude = branch.Latitude + (rng.NextDouble() - .5) * 0.001, Longitude = branch.Longitude + (rng.NextDouble() - .5) * 0.001,
                AccuracyMeters = rng.Next(5, 40), WithinGeofence = true, DistanceMeters = rng.Next(5, 70)
            };
    }
}
