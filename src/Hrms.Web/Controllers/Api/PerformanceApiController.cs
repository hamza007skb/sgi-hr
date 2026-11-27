using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Email;
using Hrms.Web.Services.Performance;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>
/// Performance for the app: my goals and appraisals, my team's for managers, feedback and peer
/// requests. Same rules as the web (MyPerformanceController): every step goes through
/// <see cref="PerformanceService"/>, and what a person may do is worked out per appraisal.
/// </summary>
[Route("api/v1/performance")]
public class PerformanceApiController(HrmsDbContext db, PerformanceService performance, Notifier notify, Services.Access.AccessService access) : EmployeeApiController
{
    private IQueryable<EmployeeGoal> Goals => db.EmployeeGoals.Include(g => g.Kpi).Include(g => g.OrgGoal).Include(g => g.AppraisalCycle);

    // ---- my performance -----------------------------------------------------------------------

    [HttpGet]
    public async Task<PerformanceHomeDto> Home()
    {
        var scale = await performance.ScaleAsync();
        var goals = await Goals.Where(g => g.EmployeeId == Me && g.Status != GoalStatus.Cancelled)
            .OrderBy(g => g.Status == GoalStatus.Completed).ThenBy(g => g.DueDate).ToListAsync();
        var appraisals = await db.Appraisals.Include(a => a.AppraisalCycle).Include(a => a.Employee)
            .Where(a => a.EmployeeId == Me && a.AppraisalCycle!.Status != CycleStatus.Draft).OrderByDescending(a => a.AppraisalCycle!.PeriodEnd).ToListAsync();
        var feedback = await db.PerformanceFeedback.Where(f => f.EmployeeId == Me && f.Kind != FeedbackKind.PrivateNote)
            .OrderByDescending(f => f.CreatedAtUtc).Take(20).ToListAsync();
        var peers = await PeerRequests().Where(r => r.SubmittedAtUtc == null && !r.Declined && r.Appraisal!.Stage <= AppraisalStage.SecondReview).ToListAsync();
        var hasTeam = await db.Employees.AnyAsync(e => e.ReportsToId == Me && e.Status != EmployeeStatus.Separated);
        return new PerformanceHomeDto(goals.Select(PerformanceDtos.OwnGoal).ToList(), appraisals.Select(a => PerformanceDtos.Summary(a, scale, false)).ToList(),
            feedback.Select(PerformanceDtos.Feedback).ToList(), peers.Select(Peer).ToList(), hasTeam, await ReviewQueue().CountAsync(),
            await performance.PendingCountAsync(User));
    }

    /// <summary>The Today screen's banner: what's waiting, the most pressing first.</summary>
    [HttpGet("waiting")]
    public async Task<PerformanceWaitingDto> Waiting()
    {
        var count = await performance.PendingCountAsync(User);
        if (count == 0) return new PerformanceWaitingDto(0, null);
        var own = await db.Appraisals.Include(a => a.AppraisalCycle).Where(a => a.EmployeeId == Me && a.AppraisalCycle!.Status != CycleStatus.Draft
            && (a.Stage == AppraisalStage.GoalSetting || a.Stage == AppraisalStage.SelfReview || a.Stage == AppraisalStage.Released)).OrderBy(a => a.Stage).FirstOrDefaultAsync();
        var reviews = await ReviewQueue().CountAsync();
        var message = own?.Stage switch
        {
            AppraisalStage.SelfReview => "Your self-review is open",
            AppraisalStage.Released => "Your appraisal result is ready",
            AppraisalStage.GoalSetting => "Agree your goals for the year",
            _ => reviews > 0 ? $"{reviews} review(s) waiting for you" : "Something needs your attention"
        };
        return new PerformanceWaitingDto(count, message);
    }

