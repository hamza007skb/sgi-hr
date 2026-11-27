using System.ComponentModel.DataAnnotations;
using ClosedXML.Excel;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Tenancy;
using Hrms.Web.Services.Performance;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// HR's side of performance: review cycles, calibration and release, everyone's goals and
/// improvement plans. The appraisal form itself is on MyPerformanceController, shared with
/// employees and managers.
/// </summary>
[Permission(Permissions.PerformanceView)]
[Route("performance/{action=Index}/{id?}")]
public class PerformanceController(HrmsDbContext db, PerformanceService performance, Services.Access.AccessService access) : AppController
{
    public record CycleRow(AppraisalCycle Cycle, Dictionary<AppraisalStage, int> Stages, int Total);

    public class CycleForm
    {
        public int Id { get; set; }
        [Required, StringLength(150)] public string Name { get; set; } = "";
        public CycleType Type { get; set; } = CycleType.Annual;
        [Display(Name = "Period from")] public DateOnly PeriodStart { get; set; }
        [Display(Name = "Period to")] public DateOnly PeriodEnd { get; set; }
        [Display(Name = "Start with goal setting")] public bool StartWithGoalSetting { get; set; } = true;
        [Display(Name = "Goals agreed by")] public DateOnly? GoalSettingDue { get; set; }
        [Display(Name = "Self-reviews by")] public DateOnly? SelfReviewDue { get; set; }
        [Display(Name = "Manager reviews by")] public DateOnly? ManagerReviewDue { get; set; }
        [Display(Name = "Appraisal form")] public int AppraisalTemplateId { get; set; }
    }

    // ---- cycles -------------------------------------------------------------------------------

