using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Performance;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Tenancy;
using Hrms.Web.Services.Email;
using Hrms.Web.Services.Performance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// Performance for everyone signed in: my goals, feedback and appraisals; my team's for managers;
/// and the appraisal form itself, which employees, reviewers, peers and HR all open. What each
/// person may do is decided per appraisal (<see cref="AppraisalRole"/>), not by the route.
/// </summary>
[Authorize(Policy = Policies.CompanyMember)]
[Route("me/performance/{action=Index}/{id?}")]
public class MyPerformanceController(HrmsDbContext db, PerformanceService performance, Services.Access.AccessService access, Notifier notify) : AppController
{
    private int? Me => User.EmployeeId();

    public record TeamRow(Employee Employee, int Goals, int Proposed, int Progress, Appraisal? Current);

    public record AppraisalPage(Appraisal Appraisal, AppraisalRole Role, bool WritesManager, List<RatingLevel> Scale, List<EmployeeGoal> Goals,
        List<PerformanceFeedback> Feedback, List<GoalCheckIn> CheckIns, List<ImprovementPlan> Plans);

    // ---- my performance -----------------------------------------------------------------------

    public async Task<IActionResult> Index()
    {
        if (Me is not { } me) return View("~/Views/Me/NoEmployee.cshtml");
        ViewBag.Goals = await db.EmployeeGoals.Include(g => g.OrgGoal).Include(g => g.Kpi).Include(g => g.AppraisalCycle).Include(g => g.CheckIns)
            .Where(g => g.EmployeeId == me && g.Status != GoalStatus.Cancelled).OrderBy(g => g.Status == GoalStatus.Completed).ThenBy(g => g.DueDate).ToListAsync();
        ViewBag.Appraisals = await db.Appraisals.Include(a => a.AppraisalCycle).Include(a => a.Reviewer)
            .Where(a => a.EmployeeId == me && a.AppraisalCycle!.Status != CycleStatus.Draft).OrderByDescending(a => a.AppraisalCycle!.PeriodEnd).ToListAsync();
        ViewBag.Feedback = await db.PerformanceFeedback.Where(f => f.EmployeeId == me && f.Kind != FeedbackKind.PrivateNote)
            .OrderByDescending(f => f.CreatedAtUtc).Take(20).ToListAsync();
        ViewBag.Plans = await db.ImprovementPlans.Where(p => p.EmployeeId == me).OrderByDescending(p => p.StartDate).ToListAsync();
        ViewBag.PeerRequests = await db.PeerFeedbackRequests.Include(r => r.Appraisal).ThenInclude(a => a!.Employee)
            .Where(r => r.PeerId == me && r.SubmittedAtUtc == null && !r.Declined && r.Appraisal!.Stage <= AppraisalStage.SecondReview).ToListAsync();
        ViewBag.ToReview = await ReviewQueue(me).CountAsync();
        ViewBag.HasTeam = await db.Employees.AnyAsync(e => e.ReportsToId == me && e.Status != EmployeeStatus.Separated);
        ViewBag.Scale = await performance.ScaleAsync();
        return View();
    }

    /// <summary>Appraisals waiting for this person as manager or second-level reviewer.</summary>
    private IQueryable<Appraisal> ReviewQueue(int me) => db.Appraisals.Where(a => a.AppraisalCycle!.Status == CycleStatus.Open
        && ((a.ReviewerId == me && (a.Stage == AppraisalStage.ManagerReview || a.Stage == AppraisalStage.GoalSetting)) || (a.SecondReviewerId == me && a.Stage == AppraisalStage.SecondReview)));

    // ---- my team ------------------------------------------------------------------------------

