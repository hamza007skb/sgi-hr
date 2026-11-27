using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Performance;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>The building blocks of appraisals: the rating scale, KPIs, competencies and forms.</summary>
[Permission(Permissions.PerformanceView)]
[Route("performance/setup/{action=Index}/{id?}")]
public class PerformanceSetupController(HrmsDbContext db, PerformanceService performance) : AppController
{
    public record LevelInput(int Value, string? Name, string? Description, decimal MinScore, decimal MinAchievement, decimal SuggestedIncrementPercent, decimal? GuidelinePercent, string? Color);

    // ---- rating scale -------------------------------------------------------------------------

    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = (Kpis: await db.Kpis.CountAsync(k => k.IsActive), Competencies: await db.Competencies.CountAsync(c => c.IsActive),
            Templates: await db.AppraisalTemplates.CountAsync(t => t.IsActive));
        return View(await performance.ScaleAsync());
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> SaveScale(List<LevelInput> levels)
    {
        var scale = await performance.ScaleAsync();
        string? error = null;
        foreach (var input in levels)
        {
            var level = scale.FirstOrDefault(l => l.Value == input.Value);
            if (level is null) continue;
            if (string.IsNullOrWhiteSpace(input.Name)) error = "Every level needs a name.";
            else if (input.MinScore is < 0 or > 5) error = "\"Score from\" is on the 1–5 scale.";
            else if (input.MinAchievement is < 0 or > 150) error = "\"KPI achievement from\" is a percentage up to 150.";
            else if (input.SuggestedIncrementPercent is < 0 or > 100 || input.GuidelinePercent is < 0 or > 100) error = "Percentages are from 0 to 100.";
            if (error is not null) break;
            (level.Name, level.Description, level.MinScore, level.MinAchievement) = (input.Name!.Trim(), input.Description?.Trim(), input.MinScore, input.MinAchievement);
            (level.SuggestedIncrementPercent, level.GuidelinePercent) = (input.SuggestedIncrementPercent, input.GuidelinePercent);
            if (input.Color is { Length: 7 } c && c[0] == '#') level.Color = c;
        }
        // Each level must start above the one below it, or some ratings could never be given.
        var ordered = scale.OrderBy(l => l.Value).ToList();
        if (error is null && ordered.Zip(ordered.Skip(1)).Any(p => p.Second.MinScore <= p.First.MinScore || p.Second.MinAchievement <= p.First.MinAchievement))
            error = "Each level's \"score from\" and \"KPI achievement from\" must be higher than the level below it.";
        if (error is not null)
        {
            Error(error);
            return RedirectToAction(nameof(Index));
        }
        await db.SaveChangesAsync();
        Success("Rating scale saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> LoadStarter()
    {
        await performance.ScaleAsync();
        var r = await StarterLibrary.LoadAsync(db);
        if (r.Competencies + r.Kpis + r.Templates == 0) Success("The starter library is already loaded.");
        else Success($"Added {r.Competencies} competencies, {r.Kpis} KPIs and {r.Templates} appraisal forms. Change them to suit the company.");
        return RedirectToAction(nameof(Index));
    }

    // ---- KPIs ---------------------------------------------------------------------------------

    public async Task<IActionResult> Kpis(int? departmentId, ScorecardPerspective? perspective, string? q)
    {
        var query = db.Kpis.Include(k => k.Department).AsQueryable();
        if (departmentId is { } d) query = query.Where(k => k.DepartmentId == d);
        if (perspective is { } p) query = query.Where(k => k.Perspective == p);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(k => k.Name.Contains(q));
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", departmentId);
        (ViewBag.Perspective, ViewBag.Q) = (perspective, q);
        ViewBag.InUse = await db.EmployeeGoals.Where(g => g.KpiId != null).GroupBy(g => g.KpiId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(await query.OrderBy(k => k.Department!.Name).ThenBy(k => k.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditKpi(int? id)
    {
        await KpiLookups();
        return id is null ? View(new Kpi()) : await db.Kpis.FindAsync(id) is { } k ? View(k) : NotFound();
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditKpi(int id, [Bind("Name,Description,Formula,Unit,Direction,DefaultTarget,Perspective,DepartmentId,IsActive")] Kpi input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        else if (await db.Kpis.AnyAsync(k => k.Name == input.Name.Trim() && k.Id != id)) ModelState.AddModelError(nameof(input.Name), "There's already a KPI with this name.");
        if (input.DepartmentId is { } d && !await db.Departments.AnyAsync(x => x.Id == d)) ModelState.AddModelError(nameof(input.DepartmentId), "Unknown department.");
        if (input.Direction == KpiDirection.HigherIsBetter && input.DefaultTarget is <= 0) ModelState.AddModelError(nameof(input.DefaultTarget), "A higher-is-better target must be above zero.");
        if (!ModelState.IsValid) { input.Id = id; await KpiLookups(); return View(input); }

        var k = id == 0 ? db.Kpis.Add(new Kpi()).Entity : await db.Kpis.FindAsync(id);
        if (k is null) return NotFound();
        (k.Name, k.Description, k.Formula, k.Unit, k.Direction) = (input.Name.Trim(), input.Description?.Trim(), input.Formula?.Trim(), input.Unit, input.Direction);
        (k.DefaultTarget, k.Perspective, k.DepartmentId, k.IsActive) = (input.DefaultTarget, input.Perspective, input.DepartmentId, input.IsActive);
        await db.SaveChangesAsync();
        Success($"KPI '{k.Name}' saved.");
        return RedirectToAction(nameof(Kpis));
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> DeleteKpi(int id)
    {
        var k = await db.Kpis.FindAsync(id);
        if (k is null) return NotFound();
        if (await db.EmployeeGoals.AnyAsync(g => g.KpiId == id)) Error($"Goals are set against '{k.Name}'. Deactivate it instead.");
        else { db.Kpis.Remove(k); await db.SaveChangesAsync(); Success($"KPI '{k.Name}' deleted."); }
        return RedirectToAction(nameof(Kpis));
    }

    private async Task KpiLookups() =>
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name");

    // ---- competencies -------------------------------------------------------------------------

    public async Task<IActionResult> Competencies()
    {
        ViewBag.InUse = await db.AppraisalTemplateCompetencies.GroupBy(c => c.CompetencyId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(await db.Competencies.OrderBy(c => c.Category).ThenBy(c => c.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditCompetency(int? id) =>
        id is null ? View(new Competency()) : await db.Competencies.FindAsync(id) is { } c ? View(c) : NotFound();

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditCompetency(int id, [Bind("Name,Description,Indicators,Category,IsActive")] Competency input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        else if (await db.Competencies.AnyAsync(c => c.Name == input.Name.Trim() && c.Id != id)) ModelState.AddModelError(nameof(input.Name), "There's already a competency with this name.");
        if (!ModelState.IsValid) { input.Id = id; return View(input); }

        var c = id == 0 ? db.Competencies.Add(new Competency()).Entity : await db.Competencies.FindAsync(id);
        if (c is null) return NotFound();
        (c.Name, c.Description, c.Category, c.IsActive) = (input.Name.Trim(), input.Description?.Trim(), input.Category, input.IsActive);
        c.Indicators = string.Join('\n', (input.Indicators ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        if (c.Indicators.Length == 0) c.Indicators = null;
        await db.SaveChangesAsync();
        Success($"Competency '{c.Name}' saved.");
        return RedirectToAction(nameof(Competencies));
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> DeleteCompetency(int id)
    {
        var c = await db.Competencies.FindAsync(id);
        if (c is null) return NotFound();
        if (await db.AppraisalTemplateCompetencies.AnyAsync(x => x.CompetencyId == id) || await db.AppraisalItems.AnyAsync(i => i.CompetencyId == id))
            Error($"'{c.Name}' is on an appraisal form or has been rated. Deactivate it instead.");
        else { db.Competencies.Remove(c); await db.SaveChangesAsync(); Success($"Competency '{c.Name}' deleted."); }
        return RedirectToAction(nameof(Competencies));
    }

    // ---- appraisal forms ----------------------------------------------------------------------

    public async Task<IActionResult> Templates()
    {
        ViewBag.InUse = await db.AppraisalCycles.GroupBy(c => c.AppraisalTemplateId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(await db.AppraisalTemplates.Include(t => t.Competencies).ThenInclude(c => c.Competency).OrderBy(t => t.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditTemplate(int? id)
    {
        ViewBag.Competencies = await db.Competencies.Where(c => c.IsActive).OrderBy(c => c.Category).ThenBy(c => c.Name).ToListAsync();
        return id is null ? View(new AppraisalTemplate())
            : await db.AppraisalTemplates.Include(t => t.Competencies).FirstOrDefaultAsync(t => t.Id == id) is { } t ? View(t) : NotFound();
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditTemplate(int id, [Bind("Name,Description,GoalsWeight,SelfReview,SecondLevelReview,IsActive")] AppraisalTemplate input,
        List<int>? competencyIds, Dictionary<int, int>? weights)
    {
        competencyIds ??= [];
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        else if (await db.AppraisalTemplates.AnyAsync(t => t.Name == input.Name.Trim() && t.Id != id)) ModelState.AddModelError(nameof(input.Name), "There's already a form with this name.");
        if (input.GoalsWeight is < 0 or > 100) ModelState.AddModelError(nameof(input.GoalsWeight), "Enter 0 to 100.");
        if (input.GoalsWeight < 100 && competencyIds.Count == 0) ModelState.AddModelError(nameof(input.GoalsWeight), "Choose the competencies to rate, or make goals 100%.");
        var known = await db.Competencies.Where(c => competencyIds.Contains(c.Id)).Select(c => c.Id).ToListAsync();
        if (!ModelState.IsValid)
        {
            input.Id = id;
            input.Competencies = known.Select(c => new AppraisalTemplateCompetency { CompetencyId = c, Weight = Math.Clamp(weights?.GetValueOrDefault(c) ?? 1, 1, 10) }).ToList();
            ViewBag.Competencies = await db.Competencies.Where(c => c.IsActive).OrderBy(c => c.Category).ThenBy(c => c.Name).ToListAsync();
            return View(input);
        }

        var t = id == 0 ? db.AppraisalTemplates.Add(new AppraisalTemplate()).Entity
            : await db.AppraisalTemplates.Include(x => x.Competencies).FirstOrDefaultAsync(x => x.Id == id);
        if (t is null) return NotFound();
        (t.Name, t.Description, t.GoalsWeight, t.SelfReview, t.SecondLevelReview, t.IsActive) =
            (input.Name.Trim(), input.Description?.Trim(), input.GoalsWeight, input.SelfReview, input.SecondLevelReview, input.IsActive);
        db.AppraisalTemplateCompetencies.RemoveRange(t.Competencies.Where(c => !known.Contains(c.CompetencyId)));
        foreach (var cid in known)
        {
            var weight = Math.Clamp(weights?.GetValueOrDefault(cid) ?? 1, 1, 10);
            if (t.Competencies.FirstOrDefault(c => c.CompetencyId == cid) is { } line) line.Weight = weight;
            else t.Competencies.Add(new AppraisalTemplateCompetency { CompetencyId = cid, Weight = weight });
        }
        await db.SaveChangesAsync();
        Success($"Form '{t.Name}' saved. Reviews already under way keep the form they started with.");
        return RedirectToAction(nameof(Templates));
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> DeleteTemplate(int id)
    {
        var t = await db.AppraisalTemplates.FindAsync(id);
        if (t is null) return NotFound();
        if (await db.AppraisalCycles.AnyAsync(c => c.AppraisalTemplateId == id) || await db.Appraisals.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).AnyAsync(a => a.AppraisalTemplateId == id))
            Error($"'{t.Name}' has been used in a cycle. Deactivate it instead.");
        else { db.AppraisalTemplates.Remove(t); await db.SaveChangesAsync(); Success($"Form '{t.Name}' deleted."); }
        return RedirectToAction(nameof(Templates));
    }
}
