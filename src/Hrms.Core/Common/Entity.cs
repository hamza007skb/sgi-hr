namespace Hrms.Core.Common;

/// <summary>Base for every persisted row.</summary>
public abstract class Entity
{
    public int Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>
/// A row owned by one client company. The DbContext stamps <see cref="CompanyId"/> on insert
/// and hides other companies' rows with a global query filter, so application code never
/// filters by company itself.
/// </summary>
public interface ITenantOwned
{
    int CompanyId { get; set; }
}

public abstract class TenantEntity : Entity, ITenantOwned
{
    public int CompanyId { get; set; }
}