    /// <summary>Appraisals waiting for this person as manager (goals or review) or second-level reviewer.</summary>
    private IQueryable<Appraisal> ReviewQueue() => db.Appraisals.Where(a => a.AppraisalCycle!.Status == CycleStatus.Open
        && ((a.ReviewerId == Me && (a.Stage == AppraisalStage.ManagerReview || a.Stage == AppraisalStage.GoalSetting)) || (a.SecondReviewerId == Me && a.Stage == AppraisalStage.SecondReview)));

    // ---- goals --------------------------------------------------------------------------------

    /// <summary>The choices for a new or changed goal for <paramref name="employeeId"/> (yourself when omitted).</summary>
    [HttpGet("goals/form")]
    public async Task<ActionResult<GoalFormDto>> GoalForm(int? employeeId, int? goalId)
    {
        var owner = employeeId ?? Me;
        if (owner != Me && !await performance.ManagesGoalsOfAsync(User, owner)) return Fail("You can't set goals for this person.", 403);
        var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == owner);
        if (e is null) return Fail("Employee not found.", 404);
        var kpis = await db.Kpis.Include(k => k.Department).Where(k => k.IsActive)
            .OrderBy(k => k.DepartmentId == e.DepartmentId ? 0 : k.DepartmentId == null ? 1 : 2).ThenBy(k => k.Name).ToListAsync();
        var cycles = await db.AppraisalCycles.Where(c => c.Status == CycleStatus.Draft || c.Status == CycleStatus.Open).OrderByDescending(c => c.PeriodEnd)
            .Select(c => new OptionDto(c.Id, c.Name)).ToListAsync();
        var supports = await db.OrgGoals.Include(x => x.Department).Where(x => x.Status == GoalStatus.Active && (x.DepartmentId == null || x.DepartmentId == e.DepartmentId))
            .OrderBy(x => x.DepartmentId).ThenBy(x => x.Title).Select(x => new OptionDto(x.Id, (x.Department == null ? "Company: " : x.Department.Name + ": ") + x.Title)).ToListAsync();
        var other = await db.EmployeeGoals.Where(g => g.EmployeeId == owner && g.Id != goalId && g.Status != GoalStatus.Cancelled && g.Status != GoalStatus.Completed).SumAsync(g => g.Weight);
        return new GoalFormDto(owner, e.FullName, owner == Me, other,
            kpis.Select(k => new KpiOptionDto(k.Id, k.Name, k.Department?.Name, k.Unit, k.Direction, k.DefaultTarget, k.Formula, k.Perspective)).ToList(), cycles, supports);
    }

    [HttpGet("goals/{id:int}")]
    public async Task<ActionResult<GoalDto>> Goal(int id)
    {
        var g = await Goals.FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return Fail("Goal not found.", 404);
        if (g.EmployeeId == Me) return PerformanceDtos.OwnGoal(g);
        return await performance.ManagesGoalsOfAsync(User, g.EmployeeId) ? PerformanceDtos.ManagedGoal(g) : Fail("You don't have access to this goal.", 403);
    }

    [HttpPost("goals")]
    public Task<ActionResult<GoalDto>> AddGoal(SaveGoalRequest request) => SaveGoal(0, request);

    [HttpPost("goals/{id:int}")]
    public async Task<ActionResult<GoalDto>> SaveGoal(int id, SaveGoalRequest request)
    {
        var input = new EmployeeGoal
        {
            Title = request.Title ?? "", Description = request.Description, Measure = request.Measure, KpiId = request.KpiId, Unit = request.Unit, Direction = request.Direction,
            Baseline = request.Baseline, Target = request.Target, Progress = request.Progress, Weight = request.Weight, Perspective = request.Perspective,
            StartDate = request.StartDate, DueDate = request.DueDate, OrgGoalId = request.OrgGoalId, AppraisalCycleId = request.AppraisalCycleId,
            Status = request.Status ?? GoalStatus.Active
        };
        var saved = await performance.SaveGoalAsync(User, id, request.EmployeeId, input, MyName);
        if (saved.Goal is not { } goal) return Fail(saved.Error!, saved.Forbidden ? 403 : 400);
        var loaded = await Goals.SingleAsync(g => g.Id == goal.Id);
        return goal.EmployeeId == Me ? PerformanceDtos.OwnGoal(loaded) : PerformanceDtos.ManagedGoal(loaded);
    }

    /// <summary>Removes a goal not yet agreed; a manager cancelling an agreed goal keeps it on record.</summary>
    [HttpPost("goals/{id:int}/remove")]
    public async Task<IActionResult> RemoveGoal(int id)
    {
        var g = await db.EmployeeGoals.FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return Fail("Goal not found.", 404);
        var manages = await performance.ManagesGoalsOfAsync(User, g.EmployeeId);
        if (g.Status == GoalStatus.Proposed && (g.EmployeeId == Me || manages)) db.EmployeeGoals.Remove(g);
        else if (manages && g.Status is GoalStatus.Active or GoalStatus.Completed) g.Status = GoalStatus.Cancelled;
        else return Fail("You can't remove this goal.", 403);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("goals/{id:int}/checkin")]
    public async Task<ActionResult<GoalDto>> CheckIn(int id, CheckInRequest request)
    {
        var g = await Goals.FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return Fail("Goal not found.", 404);
        if (!await performance.CanCheckInAsync(User, g)) return Fail("You can't update this goal.", 403);
        if (g.Status == GoalStatus.Proposed) return Fail("Progress can be recorded once the goal is agreed.");
        if (await performance.CheckInAsync(g, request.Actual, request.Progress, request.Health, request.Comment, MyName) is { } error) return Fail(error);
        return g.EmployeeId == Me ? PerformanceDtos.OwnGoal(g) : PerformanceDtos.ManagedGoal(g);
    }

    /// <summary>Tells the manager the proposed goals are ready to agree.</summary>
    [HttpPost("goals/submit")]
    public async Task<ActionResult<MessageResponse>> SubmitGoals()
    {
        var count = await db.EmployeeGoals.CountAsync(g => g.EmployeeId == Me && g.Status == GoalStatus.Proposed);
        if (count == 0) return Fail("There are no proposed goals to send.");
        await notify.GoalsProposedAsync(Me, count);
        return new MessageResponse($"{count} goal(s) sent to your manager to agree.");
    }

    // ---- the appraisal form --------------------------------------------------------------------

    [HttpGet("appraisals/{id:int}")]
    public async Task<ActionResult<AppraisalDto>> Appraisal(int id)
    {
        var (a, role, error) = await LoadAsync(id);
        if (error is not null) return error;
        return await DtoAsync(a!, role!);
    }

    [HttpPost("appraisals/{id:int}/self")]
    public async Task<ActionResult<AppraisalDto>> SaveSelf(int id, SelfReviewRequest request)
    {
        var (a, role, error) = await LoadAsync(id);
        if (error is not null) return error;
        if (!role!.IsSelf) return Fail("Only the employee writes the self-review.", 403);
        if (await performance.SaveSelfAsync(a!, Ratings(request.Items), new SelfReviewInput(request.Achievements, request.Challenges, request.TrainingNeeds), request.Submit) is { } failed)
            return Fail(failed);
        return await DtoAsync(a!, role);
    }

    [HttpPost("appraisals/{id:int}/manager")]
    public async Task<ActionResult<AppraisalDto>> SaveManager(int id, ManagerReviewRequest r)
    {
        var (a, role, error) = await LoadAsync(id);
        if (error is not null) return error;
        if (!performance.WritesManagerReview(role!, a!, User)) return Fail("Only the reviewer writes this review.", 403);
        var input = new ManagerReviewInput(r.Strengths, r.Improvements, r.DevelopmentPlan, r.Comment, r.Potential, r.RecommendedIncrementPercent,
            r.RecommendPromotion, r.RecommendImprovementPlan, r.ProbationOutcome);
        if (await performance.SaveManagerAsync(a!, Ratings(r.Items), input, r.Submit, MyName) is { } failed) return Fail(failed);
        return await DtoAsync(a!, role!);
    }

    [HttpPost("appraisals/{id:int}/second")]
    public async Task<ActionResult<AppraisalDto>> SecondReview(int id, SecondReviewRequest request)
    {
        var (a, role, error) = await LoadAsync(id);
        if (error is not null) return error;
        if (!role!.IsSecondReviewer) return Fail("Only the second-level reviewer signs this off.", 403);
        if (await performance.SecondReviewAsync(a!, request.Comment, request.Agree, MyName) is { } failed) return Fail(failed);
        return await DtoAsync(a!, role);
    }

    [HttpPost("appraisals/{id:int}/return")]
    public async Task<ActionResult<AppraisalDto>> Return(int id, ReturnRequest request)
    {
        var (a, role, error) = await LoadAsync(id);
        if (error is not null) return error;
        var allowed = a!.Stage switch
        {
            AppraisalStage.ManagerReview => performance.WritesManagerReview(role!, a, User),
            AppraisalStage.SecondReview => role!.IsSecondReviewer,
            AppraisalStage.HrReview => role!.CanApprove,
            _ => false
        };
        if (!allowed) return Fail("You can't send this back.", 403);
        if (await performance.ReturnAsync(a, request.Note, MyName) is { } failed) return Fail(failed);
        return await DtoAsync(a, role!);
    }

    /// <summary>The manager (or HR) locks in the agreed goals and opens the review.</summary>
    [HttpPost("appraisals/{id:int}/start")]
    public async Task<ActionResult<AppraisalDto>> StartReview(int id)
    {
        var (a, role, error) = await LoadAsync(id);
        if (error is not null) return error;
        if (role!.IsSelf || !await performance.ManagesGoalsOfAsync(User, a!.EmployeeId)) return Fail("Only the manager or HR starts the review.", 403);
        if (await performance.StartReviewAsync(a) is { } failed) return Fail(failed);
        await notify.AppraisalStepAsync(a.Id);
        (a, role, _) = await LoadAsync(id);
        return await DtoAsync(a!, role!);
    }

    [HttpPost("appraisals/{id:int}/acknowledge")]
    public async Task<ActionResult<AppraisalDto>> Acknowledge(int id, AcknowledgeRequest request)
    {
        var (a, role, error) = await LoadAsync(id);
        if (error is not null) return error;
        if (!role!.IsSelf) return Fail("Only the employee acknowledges their appraisal.", 403);
        if (await performance.AcknowledgeAsync(a!, request.Agrees, request.Response) is { } failed) return Fail(failed);
        return await DtoAsync(a!, role);
    }

    private async Task<(Appraisal? Appraisal, AppraisalRole? Role, ActionResult? Error)> LoadAsync(int id)
    {
        var a = await performance.LoadAsync(id);
        if (a is null) return (null, null, Fail("Appraisal not found.", 404));
        var role = await performance.RoleAsync(User, a);
        if (!role.CanView || (a.AppraisalCycle!.Status == CycleStatus.Draft && !role.IsHr)) return (null, null, Fail("You don't have access to this appraisal.", 403));
        return (a, role, null);
    }

    private async Task<AppraisalDto> DtoAsync(Appraisal a, AppraisalRole role)
    {
        var goals = a.Stage == AppraisalStage.GoalSetting
            ? await performance.GoalsFor(a.EmployeeId, a.AppraisalCycle!).Include(g => g.Kpi).Include(g => g.OrgGoal).Include(g => g.AppraisalCycle).OrderBy(g => g.DueDate).ToListAsync()
            : [];
        var managesGoals = !role.IsSelf && await performance.ManagesGoalsOfAsync(User, a.EmployeeId);
        return PerformanceDtos.Appraisal(a, role, performance.WritesManagerReview(role, a, User), managesGoals, await performance.ScaleAsync(), goals);
    }

    private static List<ItemInput> Ratings(List<ItemRatingDto>? items) => (items ?? []).Select(i => new ItemInput(i.Id, i.Rating, i.Comment, i.Actual)).ToList();

    // ---- my team ------------------------------------------------------------------------------

    [HttpGet("team")]
    public async Task<TeamDto> Team()
    {
        var scale = await performance.ScaleAsync();
        var waiting = await ReviewQueue().Include(a => a.AppraisalCycle).Include(a => a.Employee).OrderBy(a => a.Stage).ToListAsync();
        var team = await db.Employees.Include(e => e.Designation).Where(e => e.ReportsToId == Me && e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName).ToListAsync();
        var ids = team.Select(e => e.Id).ToList();
        var goals = await db.EmployeeGoals.Where(g => ids.Contains(g.EmployeeId) && g.Status != GoalStatus.Cancelled).ToListAsync();
        var current = (await db.Appraisals.Include(a => a.AppraisalCycle).Where(a => ids.Contains(a.EmployeeId) && a.AppraisalCycle!.Status == CycleStatus.Open).ToListAsync())
            .GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.AppraisalCycle!.PeriodEnd).First());
        var members = team.Select(e =>
        {
            var own = goals.Where(g => g.EmployeeId == e.Id && g.Status != GoalStatus.Proposed).ToList();
            var progress = own.Count == 0 ? 0 : (int)Math.Round(own.Average(g => (double)PerformanceService.ProgressOf(g)));
            var a = current.GetValueOrDefault(e.Id);
            return new TeamMemberDto(e.Id, e.FullName, e.Designation?.Title, own.Count, goals.Count(g => g.EmployeeId == e.Id && g.Status == GoalStatus.Proposed), progress,
                a?.Id, a?.Stage, a is null ? null : Infrastructure.PerfUi.StageLabel(a.Stage));
        }).ToList();
        return new TeamDto(waiting.Select(a => PerformanceDtos.Summary(a, scale, true)).ToList(), members);
    }

    [HttpGet("team/{employeeId:int}")]
    public async Task<ActionResult<TeamMemberDetailDto>> Member(int employeeId)
    {
        if (!await performance.ManagesGoalsOfAsync(User, employeeId)) return Fail("You don't manage this person.", 403);
        var e = await db.Employees.Include(x => x.Designation).FirstOrDefaultAsync(x => x.Id == employeeId);
        if (e is null) return Fail("Employee not found.", 404);
        var scale = await performance.ScaleAsync();
        var goals = await Goals.Where(g => g.EmployeeId == employeeId && g.Status != GoalStatus.Cancelled).OrderBy(g => g.Status).ThenBy(g => g.DueDate).ToListAsync();
        var feedback = await db.PerformanceFeedback.Where(f => f.EmployeeId == employeeId && (f.Kind != FeedbackKind.PrivateNote || f.FromEmployeeId == Me))
            .OrderByDescending(f => f.CreatedAtUtc).Take(20).ToListAsync();
        var appraisals = await db.Appraisals.Include(a => a.AppraisalCycle).Include(a => a.Employee)
            .Where(a => a.EmployeeId == employeeId && a.AppraisalCycle!.Status != CycleStatus.Draft).OrderByDescending(a => a.AppraisalCycle!.PeriodEnd).ToListAsync();
        return new TeamMemberDetailDto(e.Id, e.FullName, e.Designation?.Title, goals.Select(PerformanceDtos.ManagedGoal).ToList(),
            feedback.Select(PerformanceDtos.Feedback).ToList(), appraisals.Select(a => PerformanceDtos.Summary(a, scale, true)).ToList());
    }

    [HttpPost("team/{employeeId:int}/agree-goals")]
    public async Task<ActionResult<MessageResponse>> AgreeGoals(int employeeId)
    {
        if (!await performance.ManagesGoalsOfAsync(User, employeeId)) return Fail("You don't manage this person.", 403);
        var n = await performance.ApproveGoalsAsync(employeeId, null, MyName);
        return n == 0 ? Fail("No goals were waiting to be agreed.") : new MessageResponse($"{n} goal(s) agreed.");
    }

    // ---- feedback -----------------------------------------------------------------------------

    /// <summary>Colleagues to give feedback to; <see cref="PersonDto.CanNote"/> marks the people this user may keep private notes on.</summary>
    [HttpGet("people")]
    public async Task<List<PersonDto>> People()
    {
        var people = await db.AllEmployees.Where(e => e.Status != EmployeeStatus.Separated && e.Id != Me).OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new { e.Id, e.FirstName, e.LastName, e.EmployeeCode, e.ReportsToId }).ToListAsync();
        var hr = access.Current.Can(Hrms.Core.Common.Permissions.PerformanceManage);
        return people.Select(p => new PersonDto(p.Id, string.IsNullOrWhiteSpace(p.LastName) ? p.FirstName : $"{p.FirstName} {p.LastName}", p.EmployeeCode, hr || p.ReportsToId == Me)).ToList();
    }

    [HttpPost("feedback")]
    public async Task<ActionResult<MessageResponse>> Feedback(GiveFeedbackRequest request)
    {
        var saved = await performance.GiveFeedbackAsync(User, request.EmployeeId, request.Kind, request.Text, MyName);
        if (saved.Error is { } error) return Fail(error, saved.Forbidden ? 403 : 400);
        return new MessageResponse(request.Kind == FeedbackKind.PrivateNote ? "Note saved. Only you and HR can see it." : "Feedback sent.");
    }

    // ---- peer (360°) feedback ------------------------------------------------------------------

    private IQueryable<PeerFeedbackRequest> PeerRequests() =>
        db.PeerFeedbackRequests.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(r => r.Appraisal).ThenInclude(a => a!.Employee).ThenInclude(e => e!.Designation)
            .Include(r => r.Appraisal).ThenInclude(a => a!.AppraisalCycle).Where(r => r.PeerId == Me);

    private static PeerRequestDto Peer(PeerFeedbackRequest r) =>
        new(r.Id, r.AppraisalId, r.Appraisal!.Employee!.FullName, r.Appraisal.Employee.Designation?.Title, r.Appraisal.AppraisalCycle?.Name, r.RequestedBy,
            r.SubmittedAtUtc is not null || r.Declined);

    [HttpGet("peer/{id:int}")]
    public async Task<ActionResult<PeerRequestDto>> PeerRequest(int id) =>
        await PeerRequests().FirstOrDefaultAsync(r => r.Id == id) is { } r ? Peer(r) : Fail("Request not found.", 404);

    [HttpPost("peer/{id:int}")]
    public async Task<ActionResult<MessageResponse>> AnswerPeer(int id, PeerFeedbackDto answer)
    {
        var r = await PeerRequests().FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return Fail("Request not found.", 404);
        if (r.SubmittedAtUtc is not null || r.Declined) return Fail("You've already answered this request.");
        if (r.Appraisal!.Stage > AppraisalStage.SecondReview) return Fail("The review has moved on; feedback is no longer needed.");
        if (answer.Decline) r.Declined = true;
        else
        {
            if (answer.Rating is not (>= 1 and <= 5) || string.IsNullOrWhiteSpace(answer.Strengths)) return Fail("Give a rating and say what they do well.");
            (r.Rating, r.Strengths, r.Improvements, r.SubmittedAtUtc) = (answer.Rating, answer.Strengths.Trim(), answer.Improvements?.Trim(), DateTime.UtcNow);
        }
        await db.SaveChangesAsync();
        return new MessageResponse(answer.Decline ? "Request declined." : "Thank you. Your feedback has gone to the reviewer.");
    }
}
