using Hrms.Core.Common;

namespace Hrms.Web.Models;

/// <summary>The permission checkboxes for a role (company role, template or platform role).</summary>
/// <param name="Catalogue">Permissions.Company or Permissions.Platform.</param>
/// <param name="Selected">The keys the role grants; "*" ticks everything.</param>
/// <param name="ReadOnly">Shown but not changeable (the locked administrator roles).</param>
public sealed record PermissionGridModel(IReadOnlyList<Permissions.Module> Catalogue, IReadOnlySet<string> Selected, bool ReadOnly = false)
{
    public bool Has(string key) => Selected.Contains(Permissions.All) || Selected.Contains(key);
}
