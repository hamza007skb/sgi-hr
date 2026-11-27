using Microsoft.AspNetCore.Identity;

namespace Hrms.Web.Data;

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
    /// <summary>Null only for platform staff.</summary>
    public int? CompanyId { get; set; }
    public int? EmployeeId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginUtc { get; set; }
    /// <summary>
    /// Set when someone else chose the password (a new login, or an administrator's reset) and
    /// emailed it: the owner must replace it before doing anything else.
    /// </summary>
    public bool MustChangePassword { get; set; }

    // Data access: which employees this login's roles apply to. Both empty means everyone in the
    // company. Otherwise an employee must be in one of the branches (if any are listed) and one of
    // the departments (if any are listed). People always see their own records.
    /// <summary>Comma-separated branch ids, or empty for every branch.</summary>
    public string? AccessBranchIds { get; set; }
    /// <summary>Comma-separated department ids, or empty for every department.</summary>
    public string? AccessDepartmentIds { get; set; }
}
