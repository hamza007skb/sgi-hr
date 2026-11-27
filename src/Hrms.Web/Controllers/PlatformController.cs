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
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>Platform operator screens: client companies and their subscriptions.</summary>
[Authorize(Policy = Policies.Platform)]
[Route("platform/{action=Index}/{id?}")]
public class PlatformController(HrmsDbContext db, UserManager<ApplicationUser> users, ActAsCompanyService actAs,
    DbContextOptions<HrmsDbContext> options, Services.Email.Notifier notifier) : AppController
{
    public record CompanyRow(Company Company, int Employees, int Users);

    public class NewCompanyModel
    {
        [Required, StringLength(200)] public string Name { get; set; } = "";
        [Required, StringLength(40), RegularExpression("^[a-z0-9-]+$", ErrorMessage = "Lowercase letters, digits and hyphens only.")]
        public string Code { get; set; } = "";
        [Required, StringLength(80)] public string Country { get; set; } = "";
        [Required, StringLength(3, MinimumLength = 3), Display(Name = "Currency (ISO code)")] public string CurrencyCode { get; set; } = "USD";
        [Required, Display(Name = "Time zone")] public string TimeZoneId { get; set; } = "UTC";
        [Range(1, 100_000), Display(Name = "Licensed employees")] public int MaxEmployees { get; set; } = 50;
        [Display(Name = "Pay frequency")] public PayFrequency PayFrequency { get; set; } = PayFrequency.Monthly;

        [Required, StringLength(150), Display(Name = "Administrator name")] public string AdminName { get; set; } = "";
        [Required, EmailAddress, Display(Name = "Administrator email")] public string AdminEmail { get; set; } = "";
        [Required, MinLength(8), DataType(DataType.Password), Display(Name = "Temporary password")] public string AdminPassword { get; set; } = "";
    }

    /// <summary>
    /// Platform screens run outside any company. Opening one while acting for a company ends
    /// that session first; otherwise the write guard in the DbContext would refuse, correctly,
    /// to create another company's rows under the acting company.
    /// </summary>
    public override async Task OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context, Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
    {
        if (User.IsActingAsCompany() && context.ActionDescriptor.RouteValues["action"] != nameof(Leave))
        {
            await EndSupportAsync();
            context.Result = HttpMethods.IsGet(Request.Method)
                ? Redirect(Request.Path + Request.QueryString)
                : RedirectToAction(nameof(Index));
            return;
        }
        await next();
    }

    /// <summary>The company sees in its own audit log when the platform operator was inside it.</summary>
    private async Task EndSupportAsync()
    {
        if (User.CompanyId() is { } acting)
        {
            db.AddAuditEvent(AuditAction.SupportAccessEnded, "Platform administrator left the company", acting);
            await db.SaveChangesAsync();
        }
        actAs.Stop(Response);
    }

    [Permission(Permissions.PlatformCompaniesView)]
    public async Task<IActionResult> Index()
    {
        var employees = await db.Employees.IgnoreQueryFilters().Where(e => e.Status != EmployeeStatus.Separated)
            .GroupBy(e => e.CompanyId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var userCounts = await db.Users.Where(u => u.CompanyId != null)
            .GroupBy(u => u.CompanyId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var rows = (await db.Companies.OrderBy(c => c.Name).ToListAsync())
            .Select(c => new CompanyRow(c, employees.GetValueOrDefault(c.Id), userCounts.GetValueOrDefault(c.Id))).ToList();
        return View(rows);
    }

    [HttpGet, Permission(Permissions.PlatformCompaniesManage)]
    public IActionResult Create() => View(new NewCompanyModel());

    [HttpPost, Permission(Permissions.PlatformCompaniesManage)]
    public async Task<IActionResult> Create(NewCompanyModel m)
    {
        m.Code = m.Code.Trim().ToLowerInvariant();
        if (await db.Companies.AnyAsync(c => c.Code == m.Code)) ModelState.AddModelError(nameof(m.Code), "That code is already taken.");
        if (await users.FindByEmailAsync(m.AdminEmail) is not null) ModelState.AddModelError(nameof(m.AdminEmail), "A login with this email already exists.");
        if (!IsKnownTimeZone(m.TimeZoneId)) ModelState.AddModelError(nameof(m.TimeZoneId), "Unknown time zone.");
        if (!ModelState.IsValid) return View(m);

        await using var tx = await db.Database.BeginTransactionAsync();
        var company = new Company
        {
            Name = m.Name.Trim(), Code = m.Code, Country = m.Country.Trim(), CurrencyCode = m.CurrencyCode.ToUpperInvariant(),
            TimeZoneId = m.TimeZoneId, MaxEmployees = m.MaxEmployees, PayFrequency = m.PayFrequency,
            EmployeeCodePrefix = new string(m.Code.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant() is { Length: > 0 } p ? p : "EMP"
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        // Every company starts with a head office, so employees can be created straight away.
        db.Branches.Add(new Branch { CompanyId = company.Id, Name = "Head Office", IsHeadOffice = true });
        await db.SaveChangesAsync();

        var admin = new ApplicationUser { UserName = m.AdminEmail, Email = m.AdminEmail, EmailConfirmed = true, FullName = m.AdminName, CompanyId = company.Id };
        var created = await users.CreateAsync(admin, m.AdminPassword);
        if (!created.Succeeded)
        {
            foreach (var e in created.Errors) ModelState.AddModelError(nameof(m.AdminPassword), e.Description);
            return View(m); // transaction rolls back on dispose
        }
        await tx.CommitAsync();

        await using (var tenantDb = new HrmsDbContext(options, new FixedTenantContext(company.Id)))
        {
            await Services.Time.CompanyDefaults.EnsureAsync(tenantDb);
            // Its roles (the locked administrator role plus the platform templates), and the first administrator in it.
            await AccessSeeder.EnsureCompanyAsync(tenantDb);
            await AccessSeeder.GrantAsync(tenantDb, admin.Id, Roles.CompanyAdmin);
        }
        var sent = await Services.Email.AccountLinks.SendSignInDetailsAsync(users, notifier, admin, m.AdminPassword, isNew: true);

        Success($"{company.Name} created. {m.AdminEmail} can now sign in. {sent}");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet, Permission(Permissions.PlatformCompaniesView)]
    public async Task<IActionResult> Edit(int id)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return NotFound();
        ViewBag.Admins = await AdminsAsync(id);
        return View(company);
    }

    /// <summary>The way back in for a company administrator who lost both their phone and their recovery codes.</summary>
    [HttpPost, Permission(Permissions.PlatformSupport)]
    public async Task<IActionResult> ResetTwoFactor(int id, string userId)
    {
        var admin = await users.FindByIdAsync(userId);
        if (admin is null || admin.CompanyId != id) return NotFound();
        await TwoFactorReset.ClearAsync(users, admin);
        db.AddAuditEvent(AuditAction.TwoFactorReset, $"Two-step sign-in reset for {admin.FullName} by the platform administrator", id,
            entityType: nameof(ApplicationUser), entityId: admin.Id, employeeId: admin.EmployeeId).ActorIsSupport = true;
        await db.SaveChangesAsync();
        Success($"Two-step sign-in reset for {admin.FullName}. They set up a new phone at their next sign-in.");
        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost, Permission(Permissions.PlatformCompaniesManage)]
    public async Task<IActionResult> Edit(int id, string name, string country, string currencyCode, string timeZoneId, int maxEmployees, bool isActive)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return NotFound();
        if (string.IsNullOrWhiteSpace(name) || maxEmployees < 1 || currencyCode?.Length != 3 || !IsKnownTimeZone(timeZoneId))
        {
            Error("Check the values: name is required, currency is a 3-letter code, the time zone must exist and the licence at least 1.");
            return RedirectToAction(nameof(Edit), new { id });
        }
        company.Name = name.Trim();
        company.Country = country?.Trim() ?? "";
        company.CurrencyCode = currencyCode.ToUpperInvariant();
        company.TimeZoneId = timeZoneId;
        company.MaxEmployees = maxEmployees;
        company.IsActive = isActive;
        await db.SaveChangesAsync();
        Success($"{company.Name} saved.");
        return RedirectToAction(nameof(Index));
    }

    // ---- company administrators ------------------------------------------------------------
    // The platform operator can always fix who administers a company: a wrong email at setup,
    // an administrator who left, or a second one to share the work.

    public class AdminForm
    {
        public string? UserId { get; set; }
        [Required, StringLength(150), Display(Name = "Full name")] public string FullName { get; set; } = "";
        [Required, EmailAddress, StringLength(256), Display(Name = "Sign-in email")] public string Email { get; set; } = "";
        [StringLength(100, MinimumLength = 8, ErrorMessage = "The password must be at least 8 characters."), DataType(DataType.Password), Display(Name = "Password")]
        public string? Password { get; set; }
        [Display(Name = "Active: can sign in")] public bool IsActive { get; set; } = true;
    }

    [HttpGet, Permission(Permissions.PlatformAccess)]
    public async Task<IActionResult> Admin(int id, string? userId)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return NotFound();
        var f = new AdminForm();
        if (userId is not null)
        {
            if (await FindAdminAsync(id, userId) is not { } admin) return NotFound();
            f = new AdminForm { UserId = admin.Id, FullName = admin.FullName, Email = admin.Email ?? "", IsActive = admin.IsActive };
        }
        ViewBag.Company = company;
        return View(f);
    }

    [HttpPost, Permission(Permissions.PlatformAccess)]
    public async Task<IActionResult> Admin(int id, AdminForm f)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return NotFound();
        ApplicationUser? admin = null;
        if (f.UserId is not null && (admin = await FindAdminAsync(id, f.UserId)) is null) return NotFound();

        var email = f.Email.Trim();
        ApplicationUser? promote = null;
        if (await users.FindByEmailAsync(email) is { } clash && clash.Id != admin?.Id)
        {
            // Someone in this company who isn't an administrator yet (an HR manager, say) is simply made one.
            if (admin is null && clash.CompanyId == id && !await IsAdminAsync(id, clash.Id)) promote = clash;
            else ModelState.AddModelError(nameof(f.Email), clash.CompanyId == id
                ? "This email is already an administrator of the company."
                : "This email is already used by a login in another company or on the platform.");
        }
        if (admin is null && promote is null && string.IsNullOrWhiteSpace(f.Password))
            ModelState.AddModelError(nameof(f.Password), "Give the new administrator a password. They can change it after signing in.");
        if (admin is { IsActive: true } && !f.IsActive && await ActiveAdminCountAsync(id) <= 1)
            ModelState.AddModelError(nameof(f.IsActive), "This is the company's only active administrator. Add another one first.");
        if (!ModelState.IsValid) { ViewBag.Company = company; return View(f); }

        await using var tx = await db.Database.BeginTransactionAsync();
        string message;
        string? issued = null; // a password chosen here, to email to its owner
        var isNewLogin = false;
        if (promote is not null)
        {
            await MakeAdminAsync(id, promote.Id);
            if (!await SetPasswordAsync(promote, f.Password)) { ViewBag.Company = company; return View(f); }
            if (!string.IsNullOrWhiteSpace(f.Password)) issued = f.Password;
            admin = promote;
            message = $"{promote.FullName} already had a login at {company.Name} and is now also an administrator.";
        }
        else if (admin is null)
        {
            admin = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = f.FullName.Trim(), CompanyId = id, IsActive = f.IsActive };
            if (!Succeeded(await users.CreateAsync(admin, f.Password!))) { ViewBag.Company = company; return View(f); }
            (issued, isNewLogin) = (f.Password, true);
            await MakeAdminAsync(id, admin.Id);
            message = $"{admin.FullName} is now an administrator of {company.Name} and can sign in as {email}.";
        }
        else
        {
            var changedEmail = !string.Equals(admin.Email, email, StringComparison.OrdinalIgnoreCase);
            var deactivated = admin.IsActive && !f.IsActive;
            admin.FullName = f.FullName.Trim();
            admin.IsActive = f.IsActive;
            if (changedEmail)
            {
                await users.SetEmailAsync(admin, email);
                admin.EmailConfirmed = true;
                await users.SetUserNameAsync(admin, email);
            }
            if (!Succeeded(await users.UpdateAsync(admin)) || !await SetPasswordAsync(admin, f.Password)) { ViewBag.Company = company; return View(f); }
            if (!string.IsNullOrWhiteSpace(f.Password)) issued = f.Password;
            if (changedEmail || deactivated) await users.UpdateSecurityStampAsync(admin); // signs them out everywhere
            message = $"{admin.FullName} saved." + (changedEmail ? $" They now sign in as {email}." : "");
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        if (issued is not null) message += " " + await Services.Email.AccountLinks.SendSignInDetailsAsync(users, notifier, admin, issued, isNewLogin);
        Success(message);
        return RedirectToAction(nameof(Edit), new { id });

        bool Succeeded(IdentityResult result)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return result.Succeeded;
        }
        async Task<bool> SetPasswordAsync(ApplicationUser u, string? password)
        {
            if (string.IsNullOrWhiteSpace(password)) return true;
            if (!Succeeded(await users.ResetPasswordAsync(u, await users.GeneratePasswordResetTokenAsync(u), password))) return false;
            db.AddAuditEvent(AuditAction.PasswordReset, $"Password set for {u.FullName} by the platform administrator", id,
                entityType: nameof(ApplicationUser), entityId: u.Id, employeeId: u.EmployeeId).ActorIsSupport = true;
            return true;
        }
    }

    /// <summary>
    /// Takes away administrator rights. A login that was only an administrator, and isn't anyone's
    /// self-service login, is deleted, so its email address can be used again.
    /// </summary>
    [HttpPost, Permission(Permissions.PlatformAccess)]
    public async Task<IActionResult> RemoveAdmin(int id, string userId)
    {
        if (await FindAdminAsync(id, userId) is not { } admin) return NotFound();
        if (admin.IsActive && await ActiveAdminCountAsync(id) <= 1)
        {
            Error($"{admin.FullName} is the company's only active administrator. Add another one first.");
            return RedirectToAction(nameof(Edit), new { id });
        }
        var onlyAdmin = (await AccessService.RolesOfAsync(db, admin.Id, id)).All(r => r.IsLocked);
        var selfService = admin.EmployeeId is not null || await db.Employees.IgnoreQueryFilters().AnyAsync(e => e.UserId == admin.Id);
        if (onlyAdmin && !selfService)
        {
            var result = await users.DeleteAsync(admin);
            if (!result.Succeeded) { Error(string.Join(" ", result.Errors.Select(e => e.Description))); return RedirectToAction(nameof(Edit), new { id }); }
            db.AddAuditEvent(AuditAction.Deleted, $"Administrator login {admin.Email} ({admin.FullName}) removed by the platform administrator", id,
                entityType: nameof(ApplicationUser), entityId: admin.Id).ActorIsSupport = true;
            Success($"{admin.FullName} removed. {admin.Email} can be used for another login now.");
        }
        else
        {
            await RemoveAdminRoleAsync(id, admin.Id);
            await users.UpdateSecurityStampAsync(admin);
            db.AddAuditEvent(AuditAction.Updated, $"{admin.FullName} is no longer an administrator (removed by the platform administrator)", id,
                entityType: nameof(ApplicationUser), entityId: admin.Id, employeeId: admin.EmployeeId).ActorIsSupport = true;
            Success($"{admin.FullName} is no longer an administrator. Their own login stays, with their other roles.");
        }
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Edit), new { id });
    }

    // A company administrator is a login holding the company's locked administrator role.
    private IQueryable<string> AdminIds(int companyId) =>
        db.UserAccessRoles.IgnoreQueryFilters().Where(x => x.CompanyId == companyId && x.AccessRole!.IsLocked).Select(x => x.UserId);

    private Task<List<ApplicationUser>> AdminsAsync(int companyId)
    {
        var ids = AdminIds(companyId);
        return db.Users.Where(u => u.CompanyId == companyId && ids.Contains(u.Id)).OrderBy(u => u.FullName).ToListAsync();
    }

    private Task<bool> IsAdminAsync(int companyId, string userId) => AdminIds(companyId).ContainsAsync(userId);

    private async Task<ApplicationUser?> FindAdminAsync(int companyId, string userId) =>
        await users.FindByIdAsync(userId) is { } u && u.CompanyId == companyId && await IsAdminAsync(companyId, userId) ? u : null;

    private Task<int> ActiveAdminCountAsync(int companyId)
    {
        var ids = AdminIds(companyId);
        return db.Users.CountAsync(u => u.CompanyId == companyId && u.IsActive && ids.Contains(u.Id));
    }

    private async Task MakeAdminAsync(int companyId, string userId)
    {
        var role = await db.AccessRoles.IgnoreQueryFilters().SingleAsync(r => r.CompanyId == companyId && r.IsLocked);
        if (!await IsAdminAsync(companyId, userId)) db.UserAccessRoles.Add(new UserAccessRole { CompanyId = companyId, UserId = userId, AccessRoleId = role.Id });
        await db.SaveChangesAsync();
    }

    private async Task RemoveAdminRoleAsync(int companyId, string userId)
    {
        db.UserAccessRoles.RemoveRange(await db.UserAccessRoles.IgnoreQueryFilters()
            .Where(x => x.CompanyId == companyId && x.UserId == userId && x.AccessRole!.IsLocked).ToListAsync());
        await db.SaveChangesAsync();
    }

    // ---- delete ----------------------------------------------------------------------------

    /// <summary>
    /// Undoes a company set up by mistake. Only while it has no employees and no payroll: a company
    /// in real use is switched off instead, which keeps its records.
    /// </summary>
    [HttpPost, Permission(Permissions.PlatformCompaniesDelete)]
    public async Task<IActionResult> Delete(int id, string? confirmCode)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return NotFound();
        if (!string.Equals(confirmCode?.Trim(), company.Code, StringComparison.OrdinalIgnoreCase))
        {
            Error($"Type the company code, {company.Code}, to confirm the deletion.");
            return RedirectToAction(nameof(Edit), new { id });
        }
        var employees = await db.Employees.IgnoreQueryFilters().CountAsync(e => e.CompanyId == id);
        var runs = await db.PayrollRuns.IgnoreQueryFilters().CountAsync(r => r.CompanyId == id);
        if (employees > 0 || runs > 0)
        {
            Error($"{company.Name} has {employees} employee record(s) and {runs} payroll run(s), so it can't be deleted. Switch it off instead: nobody can sign in, and its records are kept.");
            return RedirectToAction(nameof(Edit), new { id });
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        try { await db.Database.ExecuteSqlRawAsync(DeleteCompanySql, id); }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            await tx.RollbackAsync();
            Error($"Nothing was deleted. {ex.Message}");
            return RedirectToAction(nameof(Edit), new { id });
        }
        db.AddAuditEvent(AuditAction.Deleted, $"Company {company.Name} ({company.Code}) deleted with its setup and logins", null);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Success($"{company.Name} deleted, with its setup and its logins. The code {company.Code} and those email addresses can be used again.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Deletes every row of one company. Tables are found by their CompanyId column, so new ones are
    /// covered without changes here; rows that other rows still point at are retried on the next
    /// pass, which settles the order. Anything left at the end undoes the lot.
    /// </summary>
    private const string DeleteCompanySql = """
        SET XACT_ABORT OFF;
        DECLARE @id int = {0};
        DECLARE @tables TABLE (Name nvarchar(300));
        INSERT @tables SELECT QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name) FROM sys.tables t
        WHERE t.name NOT IN (N'Companies', N'AspNetUsers') AND EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = N'CompanyId');
        DECLARE @pass int = 0, @blocked int = 1, @name nvarchar(300), @sql nvarchar(max);
        WHILE @blocked > 0 AND @pass < 25
        BEGIN
            SELECT @pass += 1, @blocked = 0;
            DECLARE tables_cursor CURSOR LOCAL FAST_FORWARD FOR SELECT Name FROM @tables;
            OPEN tables_cursor;
            FETCH NEXT FROM tables_cursor INTO @name;
            WHILE @@FETCH_STATUS = 0
            BEGIN
                SET @sql = N'DELETE FROM ' + @name + N' WHERE CompanyId = @id';
                BEGIN TRY EXEC sp_executesql @sql, N'@id int', @id; END TRY
                BEGIN CATCH IF ERROR_NUMBER() <> 547 THROW; SET @blocked += 1; END CATCH;
                FETCH NEXT FROM tables_cursor INTO @name;
            END
            CLOSE tables_cursor; DEALLOCATE tables_cursor;
        END
        IF @blocked > 0 THROW 50000, N'Some of the company''s records are still in use.', 1;
        DELETE FROM AspNetUserRoles WHERE UserId IN (SELECT Id FROM AspNetUsers WHERE CompanyId = @id);
        DELETE FROM AspNetUserClaims WHERE UserId IN (SELECT Id FROM AspNetUsers WHERE CompanyId = @id);
        DELETE FROM AspNetUserLogins WHERE UserId IN (SELECT Id FROM AspNetUsers WHERE CompanyId = @id);
        DELETE FROM AspNetUserTokens WHERE UserId IN (SELECT Id FROM AspNetUsers WHERE CompanyId = @id);
        DELETE FROM AspNetUsers WHERE CompanyId = @id;
        DELETE FROM Companies WHERE Id = @id;
        """;

    /// <summary>Step into a company as its administrator, for setup and support.</summary>
    [HttpPost, Permission(Permissions.PlatformSupport)]
    public async Task<IActionResult> Enter(int id)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return NotFound();
        actAs.Start(Response, company.Id, company.Name);
        db.AddAuditEvent(AuditAction.SupportAccessStarted, "Platform administrator opened the company as its administrator", company.Id).ActorIsSupport = true;
        await db.SaveChangesAsync();
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    public async Task<IActionResult> Leave()
    {
        await EndSupportAsync();
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Every company's audit trail in one place, including sign-ins on addresses with no account.</summary>
    [Permission(Permissions.PlatformAudit)]
    public Task<IActionResult> Audit([FromQuery] Models.AuditQuery q) =>
        AuditController.RenderAsync(this, db, q, companyId: null, platform: true);

    private static bool IsKnownTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        try { TimeZoneInfo.FindSystemTimeZoneById(id); return true; }
        catch (TimeZoneNotFoundException) { return false; }
    }
}
