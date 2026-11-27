using System.Security.Claims;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Services.Access;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Tests;

public class PermissionCatalogueTests
{
    [Fact]
    public void Managing_brings_viewing_with_it_and_unknown_keys_are_dropped()
    {
        var stored = Permissions.Format([Permissions.PayrollApprove, Permissions.EmployeesImport, "made.up"], Permissions.Company);
        Assert.Equal(new HashSet<string> { Permissions.EmployeesView, Permissions.EmployeesImport, Permissions.PayrollView, Permissions.PayrollApprove }, Permissions.Parse(stored));
    }

    [Fact]
    public void Platform_keys_do_not_leak_into_company_roles() =>
        Assert.Empty(Permissions.Parse(Permissions.Format([Permissions.PlatformStaff], Permissions.Company)));

    [Fact]
    public void Star_grants_everything_including_later_permissions()
    {
        var all = Permissions.Parse(Permissions.All);
        Assert.True(Permissions.Grants(all, Permissions.AuditView));
        Assert.True(Permissions.Grants(all, "anything.added.later"));
    }

    [Fact]
    public void Every_key_is_unique_and_labelled()
    {
        var keys = Permissions.Company.Concat(Permissions.Platform).SelectMany(m => m.Grants).Select(g => g.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.All(keys, k => Assert.NotEqual(k, Permissions.Label(k)));
    }

    [Theory]
    [InlineData(null, null, true)]   // limited to Islamabad (3), Finance (7)
    [InlineData(3, 7, true)]
    [InlineData(3, 8, false)]
    [InlineData(1, 7, false)]
    public void Data_access_needs_a_matching_branch_and_department(int? branch, int? department, bool expected)
    {
        var access = new UserAccess { CompanyId = 1, BranchIds = [3], DepartmentIds = [7] };
        if (branch is null) { Assert.True(new UserAccess { CompanyId = 1 }.Covers(1, 2)); return; }
        Assert.Equal(expected, access.Covers(branch, department));
    }

    [Fact]
    public void Administrators_are_never_limited() =>
        Assert.False(new UserAccess { CompanyId = 1, IsCompanyAdmin = true, BranchIds = [3] }.IsDataLimited);
}

/// <summary>The access tables on SQLite: moving off the old fixed roles, two-step rules and the data-access filter.</summary>
public sealed class AccessTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _services;
    private readonly DefaultHttpContext _http = new();
    private readonly int _company;