    public async Task<IActionResult> Index()
    {
        var cycles = await db.AppraisalCycles.Include(c => c.AppraisalTemplate).OrderByDescending(c => c.PeriodEnd).ThenByDescending(c => c.Id).ToListAsync();
        var counts = (await db.Appraisals.GroupBy(a => new { a.AppraisalCycleId, a.Stage }).Select(g => new { g.Key.AppraisalCycleId, g.Key.Stage, Count = g.Count() }).ToListAsync())
            .GroupBy(x => x.AppraisalCycleId).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.Stage, x => x.Count));
        ViewBag.ActiveGoals = await db.EmployeeGoals.CountAsync(g => g.Status == GoalStatus.Active);
        ViewBag.ProposedGoals = await db.EmployeeGoals.CountAsync(g => g.Status == GoalStatus.Proposed);
        ViewBag.OpenPlans = await db.ImprovementPlans.CountAsync(p => p.Status == PlanStatus.Active || p.Status == PlanStatus.Extended);
        ViewBag.Feedback = await db.PerformanceFeedback.CountAsync(f => f.CreatedAtUtc >= DateTime.UtcNow.AddDays(-30) && f.Kind != FeedbackKind.PrivateNote);
        ViewBag.HasSetup = await db.AppraisalTemplates.AnyAsync(t => t.IsActive);
        return View(cycles.Select(c => new CycleRow(c, counts.GetValueOrDefault(c.Id) ?? [], counts.GetValueOrDefault(c.Id)?.Values.Sum() ?? 0)).ToList());
    }

    [HttpGet, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditCycle(int? id)
    {
        await CycleLookups();
        if (id is null)
        {
            var year = DateTime.Today.Year;
            return View(new CycleForm
            {
                Name = $"Annual appraisal {year}", PeriodStart = new DateOnly(year, 1, 1), PeriodEnd = new DateOnly(year, 12, 31),
                AppraisalTemplateId = await db.AppraisalTemplates.Where(t => t.IsActive).OrderBy(t => t.Name == "Staff" ? 0 : 1).ThenBy(t => t.Name).Select(t => t.Id).FirstOrDefaultAsync()
            });
        }
        var c = await db.AppraisalCycles.FindAsync(id);
        if (c is null) return NotFound();
        ViewBag.Status = c.Status;
        return View(new CycleForm
        {
            Id = c.Id, Name = c.Name, Type = c.Type, PeriodStart = c.PeriodStart, PeriodEnd = c.PeriodEnd, StartWithGoalSetting = c.StartWithGoalSetting,
            GoalSettingDue = c.GoalSettingDue, SelfReviewDue = c.SelfReviewDue, ManagerReviewDue = c.ManagerReviewDue, AppraisalTemplateId = c.AppraisalTemplateId
        });
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditCycle(CycleForm f)
    {
        var existing = f.Id == 0 ? null : await db.AppraisalCycles.FindAsync(f.Id);
        if (f.Id != 0 && existing is null) return NotFound();
        if (existing is { Status: CycleStatus.Closed }) { Error("A closed cycle can't be changed."); return RedirectToAction(nameof(Cycle), new { id = f.Id }); }
        if (f.PeriodEnd <= f.PeriodStart) ModelState.AddModelError(nameof(f.PeriodEnd), "The period must end after it starts.");
        if (await db.AppraisalCycles.AnyAsync(c => c.Name == f.Name.Trim() && c.Id != f.Id)) ModelState.AddModelError(nameof(f.Name), "There's already a cycle with this name.");
        if ((existing is null || existing.Status == CycleStatus.Draft) && !await db.AppraisalTemplates.AnyAsync(t => t.Id == f.AppraisalTemplateId && t.IsActive))
            ModelState.AddModelError(nameof(f.AppraisalTemplateId), "Choose an active appraisal form.");
        if (!ModelState.IsValid) { await CycleLookups(); ViewBag.Status = existing?.Status; return View(f); }

        var c = existing ?? db.AppraisalCycles.Add(new AppraisalCycle { CreatedBy = CurrentUserName }).Entity;
        (c.Name, c.Type, c.PeriodStart, c.PeriodEnd) = (f.Name.Trim(), f.Type, f.PeriodStart, f.PeriodEnd);
        (c.GoalSettingDue, c.SelfReviewDue, c.ManagerReviewDue) = (f.GoalSettingDue, f.SelfReviewDue, f.ManagerReviewDue);
        if (c.Status == CycleStatus.Draft)
        {
            // The form and the starting point are settled at launch.
            if (c.AppraisalTemplateId != f.AppraisalTemplateId && c.Id != 0)
                foreach (var a in await db.Appraisals.Where(a => a.AppraisalCycleId == c.Id && a.AppraisalTemplateId == c.AppraisalTemplateId).ToListAsync())
                    await performance.ChangeTemplateAsync(a, f.AppraisalTemplateId);
            (c.AppraisalTemplateId, c.StartWithGoalSetting) = (f.AppraisalTemplateId, f.StartWithGoalSetting);
        }
        await db.SaveChangesAsync();
        Success(f.Id == 0 ? $"{c.Name} created. Add the people to be appraised, then launch it." : $"{c.Name} saved.");
        return RedirectToAction(nameof(Cycle), new { id = c.Id });
    }

    private async Task CycleLookups() =>
        ViewBag.Templates = new SelectList(await db.AppraisalTemplates.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync(), "Id", "Name");

    public async Task<IActionResult> Cycle(int id, AppraisalStage? stage, int? departmentId, string? q)
    {
        var cycle = await db.AppraisalCycles.Include(c => c.AppraisalTemplate).FirstOrDefaultAsync(c => c.Id == id);
        if (cycle is null) return NotFound();
        var all = db.Appraisals.Where(a => a.AppraisalCycleId == id);
        ViewBag.StageCounts = await all.GroupBy(a => a.Stage).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var query = all.Include(a => a.Employee).ThenInclude(e => e!.Department).Include(a => a.Employee).ThenInclude(e => e!.Designation)
            .Include(a => a.Reviewer).Include(a => a.AppraisalTemplate).AsQueryable();
        if (stage is { } s) query = query.Where(a => a.Stage == s);
        if (departmentId is { } d) query = query.Where(a => a.Employee!.DepartmentId == d);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(a => (a.Employee!.FirstName + " " + a.Employee.LastName).Contains(q) || a.Employee.EmployeeCode.Contains(q));
        ViewBag.Scale = await performance.ScaleAsync();
        (ViewBag.Stage, ViewBag.DepartmentId, ViewBag.Q) = (stage, departmentId, q);
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", departmentId);
        ViewBag.Branches = new SelectList(await db.Branches.OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
        ViewBag.Templates = new SelectList(await db.AppraisalTemplates.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync(), "Id", "Name");
        ViewBag.ToApply = await all.CountAsync(a => a.Stage >= AppraisalStage.Released && a.IncrementAppliedAtUtc == null && a.IncrementPercent > 0);
        ViewBag.CanApplyIncrements = access.Current.Can(Permissions.SalariesManage) && access.Current.Can(Permissions.PerformanceApprove);
        cycle.Appraisals = await query.OrderBy(a => a.Employee!.FirstName).ThenBy(a => a.Employee!.LastName).ToListAsync();
        return View(cycle);
    }

    /// <summary>Adds everyone matching the filters who joined by the given date and isn't in the cycle yet.</summary>
    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> AddParticipants(int id, int? departmentId, int? branchId, EmploymentType? employmentType, DateOnly? joinedBy, List<int>? employeeIds)
    {
        var cycle = await db.AppraisalCycles.FindAsync(id);
        if (cycle is null) return NotFound();
        var q = db.Employees.Where(e => e.Status != EmployeeStatus.Separated);
        if (employeeIds is { Count: > 0 }) q = q.Where(e => employeeIds.Contains(e.Id));
        else
        {
            if (departmentId is { } d) q = q.Where(e => e.DepartmentId == d);
            if (branchId is { } b) q = q.Where(e => e.BranchId == b);
            if (employmentType is { } t) q = q.Where(e => e.EmploymentType == t);
            if (joinedBy is { } j) q = q.Where(e => e.DateOfJoining <= j);
        }
        var added = await performance.AddParticipantsAsync(cycle, await q.Select(e => e.Id).ToListAsync());
        if (cycle.Status is CycleStatus.Released or CycleStatus.Closed) Error("People can't be added once results are released.");
        else Success(added == 0 ? "Nobody new matched: everyone who fits is already in this cycle." : $"{added} added to {cycle.Name}.");
        return RedirectToAction(nameof(Cycle), new { id });
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> RemoveParticipant(int id)
    {
        var a = await db.Appraisals.Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        if (a.Stage > AppraisalStage.GoalSetting) Error($"{a.Employee!.FullName}'s review has started, so it can't be removed.");
        else
        {
            db.Appraisals.Remove(a);
            await db.SaveChangesAsync();
            Success($"{a.Employee!.FullName} removed from the cycle. Their goals are kept.");
        }
        return RedirectToAction(nameof(Cycle), new { id = a.AppraisalCycleId });
    }

    [HttpGet, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> Participant(int id)
    {
        var a = await db.Appraisals.Include(x => x.Employee).Include(x => x.AppraisalCycle).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        var people = await db.AllEmployees.Where(e => e.Status != EmployeeStatus.Separated && e.Id != a.EmployeeId).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync();
        ViewBag.Reviewers = new SelectList(people, "Id", "Name", a.ReviewerId);
        ViewBag.SecondReviewers = new SelectList(people, "Id", "Name", a.SecondReviewerId);
        ViewBag.Templates = new SelectList(await db.AppraisalTemplates.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync(), "Id", "Name", a.AppraisalTemplateId);
        return View(a);
    }

    /// <summary>Changes who reviews, e.g. when the line manager has left, and (before it starts) the form.</summary>
    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> Participant(int id, int? reviewerId, int? secondReviewerId, int templateId)
    {
        var a = await db.Appraisals.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        if (a.Stage >= AppraisalStage.Released) { Error("The result has been released; reviewers can no longer change."); return RedirectToAction(nameof(Cycle), new { id = a.AppraisalCycleId }); }
        if (reviewerId == a.EmployeeId || secondReviewerId == a.EmployeeId) { Error("Nobody reviews themselves."); return RedirectToAction(nameof(Participant), new { id }); }
        if (reviewerId is { } r && !await db.AllEmployees.AnyAsync(e => e.Id == r)) return BadRequest();
        if (secondReviewerId is { } s && !await db.AllEmployees.AnyAsync(e => e.Id == s)) return BadRequest();
        if (templateId != a.AppraisalTemplateId && await performance.ChangeTemplateAsync(a, templateId) is { } error) { Error(error); return RedirectToAction(nameof(Participant), new { id }); }
        a.ReviewerId = reviewerId;
        a.SecondReviewerId = a.HasSecondReview ? secondReviewerId : null;
        // Waiting on a second reviewer who's been removed: on to HR instead.
        if (a.Stage == AppraisalStage.SecondReview && a.SecondReviewerId is null) a.Stage = AppraisalStage.HrReview;
        await db.SaveChangesAsync();
        Success("Saved.");
        return RedirectToAction(nameof(Cycle), new { id = a.AppraisalCycleId });
    }

    [HttpPost, Permission(Permissions.PerformanceManage), AllEmployees]
    public async Task<IActionResult> Launch(int id)
    {
        var cycle = await db.AppraisalCycles.FindAsync(id);
        if (cycle is null) return NotFound();
        var error = await performance.LaunchAsync(cycle, CurrentUserName);
        if (error is null) Success(cycle.StartWithGoalSetting ? "Launched. Everyone has been asked to agree their goals." : "Launched. Self-reviews are open.");
        else Error(error);
        return RedirectToAction(nameof(Cycle), new { id });
    }

    [HttpPost, Permission(Permissions.PerformanceManage), AllEmployees]
    public async Task<IActionResult> StartReviews(int id)
    {
        var cycle = await db.AppraisalCycles.FindAsync(id);
        if (cycle is null) return NotFound();
        var (moved, problems) = await performance.StartAllReviewsAsync(cycle);
        if (moved > 0) Success($"Reviews started for {moved} people.");
        if (problems.Count > 0) Error($"Still at goal setting ({problems.Count}): {string.Join(" · ", problems.Take(8))}{(problems.Count > 8 ? " …" : "")}");
        else if (moved == 0) Success("Nobody is waiting at goal setting.");
        return RedirectToAction(nameof(Cycle), new { id });
    }

    // ---- calibration and release --------------------------------------------------------------

    public async Task<IActionResult> Calibration(int id, int? departmentId)
    {
        var cycle = await db.AppraisalCycles.FirstOrDefaultAsync(c => c.Id == id);
        if (cycle is null) return NotFound();
        var q = db.Appraisals.Include(a => a.Employee).ThenInclude(e => e!.Department).Include(a => a.Employee).ThenInclude(e => e!.Designation).Include(a => a.Reviewer)
            .Where(a => a.AppraisalCycleId == id && a.Stage >= AppraisalStage.HrReview);
        if (departmentId is { } d) q = q.Where(a => a.Employee!.DepartmentId == d);
        ViewBag.Scale = await performance.ScaleAsync();
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", departmentId);
        ViewBag.DepartmentId = departmentId;
        ViewBag.InProgress = await db.Appraisals.CountAsync(a => a.AppraisalCycleId == id && a.Stage < AppraisalStage.HrReview && (departmentId == null || a.Employee!.DepartmentId == departmentId));
        ViewBag.CanApprove = access.Current.Can(Permissions.PerformanceApprove);
        ViewBag.Cycle = cycle;
        return View(await q.OrderByDescending(a => a.ManagerScore).ToListAsync());
    }

    [HttpPost, Permission(Permissions.PerformanceApprove)]
    public async Task<IActionResult> Calibrate(int appraisalId, int finalRating, decimal? incrementPercent, string? reason, string? hrComment, int? departmentId)
    {
        var a = await db.Appraisals.Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == appraisalId);
        if (a is null) return NotFound();
        if (a.EmployeeId == User.EmployeeId()) return Forbid();
        var error = await performance.CalibrateAsync(a, finalRating, incrementPercent, reason, hrComment, CurrentUserName);
        if (error is null) Success($"{a.Employee!.FullName}: saved."); else Error($"{a.Employee!.FullName}: {error}");
        return RedirectToAction(nameof(Calibration), new { id = a.AppraisalCycleId, departmentId });
    }

    [HttpPost, Permission(Permissions.PerformanceApprove), AllEmployees]
    public async Task<IActionResult> Release(int id, List<int>? ids)
    {
        var cycle = await db.AppraisalCycles.FindAsync(id);
        if (cycle is null) return NotFound();
        if (cycle.Status != CycleStatus.Open) { Error("Only an open cycle's results can be released."); return RedirectToAction(nameof(Cycle), new { id }); }
        var n = await performance.ReleaseAsync(cycle, ids is { Count: > 0 } ? ids : null);
        Success(n == 0 ? "Nothing was waiting with HR." : $"{n} result(s) released. Employees have been asked to read and acknowledge them."
            + (cycle.Status == CycleStatus.Released ? " Every review in the cycle is now released." : ""));
        return RedirectToAction(nameof(Calibration), new { id });
    }

    [HttpPost, Permission(Permissions.PerformanceApprove), AllEmployees]
    public async Task<IActionResult> ApplyIncrements(int id, DateOnly effectiveFrom)
    {
        if (!access.Current.Can(Permissions.SalariesManage)) { Error("Applying increments changes salaries, so it also needs Salaries: Manage."); return RedirectToAction(nameof(Cycle), new { id }); }
        var cycle = await db.AppraisalCycles.FindAsync(id);
        if (cycle is null) return NotFound();
        var (applied, skipped) = await performance.ApplyIncrementsAsync(cycle, effectiveFrom, CurrentUserName);
        if (applied > 0) Success($"{applied} salary revision(s) made from {effectiveFrom:d MMM yyyy}. Payroll picks them up from that month.");
        if (skipped.Count > 0) Error($"Not applied ({skipped.Count}): {string.Join(" · ", skipped.Take(8))}{(skipped.Count > 8 ? " …" : "")}");
        else if (applied == 0) Success("No increments were waiting to be applied.");
        return RedirectToAction(nameof(Cycle), new { id });
    }

    [HttpPost, Permission(Permissions.PerformanceManage), AllEmployees]
    public async Task<IActionResult> Close(int id)
    {
        var cycle = await db.AppraisalCycles.FindAsync(id);
        if (cycle is null) return NotFound();
        var error = await performance.CloseAsync(cycle);
        if (error is null) Success($"{cycle.Name} closed."); else Error(error);
        return RedirectToAction(nameof(Cycle), new { id });
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> DeleteCycle(int id)
    {
        var cycle = await db.AppraisalCycles.FindAsync(id);
        if (cycle is null) return NotFound();
        if (cycle.Status != CycleStatus.Draft) { Error("Only a cycle that hasn't been launched can be deleted."); return RedirectToAction(nameof(Cycle), new { id }); }
        db.Appraisals.RemoveRange(await db.Appraisals.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(a => a.AppraisalCycleId == id).ToListAsync());
        db.AppraisalCycles.Remove(cycle);
        await db.SaveChangesAsync();
        Success($"{cycle.Name} deleted.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The cycle as a spreadsheet: one row per person with scores, ratings, recommendations and the acknowledgement.</summary>
    public async Task<IActionResult> Export(int id)
    {
        var cycle = await db.AppraisalCycles.FirstOrDefaultAsync(c => c.Id == id);
        if (cycle is null) return NotFound();
        var scale = await performance.ScaleAsync();
        var rows = await db.Appraisals.Include(a => a.Employee).ThenInclude(e => e!.Department).Include(a => a.Employee).ThenInclude(e => e!.Designation)
            .Include(a => a.Reviewer).Where(a => a.AppraisalCycleId == id).OrderBy(a => a.Employee!.EmployeeCode).ToListAsync();
        string Name(int? r) => r is { } v ? scale.FirstOrDefault(l => l.Value == v)?.Name ?? v.ToString() : "";

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Appraisals");
        string[] head = ["Code", "Employee", "Department", "Designation", "Reviewer", "Stage", "Self score", "Goals score", "Competencies score", "Manager score",
            "Manager rating", "Final rating", "Calibration reason", "Potential", "Increment %", "Promotion", "Improvement plan", "Probation", "Agrees", "Employee response", "Increment applied"];
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Row(1).Style.Font.Bold = true;
        var row = 2;
        foreach (var a in rows)
        {
            object?[] values = [a.Employee!.EmployeeCode, a.Employee.FullName, a.Employee.Department?.Name, a.Employee.Designation?.Title, a.Reviewer?.FullName,
                PerfUi.StageLabel(a.Stage), a.SelfScore, a.GoalsScore, a.CompetenciesScore, a.ManagerScore, Name(a.ManagerRating), Name(a.FinalRating),
                a.CalibrationReason, a.Potential?.ToString(), a.IncrementPercent, a.RecommendPromotion ? "Yes" : "", a.RecommendImprovementPlan ? "Yes" : "",
                a.ProbationOutcome?.Humanize(), a.EmployeeAgrees switch { true => "Yes", false => "No", _ => "" }, a.EmployeeResponse,
                a.IncrementAppliedAtUtc?.ToString("dd MMM yyyy")];
            for (var i = 0; i < values.Length; i++)
                ws.Cell(row, i + 1).Value = values[i] switch { null => Blank.Value, decimal m => m, string s => s, var o => o.ToString() };
            row++;
        }
        ws.Columns().AdjustToContents(1, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{cycle.Name}.xlsx");
    }

    // ---- goals ---------------------------------------------------------------------------------

    public async Task<IActionResult> Goals(int? departmentId, GoalStatus? status, string? q)
    {
        ViewBag.OrgGoals = await db.OrgGoals.Include(g => g.Department).Include(g => g.Owner).Include(g => g.Parent)
            .Where(g => g.Status != GoalStatus.Cancelled).OrderBy(g => g.DepartmentId).ThenBy(g => g.DueDate).ToListAsync();
        var query = db.EmployeeGoals.Include(g => g.Employee).ThenInclude(e => e!.Department).Include(g => g.OrgGoal).Include(g => g.Kpi).AsQueryable();
        query = status is { } s ? query.Where(g => g.Status == s) : query.Where(g => g.Status != GoalStatus.Cancelled);
        if (departmentId is { } d) query = query.Where(g => g.Employee!.DepartmentId == d);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(g => g.Title.Contains(q) || (g.Employee!.FirstName + " " + g.Employee.LastName).Contains(q));
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", departmentId);
        (ViewBag.Status, ViewBag.DepartmentId, ViewBag.Q) = (status, departmentId, q);
        ViewBag.AlignedCounts = await db.EmployeeGoals.Where(g => g.OrgGoalId != null && g.Status != GoalStatus.Cancelled).GroupBy(g => g.OrgGoalId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(await query.OrderBy(g => g.Employee!.FirstName).ThenBy(g => g.DueDate).Take(1000).ToListAsync());
    }

    [HttpGet, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditOrgGoal(int? id, int? parentId)
    {
        await OrgGoalLookups(id);
        if (id is null)
        {
            var year = DateTime.Today.Year;
            return View(new OrgGoal { StartDate = new DateOnly(year, 1, 1), DueDate = new DateOnly(year, 12, 31), ParentId = parentId });
        }
        return await db.OrgGoals.FindAsync(id) is { } g ? View(g) : NotFound();
    }

    [HttpPost, Permission(Permissions.PerformanceManage)]
    public async Task<IActionResult> EditOrgGoal(int id, [Bind("Title,Description,DepartmentId,ParentId,Perspective,StartDate,DueDate,OwnerId,Status")] OrgGoal input)
    {
        if (string.IsNullOrWhiteSpace(input.Title)) ModelState.AddModelError(nameof(input.Title), "Title is required.");
        if (input.DueDate < input.StartDate) ModelState.AddModelError(nameof(input.DueDate), "The due date is before the start date.");
        if (input.ParentId is { } p && (p == id || !await db.OrgGoals.AnyAsync(g => g.Id == p && g.DepartmentId == null)))
            ModelState.AddModelError(nameof(input.ParentId), "A department goal supports a company goal.");
        if (input.DepartmentId is null) input.ParentId = null;
        if (input.DepartmentId is { } d && !await db.Departments.AnyAsync(x => x.Id == d)) ModelState.AddModelError(nameof(input.DepartmentId), "Unknown department.");
        if (input.OwnerId is { } o && !await db.AllEmployees.AnyAsync(e => e.Id == o)) ModelState.AddModelError(nameof(input.OwnerId), "Unknown employee.");
        if (!ModelState.IsValid) { input.Id = id; await OrgGoalLookups(id); return View(input); }

        var g = id == 0 ? db.OrgGoals.Add(new OrgGoal()).Entity : await db.OrgGoals.FindAsync(id);
        if (g is null) return NotFound();
        (g.Title, g.Description, g.DepartmentId, g.ParentId, g.Perspective) = (input.Title.Trim(), input.Description?.Trim(), input.DepartmentId, input.ParentId, input.Perspective);
        (g.StartDate, g.DueDate, g.OwnerId, g.Status) = (input.StartDate, input.DueDate, input.OwnerId, input.Status == GoalStatus.Proposed ? GoalStatus.Active : input.Status);
        await db.SaveChangesAsync();
        Success($"Goal '{g.Title}' saved.");
        return RedirectToAction(nameof(Goals));
    }

    private async Task OrgGoalLookups(int? id)
    {
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
        ViewBag.Parents = new SelectList(await db.OrgGoals.Where(g => g.DepartmentId == null && g.Id != id && g.Status != GoalStatus.Cancelled).OrderBy(g => g.Title).ToListAsync(), "Id", "Title");
        ViewBag.Owners = new SelectList(await db.AllEmployees.Where(e => e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
    }

    // ---- improvement plans --------------------------------------------------------------------

    public async Task<IActionResult> Plans(PlanStatus? status)
    {
        var q = db.ImprovementPlans.Include(p => p.Employee).ThenInclude(e => e!.Department).Include(p => p.Manager).Include(p => p.Reviews).AsQueryable();
        q = status is { } s ? q.Where(p => p.Status == s) : q.Where(p => p.Status == PlanStatus.Active || p.Status == PlanStatus.Extended);
        ViewBag.Status = status;
        return View(await q.OrderBy(p => p.EndDate).ToListAsync());
    }
}