    public async Task<IActionResult> Team(int? employeeId)
    {
        if (Me is not { } me) return View("~/Views/Me/NoEmployee.cshtml");
        var team = await db.Employees.Include(e => e.Designation).Where(e => e.ReportsToId == me && e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName).ToListAsync();
        var ids = team.Select(e => e.Id).ToList();
        var goals = await db.EmployeeGoals.Where(g => ids.Contains(g.EmployeeId) && g.Status != GoalStatus.Cancelled).ToListAsync();
        var current = (await db.Appraisals.Include(a => a.AppraisalCycle).Where(a => ids.Contains(a.EmployeeId) && a.AppraisalCycle!.Status == CycleStatus.Open).ToListAsync())
            .GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.AppraisalCycle!.PeriodEnd).First());
        ViewBag.Rows = team.Select(e =>
        {
            var own = goals.Where(g => g.EmployeeId == e.Id && g.Status != GoalStatus.Proposed).ToList();
            var progress = own.Count == 0 ? 0 : (int)Math.Round(own.Average(g => (double)PerformanceService.ProgressOf(g)));
            return new TeamRow(e, own.Count, goals.Count(g => g.EmployeeId == e.Id && g.Status == GoalStatus.Proposed), progress, current.GetValueOrDefault(e.Id));
        }).ToList();
        ViewBag.Queue = await ReviewQueue(me).Include(a => a.Employee).Include(a => a.AppraisalCycle).OrderBy(a => a.Stage).ToListAsync();
        ViewBag.SecondLevel = await db.Appraisals.Include(a => a.Employee).Include(a => a.AppraisalCycle)
            .Where(a => a.SecondReviewerId == me && a.AppraisalCycle!.Status == CycleStatus.Open && a.Stage != AppraisalStage.SecondReview).ToListAsync();

        Employee? selected = null;
        if (employeeId is { } id)
        {
            if (!await performance.ManagesGoalsOfAsync(User, id)) return Forbid();
            selected = await db.Employees.Include(e => e.Designation).Include(e => e.Department).FirstOrDefaultAsync(e => e.Id == id);
            if (selected is null) return NotFound();
            ViewBag.SelectedGoals = await db.EmployeeGoals.Include(g => g.OrgGoal).Include(g => g.AppraisalCycle).Include(g => g.CheckIns)
                .Where(g => g.EmployeeId == id && g.Status != GoalStatus.Cancelled).OrderBy(g => g.Status).ThenBy(g => g.DueDate).ToListAsync();
            ViewBag.SelectedFeedback = await db.PerformanceFeedback.Where(f => f.EmployeeId == id && (f.Kind != FeedbackKind.PrivateNote || f.FromEmployeeId == me))
                .OrderByDescending(f => f.CreatedAtUtc).Take(20).ToListAsync();
            ViewBag.SelectedAppraisals = await db.Appraisals.Include(a => a.AppraisalCycle).Where(a => a.EmployeeId == id && a.AppraisalCycle!.Status != CycleStatus.Draft)
                .OrderByDescending(a => a.AppraisalCycle!.PeriodEnd).ToListAsync();
            ViewBag.SelectedPlans = await db.ImprovementPlans.Where(p => p.EmployeeId == id).OrderByDescending(p => p.StartDate).ToListAsync();
        }
        ViewBag.Selected = selected;
        ViewBag.Scale = await performance.ScaleAsync();
        return View();
    }

    // ---- goals --------------------------------------------------------------------------------

    [HttpGet]
    public async Task<IActionResult> EditGoal(int? id, int? employeeId, int? cycleId)
    {
        EmployeeGoal goal;
        if (id is { } gid)
        {
            var found = await db.EmployeeGoals.Include(g => g.Employee).FirstOrDefaultAsync(g => g.Id == gid);
            if (found is null) return NotFound();
            if (!await CanEditGoalAsync(found)) return Forbid();
            goal = found;
        }
        else
        {
            var owner = employeeId ?? Me;
            if (owner is not { } o) return View("~/Views/Me/NoEmployee.cshtml");
            if (o != Me && !await performance.ManagesGoalsOfAsync(User, o)) return Forbid();
            var cycle = cycleId is { } c ? await db.AppraisalCycles.FirstOrDefaultAsync(x => x.Id == c) : null;
            var today = DateOnly.FromDateTime(DateTime.Today);
            goal = new EmployeeGoal
            {
                EmployeeId = o, Employee = await db.Employees.FindAsync(o), AppraisalCycleId = cycle?.Id,
                StartDate = cycle?.PeriodStart ?? new DateOnly(today.Year, 1, 1), DueDate = cycle?.PeriodEnd ?? new DateOnly(today.Year, 12, 31)
            };
        }
        await GoalLookups(goal);
        return View(goal);
    }

    [HttpPost]
    public async Task<IActionResult> EditGoal(int id, int employeeId, [Bind("Title,Description,Measure,KpiId,Unit,Direction,Baseline,Target,Progress,Weight,Perspective,StartDate,DueDate,OrgGoalId,AppraisalCycleId,Status")] EmployeeGoal input)
    {
        var saved = await performance.SaveGoalAsync(User, id, employeeId, input, CurrentUserName);
        if (saved.Forbidden) return Forbid();
        if (saved.Goal is not { } goal)
        {
            ModelState.AddModelError("", saved.Error!);
            var owner = id == 0 ? employeeId : await db.EmployeeGoals.Where(g => g.Id == id).Select(g => g.EmployeeId).FirstOrDefaultAsync();
            (input.Id, input.EmployeeId, input.Employee) = (id, owner, await db.Employees.FindAsync(owner));
            await GoalLookups(input);
            return View(input);
        }
        var isOwner = goal.EmployeeId == Me;
        Success(isOwner && goal.Status == GoalStatus.Proposed ? "Goal saved. When your goals are ready, send them to your manager to agree." : "Goal saved.");
        return isOwner ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Team), new { employeeId = goal.EmployeeId });
    }

    private Task<bool> CanEditGoalAsync(EmployeeGoal g) => performance.CanEditGoalAsync(User, g);

    private async Task GoalLookups(EmployeeGoal g)
    {
        var departmentId = await db.Employees.Where(e => e.Id == g.EmployeeId).Select(e => e.DepartmentId).FirstOrDefaultAsync();
        ViewBag.Kpis = await db.Kpis.Include(k => k.Department).Where(k => k.IsActive || k.Id == g.KpiId).OrderBy(k => k.DepartmentId == departmentId ? 0 : k.DepartmentId == null ? 1 : 2).ThenBy(k => k.Name).ToListAsync();
        ViewBag.OrgGoals = new SelectList(await db.OrgGoals.Include(x => x.Department).Where(x => x.Status == GoalStatus.Active && (x.DepartmentId == null || x.DepartmentId == departmentId))
            .OrderBy(x => x.DepartmentId).ThenBy(x => x.Title).Select(x => new { x.Id, Title = (x.Department == null ? "Company: " : x.Department.Name + ": ") + x.Title }).ToListAsync(), "Id", "Title", g.OrgGoalId);
        ViewBag.Cycles = new SelectList(await db.AppraisalCycles.Where(c => c.Status == CycleStatus.Draft || c.Status == CycleStatus.Open).OrderByDescending(c => c.PeriodEnd).ToListAsync(), "Id", "Name", g.AppraisalCycleId);
        ViewBag.IsOwner = g.EmployeeId == Me;
        var others = await db.EmployeeGoals.Where(x => x.EmployeeId == g.EmployeeId && x.Id != g.Id && x.Status != GoalStatus.Cancelled
            && (g.AppraisalCycleId != null ? x.AppraisalCycleId == g.AppraisalCycleId : x.AppraisalCycleId == null && x.DueDate.Year == g.DueDate.Year)).SumAsync(x => x.Weight);
        ViewBag.OtherWeight = others;
    }

    [HttpPost]
    public async Task<IActionResult> DeleteGoal(int id)
    {
        var g = await db.EmployeeGoals.FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return NotFound();
        var manages = await performance.ManagesGoalsOfAsync(User, g.EmployeeId);
        if (g.Status == GoalStatus.Proposed && (g.EmployeeId == Me || manages))
        {
            db.EmployeeGoals.Remove(g);
            Success("Goal removed.");
        }
        else if (manages && g.Status is GoalStatus.Active or GoalStatus.Completed)
        {
            g.Status = GoalStatus.Cancelled;
            Success("Goal cancelled. It stays on record but no longer counts.");
        }
        else return Forbid();
        await db.SaveChangesAsync();
        return g.EmployeeId == Me ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Team), new { employeeId = g.EmployeeId });
    }

    [HttpPost]
    public async Task<IActionResult> CheckIn(int id, decimal? actual, int? progress, GoalHealth health, string? comment)
    {
        var g = await db.EmployeeGoals.FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return NotFound();
        if (!await performance.CanCheckInAsync(User, g)) return Forbid();
        if (g.Status == GoalStatus.Proposed) Error("Progress can be recorded once the goal is agreed.");
        else if (await performance.CheckInAsync(g, actual, progress, health, comment, CurrentUserName) is { } error) Error(error);
        else Success("Progress recorded.");
        return g.EmployeeId == Me ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Team), new { employeeId = g.EmployeeId });
    }

    /// <summary>The employee tells their manager the proposed goals are ready to agree.</summary>
    [HttpPost]
    public async Task<IActionResult> SubmitGoals()
    {
        if (Me is not { } me) return View("~/Views/Me/NoEmployee.cshtml");
        var count = await db.EmployeeGoals.CountAsync(g => g.EmployeeId == me && g.Status == GoalStatus.Proposed);
        if (count == 0) Error("There are no proposed goals to send.");
        else
        {
            await notify.GoalsProposedAsync(me, count);
            Success($"{count} goal(s) sent to your manager to agree.");
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ApproveGoals(int employeeId)
    {
        if (!await performance.ManagesGoalsOfAsync(User, employeeId)) return Forbid();
        var n = await performance.ApproveGoalsAsync(employeeId, null, CurrentUserName);
        if (n == 0) Error("No goals were waiting to be agreed."); else Success($"{n} goal(s) agreed.");
        return RedirectToAction(nameof(Team), new { employeeId });
    }

    // ---- feedback -----------------------------------------------------------------------------

    [HttpGet]
    public async Task<IActionResult> Feedback(int? employeeId)
    {
        if (Me is not { } me) return View("~/Views/Me/NoEmployee.cshtml");
        ViewBag.People = new SelectList(await db.AllEmployees.Where(e => e.Status != EmployeeStatus.Separated && e.Id != me).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name", employeeId);
        ViewBag.EmployeeId = employeeId;
        ViewBag.CanNote = employeeId is { } id && await performance.ManagesGoalsOfAsync(User, id);
        ViewBag.Given = await db.PerformanceFeedback.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(f => f.Employee)
            .Where(f => f.FromEmployeeId == me).OrderByDescending(f => f.CreatedAtUtc).Take(20).ToListAsync();
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> Feedback(int employeeId, FeedbackKind kind, string? text, string? returnUrl)
    {
        if (Me is null) return View("~/Views/Me/NoEmployee.cshtml");
        var saved = await performance.GiveFeedbackAsync(User, employeeId, kind, text, CurrentUserName);
        if (saved.Forbidden) return Forbid();
        if (saved.Error is { } error) { Error(error); return RedirectToAction(nameof(Feedback), new { employeeId }); }
        Success(kind == FeedbackKind.PrivateNote ? "Note saved. Only you and HR can see it." : "Feedback sent.");
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Feedback));
    }

    // ---- the appraisal form --------------------------------------------------------------------

    public async Task<IActionResult> Appraisal(int id)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        var role = await performance.RoleAsync(User, a);
        if (!role.CanView || a.AppraisalCycle!.Status == CycleStatus.Draft && !role.IsHr) return Forbid();

        var cycle = a.AppraisalCycle!;
        var goals = await performance.GoalsFor(a.EmployeeId, cycle).Include(g => g.OrgGoal).OrderBy(g => g.DueDate).ToListAsync();
        var reviewerView = role.IsReviewer || role.IsSecondReviewer || role.IsHr;
        var from = cycle.PeriodStart.ToDateTime(TimeOnly.MinValue);
        var to = cycle.PeriodEnd.ToDateTime(TimeOnly.MaxValue);
        // The employee sees praise and suggestions; reviewers and HR also see private notes, as a reminder of the year.
        var feedback = await db.PerformanceFeedback.Where(f => f.EmployeeId == a.EmployeeId && f.CreatedAtUtc >= from && f.CreatedAtUtc <= to
            && (reviewerView || f.Kind != FeedbackKind.PrivateNote)).OrderByDescending(f => f.CreatedAtUtc).ToListAsync();
        var goalIds = goals.Select(g => g.Id).ToList();
        var checkIns = await db.GoalCheckIns.Where(c => goalIds.Contains(c.EmployeeGoalId)).OrderByDescending(c => c.CreatedAtUtc).Take(50).ToListAsync();
        var plans = reviewerView ? await db.ImprovementPlans.Where(p => p.EmployeeId == a.EmployeeId).OrderByDescending(p => p.StartDate).ToListAsync() : [];
        var asked = a.PeerRequests.Select(r => r.PeerId).ToList();
        if (reviewerView)
            ViewBag.Peers = new SelectList(await db.AllEmployees.Where(e => e.Status != EmployeeStatus.Separated && e.Id != a.EmployeeId && e.Id != Me
                && !asked.Contains(e.Id)).OrderBy(e => e.FirstName)
                .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
        return View(new AppraisalPage(a, role, performance.WritesManagerReview(role, a, User), await performance.ScaleAsync(), goals, feedback, checkIns, plans));
    }

    [HttpPost]
    public async Task<IActionResult> SaveSelf(int id, List<ItemInput>? items, SelfReviewInput self, bool submit)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        if (!(await performance.RoleAsync(User, a)).IsSelf) return Forbid();
        var error = await performance.SaveSelfAsync(a, items ?? [], self, submit);
        if (error is null) Success(submit ? "Self-review submitted to your manager." : "Draft saved."); else Error(error);
        return RedirectToAction(nameof(Appraisal), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> SaveManager(int id, List<ItemInput>? items, ManagerReviewInput review, bool submit)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        var role = await performance.RoleAsync(User, a);
        if (!performance.WritesManagerReview(role, a, User)) return Forbid();
        var error = await performance.SaveManagerAsync(a, items ?? [], review, submit, CurrentUserName);
        if (error is null) Success(submit ? $"Review of {a.Employee!.FullName} submitted." : "Draft saved."); else Error(error);
        return submit && error is null ? RedirectToAction(nameof(Team)) : RedirectToAction(nameof(Appraisal), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> SecondReview(int id, string? comment, bool agree)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        if (!(await performance.RoleAsync(User, a)).IsSecondReviewer) return Forbid();
        var error = await performance.SecondReviewAsync(a, comment, agree, CurrentUserName);
        if (error is null) Success(agree ? "Agreed and passed to HR." : "Sent back to the manager."); else Error(error);
        return RedirectToAction(nameof(Appraisal), new { id });
    }

    /// <summary>Sends the review back a step: the manager to the employee, the second reviewer or HR to the manager.</summary>
    [HttpPost]
    public async Task<IActionResult> Return(int id, string? note)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        var role = await performance.RoleAsync(User, a);
        var allowed = a.Stage switch
        {
            AppraisalStage.ManagerReview => performance.WritesManagerReview(role, a, User),
            AppraisalStage.SecondReview => role.IsSecondReviewer,
            AppraisalStage.HrReview => role.CanApprove,
            _ => false
        };
        if (!allowed) return Forbid();
        var error = await performance.ReturnAsync(a, note, CurrentUserName);
        if (error is null) Success("Sent back with your note."); else Error(error);
        return RedirectToAction(nameof(Appraisal), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> StartReview(int id)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        var role = await performance.RoleAsync(User, a);
        if (!role.IsReviewer && !(role.IsHr && access.Current.Can(Permissions.PerformanceManage))) return Forbid();
        var error = await performance.StartReviewAsync(a);
        if (error is null)
        {
            await notify.AppraisalStepAsync(a.Id);
            Success(a.Stage == AppraisalStage.SelfReview ? "Goals locked in; the self-review is open." : "Goals locked in; the review is open.");
        }
        else Error(error);
        return RedirectToAction(nameof(Appraisal), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Release(int id)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        if (!(await performance.RoleAsync(User, a)).CanApprove) return Forbid();
        var n = await performance.ReleaseAsync(a.AppraisalCycle!, [a.Id]);
        if (n == 1) Success($"Released to {a.Employee!.FullName}."); else Error("Only a review with HR can be released.");
        return RedirectToAction(nameof(Appraisal), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Acknowledge(int id, bool agrees, string? response)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        if (!(await performance.RoleAsync(User, a)).IsSelf) return Forbid();
        var error = await performance.AcknowledgeAsync(a, agrees, response);
        if (error is null) Success(agrees ? "Thank you. Your appraisal is complete." : "Recorded. HR has been told you disagree and will follow it up."); else Error(error);
        return RedirectToAction(nameof(Appraisal), new { id });
    }

    // ---- peer (360°) feedback ------------------------------------------------------------------

    [HttpPost]
    public async Task<IActionResult> RequestPeer(int id, int peerId)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return NotFound();
        var role = await performance.RoleAsync(User, a);
        if (!performance.WritesManagerReview(role, a, User) && !role.IsHr) return Forbid();
        if (a.Stage > AppraisalStage.ManagerReview) Error("Peer feedback can be asked for until the manager submits the review.");
        else if (peerId == a.EmployeeId || a.PeerRequests.Any(r => r.PeerId == peerId)) Error("Already asked, or not a colleague.");
        else if (!await db.AllEmployees.AnyAsync(e => e.Id == peerId && e.Status != EmployeeStatus.Separated)) return NotFound();
        else
        {
            var r = new PeerFeedbackRequest { AppraisalId = a.Id, PeerId = peerId, RequestedBy = CurrentUserName };
            db.PeerFeedbackRequests.Add(r);
            await db.SaveChangesAsync();
            await notify.PeerFeedbackRequestedAsync(r.Id);
            Success("Feedback requested.");
        }
        return RedirectToAction(nameof(Appraisal), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Peer(int id)
    {
        var r = await db.PeerFeedbackRequests.Include(x => x.Appraisal).ThenInclude(a => a!.Employee).ThenInclude(e => e!.Designation)
            .Include(x => x.Appraisal).ThenInclude(a => a!.AppraisalCycle).IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (r.PeerId != Me) return Forbid();
        return View(r);
    }

    [HttpPost]
    public async Task<IActionResult> Peer(int id, int? rating, string? strengths, string? improvements, bool decline = false)
    {
        var r = await db.PeerFeedbackRequests.Include(x => x.Appraisal).IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (r.PeerId != Me) return Forbid();
        if (r.SubmittedAtUtc is not null || r.Declined) { Error("You've already answered this request."); return RedirectToAction(nameof(Index)); }
        if (r.Appraisal!.Stage > AppraisalStage.SecondReview) { Error("The review has moved on; feedback is no longer needed."); return RedirectToAction(nameof(Index)); }
        if (decline) r.Declined = true;
        else
        {
            if (rating is not (>= 1 and <= 5) || string.IsNullOrWhiteSpace(strengths)) { Error("Give a rating and say what they do well."); return RedirectToAction(nameof(Peer), new { id }); }
            (r.Rating, r.Strengths, r.Improvements, r.SubmittedAtUtc) = (rating, strengths.Trim(), improvements?.Trim(), DateTime.UtcNow);
        }
        await db.SaveChangesAsync();
        Success(decline ? "Request declined." : "Thank you. Your feedback has gone to the reviewer.");
        return RedirectToAction(nameof(Index));
    }

    // ---- improvement plans --------------------------------------------------------------------

    public async Task<IActionResult> Plan(int id)
    {
        var p = await db.ImprovementPlans.Include(x => x.Employee).ThenInclude(e => e!.Designation).Include(x => x.Manager).Include(x => x.Reviews.OrderByDescending(r => r.Date))
            .Include(x => x.Appraisal).ThenInclude(a => a!.AppraisalCycle).FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        var manages = await CanRunPlanAsync(p.EmployeeId);
        if (p.EmployeeId != Me && !manages && !access.Current.Can(Permissions.PerformanceView)) return Forbid();
        ViewBag.Manages = manages;
        return View(p);
    }

    /// <summary>The line manager or HR with Manage runs a plan.</summary>
    private Task<bool> CanRunPlanAsync(int employeeId) => performance.ManagesGoalsOfAsync(User, employeeId);

    [HttpGet]
    public async Task<IActionResult> EditPlan(int? id, int? employeeId, int? appraisalId)
    {
        ImprovementPlan p;
        if (id is { } pid)
        {
            var found = await db.ImprovementPlans.Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == pid);
            if (found is null) return NotFound();
            p = found;
            if (!p.IsOpen) { Error("A finished plan can't be changed."); return RedirectToAction(nameof(Plan), new { id }); }
        }
        else
        {
            var a = appraisalId is { } aid ? await db.Appraisals.FirstOrDefaultAsync(x => x.Id == aid) : null;
            var owner = a?.EmployeeId ?? employeeId;
            if (owner is null) return BadRequest();
            var today = DateOnly.FromDateTime(DateTime.Today);
            p = new ImprovementPlan
            {
                EmployeeId = owner.Value, Employee = await db.Employees.FindAsync(owner.Value), AppraisalId = a?.Id, StartDate = today, EndDate = today.AddDays(90),
                ManagerId = a?.ReviewerId ?? await db.Employees.Where(e => e.Id == owner).Select(e => e.ReportsToId).FirstOrDefaultAsync(),
                Concerns = a?.Improvements ?? ""
            };
        }
        if (p.Employee is null) return NotFound();
        if (!await CanRunPlanAsync(p.EmployeeId)) return Forbid();
        await PlanLookups(p);
        return View(p);
    }

    [HttpPost]
    public async Task<IActionResult> EditPlan(int id, int employeeId, [Bind("AppraisalId,ManagerId,StartDate,EndDate,Concerns,Objectives,Support")] ImprovementPlan input)
    {
        var p = id == 0 ? null : await db.ImprovementPlans.FirstOrDefaultAsync(x => x.Id == id);
        if (id != 0 && p is null) return NotFound();
        var owner = p?.EmployeeId ?? employeeId;
        if (!await CanRunPlanAsync(owner)) return Forbid();
        if (p is { IsOpen: false }) { Error("A finished plan can't be changed."); return RedirectToAction(nameof(Plan), new { id }); }
        if (input.EndDate <= input.StartDate) ModelState.AddModelError(nameof(input.EndDate), "The plan must end after it starts.");
        if (string.IsNullOrWhiteSpace(input.Concerns)) ModelState.AddModelError(nameof(input.Concerns), "Describe the performance concern.");
        if (string.IsNullOrWhiteSpace(input.Objectives)) ModelState.AddModelError(nameof(input.Objectives), "Set out what success looks like.");
        if (input.ManagerId == owner) ModelState.AddModelError(nameof(input.ManagerId), "Choose someone other than the employee.");
        if (input.AppraisalId is { } aid && !await db.Appraisals.AnyAsync(a => a.Id == aid && a.EmployeeId == owner)) input.AppraisalId = null;
        if (!ModelState.IsValid)
        {
            (input.Id, input.EmployeeId, input.Employee) = (id, owner, await db.Employees.FindAsync(owner));
            await PlanLookups(input);
            return View(input);
        }
        var isNew = p is null;
        p ??= db.ImprovementPlans.Add(new ImprovementPlan { EmployeeId = owner, CreatedBy = CurrentUserName }).Entity;
        (p.AppraisalId, p.ManagerId, p.StartDate, p.EndDate) = (input.AppraisalId ?? p.AppraisalId, input.ManagerId, input.StartDate, input.EndDate);
        (p.Concerns, p.Objectives, p.Support) = (input.Concerns.Trim(), input.Objectives.Trim(), input.Support?.Trim());
        await db.SaveChangesAsync();
        if (isNew) await notify.ImprovementPlanStartedAsync(p.Id);
        Success(isNew ? "Improvement plan started. The employee has been asked to read and acknowledge it." : "Plan saved.");
        return RedirectToAction(nameof(Plan), new { id = p.Id });
    }

    private async Task PlanLookups(ImprovementPlan p) =>
        ViewBag.Managers = new SelectList(await db.AllEmployees.Where(e => e.Status != EmployeeStatus.Separated && e.Id != p.EmployeeId).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name", p.ManagerId);

    [HttpPost]
    public async Task<IActionResult> PlanReview(int id, DateOnly date, GoalHealth progress, string? note)
    {
        var p = await db.ImprovementPlans.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        if (!await CanRunPlanAsync(p.EmployeeId)) return Forbid();
        if (!p.IsOpen) Error("The plan has finished.");
        else if (string.IsNullOrWhiteSpace(note)) Error("Write what was discussed.");
        else
        {
            db.ImprovementPlanReviews.Add(new ImprovementPlanReview { ImprovementPlanId = id, Date = date, Progress = progress, Note = note.Trim(), RecordedBy = CurrentUserName });
            await db.SaveChangesAsync();
            Success("Review recorded.");
        }
        return RedirectToAction(nameof(Plan), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> ClosePlan(int id, PlanStatus status, string? outcome, DateOnly? extendTo)
    {
        var p = await db.ImprovementPlans.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        if (!await CanRunPlanAsync(p.EmployeeId)) return Forbid();
        if (!p.IsOpen) { Error("The plan has already finished."); return RedirectToAction(nameof(Plan), new { id }); }
        if (status == PlanStatus.Extended)
        {
            if (extendTo is not { } to || to <= p.EndDate) { Error("Choose a new end date after the current one."); return RedirectToAction(nameof(Plan), new { id }); }
            (p.Status, p.EndDate) = (PlanStatus.Extended, to);
            db.ImprovementPlanReviews.Add(new ImprovementPlanReview { ImprovementPlanId = id, Date = DateOnly.FromDateTime(DateTime.Today), Progress = GoalHealth.AtRisk,
                Note = $"Extended to {to:d MMM yyyy}." + (string.IsNullOrWhiteSpace(outcome) ? "" : $" {outcome.Trim()}"), RecordedBy = CurrentUserName });
        }
        else if (status is PlanStatus.Successful or PlanStatus.Unsuccessful or PlanStatus.Cancelled)
        {
            if (string.IsNullOrWhiteSpace(outcome)) { Error("Record the outcome."); return RedirectToAction(nameof(Plan), new { id }); }
            (p.Status, p.Outcome) = (status, outcome.Trim());
        }
        else return BadRequest();
        await db.SaveChangesAsync();
        Success(status == PlanStatus.Extended ? "Plan extended." : "Plan closed.");
        return RedirectToAction(nameof(Plan), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> AcknowledgePlan(int id, string? response)
    {
        var p = await db.ImprovementPlans.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        if (p.EmployeeId != Me) return Forbid();
        if (p.AcknowledgedAtUtc is null) (p.AcknowledgedAtUtc, p.EmployeeResponse) = (DateTime.UtcNow, string.IsNullOrWhiteSpace(response) ? null : response.Trim());
        await db.SaveChangesAsync();
        Success("Thank you for acknowledging the plan.");
        return RedirectToAction(nameof(Plan), new { id });
    }
}