    public AccessTests()
    {
        _connection.Open();
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddDataProtection();
        s.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = _http });
        s.AddSingleton<ITenantContext>(new FixedTenantContext(null));
        s.AddDbContext<HrmsDbContext>(o => o.UseSqlite(_connection));
        s.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<HrmsDbContext>();
        _services = s.BuildServiceProvider();
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
        db.Database.EnsureCreated();
        var acme = new Company { Name = "Acme", Code = "acme", TimeZoneId = "UTC" };
        db.Companies.Add(acme);
        db.SaveChanges();
        _company = acme.Id;
    }

    public void Dispose() { _services.Dispose(); _connection.Dispose(); }

    /// <summary>A context for the company that, like the app's, reads the request's user for data access.</summary>
    private HrmsDbContext Db() => new(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).UseApplicationServiceProvider(_services).Options,
        new FixedTenantContext(_company)) { AuditEnabled = false };

    private async Task<ApplicationUser> UserAsync(string email, params string[] oldRoles)
    {
        using var scope = _services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var u = new ApplicationUser { UserName = email, Email = email, FullName = email, CompanyId = _company };
        Assert.True((await users.CreateAsync(u, "Passw0rd!x")).Succeeded);
        foreach (var r in oldRoles)
        {
            if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new IdentityRole(r));
            await users.AddToRoleAsync(u, r);
        }
        return u;
    }

    private async Task SeedAsync()
    {
        using var scope = _services.CreateScope();
        await AccessSeeder.EnsurePlatformAsync(scope.ServiceProvider.GetRequiredService<HrmsDbContext>(), scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>());
        await using var db = Db();
        await AccessSeeder.EnsureCompanyAsync(db);
    }

    [Fact]
    public async Task Logins_move_off_the_old_roles_onto_matching_company_roles_once()
    {
        var admin = await UserAsync("admin@acme.test", Roles.CompanyAdmin);
        var hr = await UserAsync("hr@acme.test", Roles.HrManager, Roles.Employee);
        await SeedAsync();
        await SeedAsync(); // again: nothing doubles

        await using var db = Db();
        var held = await db.UserAccessRoles.Include(x => x.AccessRole).ToListAsync();
        Assert.Equal(["Company administrator"], held.Where(x => x.UserId == admin.Id).Select(x => x.AccessRole!.Name));
        Assert.Equal(["Employee (self-service)", "HR manager"], held.Where(x => x.UserId == hr.Id).Select(x => x.AccessRole!.Name).Order());
        Assert.Empty(await db.UserRoles.ToListAsync());
        Assert.Equal(6, await db.AccessRoles.CountAsync());
        var hrRole = await db.AccessRoles.SingleAsync(r => r.SystemKey == Roles.HrManager);
        Assert.Contains(Permissions.LeaveApprove, Permissions.Parse(hrRole.Permissions));
        Assert.DoesNotContain(Permissions.SalariesView, Permissions.Parse(hrRole.Permissions)); // HR managers don't see pay, as before
    }

    [Fact]
    public async Task Two_step_follows_the_roles()
    {
        var admin = await UserAsync("admin@acme.test", Roles.CompanyAdmin);
        var hr = await UserAsync("hr@acme.test", Roles.HrManager);
        await SeedAsync();
        await using var db = Db();
        Assert.True(await AccessService.RequiresTwoFactorAsync(db, admin, isPlatformUser: false));
        Assert.False(await AccessService.RequiresTwoFactorAsync(db, hr, isPlatformUser: false));

        (await db.AccessRoles.SingleAsync(r => r.SystemKey == Roles.HrManager)).RequireTwoFactor = true;
        await db.SaveChangesAsync();
        Assert.True(await AccessService.RequiresTwoFactorAsync(db, hr, isPlatformUser: false));
        Assert.True(await AccessService.RequiresTwoFactorAsync(db, new ApplicationUser(), isPlatformUser: true));
    }

    [Fact]
    public async Task A_limited_login_sees_its_branches_employees_their_records_and_its_own()
    {
        int lahore, karachi, me, other, mine;
        await using (var db = Db())
        {
            var l = new Branch { Name = "Lahore" };
            var k = new Branch { Name = "Karachi" };
            var dept = new Department { Name = "Ops" };
            var desig = new Designation { Title = "Clerk" };
            db.AddRange(l, k, dept, desig);
            await db.SaveChangesAsync();
            (lahore, karachi) = (l.Id, k.Id);
            Employee E(string code, int branch) => new() { EmployeeCode = code, FirstName = code, DateOfJoining = new DateOnly(2024, 1, 1), BranchId = branch, DepartmentId = dept.Id, DesignationId = desig.Id };
            var inLahore = E("L1", lahore);
            var inKarachi = E("K1", karachi);
            var self = E("K2", karachi);
            db.Employees.AddRange(inLahore, inKarachi, self);
            await db.SaveChangesAsync();
            (other, me, mine) = (inKarachi.Id, self.Id, inLahore.Id);
            var type = new LeaveType { Name = "Casual", Code = "CL", AnnualDays = 10 };
            db.LeaveTypes.Add(type);
            await db.SaveChangesAsync();
            foreach (var e in new[] { inLahore, inKarachi, self })
                db.LeaveRequests.Add(new LeaveRequest { EmployeeId = e.Id, LeaveTypeId = type.Id, FromDate = new DateOnly(2026, 1, 5), ToDate = new DateOnly(2026, 1, 5), Days = 1 });
            await db.SaveChangesAsync();
        }

        // Signed in as K2 (Karachi), limited to Lahore.
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(HrmsClaims.CompanyId, _company.ToString())], "test"));
        _http.Items[AccessService.ItemKey] = new UserAccess { UserId = "u", CompanyId = _company, EmployeeId = me, BranchIds = [lahore] };
        await using (var db = Db())
        {
            Assert.Equal(["K2", "L1"], (await db.Employees.Select(e => e.EmployeeCode).ToListAsync()).Order());
            Assert.Equal(2, await db.LeaveRequests.CountAsync());
            Assert.False(await db.LeaveRequests.AnyAsync(r => r.EmployeeId == other));
            Assert.Equal(3, await db.AllEmployees.CountAsync()); // uniqueness checks and headcount see everyone
        }

        // Unlimited: everyone. Signed in but access never worked out: refused rather than showing everyone.
        _http.Items[AccessService.ItemKey] = new UserAccess { UserId = "u", CompanyId = _company, EmployeeId = me };
        await using (var db = Db()) Assert.Equal(3, await db.Employees.CountAsync());
        _http.Items.Remove(AccessService.ItemKey);
        await using (var db = Db()) await Assert.ThrowsAsync<InvalidOperationException>(() => db.Employees.CountAsync());
        Assert.True(mine > 0 && karachi > 0);
    }
}
