using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Services.Access;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>A company's roles: named sets of permissions, given to logins on the Users screen.</summary>
[Authorize]
[Route("setup/roles/{action=Index}/{id?}")]
[Route("platform/companies/{companyId:int}/roles/{action=Index}/{id?}")]
public class AccessRolesController(HrmsDbContext db, AccessService access, ActAsCompanyService actAs) : CompanyAccessController(db, access, actAs)
{
    public record Row(AccessRole Role, int Logins);

    public async Task<IActionResult> Index()
    {
        var counts = await CompanyRoleLinks().GroupBy(x => x.AccessRoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var roles = await CompanyRoles().OrderBy(r => r.IsLocked ? 0 : 1).ThenBy(r => r.Name).ToListAsync();
        return View(roles.Select(r => new Row(r, counts.GetValueOrDefault(r.Id))).ToList());
    }

    /// <param name="copyFrom">Start a new role as a copy of this one.</param>
    [HttpGet]
    public async Task<IActionResult> Edit(int? id, int? copyFrom)
    {
        AccessRole role;
        if (id is { } rid)
        {
            if (await CompanyRoles().FirstOrDefaultAsync(r => r.Id == rid) is not { } found) return NotFound();
            role = found;
        }
        else if (copyFrom is { } source && await CompanyRoles().FirstOrDefaultAsync(r => r.Id == source) is { } original)
            role = new AccessRole { Name = $"{original.Name} (copy)", Description = original.Description, RequireTwoFactor = original.RequireTwoFactor,
                Permissions = original.IsLocked ? Permissions.Format(Permissions.CompanyKeys, Permissions.Company) : original.Permissions };
        else role = new AccessRole();
        await Holders(role.Id);
        return View(role);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, string? name, string? description, bool requireTwoFactor, List<string>? permissions)
    {
        AccessRole? role = id == 0 ? null : await CompanyRoles().FirstOrDefaultAsync(r => r.Id == id);
        if (id != 0 && role is null) return NotFound();
        if (role is { IsLocked: true })
        {
            Error("The company administrator role always has everything and can't be changed.");
            return RedirectToAction(nameof(Index), Route());
        }

        var draft = new AccessRole { Id = id, Name = name?.Trim() ?? "", Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            RequireTwoFactor = requireTwoFactor, Permissions = Permissions.Format(permissions ?? [], Permissions.Company) };
        var granted = Permissions.Parse(draft.Permissions);
        var before = Permissions.Parse(role?.Permissions);

        if (draft.Name.Length == 0) ModelState.AddModelError(nameof(name), "Give the role a name.");
        else if (draft.Name.Length > 100) ModelState.AddModelError(nameof(name), "At most 100 characters.");
        else if (await CompanyRoles().AnyAsync(r => r.Name == draft.Name && r.Id != id)) ModelState.AddModelError(nameof(name), "Another role has this name.");
        if (draft.Description is { Length: > 300 }) ModelState.AddModelError(nameof(description), "At most 300 characters.");
        // Someone who isn't an administrator can only hand out what they have themselves.
        if (!CanManageAdmins && granted.Except(before).Where(k => !Me.Can(k)).ToList() is { Count: > 0 } beyond)
            ModelState.AddModelError("", $"You can't give permissions you don't have yourself: {Describe(beyond)}.");
        // Nor edit away their own way back in.
        if (!PlatformMode && role is not null && !granted.Contains(Permissions.AccessManage) && before.Contains(Permissions.AccessManage)
            && await HoldsAsync(role.Id) && !await OtherRoleGrantsAccessManageAsync(role.Id))
            ModelState.AddModelError("", "You hold this role and it's your only way to manage access. Keep Users & access: Manage, or you'd lock yourself out.");
        if (!ModelState.IsValid) { await Holders(id); return View(draft); }

        if (role is null)
        {
            role = new AccessRole { CompanyId = TargetCompanyId };
            db.AccessRoles.Add(role);
        }
        (role.Name, role.Description, role.RequireTwoFactor, role.Permissions) = (draft.Name, draft.Description, draft.RequireTwoFactor, draft.Permissions);
        await db.SaveChangesAsync();
        Success($"Role {role.Name} saved. It applies to its logins from their next click; a two-step requirement within a few minutes.");
        return RedirectToAction(nameof(Index), Route());
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        if (await CompanyRoles().FirstOrDefaultAsync(r => r.Id == id) is not { } role) return NotFound();
        var holders = await CompanyRoleLinks().CountAsync(x => x.AccessRoleId == id);
        if (role.IsLocked) Error("The company administrator role can't be deleted.");
        else if (holders > 0) Error($"{holders} login(s) hold {role.Name}. Give them another role first, then delete it.");
        else
        {
            db.AccessRoles.Remove(role);
            await db.SaveChangesAsync();
            Success($"Role {role.Name} deleted.");
        }
        return RedirectToAction(nameof(Index), Route());
    }

    private Task<bool> HoldsAsync(int roleId) => CompanyRoleLinks().AnyAsync(x => x.AccessRoleId == roleId && x.UserId == Me.UserId);

    private async Task<bool> OtherRoleGrantsAccessManageAsync(int roleId) =>
        (await CompanyRoleLinks().Where(x => x.UserId == Me.UserId && x.AccessRoleId != roleId).Select(x => x.AccessRole!.Permissions).ToListAsync())
        .Any(p => Permissions.Grants(Permissions.Parse(p), Permissions.AccessManage));

    private static string Describe(IEnumerable<string> keys) => string.Join(", ", keys.Select(Permissions.Label));

    private async Task Holders(int roleId)
    {
        var ids = await CompanyRoleLinks().Where(x => x.AccessRoleId == roleId).Select(x => x.UserId).ToListAsync();
        ViewBag.Holders = roleId == 0 ? [] : await CompanyUsers().Where(u => ids.Contains(u.Id)).OrderBy(u => u.FullName).ToListAsync();
    }
}
