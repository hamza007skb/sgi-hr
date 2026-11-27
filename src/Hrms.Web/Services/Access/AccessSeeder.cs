using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Access;

/// <summary>
/// Makes sure the access system has what it needs. Safe to run at every startup: it only adds
/// what is missing. It also moves logins off the old fixed roles once, onto the company roles of
/// the same name, so everyone keeps exactly the access they had.
/// </summary>
public static class AccessSeeder
{
    public const string CompanyAdminName = "Company administrator";
    public const string PlatformAdminName = "Platform administrator";

    /// <summary>Role templates, the locked platform administrator role, and every existing super-admin in it.</summary>
    public static async Task EnsurePlatformAsync(HrmsDbContext db, UserManager<ApplicationUser> users)
    {
        if (!await db.RoleTemplates.AnyAsync())
        {
            var order = 0;
            foreach (var (key, name, description, grants) in Permissions.DefaultTemplates)
                db.RoleTemplates.Add(new RoleTemplate { Key = key, Name = name, Description = description, Permissions = Permissions.Format(grants, Permissions.Company), DisplayOrder = order += 10 });
        }

        var admin = await db.PlatformRoles.FirstOrDefaultAsync(r => r.IsLocked);
        if (admin is null)
        {
            admin = new PlatformRole { Name = PlatformAdminName, IsLocked = true, Permissions = Permissions.All,
                Description = "Runs the whole platform: every company, the role templates and platform staff." };
            db.PlatformRoles.Add(admin);
        }
        await db.SaveChangesAsync();

        // Super-admins from before platform roles existed keep full rights.
        var withRole = await db.UserPlatformRoles.Select(x => x.UserId).Distinct().ToListAsync();
        foreach (var u in (await users.GetUsersInRoleAsync(Roles.SuperAdmin)).Where(u => !withRole.Contains(u.Id)))
            db.UserPlatformRoles.Add(new UserPlatformRole { UserId = u.Id, PlatformRoleId = admin.Id });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// The company's roles: the locked administrator role, then one per active template. Then any
    /// login still on an old fixed role is moved to the company role started from it.
    /// </summary>
    /// <param name="tenantDb">A context for that company (FixedTenantContext).</param>
    public static async Task EnsureCompanyAsync(HrmsDbContext tenantDb)
    {
        var companyId = tenantDb.CurrentCompanyId ?? throw new InvalidOperationException("A company context is needed.");
        if (!await tenantDb.AccessRoles.AnyAsync())
        {
            tenantDb.AccessRoles.Add(new AccessRole
            {
                Name = CompanyAdminName, SystemKey = Roles.CompanyAdmin, IsLocked = true, RequireTwoFactor = true, Permissions = Permissions.All,
                Description = "Everything in the company, including who else can do what. Can't be changed.",
            });
            foreach (var t in await tenantDb.RoleTemplates.Where(t => t.IsActive).OrderBy(t => t.DisplayOrder).ThenBy(t => t.Name).ToListAsync())
                tenantDb.AccessRoles.Add(new AccessRole { Name = t.Name, Description = t.Description, SystemKey = t.Key, RequireTwoFactor = t.RequireTwoFactor, Permissions = t.Permissions });
            await tenantDb.SaveChangesAsync();
        }

        var legacy = await (from u in tenantDb.Users
                            where u.CompanyId == companyId
                            join ur in tenantDb.UserRoles on u.Id equals ur.UserId
                            join r in tenantDb.Roles on ur.RoleId equals r.Id
                            where r.Name != Roles.SuperAdmin
                            select new { Link = ur, r.Name }).ToListAsync();
        if (legacy.Count == 0) return;

        var roles = await tenantDb.AccessRoles.Where(r => r.SystemKey != null).ToListAsync();
        var held = await tenantDb.UserAccessRoles.Select(x => new { x.UserId, x.AccessRoleId }).ToListAsync();
        foreach (var l in legacy)
        {
            var role = roles.FirstOrDefault(r => r.SystemKey == l.Name);
            if (role is not null && !held.Any(h => h.UserId == l.Link.UserId && h.AccessRoleId == role.Id))
            {
                tenantDb.UserAccessRoles.Add(new UserAccessRole { UserId = l.Link.UserId, AccessRoleId = role.Id });
                held.Add(new { l.Link.UserId, AccessRoleId = role.Id });
            }
            tenantDb.UserRoles.Remove(l.Link);
        }
        await tenantDb.SaveChangesAsync();
    }

    public static Task<AccessRole> AdminRoleAsync(HrmsDbContext tenantDb) => tenantDb.AccessRoles.SingleAsync(r => r.IsLocked);

    /// <summary>Gives a login roles (by system key, e.g. Roles.Employee), adding only those it lacks.</summary>
    public static async Task GrantAsync(HrmsDbContext tenantDb, string userId, params string[] systemKeys)
    {
        var roles = await tenantDb.AccessRoles.Where(r => r.SystemKey != null && systemKeys.Contains(r.SystemKey)).Select(r => r.Id).ToListAsync();
        var held = await tenantDb.UserAccessRoles.Where(x => x.UserId == userId).Select(x => x.AccessRoleId).ToListAsync();
        foreach (var id in roles.Except(held)) tenantDb.UserAccessRoles.Add(new UserAccessRole { UserId = userId, AccessRoleId = id });
        await tenantDb.SaveChangesAsync();
    }
}
