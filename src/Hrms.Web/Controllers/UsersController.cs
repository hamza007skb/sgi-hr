using System.ComponentModel.DataAnnotations;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Access;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>A company's logins: their roles, what employees they see, and two-step sign-in.</summary>
[Authorize]
[Route("setup/users/{action=Index}/{id?}")]
[Route("platform/companies/{companyId:int}/users/{action=Index}/{id?}")]
public class UsersController(HrmsDbContext db, UserManager<ApplicationUser> users, Services.Email.Notifier notifier, AccessService access, ActAsCompanyService actAs)
    : CompanyAccessController(db, access, actAs)
{
    public record Row(ApplicationUser User, List<AccessRole> Roles, string? EmployeeCode, string DataAccess);

    public class Form
    {
        public string? Id { get; set; }
        [Required, StringLength(150), Display(Name = "Full name")] public string FullName { get; set; } = "";
        [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
        [StringLength(100, MinimumLength = 8, ErrorMessage = "The password must be at least 8 characters."), DataType(DataType.Password), Display(Name = "Password")]
        public string? Password { get; set; }
        [Display(Name = "Linked employee")] public int? EmployeeId { get; set; }
        public List<int> RoleIds { get; set; } = [];
        [Display(Name = "Active: can sign in")] public bool IsActive { get; set; } = true;
        /// <summary>False: every employee. True: only the branches and departments below.</summary>
        public bool LimitData { get; set; }
        public List<int> BranchIds { get; set; } = [];
        public List<int> DepartmentIds { get; set; } = [];
        /// <summary>Shown only; never read back from the form.</summary>
        [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public bool TwoFactorEnabled { get; set; }
        [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public DateTime? LastLoginUtc { get; set; }
    }

    public async Task<IActionResult> Index(string? q, int? roleId, string? status)
    {
        var query = CompanyUsers();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(u => u.FullName.Contains(q) || u.Email!.Contains(q));
        if (status == "active") query = query.Where(u => u.IsActive);
        else if (status == "disabled") query = query.Where(u => !u.IsActive);
        var roleLinks = CompanyRoleLinks();
        if (roleId is { } rid) query = query.Where(u => roleLinks.Any(x => x.UserId == u.Id && x.AccessRoleId == rid));
        var list = await query.OrderBy(u => u.FullName).ToListAsync();

        var roles = await CompanyRoles().OrderBy(r => r.IsLocked ? 0 : 1).ThenBy(r => r.Name).ToListAsync();
        var links = await CompanyRoleLinks().Select(x => new { x.UserId, x.AccessRoleId }).ToListAsync();
        var codes = await CompanyEmployees().Where(e => e.UserId != null).Select(e => new { e.UserId, e.EmployeeCode }).ToListAsync();
        var branches = await CompanyBranches().ToDictionaryAsync(b => b.Id, b => b.Name);
        var departments = await CompanyDepartments().ToDictionaryAsync(d => d.Id, d => d.Name);
        var rows = list.Select(u => new Row(u,
            roles.Where(r => links.Any(l => l.UserId == u.Id && l.AccessRoleId == r.Id)).ToList(),
            codes.FirstOrDefault(c => c.UserId == u.Id)?.EmployeeCode,
            DescribeDataAccess(u, branches, departments))).ToList();

        ViewBag.Roles = roles;
        (ViewBag.Q, ViewBag.RoleId, ViewBag.Status) = (q, roleId, status);
        return View(rows);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(string? id)
    {
        var f = new Form();
        if (id is not null)
        {
            if (await FindAsync(id) is not { } u) return NotFound();
            f = new Form
            {
                Id = u.Id, FullName = u.FullName, Email = u.Email ?? "", EmployeeId = u.EmployeeId, IsActive = u.IsActive,
                TwoFactorEnabled = u.TwoFactorEnabled, LastLoginUtc = u.LastLoginUtc,
                RoleIds = await CompanyRoleLinks().Where(x => x.UserId == u.Id).Select(x => x.AccessRoleId).ToListAsync(),
                BranchIds = [.. UserAccess.ParseIds(u.AccessBranchIds)], DepartmentIds = [.. UserAccess.ParseIds(u.AccessDepartmentIds)],
            };
            f.LimitData = f.BranchIds.Count > 0 || f.DepartmentIds.Count > 0;
        }
        else if (await CompanyRoles().FirstOrDefaultAsync(r => r.SystemKey == Roles.Employee) is { } self) f.RoleIds = [self.Id];
        await Lookups(f);
        return View(f);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Form f)
    {
        var existing = f.Id is null ? null : await FindAsync(f.Id);
        if (f.Id is not null && existing is null) return NotFound();
        if (existing is not null) (f.TwoFactorEnabled, f.LastLoginUtc) = (existing.TwoFactorEnabled, existing.LastLoginUtc);

        var roles = await CompanyRoles().ToListAsync();
        var chosen = roles.Where(r => f.RoleIds.Contains(r.Id)).ToList();
        var before = existing is null ? [] : await CompanyRoleLinks().Where(x => x.UserId == existing.Id).Select(x => x.AccessRoleId).ToListAsync();
        var wasAdmin = roles.Any(r => r.IsLocked && before.Contains(r.Id));
        var willBeAdmin = chosen.Any(r => r.IsLocked);
        var isSelf = existing is not null && !PlatformMode && existing.Id == Me.UserId;

        if (chosen.Count == 0) ModelState.AddModelError(nameof(f.RoleIds), "Choose at least one role. For self-service only, choose Employee (self-service).");
        if ((wasAdmin || willBeAdmin) && !CanManageAdmins)
            ModelState.AddModelError("", "Only a company administrator can change an administrator's login or give the administrator role.");
        if (isSelf && !f.IsActive) ModelState.AddModelError(nameof(f.IsActive), "You can't switch off your own login.");
        if (isSelf && wasAdmin && !willBeAdmin) ModelState.AddModelError(nameof(f.RoleIds), "You can't take away your own administrator role. Ask another administrator.");
        if (isSelf && !chosen.Any(r => Permissions.Grants(Permissions.Parse(r.Permissions), Permissions.AccessManage)))
            ModelState.AddModelError(nameof(f.RoleIds), "Keep a role that lets you manage access, or you would lock yourself out of this page.");
        if (wasAdmin && (!willBeAdmin || !f.IsActive) && await OtherActiveAdminsAsync(existing!.Id) == 0)
            ModelState.AddModelError(nameof(f.RoleIds), "This is the company's only active administrator. Make someone else an administrator first.");

        if (await users.FindByEmailAsync(f.Email.Trim()) is { } clash && clash.Id != f.Id)
            ModelState.AddModelError(nameof(f.Email), "Another login already uses this email.");
        if (f.EmployeeId is { } empId)
        {
            var emp = await CompanyEmployees().FirstOrDefaultAsync(e => e.Id == empId);
            if (emp is null) ModelState.AddModelError(nameof(f.EmployeeId), "Unknown employee.");
            else if (emp.UserId is not null && emp.UserId != f.Id) ModelState.AddModelError(nameof(f.EmployeeId), $"{emp.FullName} already has another login.");
        }

        // Data access: only ids of this company count.
        var branchIds = f.LimitData ? await CompanyBranches().Where(b => f.BranchIds.Contains(b.Id)).Select(b => b.Id).ToListAsync() : [];
        var departmentIds = f.LimitData ? await CompanyDepartments().Where(d => f.DepartmentIds.Contains(d.Id)).Select(d => d.Id).ToListAsync() : [];
        if (f.LimitData && branchIds.Count == 0 && departmentIds.Count == 0)
            ModelState.AddModelError(nameof(f.LimitData), "Choose the branches or departments this login may see, or choose All employees.");
        if (!ModelState.IsValid) { await Lookups(f); return View(f); }

        ApplicationUser u;
        string? issued = null; // a password someone other than the owner chose, to email to them
        await using var tx = await db.Database.BeginTransactionAsync();
        if (existing is null)
        {
            u = new ApplicationUser { UserName = f.Email.Trim(), Email = f.Email.Trim(), EmailConfirmed = true, CompanyId = TargetCompanyId };
            Apply(u);
            issued = string.IsNullOrWhiteSpace(f.Password) ? Services.Email.AccountLinks.TemporaryPassword() : f.Password;
            var created = await users.CreateAsync(u, issued);
            if (!created.Succeeded) return await Fail(f, created);
        }
        else
        {
            u = existing;
            var wasActive = u.IsActive;
            var oldEmployee = u.EmployeeId;
            var emailChanged = !string.Equals(u.Email, f.Email.Trim(), StringComparison.OrdinalIgnoreCase);
            Apply(u);
            if (emailChanged)
            {
                await users.SetEmailAsync(u, f.Email.Trim());
                u.EmailConfirmed = true;
                await users.SetUserNameAsync(u, f.Email.Trim());
            }
            var updated = await users.UpdateAsync(u);
            if (!updated.Succeeded) return await Fail(f, updated);
            if (!string.IsNullOrWhiteSpace(f.Password))
            {
                var reset = await users.ResetPasswordAsync(u, await users.GeneratePasswordResetTokenAsync(u), f.Password);
                if (!reset.Succeeded) return await Fail(f, reset);
                db.AddAuditEvent(AuditAction.PasswordReset, $"Password set for {u.FullName} by {CurrentUserName}", TargetCompanyId,
                    entityType: nameof(ApplicationUser), entityId: u.Id, employeeId: u.EmployeeId).ActorIsSupport = PlatformMode;
                if (!isSelf) issued = f.Password;
            }
            if ((wasActive && !u.IsActive) || emailChanged) await users.UpdateSecurityStampAsync(u); // signs them out everywhere
            if (oldEmployee is { } old && old != u.EmployeeId)
                await CompanyEmployees().Where(e => e.Id == old).ExecuteUpdateAsync(s => s.SetProperty(e => e.UserId, (string?)null));
        }

        // Roles: add the new ones, take away the rest.
        var current = await CompanyRoleLinks().Where(x => x.UserId == u.Id).ToListAsync();
        db.UserAccessRoles.RemoveRange(current.Where(x => !chosen.Any(r => r.Id == x.AccessRoleId)));
        foreach (var r in chosen.Where(r => !current.Any(x => x.AccessRoleId == r.Id)))
            db.UserAccessRoles.Add(new UserAccessRole { CompanyId = TargetCompanyId, UserId = u.Id, AccessRoleId = r.Id });
        await db.SaveChangesAsync();
        if (u.EmployeeId is { } linked)
            await CompanyEmployees().Where(e => e.Id == linked).ExecuteUpdateAsync(s => s.SetProperty(e => e.UserId, u.Id));
        await tx.CommitAsync();

        var sent = issued is null ? "" : " " + await Services.Email.AccountLinks.SendSignInDetailsAsync(users, notifier, u, issued, isNew: existing is null);
        Success($"Login for {u.FullName} saved.{sent}");
        return RedirectToAction(nameof(Index), Route());

        void Apply(ApplicationUser x)
        {
            x.FullName = f.FullName.Trim();
            x.EmployeeId = f.EmployeeId;
            x.IsActive = f.IsActive;
            x.AccessBranchIds = UserAccess.FormatIds(branchIds);
            x.AccessDepartmentIds = UserAccess.FormatIds(departmentIds);
        }
    }

    /// <summary>For a lost phone with no recovery codes left. They set it up again at their next sign-in.</summary>
    [HttpPost]
    public async Task<IActionResult> ResetTwoFactor(string id)
    {
        if (await FindAsync(id) is not { } u) return NotFound();
        if (!PlatformMode && u.Id == Me.UserId)
        {
            Error("Use Two-step sign-in in your own menu to move to a new phone.");
            return RedirectToAction(nameof(Edit), Route(new { id }));
        }
        if (await IsAdminAsync(u.Id) && !CanManageAdmins)
        {
            Error("Only a company administrator can reset an administrator's two-step sign-in.");
            return RedirectToAction(nameof(Edit), Route(new { id }));
        }
        await TwoFactorReset.ClearAsync(users, u);
        db.AddAuditEvent(AuditAction.TwoFactorReset, $"Two-step sign-in reset for {u.FullName} by {CurrentUserName}", TargetCompanyId,
            entityType: nameof(ApplicationUser), entityId: u.Id, employeeId: u.EmployeeId).ActorIsSupport = PlatformMode;
        await db.SaveChangesAsync();
        Success($"Two-step sign-in reset for {u.FullName}. Their old authenticator and recovery codes no longer work.");
        return RedirectToAction(nameof(Edit), Route(new { id }));
    }

    private async Task<IActionResult> Fail(Form f, IdentityResult result)
    {
        foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
        await Lookups(f);
        return View(nameof(Edit), f);
    }

    private Task<ApplicationUser?> FindAsync(string id) => CompanyUsers().FirstOrDefaultAsync(u => u.Id == id);

    private Task<bool> IsAdminAsync(string userId) => CompanyRoleLinks().AnyAsync(x => x.UserId == userId && x.AccessRole!.IsLocked);

    private Task<int> OtherActiveAdminsAsync(string userId)
    {
        var links = CompanyRoleLinks();
        return CompanyUsers().CountAsync(u => u.Id != userId && u.IsActive && links.Any(x => x.UserId == u.Id && x.AccessRole!.IsLocked));
    }

    private async Task Lookups(Form f)
    {
        ViewBag.Roles = await CompanyRoles().OrderBy(r => r.IsLocked ? 0 : 1).ThenBy(r => r.Name).ToListAsync();
        ViewBag.Employees = new SelectList(await CompanyEmployees().Where(e => e.Status != EmployeeStatus.Separated || e.Id == f.EmployeeId).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
        ViewBag.Branches = await CompanyBranches().Where(b => b.IsActive || f.BranchIds.Contains(b.Id)).OrderBy(b => b.Name).ToListAsync();
        ViewBag.Departments = await CompanyDepartments().Where(d => d.IsActive || f.DepartmentIds.Contains(d.Id)).OrderBy(d => d.Name).ToListAsync();
        ViewBag.IsSelf = f.Id is not null && !PlatformMode && f.Id == Me.UserId;
        ViewBag.HoldsAdmin = f.Id is not null && await IsAdminAsync(f.Id);
    }
}
