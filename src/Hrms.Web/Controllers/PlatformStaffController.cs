using System.ComponentModel.DataAnnotations;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// People who run the platform for every company, and what each may do. All platform staff use
/// two-step sign-in. They belong to no company.
/// </summary>
[Authorize(Policy = Policies.Platform)]
[Permission(Permissions.PlatformStaff)]
[Route("platform/staff/{action=Index}/{id?}")]
public class PlatformStaffController(HrmsDbContext db, UserManager<ApplicationUser> users, AccessService access, Services.Email.Notifier notifier) : AppController
{
    public record Row(ApplicationUser User, List<PlatformRole> Roles);

    public class Form
    {
        public string? Id { get; set; }
        [Required, StringLength(150), Display(Name = "Full name")] public string FullName { get; set; } = "";
        [Required, EmailAddress, StringLength(256), Display(Name = "Sign-in email")] public string Email { get; set; } = "";
        [StringLength(100, MinimumLength = 8, ErrorMessage = "The password must be at least 8 characters."), DataType(DataType.Password)]
        public string? Password { get; set; }
        [Display(Name = "Active: can sign in")] public bool IsActive { get; set; } = true;
        public List<int> RoleIds { get; set; } = [];
        [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public bool TwoFactorEnabled { get; set; }
        [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public DateTime? LastLoginUtc { get; set; }
    }

    private UserAccess Me => access.Current;
    /// <summary>Holds the locked platform administrator role.</summary>
    private bool IsPlatformAdmin => Me.PlatformPermissions.Contains(Permissions.All);

    private IQueryable<ApplicationUser> Staff() => db.Users.Where(u => u.CompanyId == null);

    public async Task<IActionResult> Index()
    {
        var list = await Staff().OrderBy(u => u.FullName).ToListAsync();
        var roles = await db.PlatformRoles.OrderBy(r => r.IsLocked ? 0 : 1).ThenBy(r => r.Name).ToListAsync();
        var links = await db.UserPlatformRoles.Select(x => new { x.UserId, x.PlatformRoleId }).ToListAsync();
        return View(list.Select(u => new Row(u, roles.Where(r => links.Any(l => l.UserId == u.Id && l.PlatformRoleId == r.Id)).ToList())).ToList());
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string? id)
    {
        var f = new Form();
        if (id is not null)
        {
            if (await Staff().FirstOrDefaultAsync(u => u.Id == id) is not { } u) return NotFound();
            f = new Form { Id = u.Id, FullName = u.FullName, Email = u.Email ?? "", IsActive = u.IsActive, TwoFactorEnabled = u.TwoFactorEnabled, LastLoginUtc = u.LastLoginUtc,
                RoleIds = await db.UserPlatformRoles.Where(x => x.UserId == u.Id).Select(x => x.PlatformRoleId).ToListAsync() };
        }
        await Lookups(f);
        return View(f);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Form f)
    {
        var existing = f.Id is null ? null : await Staff().FirstOrDefaultAsync(u => u.Id == f.Id);
        if (f.Id is not null && existing is null) return NotFound();
        if (existing is not null) (f.TwoFactorEnabled, f.LastLoginUtc) = (existing.TwoFactorEnabled, existing.LastLoginUtc);

        var roles = await db.PlatformRoles.ToListAsync();
        var chosen = roles.Where(r => f.RoleIds.Contains(r.Id)).ToList();
        var before = existing is null ? [] : await db.UserPlatformRoles.Where(x => x.UserId == existing.Id).Select(x => x.PlatformRoleId).ToListAsync();
        var wasAdmin = roles.Any(r => r.IsLocked && before.Contains(r.Id));
        var willBeAdmin = chosen.Any(r => r.IsLocked);
        var isSelf = existing?.Id == Me.UserId;

        if (chosen.Count == 0) ModelState.AddModelError(nameof(f.RoleIds), "Choose at least one platform role.");
        if ((wasAdmin || willBeAdmin) && !IsPlatformAdmin)
            ModelState.AddModelError("", "Only a platform administrator can change a platform administrator or give that role.");
        if (!IsPlatformAdmin && chosen.Where(r => !before.Contains(r.Id)).SelectMany(r => Permissions.Parse(r.Permissions)).Where(k => !Me.Can(k)).ToList() is { Count: > 0 } beyond)
            ModelState.AddModelError(nameof(f.RoleIds), $"You can't give a role with permissions you don't have yourself: {string.Join(", ", beyond.Distinct().Select(Permissions.Label))}.");
        if (isSelf && !f.IsActive) ModelState.AddModelError(nameof(f.IsActive), "You can't switch off your own login.");
        if (isSelf && !chosen.Any(r => Permissions.Grants(Permissions.Parse(r.Permissions), Permissions.PlatformStaff)))
            ModelState.AddModelError(nameof(f.RoleIds), "Keep a role that lets you manage platform staff, or you would lock yourself out of this page.");
        if (wasAdmin && (!willBeAdmin || !f.IsActive) && await OtherActiveAdminsAsync(existing!.Id) == 0)
            ModelState.AddModelError(nameof(f.RoleIds), "This is the only active platform administrator. Make someone else one first.");
        if (await users.FindByEmailAsync(f.Email.Trim()) is { } clash && clash.Id != f.Id)
            ModelState.AddModelError(nameof(f.Email), "Another login already uses this email.");
        if (existing is null && string.IsNullOrWhiteSpace(f.Password))
            ModelState.AddModelError(nameof(f.Password), "Give them a temporary password. They'll set up two-step sign-in when they first sign in.");
        if (!ModelState.IsValid) { await Lookups(f); return View(f); }

        await using var tx = await db.Database.BeginTransactionAsync();
        ApplicationUser u;
        string? issued = null; // a password chosen here, to email to its owner
        if (existing is null)
        {
            u = new ApplicationUser { UserName = f.Email.Trim(), Email = f.Email.Trim(), EmailConfirmed = true, FullName = f.FullName.Trim(), IsActive = f.IsActive };
            if (!Succeeded(await users.CreateAsync(u, f.Password!))) { await Lookups(f); return View(f); }
            issued = f.Password;
            // The marker every platform login carries; what it may do comes from its platform roles.
            await users.AddToRoleAsync(u, Roles.SuperAdmin);
        }
        else
        {
            u = existing;
            var emailChanged = !string.Equals(u.Email, f.Email.Trim(), StringComparison.OrdinalIgnoreCase);
            var deactivated = u.IsActive && !f.IsActive;
            (u.FullName, u.IsActive) = (f.FullName.Trim(), f.IsActive);
            if (emailChanged)
            {
                await users.SetEmailAsync(u, f.Email.Trim());
                u.EmailConfirmed = true;
                await users.SetUserNameAsync(u, f.Email.Trim());
            }
            if (!Succeeded(await users.UpdateAsync(u))) { await Lookups(f); return View(f); }
            if (!string.IsNullOrWhiteSpace(f.Password))
            {
                if (!Succeeded(await users.ResetPasswordAsync(u, await users.GeneratePasswordResetTokenAsync(u), f.Password))) { await Lookups(f); return View(f); }
                db.AddAuditEvent(AuditAction.PasswordReset, $"Password set for platform login {u.Email} by {CurrentUserName}", null, entityType: nameof(ApplicationUser), entityId: u.Id);
                if (!isSelf) issued = f.Password;
            }
            if (emailChanged || deactivated) await users.UpdateSecurityStampAsync(u);
        }
        var current = await db.UserPlatformRoles.Where(x => x.UserId == u.Id).ToListAsync();
        db.UserPlatformRoles.RemoveRange(current.Where(x => !chosen.Any(r => r.Id == x.PlatformRoleId)));
        foreach (var r in chosen.Where(r => !current.Any(x => x.PlatformRoleId == r.Id)))
            db.UserPlatformRoles.Add(new UserPlatformRole { UserId = u.Id, PlatformRoleId = r.Id });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var sent = issued is null ? "" : " " + await Services.Email.AccountLinks.SendSignInDetailsAsync(users, notifier, u, issued, isNew: existing is null);
        Success($"Platform login for {u.FullName} saved.{sent}");
        return RedirectToAction(nameof(Index));

        bool Succeeded(IdentityResult result)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return result.Succeeded;
        }
    }

