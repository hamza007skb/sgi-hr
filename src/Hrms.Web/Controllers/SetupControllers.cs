using Hrms.Core.Common;
using System.ComponentModel.DataAnnotations;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

// Company master data. Each record can be deleted only while no employee uses it;
// after that it is deactivated instead, so history keeps pointing at something real.

[Permission(Permissions.OrganizationView)]
[Route("setup/branches/{action=Index}/{id?}")]
public class BranchesController(HrmsDbContext db) : AppController
{
    public class Form
    {
        public int Id { get; set; }
        [Required, StringLength(150)] public string Name { get; set; } = "";
        [StringLength(20)] public string? Code { get; set; }
        public string? Address { get; set; }
        public string? City { get; set; }
        public string? Phone { get; set; }
        [Range(-90, 90)] public double? Latitude { get; set; }
        [Range(-180, 180)] public double? Longitude { get; set; }
        [Range(0, 5000), Display(Name = "Geofence radius (m)")] public int GeofenceRadiusMeters { get; set; } = 150;
        [Display(Name = "Head office")] public bool IsHeadOffice { get; set; }
        [Display(Name = "Active")] public bool IsActive { get; set; } = true;
    }

    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await EmployeeCounts(db, e => e.BranchId);
        return View(await db.Branches.OrderByDescending(b => b.IsHeadOffice).ThenBy(b => b.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id is null) return View(new Form());
        var b = await db.Branches.FindAsync(id);
        if (b is null) return NotFound();
        return View(new Form
        {
            Id = b.Id, Name = b.Name, Code = b.Code, Address = b.Address, City = b.City, Phone = b.Phone,
            Latitude = b.Latitude, Longitude = b.Longitude, GeofenceRadiusMeters = b.GeofenceRadiusMeters,
            IsHeadOffice = b.IsHeadOffice, IsActive = b.IsActive
        });
    }

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(Form f)
    {
        if (f.Latitude.HasValue != f.Longitude.HasValue) ModelState.AddModelError(nameof(f.Latitude), "Enter both latitude and longitude, or neither.");
        if (await db.Branches.AnyAsync(b => b.Name == f.Name && b.Id != f.Id)) ModelState.AddModelError(nameof(f.Name), "A branch with this name already exists.");
        if (!ModelState.IsValid) return View(f);

        var b = f.Id == 0 ? db.Branches.Add(new Branch()).Entity : await db.Branches.FindAsync(f.Id);
        if (b is null) return NotFound();
        (b.Name, b.Code, b.Address, b.City, b.Phone) = (f.Name.Trim(), f.Code, f.Address, f.City, f.Phone);
        (b.Latitude, b.Longitude, b.GeofenceRadiusMeters) = (f.Latitude, f.Longitude, f.GeofenceRadiusMeters);
        (b.IsHeadOffice, b.IsActive) = (f.IsHeadOffice, f.IsActive);
        if (f.IsHeadOffice)
            await db.Branches.Where(x => x.Id != f.Id && x.IsHeadOffice).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsHeadOffice, false));
        await db.SaveChangesAsync();
        Success($"Branch '{b.Name}' saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var b = await db.Branches.FindAsync(id);
        if (b is null) return NotFound();
        if (await db.AllEmployees.AnyAsync(e => e.BranchId == id)) Error($"'{b.Name}' has employees. Deactivate it instead.");
        else if (await db.EmployeeChanges.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).AnyAsync(c => c.OldBranchId == id || c.NewBranchId == id))
            Error($"'{b.Name}' is in employees' transfer history. Deactivate it instead.");
        else if (await db.Imprests.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).AnyAsync(x => x.BranchId == id))
            Error($"'{b.Name}' has imprests recorded against it. Deactivate it instead.");
        else if (await db.LeaveEncashmentRuns.AnyAsync(r => r.BranchId == id) || await db.BonusRuns.AnyAsync(r => r.BranchId == id))
            Error($"'{b.Name}' has a leave encashment or bonus run for it. Deactivate it instead.");
        else { db.Branches.Remove(b); await db.SaveChangesAsync(); Success($"Branch '{b.Name}' deleted."); }
        return RedirectToAction(nameof(Index));
    }

    internal static async Task<Dictionary<int, int>> EmployeeCounts(HrmsDbContext db, System.Linq.Expressions.Expression<Func<Employee, int?>> key) =>
        await db.Employees.Where(e => e.Status != Core.Enums.EmployeeStatus.Separated)
            .GroupBy(key).Where(g => g.Key != null)
            .Select(g => new { Key = g.Key!.Value, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
}

[Permission(Permissions.OrganizationView)]
[Route("setup/departments/{action=Index}/{id?}")]
public class DepartmentsController(HrmsDbContext db) : AppController
{
    public class Form
    {
        public int Id { get; set; }
        [Required, StringLength(150)] public string Name { get; set; } = "";
        [StringLength(20)] public string? Code { get; set; }
        [Display(Name = "Parent department")] public int? ParentDepartmentId { get; set; }
        [Display(Name = "Head of department")] public int? HeadEmployeeId { get; set; }
        [Display(Name = "Active")] public bool IsActive { get; set; } = true;
    }

    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await BranchesController.EmployeeCounts(db, e => e.DepartmentId);
        return View(await db.Departments.Include(d => d.ParentDepartment).Include(d => d.HeadEmployee).OrderBy(d => d.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(int? id)
    {
        var f = new Form();
        if (id is not null)
        {
            var d = await db.Departments.FindAsync(id);
            if (d is null) return NotFound();
            f = new Form { Id = d.Id, Name = d.Name, Code = d.Code, ParentDepartmentId = d.ParentDepartmentId, HeadEmployeeId = d.HeadEmployeeId, IsActive = d.IsActive };
        }
        await Lookups(f.Id);
        return View(f);
    }

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(Form f)
    {
        if (await db.Departments.AnyAsync(d => d.Name == f.Name && d.Id != f.Id)) ModelState.AddModelError(nameof(f.Name), "A department with this name already exists.");
        if (f.ParentDepartmentId is { } parent && await IsSelfOrDescendant(parent, f.Id)) ModelState.AddModelError(nameof(f.ParentDepartmentId), "A department cannot sit under itself.");
        if (!ModelState.IsValid) { await Lookups(f.Id); return View(f); }

        var d = f.Id == 0 ? db.Departments.Add(new Department()).Entity : await db.Departments.FindAsync(f.Id);
        if (d is null) return NotFound();
        (d.Name, d.Code, d.ParentDepartmentId, d.HeadEmployeeId, d.IsActive) = (f.Name.Trim(), f.Code, f.ParentDepartmentId, f.HeadEmployeeId, f.IsActive);
        await db.SaveChangesAsync();
        Success($"Department '{d.Name}' saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var d = await db.Departments.FindAsync(id);
        if (d is null) return NotFound();
        if (await db.AllEmployees.AnyAsync(e => e.DepartmentId == id) || await db.Departments.AnyAsync(x => x.ParentDepartmentId == id)
            || await db.EmployeeChanges.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).AnyAsync(c => c.OldDepartmentId == id || c.NewDepartmentId == id))
            Error($"'{d.Name}' has employees or sub-departments. Deactivate it instead.");
        else { db.Departments.Remove(d); await db.SaveChangesAsync(); Success($"Department '{d.Name}' deleted."); }
        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> IsSelfOrDescendant(int candidateParent, int id)
    {
        if (id == 0) return false;
        var parents = await db.Departments.ToDictionaryAsync(d => d.Id, d => d.ParentDepartmentId);
        for (int? cur = candidateParent; cur is not null; cur = parents.GetValueOrDefault(cur.Value))
            if (cur == id) return true;
        return false;
    }

    private async Task Lookups(int id)
    {
        ViewBag.Parents = new SelectList(await db.Departments.Where(d => d.Id != id).OrderBy(d => d.Name).ToListAsync(), "Id", "Name");
        ViewBag.Heads = new SelectList(await db.Employees.Where(e => e.Status != Core.Enums.EmployeeStatus.Separated)
            .OrderBy(e => e.FirstName).Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
    }
}

[Permission(Permissions.OrganizationView)]
[Route("setup/designations/{action=Index}/{id?}")]
public class DesignationsController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await BranchesController.EmployeeCounts(db, e => e.DesignationId);
        return View(await db.Designations.OrderBy(d => d.Title).ToListAsync());
    }

    [HttpGet, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(int? id) =>
        id is null ? View(new Designation()) : await db.Designations.FindAsync(id) is { } d ? View(d) : NotFound();

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(int id, [Bind("Title,Code,Description,IsActive")] Designation input)
    {
        if (string.IsNullOrWhiteSpace(input.Title)) ModelState.AddModelError(nameof(input.Title), "Title is required.");
        else if (await db.Designations.AnyAsync(d => d.Title == input.Title.Trim() && d.Id != id)) ModelState.AddModelError(nameof(input.Title), "This designation already exists.");
        if (!ModelState.IsValid) { input.Id = id; return View(input); }

        var d = id == 0 ? db.Designations.Add(new Designation()).Entity : await db.Designations.FindAsync(id);
        if (d is null) return NotFound();
        (d.Title, d.Code, d.Description, d.IsActive) = (input.Title.Trim(), input.Code, input.Description, input.IsActive);
        await db.SaveChangesAsync();
        Success($"Designation '{d.Title}' saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var d = await db.Designations.FindAsync(id);
        if (d is null) return NotFound();
        if (await db.AllEmployees.AnyAsync(e => e.DesignationId == id)
            || await db.EmployeeChanges.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).AnyAsync(c => c.OldDesignationId == id || c.NewDesignationId == id))
            Error($"'{d.Title}' is in use. Deactivate it instead.");
        else { db.Designations.Remove(d); await db.SaveChangesAsync(); Success($"Designation '{d.Title}' deleted."); }
        return RedirectToAction(nameof(Index));
    }
}

[Permission(Permissions.OrganizationView)]
[Route("setup/grades/{action=Index}/{id?}")]
public class GradesController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await BranchesController.EmployeeCounts(db, e => e.GradeId);
        ViewBag.SalarySystem = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).SalarySystem;
        return View(await db.Grades.Include(g => g.Allowances).ThenInclude(a => a.PayComponent).OrderBy(g => g.Level).ThenBy(g => g.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(int? id)
    {
        var grade = id is null ? new Grade() : await db.Grades.Include(g => g.Allowances).FirstOrDefaultAsync(g => g.Id == id);
        if (grade is null) return NotFound();
        await Lookups();
        return View(grade);
    }

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Edit(int id, [Bind("Name,Level,MinSalary,MaxSalary,AnnualIncrement,IsActive")] Grade input, Dictionary<int, decimal?>? allowances)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        else if (await db.Grades.AnyAsync(g => g.Name == input.Name.Trim() && g.Id != id)) ModelState.AddModelError(nameof(input.Name), "This grade already exists.");
        if (input.MinSalary > input.MaxSalary) ModelState.AddModelError(nameof(input.MaxSalary), "Maximum must not be below minimum.");
        if (input.AnnualIncrement is { } inc)
        {
            if (inc <= 0) ModelState.AddModelError(nameof(input.AnnualIncrement), "The increment must be more than zero.");
            else if (input.MinSalary is null || input.MaxSalary is null) ModelState.AddModelError(nameof(input.AnnualIncrement), "A pay scale needs a minimum and a maximum as well.");
            else if ((input.MaxSalary - input.MinSalary) / inc > 100) ModelState.AddModelError(nameof(input.AnnualIncrement), "That makes more than 100 stages. Check the figures.");
        }
        // Only fixed components can have a standard amount; anything else in the post is ignored.
        var fixedIds = await db.PayComponents.Where(c => c.Calculation == ComponentCalculation.Fixed).Select(c => c.Id).ToListAsync();
        var wanted = (allowances ?? []).Where(kv => kv.Value is >= 0 && fixedIds.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value!.Value);
        if (!ModelState.IsValid)
        {
            input.Id = id;
            input.Allowances = wanted.Select(kv => new GradeAllowance { PayComponentId = kv.Key, Amount = kv.Value }).ToList();
            await Lookups();
            return View(input);
        }

        var g = id == 0 ? db.Grades.Add(new Grade()).Entity : await db.Grades.Include(x => x.Allowances).FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return NotFound();
        (g.Name, g.Level, g.MinSalary, g.MaxSalary, g.AnnualIncrement, g.IsActive) =
            (input.Name.Trim(), input.Level, input.MinSalary, input.MaxSalary, input.AnnualIncrement, input.IsActive);
        foreach (var a in g.Allowances.Where(a => !wanted.ContainsKey(a.PayComponentId)).ToList()) g.Allowances.Remove(a);
        foreach (var (component, amount) in wanted)
        {
            if (g.Allowances.FirstOrDefault(a => a.PayComponentId == component) is { } existing) existing.Amount = amount;
            else g.Allowances.Add(new GradeAllowance { PayComponentId = component, Amount = amount });
        }
        await db.SaveChangesAsync();
        Success($"Grade '{g.Name}' saved." + (Hrms.Core.Payroll.PayScale.Of(g) is { } s ? $" Pay scale {s}, {s.Stages} stages; it applies from the next payroll calculation." : ""));
        return RedirectToAction(nameof(Index));
    }

    private async Task Lookups()
    {
        ViewBag.FixedComponents = await db.PayComponents.Where(c => c.IsActive && c.Calculation == ComponentCalculation.Fixed).OrderBy(c => c.Kind).ThenBy(c => c.DisplayOrder).ToListAsync();
        ViewBag.SalarySystem = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).SalarySystem;
    }

    [HttpPost, Permission(Permissions.OrganizationManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var g = await db.Grades.FindAsync(id);
        if (g is null) return NotFound();
        if (await db.AllEmployees.AnyAsync(e => e.GradeId == id) || await db.EmployeeSalaries.AnyAsync(s => s.GradeId == id)) Error($"'{g.Name}' is in use. Deactivate it instead.");
        else { db.Grades.Remove(g); await db.SaveChangesAsync(); Success($"Grade '{g.Name}' deleted."); }
        return RedirectToAction(nameof(Index));
    }
}
