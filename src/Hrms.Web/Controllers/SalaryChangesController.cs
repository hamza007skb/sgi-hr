using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Models;
using Hrms.Web.Services.Payroll;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// Increments, decrements, promotions, demotions, revised salaries, designation changes and
/// transfers, one employee at a time. Saving one updates the employee: a dated salary revision for
/// payroll, and the new designation, branch or department.
/// </summary>
[Permission(Permissions.SalariesView)]
[Route("payroll/salary-changes/{action=Index}/{id?}")]
public class SalaryChangesController(HrmsDbContext db, EmployeeChangeService changes) : AppController
{
    /// <summary>Current employees, branch by branch, to pick one from.</summary>
    public async Task<IActionResult> Index(string? q, int? branchId, int? departmentId)
    {
        var query = db.Employees.Include(e => e.Branch).Include(e => e.Department).Include(e => e.Designation).Where(e => e.Status != EmployeeStatus.Separated);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(e => (e.FirstName + " " + e.LastName).Contains(term) || e.EmployeeCode.Contains(term) || (e.LegacyCode != null && e.LegacyCode.Contains(term)));
        }
        if (branchId is { } b) query = query.Where(e => e.BranchId == b);
        if (departmentId is { } d) query = query.Where(e => e.DepartmentId == d);
        var employees = await query.OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ToListAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var gross = (await db.EmployeeSalaries.Where(s => ids.Contains(s.EmployeeId) && s.EffectiveFrom <= today).Select(s => new { s.EmployeeId, s.EffectiveFrom, s.GrossSalary }).ToListAsync())
            .GroupBy(s => s.EmployeeId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.EffectiveFrom)!.GrossSalary);
        var last = (await db.EmployeeChanges.Where(c => ids.Contains(c.EmployeeId)).ToListAsync())
            .GroupBy(c => c.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.EffectiveDate).ThenByDescending(c => c.Id).First());

        (ViewBag.Q, ViewBag.BranchId, ViewBag.DepartmentId) = (q, branchId, departmentId);
        ViewBag.Branches = new SelectList(await db.Branches.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", branchId);
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", departmentId);
        ViewBag.Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode;
        return View(employees.Select(e => new SalaryChangeListRow(e, gross.TryGetValue(e.Id, out var g) ? g : null, last.GetValueOrDefault(e.Id))).ToList());
    }

    /// <summary>The change form for one employee, with their salary now and their history.</summary>
    [HttpGet]
    public async Task<IActionResult> Change(int id) => await PageAsync(id, null) is { } page ? View(page) : NotFound();

    [HttpPost, Permission(Permissions.SalariesManage)]
    public async Task<IActionResult> Change(int id, EmployeeChangeType type, DateOnly effectiveDate, string? title, string? description,
        decimal? amount, decimal? newGross, int? designationId, int? branchId, int? departmentId)
    {
        var input = new EmployeeChangeInput(id, type, effectiveDate, title, description, amount, newGross, designationId, branchId, departmentId);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (change, error) = await changes.SaveAsync(input, today, CurrentUserName);
        if (change is null)
        {
            Error(error!);
            // A fresh context: the refused change may have left a revision in this one.
            db.ChangeTracker.Clear();
            return await PageAsync(id, input) is { } page ? View(page) : NotFound();
        }
        Success(change.IsPending
            ? $"{change.Title} saved. {change.Employee!.FirstName} moves on {Ui.Date(change.EffectiveDate)}" + (change.NewGross is not null ? "; the new salary is paid from then too." : ".")
            : $"{change.Title} saved, effective {Ui.Date(change.EffectiveDate)}. {change.Employee!.FullName}'s record is updated.");
        return RedirectToAction(nameof(Change), new { id });
    }

    [HttpPost, Permission(Permissions.SalariesManage)]
    public async Task<IActionResult> Undo(int id)
    {
        var employeeId = await db.EmployeeChanges.Where(c => c.Id == id).Select(c => (int?)c.EmployeeId).FirstOrDefaultAsync();
        if (employeeId is null) return NotFound();
        if (await changes.UndoAsync(id) is { } error) Error(error); else Success("Change undone.");
        return RedirectToAction(nameof(Change), new { id = employeeId });
    }

    private async Task<SalaryChangePage?> PageAsync(int id, EmployeeChangeInput? input)
    {
        var e = await db.Employees.Include(x => x.Branch).Include(x => x.Department).Include(x => x.Designation).Include(x => x.Grade)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return null;
        var revisions = await db.EmployeeSalaries.Include(s => s.Grade).Where(s => s.EmployeeId == id).OrderBy(s => s.EffectiveFrom).ToListAsync();
        var made = await db.EmployeeChanges.Include(c => c.OldDesignation).Include(c => c.NewDesignation).Include(c => c.OldBranch).Include(c => c.NewBranch)
            .Include(c => c.OldDepartment).Include(c => c.NewDepartment).Where(c => c.EmployeeId == id).ToListAsync();

        return new SalaryChangePage
        {
            Employee = e,
            Employees = await db.Employees.Where(x => x.Status != EmployeeStatus.Separated || x.Id == id).OrderBy(x => x.FirstName).ThenBy(x => x.LastName).ToListAsync(),
            Designations = await db.Designations.Where(x => x.IsActive || x.Id == e.DesignationId).OrderBy(x => x.Title).ToListAsync(),
            Branches = await db.Branches.Where(x => x.IsActive || x.Id == e.BranchId).OrderBy(x => x.Name).ToListAsync(),
            Departments = await db.Departments.Where(x => x.IsActive || x.Id == e.DepartmentId).OrderBy(x => x.Name).ToListAsync(),
            Salary = revisions.LastOrDefault(),
            History = History(revisions, made),
            Pending = made.FirstOrDefault(c => c.IsPending),
            Input = input,
            Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode,
        };
    }

    /// <summary>
    /// The ten most recent changes, newest first: those made here, and salary revisions made anywhere
    /// else, each with the amount it went up or down by against the revision before it.
    /// </summary>
    private static List<SalaryChangePage.HistoryRow> History(List<EmployeeSalary> revisions, List<EmployeeChange> made)
    {
        var latestId = made.Count == 0 ? 0 : made.Max(c => c.Id);
        var linked = made.Where(c => c.EmployeeSalaryId is not null).Select(c => c.EmployeeSalaryId!.Value).ToHashSet();
        var rows = new List<(SalaryChangePage.HistoryRow Row, int Order)>();

        static (decimal? Up, decimal? Down, decimal? Percent) Diff(decimal? before, decimal? after) =>
            before is { } b && after is { } a && a != b ? (a > b ? a - b : null, a < b ? b - a : null, b == 0 ? null : Math.Round((a - b) / b * 100, 2)) : (null, null, null);

        for (var i = 0; i < revisions.Count; i++)
        {
            var s = revisions[i];
            if (linked.Contains(s.Id)) continue;
            var before = i > 0 ? revisions[i - 1].GrossSalary : (decimal?)null;
            var (up, down, percent) = Diff(before, s.GrossSalary);
            var kind = i == 0 ? "Salary set" : "Salary revised";
            rows.Add((new(s.EffectiveFrom, kind, s.Notes, up, down, percent, s.GrossSalary,
                s.Basis == SalarySystem.PayScale ? SalaryService.Describe(s) : null, null, false), s.Id));
        }
        foreach (var c in made)
        {
            var (up, down, percent) = Diff(c.OldGross, c.NewGross);
            var moves = c.MovesPosition ? EmployeeChangeService.Describe(c, salary: false) : null;
            rows.Add((new(c.EffectiveDate, EmployeeChangeService.Label(c.Type), c.Title, up, down, percent, c.NewGross, moves, c, c.Id == latestId), int.MaxValue / 2 + c.Id));
        }
        return rows.OrderByDescending(r => r.Row.Date).ThenByDescending(r => r.Order).Take(10).Select(r => r.Row).ToList();
    }
}
