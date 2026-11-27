using Hrms.Core.Common;

namespace Hrms.Core.Entities;

/// <summary>An office or site. Its geofence decides where mobile check-ins are accepted.</summary>
public class Branch : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Code { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Phone { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int GeofenceRadiusMeters { get; set; } = 150;
    public bool IsHeadOffice { get; set; }
    public bool IsActive { get; set; } = true;

    public bool HasGeofence => Latitude.HasValue && Longitude.HasValue && GeofenceRadiusMeters > 0;
}

public class Department : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Code { get; set; }
    public int? ParentDepartmentId { get; set; }
    public Department? ParentDepartment { get; set; }
    public int? HeadEmployeeId { get; set; }
    public Employee? HeadEmployee { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Designation : TenantEntity
{
    public string Title { get; set; } = "";
    public string? Code { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Pay grade. For individual salaries the minimum and maximum are an advisory band. With an
/// annual increment as well, they form a pay scale (BPS style, minimum – increment – maximum):
/// basic pay is the minimum plus one increment per stage, up to the maximum.
/// </summary>
public class Grade : TenantEntity
{
    public string Name { get; set; } = "";
    public int Level { get; set; }
    public decimal? MinSalary { get; set; }
    public decimal? MaxSalary { get; set; }
    public decimal? AnnualIncrement { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Fixed allowances everyone on this scale gets (conveyance, for example), unless their own salary sets a different figure.</summary>
    public List<GradeAllowance> Allowances { get; set; } = [];
}

public class GradeAllowance : TenantEntity
{
    public int GradeId { get; set; }
    public Grade? Grade { get; set; }
    public int PayComponentId { get; set; }
    public PayComponent? PayComponent { get; set; }
    public decimal Amount { get; set; }
}
