using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// The roles every new company starts with. A company's copy is its own: changing a template
/// doesn't change companies that already exist, unless a template is added to them on purpose.
/// </summary>
[Authorize(Policy = Policies.Platform)]
[Permission(Permissions.PlatformTemplates)]
[Route("platform/templates/{action=Index}/{id?}")]
public class RoleTemplatesController(HrmsDbContext db) : AppController
{
    public record Row(RoleTemplate Template, int Companies, int MissingFrom);

    public async Task<IActionResult> Index()
    {
        var templates = await db.RoleTemplates.OrderBy(t => t.DisplayOrder).ThenBy(t => t.Name).ToListAsync();
        var companies = await db.Companies.CountAsync();
        var roles = await db.AccessRoles.IgnoreQueryFilters().Select(r => new { r.CompanyId, r.Name, r.SystemKey }).ToListAsync();
        ViewBag.CompanyCount = companies;
        return View(templates.Select(t =>
        {
            var having = roles.Where(r => r.Name == t.Name || (t.Key != null && r.SystemKey == t.Key)).Select(r => r.CompanyId).Distinct().Count();
            return new Row(t, having, companies - having);
        }).ToList());
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id is null) return View(new RoleTemplate { DisplayOrder = (await db.RoleTemplates.MaxAsync(t => (int?)t.DisplayOrder) ?? 0) + 10 });
        return await db.RoleTemplates.FindAsync(id) is { } t ? View(t) : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, string? name, string? description, bool requireTwoFactor, bool isActive, int displayOrder, List<string>? permissions)
    {
        var t = id == 0 ? null : await db.RoleTemplates.FindAsync(id);
        if (id != 0 && t is null) return NotFound();
        var draft = new RoleTemplate
        {
            Id = id, Key = t?.Key, Name = name?.Trim() ?? "", Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            RequireTwoFactor = requireTwoFactor, IsActive = isActive, DisplayOrder = displayOrder,
            Permissions = Permissions.Format(permissions ?? [], Permissions.Company),
        };
        if (draft.Name.Length == 0) ModelState.AddModelError(nameof(name), "Give the template a name.");
        else if (draft.Name.Length > 100) ModelState.AddModelError(nameof(name), "At most 100 characters.");
        else if (draft.Name.Equals(Services.Access.AccessSeeder.CompanyAdminName, StringComparison.OrdinalIgnoreCase))
            ModelState.AddModelError(nameof(name), "Every company already has its own locked Company administrator role.");
        else if (await db.RoleTemplates.AnyAsync(x => x.Name == draft.Name && x.Id != id)) ModelState.AddModelError(nameof(name), "Another template has this name.");
        if (draft.Description is { Length: > 300 }) ModelState.AddModelError(nameof(description), "At most 300 characters.");
        if (!ModelState.IsValid) return View(draft);

        if (t is null) { t = new RoleTemplate(); db.RoleTemplates.Add(t); }
        (t.Name, t.Description, t.RequireTwoFactor, t.IsActive, t.DisplayOrder, t.Permissions) =
            (draft.Name, draft.Description, draft.RequireTwoFactor, draft.IsActive, draft.DisplayOrder, draft.Permissions);
        await db.SaveChangesAsync();
        Success($"Template {t.Name} saved. New companies start with it{(t.IsActive ? "" : " once it's switched on")}; existing companies keep their own roles.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        if (await db.RoleTemplates.FindAsync(id) is not { } t) return NotFound();
        db.RoleTemplates.Remove(t);
        await db.SaveChangesAsync();
        Success($"Template {t.Name} deleted. Companies that already have the role keep it.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Adds the template as a role to every company that has no role of that name (or started from it).</summary>
    [HttpPost]
    public async Task<IActionResult> AddToCompanies(int id)
    {
        if (await db.RoleTemplates.FindAsync(id) is not { } t) return NotFound();
        var have = await db.AccessRoles.IgnoreQueryFilters().Where(r => r.Name == t.Name || (t.Key != null && r.SystemKey == t.Key))
            .Select(r => r.CompanyId).Distinct().ToListAsync();
        var missing = await db.Companies.Where(c => !have.Contains(c.Id)).Select(c => c.Id).ToListAsync();
        foreach (var companyId in missing)
            db.AccessRoles.Add(new AccessRole { CompanyId = companyId, Name = t.Name, Description = t.Description, SystemKey = t.Key, RequireTwoFactor = t.RequireTwoFactor, Permissions = t.Permissions });
        db.AddAuditEvent(AuditAction.Created, $"Role template {t.Name} added to {missing.Count} compan{(missing.Count == 1 ? "y" : "ies")}", null);
        await db.SaveChangesAsync();
        Success(missing.Count == 0 ? "Every company already has this role." : $"{t.Name} added to {missing.Count} compan{(missing.Count == 1 ? "y" : "ies")}. Nobody holds it there until their administrators give it out.");
        return RedirectToAction(nameof(Index));
    }
}
