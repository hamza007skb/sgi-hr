using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Audit;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

public sealed class AuditTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _other;
    private static readonly AuditActorInfo Hana = new("u-hr", "Hana HR", IpAddress: "10.0.0.7", RequestId: "req-1");

    public AuditTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using var platform = new HrmsDbContext(_options, new FixedTenantContext(null)) { AuditEnabled = false };
        platform.Database.EnsureCreated();
        var acme = new Company { Name = "Acme", Code = "acme", TimeZoneId = "UTC" };
        var globex = new Company { Name = "Globex", Code = "globex", TimeZoneId = "UTC" };
        platform.Companies.AddRange(acme, globex);
        platform.SaveChanges();
        (_company, _other) = (acme.Id, globex.Id);
        platform.Roles.Add(new IdentityRole("HrManager") { Id = "r-hr", NormalizedName = "HRMANAGER" });
        platform.Users.Add(new ApplicationUser { Id = "u-sam", UserName = "sam@acme.test", Email = "sam@acme.test", FullName = "Sam", CompanyId = acme.Id, PasswordHash = "old-hash" });
        platform.SaveChanges();
    }

    private HrmsDbContext Db(int? company = null) => new(_options, new FixedTenantContext(company ?? _company)) { AuditActor = new Actor(Hana) };

    private List<AuditEntry> Trail()
    {
        using var db = new HrmsDbContext(_options, new FixedTenantContext(null));
        return db.AuditEntries.OrderBy(a => a.Id).ToList();
    }

    private static Employee NewEmployee(string code = "ACM-0001") => new() { EmployeeCode = code, FirstName = "Sara", LastName = "Khan", DateOfJoining = new DateOnly(2024, 1, 1) };

    [Fact]
    public async Task Creating_a_record_logs_its_new_id_values_and_who_did_it()
    {
        await using var db = Db();
        var e = NewEmployee();
        db.Employees.Add(e);
        Assert.Equal(1, await db.SaveChangesAsync()); // the audit line is not counted as the caller's row

        var a = Assert.Single(Trail());
        Assert.Equal(AuditAction.Created, a.Action);
        Assert.Equal(nameof(Employee), a.EntityType);
        Assert.Equal(e.Id.ToString(), a.EntityId);
        Assert.Equal(e.Id, a.EmployeeId);
        Assert.Equal(_company, a.CompanyId);
        Assert.Equal("ACM-0001 Sara Khan", a.Label);
        Assert.Equal(("u-hr", "Hana HR", "10.0.0.7", "req-1"), (a.UserId, a.ActorName, a.IpAddress, a.RequestId));
        var changes = AuditTrail.ReadChanges(a.Changes);
        Assert.Contains(changes, c => c is { Field: "FirstName", Old: null, New: "Sara" });
        Assert.Contains(changes, c => c is { Field: "DateOfJoining", New: "2024-01-01" });
        Assert.DoesNotContain(changes, c => c.Field is "CreatedAtUtc" or "CompanyId" or "Id");
    }

    [Fact]
    public async Task An_update_logs_only_the_fields_that_changed()
    {
        int id;
        await using (var db = Db())
        {
            var e = NewEmployee();
            db.Employees.Add(e);
            await db.SaveChangesAsync();
            id = e.Id;
        }
        await using (var db = Db())
        {
            var e = await db.Employees.SingleAsync(x => x.Id == id);
            e.Mobile = "0300-1234567";
            e.FirstName = "Sara"; // same value: not a change
            await db.SaveChangesAsync();
            await db.SaveChangesAsync(); // nothing pending: nothing logged
        }

        var a = Trail().Last();
        Assert.Equal(AuditAction.Updated, a.Action);
        var c = Assert.Single(AuditTrail.ReadChanges(a.Changes));
        Assert.Equal(("Mobile", null, "0300-1234567"), (c.Field, c.Old, c.New));
        Assert.Equal(2, Trail().Count);
    }

    [Fact]
    public async Task A_deletion_keeps_what_the_record_held()
    {
        await using var db = Db();
        var d = new Department { Name = "Finance" };
        db.Departments.Add(d);
        await db.SaveChangesAsync();
        db.Departments.Remove(d);
        await db.SaveChangesAsync();

        var a = Trail().Last();
        Assert.Equal(AuditAction.Deleted, a.Action);
        Assert.Equal("Finance", a.Label);
        Assert.Contains(AuditTrail.ReadChanges(a.Changes), c => c is { Field: "Name", Old: "Finance", New: null });
    }

    [Fact]
    public async Task References_say_what_they_point_at_and_new_ids_are_filled_in_after_the_insert()
    {
        await using var db = Db();
        var basic = new PayComponent { Name = "Basic", Code = "BASIC", Kind = ComponentKind.Earning };
        var e = NewEmployee();
        db.AddRange(basic, e);
        await db.SaveChangesAsync();

        // A new salary with its lines in one save: every id is generated by that insert.
        var salary = new EmployeeSalary { Employee = e, EffectiveFrom = new DateOnly(2026, 1, 1), GrossSalary = 100_000, Lines = [new EmployeeSalaryLine { PayComponent = basic, Amount = 60_000 }] };
        db.EmployeeSalaries.Add(salary);
        await db.SaveChangesAsync();

        var trail = Trail();
        var line = trail.Single(a => a.EntityType == nameof(EmployeeSalaryLine));
        Assert.Equal(e.Id, line.EmployeeId); // inherited from the salary it belongs to
        var changes = AuditTrail.ReadChanges(line.Changes);
        Assert.Contains(changes, c => c is { Field: "PayComponentId", Ref: nameof(PayComponent) } && c.New == basic.Id.ToString());
        Assert.Contains(changes, c => c.Field == "EmployeeSalaryId" && c.New == salary.Id.ToString());
        Assert.Contains(changes, c => c is { Field: "Amount", New: "60000" });
        Assert.Equal(salary.Id.ToString(), trail.Single(a => a.EntityType == nameof(EmployeeSalary)).EntityId);
    }

    [Fact]
    public async Task Derived_rows_and_clock_ins_are_not_logged_but_a_typed_in_punch_is()
    {
        await using var db = Db();
        var e = NewEmployee();
        db.Employees.Add(e);
        await db.SaveChangesAsync();
        var before = Trail().Count;

        db.AttendanceDays.Add(new AttendanceDay { EmployeeId = e.Id, Date = new DateOnly(2026, 10, 1), Status = AttendanceStatus.Present });
        db.AttendancePunches.Add(new AttendancePunch { EmployeeId = e.Id, PunchTimeUtc = DateTime.UtcNow.AddHours(-2), Source = PunchSource.Biometric });
        db.EmailMessages.Add(new EmailMessage { CompanyId = _company, ToAddress = "x@y.z", Subject = "s" });
        await db.SaveChangesAsync();
        Assert.Equal(before, Trail().Count);

        db.AttendancePunches.Add(new AttendancePunch { EmployeeId = e.Id, PunchTimeUtc = DateTime.UtcNow, Source = PunchSource.Manual, Note = "Forgot card" });
        await db.SaveChangesAsync();
        Assert.Equal(nameof(AttendancePunch), Trail().Last().EntityType);
    }

    [Fact]
    public async Task The_log_cannot_be_edited_or_deleted()
    {
        await using (var db = Db())
        {
            db.AddAuditEvent(AuditAction.Exported, "Employee list", _company);
            await db.SaveChangesAsync();
        }
        await using (var db = Db())
        {
            var a = await db.AuditEntries.SingleAsync();
            a.Label = "nothing to see";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        await using (var db = Db())
        {
            db.AuditEntries.Remove(await db.AuditEntries.SingleAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        Assert.Equal("Employee list", Assert.Single(Trail()).Label);
    }

    [Fact]
    public async Task Passwords_are_never_written_and_sign_in_bookkeeping_is_ignored()
    {
        await using var db = Db();
        var sam = await db.Users.SingleAsync(u => u.Id == "u-sam");
        sam.LastLoginUtc = DateTime.UtcNow;
        sam.AccessFailedCount = 2;
        sam.SecurityStamp = Guid.NewGuid().ToString();
        await db.SaveChangesAsync();
        Assert.Empty(Trail());

        sam.PasswordHash = "new-hash";
        await db.SaveChangesAsync();
        var a = Assert.Single(Trail());
        Assert.Equal(_company, a.CompanyId); // a user's changes belong to the user's company
        Assert.DoesNotContain("hash", a.Changes);
        Assert.Contains(AuditTrail.ReadChanges(a.Changes), c => c is { Field: "PasswordHash", Old: AuditTrail.HiddenValue, New: AuditTrail.HiddenValue });
    }

    [Fact]
    public async Task A_role_grant_reads_as_a_change_to_the_user()
    {
        await using var db = Db();
        db.UserRoles.Add(new IdentityUserRole<string> { UserId = "u-sam", RoleId = "r-hr" });
        await db.SaveChangesAsync();

        var a = Assert.Single(Trail());
        Assert.Equal((nameof(ApplicationUser), "u-sam", _company), (a.EntityType, a.EntityId, a.CompanyId));
        Assert.Contains(AuditTrail.ReadChanges(a.Changes), c => c is { Field: "Role", Old: null, New: "HR manager" });
    }

    [Fact]
    public async Task A_failed_save_leaves_no_audit_line_behind()
    {
        await using var db = Db();
        db.Employees.Add(NewEmployee("DUP"));
        await db.SaveChangesAsync();
        var clash = NewEmployee("DUP");
        db.Employees.Add(clash);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Single(Trail());

        clash.EmployeeCode = "ACM-0002";
        await db.SaveChangesAsync();
        Assert.Equal(2, Trail().Count); // the retry is logged once, not twice
    }

    [Fact]
    public async Task Each_line_belongs_to_the_company_of_its_record()
    {
        await using (var db = Db(_other)) { db.Departments.Add(new Department { Name = "Ops" }); await db.SaveChangesAsync(); }
        await using (var db = Db()) { db.Departments.Add(new Department { Name = "Ops" }); await db.SaveChangesAsync(); }
        Assert.Equal([_other, _company], Trail().Select(a => a.CompanyId!.Value));
    }

    [Fact]
    public async Task Auditing_can_be_switched_off_for_seeding()
    {
        await using var db = Db();
        db.AuditEnabled = false;
        db.Departments.Add(new Department { Name = "Seeded" });
        await db.SaveChangesAsync();
        Assert.Empty(Trail());
    }

    public void Dispose() => _connection.Dispose();

    private sealed class Actor(AuditActorInfo who) : IAuditActor
    {
        public AuditActorInfo Current => who;
    }
}
