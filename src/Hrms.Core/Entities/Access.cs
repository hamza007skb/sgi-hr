using Hrms.Core.Common;

namespace Hrms.Core.Entities;

/// <summary>
/// A company's role: a named set of permissions (<see cref="Permissions"/>) given to logins.
/// Every company starts with a locked "Company administrator" role that has everything, plus
/// roles copied from the platform's templates, which it can change or add to.
/// </summary>
public class AccessRole : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Which built-in role or template this started as (e.g. "HrManager"); null for a role the company made.</summary>
    public string? SystemKey { get; set; }
    /// <summary>The company administrator role: always has everything and can't be edited or deleted.</summary>
    public bool IsLocked { get; set; }
    /// <summary>Holders must sign in with an authenticator app as well as their password.</summary>
    public bool RequireTwoFactor { get; set; }
    /// <summary>Space-separated permission keys, or "*" for everything.</summary>
    public string Permissions { get; set; } = "";
    public List<UserAccessRole> Users { get; set; } = [];
}

/// <summary>A login holding a company role. A login can hold several; what they may do is the union.</summary>
public class UserAccessRole : TenantEntity
{
    public string UserId { get; set; } = "";
    public int AccessRoleId { get; set; }
    public AccessRole? AccessRole { get; set; }
}

/// <summary>A role for platform staff (people who run the service for all companies).</summary>
public class PlatformRole : Entity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>The platform administrator role: always has everything and can't be edited or deleted.</summary>
    public bool IsLocked { get; set; }
    /// <summary>Space-separated platform permission keys, or "*" for everything.</summary>
    public string Permissions { get; set; } = "";
    public List<UserPlatformRole> Users { get; set; } = [];
}

public class UserPlatformRole : Entity
{
    public string UserId { get; set; } = "";
    public int PlatformRoleId { get; set; }
    public PlatformRole? PlatformRole { get; set; }
}

/// <summary>A role every new company starts with. Changing a template doesn't change companies that already exist.</summary>
public class RoleTemplate : Entity
{
    /// <summary>Copied to the company's role as its <see cref="AccessRole.SystemKey"/>.</summary>
    public string? Key { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool RequireTwoFactor { get; set; }
    public string Permissions { get; set; } = "";
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
