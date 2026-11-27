using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

/// <summary>The processor against a real EF model: punches in UTC, days cut in the company's zone, leave and holidays applied.</summary>
public sealed class AttendanceProcessorTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly FixedClock _time = new(new DateTime(2026, 10, 9, 15, 0, 0, DateTimeKind.Utc)); // Fri 20:00 in Karachi
    private readonly int _company, _other, _employee;

    public AttendanceProcessorTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            platform.Database.EnsureCreated();
            var a = new Company { Name = "A", Code = "a", TimeZoneId = "Asia/Karachi" };
            var b = new Company { Name = "B", Code = "b", TimeZoneId = "Asia/Karachi" };
            platform.Companies.AddRange(a, b);
            platform.SaveChanges();
            (_company, _other) = (a.Id, b.Id);
        }
        using var db = Db(_company);
        db.Shifts.Add(new Shift { Name = "General", IsDefault = true });
        var e = new Employee { EmployeeCode = "A-1", FirstName = "Alice", DateOfJoining = new DateOnly(2026, 1, 1) };
        db.Employees.Add(e);
        db.SaveChanges();
        _employee = e.Id;

        using var otherDb = Db(_other);
        otherDb.Employees.Add(new Employee { EmployeeCode = "B-1", FirstName = "Bob", DateOfJoining = new DateOnly(2026, 1, 1) });
        otherDb.SaveChanges();
    }

    private HrmsDbContext Db(int companyId) => new(_options, new FixedTenantContext(companyId));

    private void Punch(HrmsDbContext db, int day, int h, int m) =>
        // Karachi is UTC+5 with no daylight saving.
        db.AttendancePunches.Add(new AttendancePunch { EmployeeId = _employee, PunchTimeUtc = new DateTime(2026, 10, day, h, m, 0).AddHours(-5), Source = PunchSource.Biometric });

    [Fact]
    public async Task Builds_a_week_from_punches_leave_and_holidays()
    {
        await using var db = Db(_company);
        Punch(db, 5, 8, 58); Punch(db, 5, 18, 2);            // Mon: present
        Punch(db, 6, 9, 40); Punch(db, 6, 18, 0);            // Tue: late
        Punch(db, 7, 9, 0);                                  // Wed: forgot to check out
        db.Holidays.Add(new Holiday { Date = new DateOnly(2026, 10, 8), Name = "Test holiday" }); // Thu
        // Fri: nothing, and it's 20:00 so the shift is over → absent
        await db.SaveChangesAsync();

        await new AttendanceProcessor(db, _time).ProcessAsync(new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 11));

        var days = await db.AttendanceDays.OrderBy(d => d.Date).ToDictionaryAsync(d => d.Date.Day);
        Assert.Equal(AttendanceStatus.Present, days[5].Status);
        Assert.Equal(new DateTime(2026, 10, 5, 8, 58, 0), days[5].FirstIn); // stored in local time
        Assert.Equal(40, days[6].LateMinutes);
        Assert.Equal(AttendanceStatus.MissingPunch, days[7].Status);
        Assert.Equal(AttendanceStatus.Holiday, days[8].Status);
        Assert.Equal(AttendanceStatus.Absent, days[9].Status);
        Assert.False(days.ContainsKey(10)); // the future is never processed
        Assert.Equal(1m, days.Values.Sum(d => d.AbsentDays));
    }

    [Fact]
    public async Task Reprocessing_after_leave_approval_turns_an_absence_into_leave()
    {
        await using var db = Db(_company);
        var processor = new AttendanceProcessor(db, _time);
        var friday = new DateOnly(2026, 10, 9);
        await processor.ProcessAsync(friday, friday);
        Assert.Equal(AttendanceStatus.Absent, (await db.AttendanceDays.SingleAsync()).Status);

        var type = new LeaveType { Name = "Sick", Code = "SL", AnnualDays = 8 };
        db.LeaveTypes.Add(type);
        db.LeaveRequests.Add(new LeaveRequest { EmployeeId = _employee, LeaveType = type, FromDate = friday, ToDate = friday, Days = 1, Reason = "Flu", Status = RequestStatus.Approved });
        await db.SaveChangesAsync();
        await processor.ProcessAsync(friday, friday);

        var day = await db.AttendanceDays.SingleAsync();
        Assert.Equal(AttendanceStatus.OnLeave, day.Status);
        Assert.Equal(0m, day.AbsentDays);
        Assert.Equal(type.Id, day.LeaveTypeId);
    }

    [Fact]
    public async Task Processing_one_company_never_touches_another()
    {
        await using var db = Db(_company);
        await new AttendanceProcessor(db, _time).ProcessAsync(new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 9));

        await using var other = Db(_other);
        Assert.Empty(await other.AttendanceDays.ToListAsync());
        await using var platform = new HrmsDbContext(_options, new FixedTenantContext(null));
        Assert.All(await platform.AttendanceDays.IgnoreQueryFilters().ToListAsync(), d => Assert.Equal(_company, d.CompanyId));
    }

    [Fact]
    public async Task The_app_sees_machine_punches_without_in_out_as_alternating_in_and_out()
    {
        await using var db = Db(_company);
        // Friday 08:58 and 18:02 from a device whose users never press In/Out, then a phone check-in.
        db.AttendancePunches.AddRange(
            new AttendancePunch { EmployeeId = _employee, PunchTimeUtc = new DateTime(2026, 10, 9, 3, 58, 0), Source = PunchSource.Biometric },
            new AttendancePunch { EmployeeId = _employee, PunchTimeUtc = new DateTime(2026, 10, 9, 13, 2, 0), Source = PunchSource.Biometric },
            new AttendancePunch { EmployeeId = _employee, PunchTimeUtc = new DateTime(2026, 10, 9, 14, 0, 0), Source = PunchSource.Mobile, Direction = PunchDirection.In });
        await db.SaveChangesAsync();

        var today = await new PunchService(db, new AttendanceProcessor(db, _time), _time).TodayAsync(_employee);
        Assert.Equal([PunchDirection.In, PunchDirection.Out, PunchDirection.In], today.Punches.Select(p => p.Direction));
        Assert.Equal(PunchDirection.Out, today.NextDirection);
    }

    [Fact]
    public async Task Punches_for_an_unknown_user_number_are_kept_until_someone_gets_that_biometric_id()
    {
        await using var db = Db(_company);
        var device = new BiometricDevice { Name = "Main door", SerialNumber = "ZK-1" };
        db.BiometricDevices.Add(device);
        await db.SaveChangesAsync();
        var service = new PunchService(db, new AttendanceProcessor(db, _time), _time);
        var monday = new DateTime(2026, 10, 5, 3, 58, 0, DateTimeKind.Utc); // 08:58 in Karachi
        (string, DateTime, PunchDirection, string?)[] sent = [("1001", monday, PunchDirection.In, null), ("1001", monday.AddHours(9), PunchDirection.Out, null)];

        Assert.Equal(2, await service.HoldUnmatchedAsync(device.Id, sent));
        Assert.Equal(0, await service.HoldUnmatchedAsync(device.Id, sent)); // the device resends: nothing doubles

        var alice = await db.Employees.SingleAsync(e => e.Id == _employee);
        alice.BiometricId = "1001";
        await db.SaveChangesAsync();
        Assert.Equal(2, await service.ClaimAllUnmatchedAsync());

        Assert.Empty(await db.UnmatchedPunches.ToListAsync());
        Assert.Equal([PunchDirection.In, PunchDirection.Out], await db.AttendancePunches.Where(p => p.EmployeeId == _employee).OrderBy(p => p.PunchTimeUtc).Select(p => p.Direction).ToListAsync());
        Assert.Equal(AttendanceStatus.Present, (await db.AttendanceDays.SingleAsync(d => d.Date == new DateOnly(2026, 10, 5))).Status);
    }

    public void Dispose() => _connection.Dispose();

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }
}