    [HttpPost]
    public async Task<IActionResult> ResetTwoFactor(string id)
    {
        if (await Staff().FirstOrDefaultAsync(u => u.Id == id) is not { } u) return NotFound();
        if (u.Id == Me.UserId) { Error("Use Two-step sign-in in your own menu to move to a new phone."); return RedirectToAction(nameof(Edit), new { id }); }
        var isAdmin = await db.UserPlatformRoles.AnyAsync(x => x.UserId == id && x.PlatformRole!.IsLocked);
        if (isAdmin && !IsPlatformAdmin) { Error("Only a platform administrator can reset another administrator's two-step sign-in."); return RedirectToAction(nameof(Edit), new { id }); }
        await TwoFactorReset.ClearAsync(users, u);
        db.AddAuditEvent(AuditAction.TwoFactorReset, $"Two-step sign-in reset for platform login {u.Email} by {CurrentUserName}", null, entityType: nameof(ApplicationUser), entityId: u.Id);
        await db.SaveChangesAsync();
        Success($"Two-step sign-in reset for {u.FullName}.");
        return RedirectToAction(nameof(Edit), new { id });
    }

    private Task<int> OtherActiveAdminsAsync(string userId)
    {
        var admins = db.UserPlatformRoles.Where(x => x.PlatformRole!.IsLocked).Select(x => x.UserId);
        return Staff().CountAsync(u => u.Id != userId && u.IsActive && admins.Contains(u.Id));
    }

