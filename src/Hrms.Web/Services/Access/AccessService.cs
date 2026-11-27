using System.Security.Claims;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Access;

/// <summary>
/// What one signed-in person may do, worked out once per request from their roles. Read fresh
/// every request, so a change to a role or a login applies from the person's next click.
/// </summary>
public sealed class UserAccess
{
    public static readonly UserAccess Anonymous = new();

    public string? UserId { get; init; }
    public int? CompanyId { get; init; }
    public int? EmployeeId { get; init; }
    /// <summary>Platform staff (no company of their own).</summary>
    public bool IsPlatformUser { get; init; }
    /// <summary>Platform staff working inside a company: they act as its administrator.</summary>
    public bool IsActingAsCompany { get; init; }
    /// <summary>Holds the locked company administrator role (or is platform staff acting as one).</summary>
    public bool IsCompanyAdmin { get; init; }
    public IReadOnlySet<string> CompanyPermissions { get; init; } = new HashSet<string>();
    public IReadOnlySet<string> PlatformPermissions { get; init; } = new HashSet<string>();
    /// <summary>Names of the company roles held, for display.</summary>
    public IReadOnlyList<string> RoleNames { get; init; } = [];
    /// <summary>Built-in keys of the roles held (CompanyAdmin, HrManager…), for the mobile app's older builds.</summary>
    public IReadOnlyList<string> SystemKeys { get; init; } = [];
    /// <summary>Branches whose employees this login may see; empty means every branch.</summary>
    public IReadOnlyList<int> BranchIds { get; init; } = [];
    /// <summary>Departments whose employees this login may see; empty means every department.</summary>
    public IReadOnlyList<int> DepartmentIds { get; init; } = [];

    /// <summary>
    /// True when employee data is limited to some branches or departments. Administrators are never
    /// limited, so a company can't lock itself out of its own records.
    /// </summary>
    public bool IsDataLimited => !IsCompanyAdmin && (BranchIds.Count > 0 || DepartmentIds.Count > 0);

    public bool Can(string permission) => Permissions.IsPlatformKey(permission)
        ? IsPlatformUser && Permissions.Grants(PlatformPermissions, permission)
        : CompanyId is not null && Permissions.Grants(CompanyPermissions, permission);

    public bool CanAny(params string[] permissions) => permissions.Any(Can);

    /// <summary>Whether an employee in this branch and department is within this login's data access.</summary>
    public bool Covers(int? branchId, int? departmentId) =>
        !IsDataLimited || ((BranchIds.Count == 0 || branchId is { } b && BranchIds.Contains(b))
                           && (DepartmentIds.Count == 0 || departmentId is { } d && DepartmentIds.Contains(d)));

    public static IReadOnlyList<int> ParseIds(string? stored) =>
        (stored ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var id) ? id : 0).Where(id => id > 0).Distinct().Order().ToList();

    public static string? FormatIds(IEnumerable<int>? ids) =>
        ids?.Where(id => id > 0).Distinct().Order().ToList() is { Count: > 0 } list ? string.Join(',', list) : null;
}

/// <summary>Works out <see cref="UserAccess"/> for the request's user and keeps it for the rest of the request.</summary>
public class AccessService(HrmsDbContext db, IHttpContextAccessor http)
{
    public const string ItemKey = "hrms.access";

    /// <summary>What the request's user may do. Before <see cref="GetAsync"/> has run, an anonymous answer.</summary>
    public UserAccess Current => http.HttpContext?.Items[ItemKey] as UserAccess ?? UserAccess.Anonymous;

    public async Task<UserAccess> GetAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var context = http.HttpContext;
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (context?.Items[ItemKey] is UserAccess cached && cached.UserId == userId) return cached;
        var access = await LoadAsync(principal, ct);
        if (context is not null) context.Items[ItemKey] = access;
        return access;
    }

    private async Task<UserAccess> LoadAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (principal.Identity?.IsAuthenticated != true || userId is null) return UserAccess.Anonymous;

        if (principal.IsInRole(Roles.SuperAdmin))
        {
            var platform = await PlatformPermissionsAsync(db, userId, ct);
            // Working inside a company needs Support access; losing it ends that at the next click.
            if (!principal.IsActingAsCompany() || !Permissions.Grants(platform, Permissions.PlatformSupport))
                return new UserAccess { UserId = userId, IsPlatformUser = true, PlatformPermissions = platform };
            // Inside a company the platform user is its administrator: everything, every employee.
            return new UserAccess
            {
                UserId = userId, IsPlatformUser = true, IsActingAsCompany = true, IsCompanyAdmin = true, PlatformPermissions = platform,
                CompanyId = principal.CompanyId(), CompanyPermissions = new HashSet<string> { Permissions.All },
                RoleNames = ["Company administrator (support access)"], SystemKeys = [Roles.CompanyAdmin],
            };
        }

        if (principal.CompanyId() is not { } companyId) return new UserAccess { UserId = userId };
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId && u.CompanyId == companyId)
            .Select(u => new { u.AccessBranchIds, u.AccessDepartmentIds, u.EmployeeId }).FirstOrDefaultAsync(ct);
        if (user is null) return new UserAccess { UserId = userId };
        var roles = await RolesOfAsync(db, userId, companyId, ct);
        return new UserAccess
        {
            UserId = userId, CompanyId = companyId, EmployeeId = user.EmployeeId,
            IsCompanyAdmin = roles.Any(r => r.IsLocked),
            CompanyPermissions = roles.SelectMany(r => Permissions.Parse(r.Permissions)).ToHashSet(),
            RoleNames = roles.Select(r => r.Name).ToList(),
            SystemKeys = roles.Where(r => r.SystemKey != null).Select(r => r.SystemKey!).ToList(),
            BranchIds = UserAccess.ParseIds(user.AccessBranchIds),
            DepartmentIds = UserAccess.ParseIds(user.AccessDepartmentIds),
        };
    }

    /// <summary>The company roles a login holds. Reads across companies, so it works from platform screens too.</summary>
    public static Task<List<AccessRole>> RolesOfAsync(HrmsDbContext db, string userId, int companyId, CancellationToken ct = default) =>
        db.UserAccessRoles.IgnoreQueryFilters().Where(x => x.UserId == userId && x.CompanyId == companyId)
            .Select(x => x.AccessRole!).OrderBy(r => r.IsLocked ? 0 : 1).ThenBy(r => r.Name).AsNoTracking().ToListAsync(ct);

    public static async Task<HashSet<string>> PlatformPermissionsAsync(HrmsDbContext db, string userId, CancellationToken ct = default) =>
        (await db.UserPlatformRoles.Where(x => x.UserId == userId).Select(x => x.PlatformRole!.Permissions).ToListAsync(ct))
            .SelectMany(Permissions.Parse).ToHashSet();

    /// <summary>
    /// Platform staff always need two-step sign-in; company logins when any role they hold says so
    /// (the company administrator role always does).
    /// </summary>
    public static async Task<bool> RequiresTwoFactorAsync(HrmsDbContext db, ApplicationUser user, bool isPlatformUser, CancellationToken ct = default)
    {
        if (isPlatformUser) return true;
        if (user.CompanyId is not { } companyId) return false;
        return await db.UserAccessRoles.IgnoreQueryFilters()
            .AnyAsync(x => x.UserId == user.Id && x.CompanyId == companyId && (x.AccessRole!.RequireTwoFactor || x.AccessRole.IsLocked), ct);
    }
}
