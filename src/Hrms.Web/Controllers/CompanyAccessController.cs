using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Access;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// The screens that decide who can do what in a company (logins and roles). The same screens
/// serve two people: the company's own access managers under Setup, and platform staff from the
/// company's platform page, where the address carries the company ("platform/companies/5/…").
/// Every query here names the company explicitly, so both work the same way.
/// </summary>
public abstract class CompanyAccessController(HrmsDbContext db, AccessService access, ActAsCompanyService actAs) : AppController
{
    /// <summary>Opened from the platform for a company, rather than by someone inside it.</summary>
    protected bool PlatformMode => RouteData.Values.ContainsKey("companyId");

    /// <summary>The company whose access is being managed.</summary>
    protected int TargetCompanyId => PlatformMode ? int.Parse(RouteData.Values["companyId"]!.ToString()!) : CompanyId;

    protected UserAccess Me => access.Current;

    /// <summary>May change things here (not just look).</summary>
    protected bool CanManage => PlatformMode || Me.Can(Permissions.AccessManage);

    /// <summary>
    /// May give or take the company administrator role, or change a login that holds it: only an
    /// administrator (or platform staff), so a lesser access manager can't make themselves one.
    /// </summary>
    protected bool CanManageAdmins => PlatformMode || Me.IsCompanyAdmin;

    /// <summary>Route values for links, keeping the company in the address on platform screens.</summary>
    protected object Route(object? values = null)
    {
        var d = new RouteValueDictionary(values);
        if (PlatformMode) d["companyId"] = TargetCompanyId;
        return d;
    }

    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (PlatformMode && User.IsActingAsCompany())
        {
            // Platform screens run outside any company: leave the one being supported first.
            actAs.Stop(Response);
            context.Result = Redirect(Request.Path + Request.QueryString);
            return;
        }
        var me = await access.GetAsync(User);
        var allowed = PlatformMode
            ? me.IsPlatformUser && me.Can(Permissions.PlatformAccess)
            : me.Can(Permissions.AccessView) && (HttpMethods.IsGet(Request.Method) || me.Can(Permissions.AccessManage));
        if (!allowed) { context.Result = Forbid(); return; }

        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == TargetCompanyId);
        if (company is null) { context.Result = NotFound(); return; }
        ViewBag.AccessCompany = company;
        ViewBag.PlatformMode = PlatformMode;
        ViewBag.RouteCompanyId = PlatformMode ? TargetCompanyId : (int?)null;
        ViewBag.CanManage = CanManage;
        ViewBag.CanManageAdmins = CanManageAdmins;
        await next();
    }

    // ---- reads, always for the target company -------------------------------------------------

    protected IQueryable<AccessRole> CompanyRoles() =>
        db.AccessRoles.IgnoreQueryFilters().Where(r => r.CompanyId == TargetCompanyId);

    protected IQueryable<UserAccessRole> CompanyRoleLinks() =>
        db.UserAccessRoles.IgnoreQueryFilters().Where(x => x.CompanyId == TargetCompanyId);

    protected IQueryable<ApplicationUser> CompanyUsers() => db.Users.Where(u => u.CompanyId == TargetCompanyId);

    protected IQueryable<Employee> CompanyEmployees() => db.Employees.IgnoreQueryFilters().Where(e => e.CompanyId == TargetCompanyId);

    protected IQueryable<Branch> CompanyBranches() => db.Branches.IgnoreQueryFilters().Where(b => b.CompanyId == TargetCompanyId);

    protected IQueryable<Department> CompanyDepartments() => db.Departments.IgnoreQueryFilters().Where(d => d.CompanyId == TargetCompanyId);

    /// <summary>"Everyone", or the branches and departments a login is limited to, by name.</summary>
    protected static string DescribeDataAccess(ApplicationUser u, IReadOnlyDictionary<int, string> branches, IReadOnlyDictionary<int, string> departments)
    {
        var b = UserAccess.ParseIds(u.AccessBranchIds).Select(id => branches.GetValueOrDefault(id)).Where(n => n != null).ToList();
        var d = UserAccess.ParseIds(u.AccessDepartmentIds).Select(id => departments.GetValueOrDefault(id)).Where(n => n != null).ToList();
        if (b.Count == 0 && d.Count == 0) return "All employees";
        var parts = new List<string>();
        if (b.Count > 0) parts.Add(string.Join(", ", b));
        if (d.Count > 0) parts.Add(string.Join(", ", d));
        return string.Join(" · ", parts);
    }
}