    private async Task Lookups(Form f)
    {
        ViewBag.Roles = await db.PlatformRoles.OrderBy(r => r.IsLocked ? 0 : 1).ThenBy(r => r.Name).ToListAsync();
        ViewBag.IsSelf = f.Id is not null && f.Id == Me.UserId;
        ViewBag.IsPlatformAdmin = IsPlatformAdmin;
        ViewBag.HoldsAdmin = f.Id is not null && await db.UserPlatformRoles.AnyAsync(x => x.UserId == f.Id && x.PlatformRole!.IsLocked);
    }
}

/// <summary>Platform roles: named sets of platform permissions, given to platform staff.</summary>
[Authorize(Policy = Policies.Platform)]
[Permission(Permissions.PlatformStaff)]
[Route("platform/roles/{action=Index}/{id?}")]
public class PlatformRolesController(HrmsDbContext db, AccessService access) : AppController
{
    public record Row(PlatformRole Role, int Logins);

    private UserAccess Me => access.Current;
    private bool IsPlatformAdmin => Me.PlatformPermissions.Contains(Permissions.All);

    public async Task<IActionResult> Index()
    {
        var counts = await db.UserPlatformRoles.GroupBy(x => x.PlatformRoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var roles = await db.PlatformRoles.OrderBy(r => r.IsLocked ? 0 : 1).ThenBy(r => r.Name).ToListAsync();
        return View(roles.Select(r => new Row(r, counts.GetValueOrDefault(r.Id))).ToList());
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int? id) =>
        id is null ? View(new PlatformRole()) : await db.PlatformRoles.FindAsync(id) is { } r ? View(r) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Edit(int id, string? name, string? description, List<string>? permissions)
    {
        var role = id == 0 ? null : await db.PlatformRoles.FindAsync(id);
        if (id != 0 && role is null) return NotFound();
        if (role is { IsLocked: true }) { Error("The platform administrator role always has everything and can't be changed."); return RedirectToAction(nameof(Index)); }

        var draft = new PlatformRole { Id = id, Name = name?.Trim() ?? "", Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Permissions = Permissions.Format(permissions ?? [], Permissions.Platform) };
        var granted = Permissions.Parse(draft.Permissions);
        var before = Permissions.Parse(role?.Permissions);
        if (draft.Name.Length == 0) ModelState.AddModelError(nameof(name), "Give the role a name.");
        else if (draft.Name.Length > 100) ModelState.AddModelError(nameof(name), "At most 100 characters.");
        else if (await db.PlatformRoles.AnyAsync(r => r.Name == draft.Name && r.Id != id)) ModelState.AddModelError(nameof(name), "Another role has this name.");
        if (!IsPlatformAdmin && granted.Except(before).Where(k => !Me.Can(k)).ToList() is { Count: > 0 } beyond)
            ModelState.AddModelError("", $"You can't give permissions you don't have yourself: {string.Join(", ", beyond.Select(Permissions.Label))}.");
        if (role is not null && before.Contains(Permissions.PlatformStaff) && !granted.Contains(Permissions.PlatformStaff)
            && await db.UserPlatformRoles.AnyAsync(x => x.PlatformRoleId == id && x.UserId == Me.UserId)
            && !(await db.UserPlatformRoles.Where(x => x.UserId == Me.UserId && x.PlatformRoleId != id).Select(x => x.PlatformRole!.Permissions).ToListAsync())
                .Any(p => Permissions.Grants(Permissions.Parse(p), Permissions.PlatformStaff)))
            ModelState.AddModelError("", "You hold this role and it's your only way to manage platform staff. Keep Platform staff: Manage.");
        if (!ModelState.IsValid) return View(draft);

        if (role is null) { role = new PlatformRole(); db.PlatformRoles.Add(role); }
        (role.Name, role.Description, role.Permissions) = (draft.Name, draft.Description, draft.Permissions);
        await db.SaveChangesAsync();
        Success($"Platform role {role.Name} saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        if (await db.PlatformRoles.FindAsync(id) is not { } role) return NotFound();
        var holders = await db.UserPlatformRoles.CountAsync(x => x.PlatformRoleId == id);
        if (role.IsLocked) Error("The platform administrator role can't be deleted.");
        else if (holders > 0) Error($"{holders} login(s) hold {role.Name}. Give them another role first.");
        else { db.PlatformRoles.Remove(role); await db.SaveChangesAsync(); Success($"Platform role {role.Name} deleted."); }
        return RedirectToAction(nameof(Index));
    }
}
