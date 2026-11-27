using System.Security.Claims;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Performance;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Performance;

/// <summary>A line of an appraisal form as posted: the rating, comment and (for target goals) actual.</summary>
public record ItemInput(int Id, int? Rating, string? Comment, decimal? Actual);

/// <summary>The self-review's free text.</summary>
public record SelfReviewInput(string? Achievements, string? Challenges, string? TrainingNeeds);

/// <summary>The manager's free text and recommendations.</summary>
public record ManagerReviewInput(string? Strengths, string? Improvements, string? DevelopmentPlan, string? Comment, Potential? Potential,
    decimal? RecommendedIncrementPercent, bool RecommendPromotion, bool RecommendImprovementPlan, ProbationOutcome? ProbationOutcome);

/// <summary>What the signed-in person may do with one appraisal.</summary>
public record AppraisalRole(bool IsSelf, bool IsReviewer, bool IsSecondReviewer, bool IsHr, bool CanApprove)
{
    public bool CanView => IsSelf || IsReviewer || IsSecondReviewer || IsHr;
    /// <summary>Reviewers and HR see everything; the employee sees the result only once it's released.</summary>
    public bool SeesManagerPart(Appraisal a) => IsReviewer || IsSecondReviewer || IsHr || a.Stage >= AppraisalStage.Released;
}

/// <summary>
/// Goals, appraisal cycles and the review workflow. Every step checks the appraisal's stage, so a
/// stale form or a second click can't move a review twice. See docs/PERFORMANCE.md.
/// </summary>
public class PerformanceService(HrmsDbContext db, TimeProvider time, SalaryService salaries, Access.AccessService access, Email.Notifier? notify = null)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ---- rating scale ---------------------------------------------------------------------------

    /// <summary>The company's scale, best first. A company that has never opened Performance gets the default one.</summary>
    public async Task<List<RatingLevel>> ScaleAsync(CancellationToken ct = default)
    {
        var scale = await db.RatingLevels.OrderByDescending(l => l.Value).ToListAsync(ct);
        if (scale.Count > 0) return scale;
        db.RatingLevels.AddRange(AppraisalScoring.DefaultScale());
        await db.SaveChangesAsync(ct);
        return await db.RatingLevels.OrderByDescending(l => l.Value).ToListAsync(ct);
    }

    // ---- who may do what ------------------------------------------------------------------------

    public async Task<AppraisalRole> RoleAsync(ClaimsPrincipal user, Appraisal a, CancellationToken ct = default)
    {
        var me = user.EmployeeId();
        var rights = await access.GetAsync(user, ct);
        // HR only within their data access: the appraisal query is already scoped, so being able to load it is the check.
        var isHr = rights.CanAny(Permissions.PerformanceView, Permissions.PerformanceManage, Permissions.PerformanceApprove);
        return new AppraisalRole(me == a.EmployeeId, me is not null && me == a.ReviewerId, me is not null && me == a.SecondReviewerId,
            isHr && me != a.EmployeeId, rights.Can(Permissions.PerformanceApprove) && me != a.EmployeeId);
    }

    /// <summary>
    /// Whether this person writes the manager's part: the reviewer, or HR with Manage when there's no
    /// reviewer (someone with no line manager).
    /// </summary>
    public bool WritesManagerReview(AppraisalRole role, Appraisal a, ClaimsPrincipal user) =>
        role.IsReviewer || (a.ReviewerId is null && role.IsHr && access.Current.Can(Permissions.PerformanceManage));

    /// <summary>Whether this person may set and agree an employee's goals: their manager, or HR with Manage.</summary>
    public async Task<bool> ManagesGoalsOfAsync(ClaimsPrincipal user, int employeeId, CancellationToken ct = default)
    {
        var me = user.EmployeeId();
        if (me == employeeId) return false;
        if ((await access.GetAsync(user, ct)).Can(Permissions.PerformanceManage)) return await db.Employees.AnyAsync(e => e.Id == employeeId, ct);
        return me is not null && await db.Employees.AnyAsync(e => e.Id == employeeId && e.ReportsToId == me, ct);
    }

    /// <summary>What's waiting for this person: their own steps, reviews of others, goals to agree and feedback asked of them.</summary>
    public async Task<int> PendingCountAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (user.EmployeeId() is not { } me) return 0;
        var own = await db.Appraisals.CountAsync(a => a.EmployeeId == me && a.AppraisalCycle!.Status != CycleStatus.Draft
            && (a.Stage == AppraisalStage.GoalSetting || a.Stage == AppraisalStage.SelfReview || a.Stage == AppraisalStage.Released), ct);
        var reviews = await db.Appraisals.CountAsync(a => a.AppraisalCycle!.Status != CycleStatus.Draft
            && ((a.ReviewerId == me && a.Stage == AppraisalStage.ManagerReview) || (a.SecondReviewerId == me && a.Stage == AppraisalStage.SecondReview)), ct);
        var goals = await db.EmployeeGoals.CountAsync(g => g.Status == GoalStatus.Proposed && g.Employee!.ReportsToId == me, ct);
        var peers = await db.PeerFeedbackRequests.CountAsync(r => r.PeerId == me && r.SubmittedAtUtc == null && !r.Declined
            && r.Appraisal!.Stage <= AppraisalStage.SecondReview, ct);
        return own + reviews + goals + peers;
    }

    // ---- goals ----------------------------------------------------------------------------------

    /// <summary>Checks a goal before it's saved. Returns why it can't be, or null.</summary>
    public static string? Validate(EmployeeGoal g)
    {
        if (string.IsNullOrWhiteSpace(g.Title)) return "Give the goal a title.";
        if (g.DueDate < g.StartDate) return "The due date is before the start date.";
        if (g.Weight is < 0 or > 100) return "Weight is a percentage from 0 to 100.";
        if (g.Measure == GoalMeasure.Target && g.Target is null) return "Enter the target, or measure the goal by milestones instead.";
        if (g.Measure == GoalMeasure.Target && g.Direction == KpiDirection.HigherIsBetter && g.Target <= 0) return "A higher-is-better target must be above zero.";
        if (g.Progress is < 0 or > 100) return "Progress is a percentage from 0 to 100.";
        return null;
    }

    /// <summary>How far through a goal is, 0–100, for progress bars.</summary>
    public static int ProgressOf(EmployeeGoal g) => g.Status == GoalStatus.Completed ? 100
        : g.Measure == GoalMeasure.Milestone ? g.Progress
        : (int)Math.Min(100, AppraisalScoring.Achievement(g.Direction, g.Target, g.Actual) ?? 0);

    public async Task<string?> CheckInAsync(EmployeeGoal g, decimal? actual, int? progress, GoalHealth health, string? comment, string by, CancellationToken ct = default)
    {
        if (g.Status is GoalStatus.Cancelled) return "This goal was cancelled.";
        if (g.Measure == GoalMeasure.Target && actual is null) return "Enter the actual so far.";
        if (g.Measure == GoalMeasure.Milestone && progress is not (>= 0 and <= 100)) return "Enter progress as a percentage from 0 to 100.";
        db.GoalCheckIns.Add(new GoalCheckIn
        {
            EmployeeGoalId = g.Id, EmployeeId = g.EmployeeId, Actual = g.Measure == GoalMeasure.Target ? actual : null,
            Progress = g.Measure == GoalMeasure.Milestone ? progress : null, Health = health, Comment = Clean(comment), RecordedBy = by
        });
        if (g.Measure == GoalMeasure.Target) g.Actual = actual; else g.Progress = progress!.Value;
        g.Health = health;
        if (g.Measure == GoalMeasure.Milestone && progress == 100 && g.Status == GoalStatus.Active) g.Status = GoalStatus.Completed;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>The manager agrees the goals an employee proposed.</summary>
    public async Task<int> ApproveGoalsAsync(int employeeId, IReadOnlyCollection<int>? goalIds, string by, CancellationToken ct = default)
    {
        var goals = await db.EmployeeGoals.Where(g => g.EmployeeId == employeeId && g.Status == GoalStatus.Proposed
            && (goalIds == null || goalIds.Contains(g.Id))).ToListAsync(ct);
        foreach (var g in goals) (g.Status, g.ApprovedBy, g.ApprovedAtUtc) = (GoalStatus.Active, by, Now);
        await db.SaveChangesAsync(ct);
        if (goals.Count > 0 && notify is not null) await notify.GoalsAgreedAsync(employeeId, goals.Count, by);
        return goals.Count;
    }

    /// <summary>The owner may change a goal until it's agreed; the manager and HR any time before it's cancelled.</summary>
    public async Task<bool> CanEditGoalAsync(ClaimsPrincipal user, EmployeeGoal g) =>
        g.Status != GoalStatus.Cancelled && (g.EmployeeId == user.EmployeeId() ? g.Status == GoalStatus.Proposed : await ManagesGoalsOfAsync(user, g.EmployeeId));

    /// <summary>The owner, their manager and HR record progress.</summary>
    public async Task<bool> CanCheckInAsync(ClaimsPrincipal user, EmployeeGoal g) =>
        g.EmployeeId == user.EmployeeId() || await ManagesGoalsOfAsync(user, g.EmployeeId);

    public record GoalSave(EmployeeGoal? Goal, string? Error, bool Forbidden = false);

    /// <summary>
    /// Adds or changes a goal for the web form and the app alike. The employee's own goals wait
    /// for their manager (Proposed); goals the manager or HR set are agreed at once.
    /// </summary>
    public async Task<GoalSave> SaveGoalAsync(ClaimsPrincipal user, int id, int employeeId, EmployeeGoal input, string by, CancellationToken ct = default)
    {
        var goal = id == 0 ? null : await db.EmployeeGoals.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (id != 0 && goal is null) return new(null, "Goal not found.");
        var owner = goal?.EmployeeId ?? employeeId;
        var isOwner = owner == user.EmployeeId();
        if (goal is not null ? !await CanEditGoalAsync(user, goal) : !isOwner && !await ManagesGoalsOfAsync(user, owner, ct))
            return new(null, "You can't change this goal.", Forbidden: true);
        if (input.KpiId is { } k)
        {
            if (await db.Kpis.FirstOrDefaultAsync(x => x.Id == k, ct) is not { } kpi) return new(null, "Unknown KPI.");
            (input.Unit, input.Direction, input.Measure) = (kpi.Unit, kpi.Direction, GoalMeasure.Target);
        }
        if (input.OrgGoalId is { } og && !await db.OrgGoals.AnyAsync(x => x.Id == og, ct)) return new(null, "Unknown company or department goal.");
        if (input.AppraisalCycleId is { } c && !await db.AppraisalCycles.AnyAsync(x => x.Id == c && x.Status != CycleStatus.Closed, ct)) return new(null, "Choose an open cycle.");
        if (Validate(input) is { } error) return new(null, error);

        var isNew = goal is null;
        goal ??= db.EmployeeGoals.Add(new EmployeeGoal { EmployeeId = owner, CreatedBy = by }).Entity;
        (goal.Title, goal.Description, goal.Measure, goal.KpiId) = (input.Title.Trim(), Clean(input.Description), input.Measure, input.KpiId);
        (goal.Unit, goal.Direction, goal.Baseline, goal.Target, goal.Weight) = (input.Unit, input.Direction, input.Baseline, input.Measure == GoalMeasure.Target ? input.Target : null, input.Weight);
        (goal.Perspective, goal.StartDate, goal.DueDate, goal.OrgGoalId, goal.AppraisalCycleId) = (input.Perspective, input.StartDate, input.DueDate, input.OrgGoalId, input.AppraisalCycleId);
        if (goal.Measure == GoalMeasure.Milestone && isNew) goal.Progress = Math.Clamp(input.Progress, 0, 100);
        if (isOwner)
        {
            if (isNew || goal.Status == GoalStatus.Proposed) goal.Status = GoalStatus.Proposed;
        }
        else
        {
            goal.Status = isNew || input.Status == GoalStatus.Proposed ? GoalStatus.Active : input.Status;
            if (goal.ApprovedAtUtc is null) (goal.ApprovedBy, goal.ApprovedAtUtc) = (by, Now);
        }
        await db.SaveChangesAsync(ct);
        return new(goal, null);
    }

    public record FeedbackSave(PerformanceFeedback? Feedback, string? Error, bool Forbidden = false);

    /// <summary>Praise or a suggestion for anyone; a private note only about someone the person manages (or anyone, for HR).</summary>
    public async Task<FeedbackSave> GiveFeedbackAsync(ClaimsPrincipal user, int employeeId, FeedbackKind kind, string? text, string fromName, CancellationToken ct = default)
    {
        if (user.EmployeeId() is not { } me) return new(null, "Your login isn't linked to an employee.");
        if (employeeId == me) return new(null, "Feedback is for other people.");
        if (!await db.AllEmployees.AnyAsync(e => e.Id == employeeId && e.Status != EmployeeStatus.Separated, ct)) return new(null, "Employee not found.");
        if (kind == FeedbackKind.PrivateNote && !await ManagesGoalsOfAsync(user, employeeId, ct)) return new(null, "Only their manager or HR can keep private notes.", Forbidden: true);
        if (string.IsNullOrWhiteSpace(text)) return new(null, "Write your feedback.");
        var trimmed = text.Trim();
        var f = new PerformanceFeedback { EmployeeId = employeeId, FromEmployeeId = me, FromName = fromName, Kind = kind, Text = trimmed[..Math.Min(trimmed.Length, 2000)] };
        db.PerformanceFeedback.Add(f);
        await db.SaveChangesAsync(ct);
        if (notify is not null) await notify.FeedbackReceivedAsync(f);
        return new(f, null);
    }

    /// <summary>The goals an appraisal rates: agreed goals set for the cycle, plus in-year goals that fall due in its period.</summary>
    public IQueryable<EmployeeGoal> GoalsFor(int employeeId, AppraisalCycle cycle) =>
        db.EmployeeGoals.Where(g => g.EmployeeId == employeeId && g.Status != GoalStatus.Cancelled
            && (g.AppraisalCycleId == cycle.Id || (g.AppraisalCycleId == null && g.DueDate >= cycle.PeriodStart && g.DueDate <= cycle.PeriodEnd)));

    // ---- cycles ---------------------------------------------------------------------------------

    /// <summary>
    /// Puts employees into a cycle with the cycle's form, their line manager as reviewer and, when the
    /// form asks for it, the manager's manager as second reviewer. Anyone already in it is skipped.
    /// </summary>
    public async Task<int> AddParticipantsAsync(AppraisalCycle cycle, IReadOnlyCollection<int> employeeIds, CancellationToken ct = default)
    {
        if (cycle.Status is CycleStatus.Released or CycleStatus.Closed) return 0;
        var template = await db.AppraisalTemplates.SingleAsync(t => t.Id == cycle.AppraisalTemplateId, ct);
        var existing = await db.Appraisals.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Where(a => a.AppraisalCycleId == cycle.Id).Select(a => a.EmployeeId).ToListAsync(ct);
        var employees = await db.Employees.Include(e => e.ReportsTo)
            .Where(e => employeeIds.Contains(e.Id) && e.Status != EmployeeStatus.Separated && !existing.Contains(e.Id)).ToListAsync(ct);
        var added = new List<Appraisal>();
        foreach (var e in employees)
        {
            var a = new Appraisal
            {
                AppraisalCycleId = cycle.Id, EmployeeId = e.Id, AppraisalTemplateId = template.Id, ReviewerId = e.ReportsToId,
                SecondReviewerId = template.SecondLevelReview ? e.ReportsTo?.ReportsToId : null,
                GoalsWeight = template.GoalsWeight, HasSelfReview = template.SelfReview, HasSecondReview = template.SecondLevelReview,
                Stage = AppraisalStage.GoalSetting
            };
            db.Appraisals.Add(a);
            added.Add(a);
        }
        await db.SaveChangesAsync(ct);
        if (cycle.Status == CycleStatus.Open)
            foreach (var a in added) await BeginAsync(cycle, a, ct);
        return added.Count;
    }

    /// <summary>Changes the form for someone whose review hasn't started yet.</summary>
    public async Task<string?> ChangeTemplateAsync(Appraisal a, int templateId, CancellationToken ct = default)
    {
        if (a.Stage > AppraisalStage.GoalSetting) return "The review has started; its form can no longer change.";
        var t = await db.AppraisalTemplates.FirstOrDefaultAsync(x => x.Id == templateId && x.IsActive, ct);
        if (t is null) return "Choose an active form.";
        (a.AppraisalTemplateId, a.GoalsWeight, a.HasSelfReview, a.HasSecondReview) = (t.Id, t.GoalsWeight, t.SelfReview, t.SecondLevelReview);
        if (!t.SecondLevelReview) a.SecondReviewerId = null;
        else if (a.SecondReviewerId is null && a.ReviewerId is { } r)
            a.SecondReviewerId = await db.Employees.Where(e => e.Id == r).Select(e => e.ReportsToId).FirstOrDefaultAsync(ct);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> LaunchAsync(AppraisalCycle cycle, string by, CancellationToken ct = default)
    {
        if (cycle.Status != CycleStatus.Draft) return "This cycle has already been launched.";
        var appraisals = await db.Appraisals.Where(a => a.AppraisalCycleId == cycle.Id).ToListAsync(ct);
        if (appraisals.Count == 0) return "Add the people to be appraised first.";
        (cycle.Status, cycle.LaunchedAtUtc) = (CycleStatus.Open, Now);
        await db.SaveChangesAsync(ct);
        foreach (var a in appraisals) await BeginAsync(cycle, a, ct);
        return null;
    }

    /// <summary>Opens one appraisal: goal setting, or straight into the reviews when the cycle uses goals already set.</summary>
    private async Task BeginAsync(AppraisalCycle cycle, Appraisal a, CancellationToken ct)
    {
        if (cycle.StartWithGoalSetting || await StartReviewAsync(a, force: true, ct) is not null)
        {
            a.Stage = AppraisalStage.GoalSetting;
            await db.SaveChangesAsync(ct);
        }
        if (notify is not null) await notify.AppraisalStepAsync(a.Id);
    }

    /// <summary>
    /// Ends goal setting: the agreed goals and the form's competencies become the lines to rate.
    /// Refused while goals are still waiting to be agreed or their weights don't add up to 100%,
    /// unless <paramref name="force"/> (HR moving everyone on), which still refuses an empty form.
    /// </summary>
    public async Task<string?> StartReviewAsync(Appraisal a, bool force = false, CancellationToken ct = default)
    {
        if (a.Stage != AppraisalStage.GoalSetting) return "The review has already started.";
        var cycle = await db.AppraisalCycles.SingleAsync(c => c.Id == a.AppraisalCycleId, ct);
        if (cycle.Status != CycleStatus.Open) return "The cycle isn't open.";
        var goals = await GoalsFor(a.EmployeeId, cycle).OrderBy(g => g.DueDate).ThenBy(g => g.Id).ToListAsync(ct);
        var proposed = goals.Count(g => g.Status == GoalStatus.Proposed);
        var agreed = goals.Where(g => g.Status is GoalStatus.Active or GoalStatus.Completed).ToList();
        var competencies = await db.AppraisalTemplateCompetencies.Include(c => c.Competency)
            .Where(c => c.AppraisalTemplateId == a.AppraisalTemplateId && c.Competency!.IsActive).OrderBy(c => c.Id).ToListAsync(ct);
        if (!force)
        {
            if (proposed > 0) return $"{proposed} goal(s) are still waiting to be agreed.";
            if (a.GoalsWeight > 0 && agreed.Count == 0) return "Agree at least one goal first.";
            var total = agreed.Sum(g => g.Weight);
            if (a.GoalsWeight > 0 && Math.Abs(total - 100) > 0.5m) return $"Goal weights add up to {total:0.##}%; they must add up to 100%.";
        }
        if (agreed.Count == 0 && competencies.Count == 0) return "There's nothing to rate: no agreed goals, and the form has no competencies.";

        db.AppraisalItems.RemoveRange(await db.AppraisalItems.Where(i => i.AppraisalId == a.Id).ToListAsync(ct));
        var order = 0;
        foreach (var g in agreed)
            db.AppraisalItems.Add(new AppraisalItem
            {
                AppraisalId = a.Id, EmployeeGoalId = g.Id, Title = g.Title, Description = g.Description, Weight = g.Weight,
                Measure = g.Measure, Unit = g.Unit, Direction = g.Direction, Target = g.Target, Actual = g.Measure == GoalMeasure.Target ? g.Actual : null,
                SortOrder = order++
            });
        foreach (var c in competencies)
            db.AppraisalItems.Add(new AppraisalItem
            {
                AppraisalId = a.Id, IsCompetency = true, CompetencyId = c.CompetencyId, Title = c.Competency!.Name,
                Description = c.Competency.Indicators ?? c.Competency.Description, Weight = c.Weight, SortOrder = order++
            });
        a.Stage = a.HasSelfReview ? AppraisalStage.SelfReview : AppraisalStage.ManagerReview;
        a.ReturnNote = null;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Moves everyone still at goal setting into the reviews. Returns how many moved, and who couldn't and why.</summary>
    public async Task<(int Moved, List<string> Problems)> StartAllReviewsAsync(AppraisalCycle cycle, CancellationToken ct = default)
    {
        var waiting = await db.Appraisals.Include(a => a.Employee).Where(a => a.AppraisalCycleId == cycle.Id && a.Stage == AppraisalStage.GoalSetting).ToListAsync(ct);
        var (moved, problems) = (0, new List<string>());
        foreach (var a in waiting)
        {
            if (await StartReviewAsync(a, force: false, ct) is { } error) { problems.Add($"{a.Employee!.FullName}: {error}"); continue; }
            moved++;
            if (notify is not null) await notify.AppraisalStepAsync(a.Id);
        }
        return (moved, problems);
    }

    // ---- reviews --------------------------------------------------------------------------------

    public Task<Appraisal?> LoadAsync(int id, CancellationToken ct = default) =>
        db.Appraisals.Include(a => a.Employee).ThenInclude(e => e!.Designation)
            .Include(a => a.Employee).ThenInclude(e => e!.Department)
            .Include(a => a.AppraisalCycle).Include(a => a.AppraisalTemplate)
            .Include(a => a.Reviewer).Include(a => a.SecondReviewer)
            .Include(a => a.Items.OrderBy(i => i.SortOrder))
            .Include(a => a.PeerRequests).ThenInclude(r => r.Peer)
            .AsSplitQuery().FirstOrDefaultAsync(a => a.Id == id, ct);

    /// <summary>Saves the employee's self-review; on <paramref name="submit"/> it goes to the manager and can't be changed.</summary>
    public async Task<string?> SaveSelfAsync(Appraisal a, IReadOnlyList<ItemInput> items, SelfReviewInput input, bool submit, CancellationToken ct = default)
    {
        if (a.Stage != AppraisalStage.SelfReview) return "The self-review isn't open.";
        if (Apply(a, items, manager: false) is { } error) return error;
        (a.Achievements, a.Challenges, a.TrainingNeeds) = (Clean(input.Achievements), Clean(input.Challenges), Clean(input.TrainingNeeds));
        a.SelfScore = AppraisalScoring.Score(a.Items, a.GoalsWeight, manager: false).Overall;
        if (submit)
        {
            if (a.Items.FirstOrDefault(i => i.SelfRating is null) is { } missing) return $"Rate every line before submitting (\"{missing.Title}\" isn't rated).";
            if (a.Achievements is null) return "Describe your main achievements before submitting.";
            (a.Stage, a.SelfSubmittedAtUtc, a.ReturnNote) = (AppraisalStage.ManagerReview, Now, null);
        }
        await db.SaveChangesAsync(ct);
        if (submit && notify is not null) await notify.AppraisalStepAsync(a.Id);
        return null;
    }

    /// <summary>
    /// Saves the manager's review; on <paramref name="submit"/> the scores are worked out and it goes
    /// to the second reviewer or HR.
    /// </summary>
    public async Task<string?> SaveManagerAsync(Appraisal a, IReadOnlyList<ItemInput> items, ManagerReviewInput input, bool submit, string by, CancellationToken ct = default)
    {
        if (a.Stage != AppraisalStage.ManagerReview) return "The manager's review isn't open.";
        if (input.RecommendedIncrementPercent is < 0 or > 100) return "The recommended increment is a percentage from 0 to 100.";
        if (Apply(a, items, manager: true) is { } error) return error;
        (a.Strengths, a.Improvements, a.DevelopmentPlan, a.ManagerComment) = (Clean(input.Strengths), Clean(input.Improvements), Clean(input.DevelopmentPlan), Clean(input.Comment));
        (a.Potential, a.RecommendedIncrementPercent, a.RecommendPromotion, a.RecommendImprovementPlan) =
            (input.Potential, input.RecommendedIncrementPercent, input.RecommendPromotion, input.RecommendImprovementPlan);
        a.ProbationOutcome = input.ProbationOutcome;
        var scale = await ScaleAsync(ct);
        var scores = AppraisalScoring.Score(a.Items, a.GoalsWeight, manager: true);
        (a.GoalsScore, a.CompetenciesScore, a.ManagerScore) = (scores.Goals, scores.Competencies, scores.Overall);
        a.ManagerRating = AppraisalScoring.RatingFor(scores.Overall, scale);
        if (submit)
        {
            if (a.Items.FirstOrDefault(i => i.ManagerRating is null) is { } missing) return $"Rate every line before submitting (\"{missing.Title}\" isn't rated).";
            if (a.ManagerComment is null) return "Write an overall comment before submitting.";
            if (a.Potential is null) return "Assess the employee's potential before submitting.";
            var cycle = await db.AppraisalCycles.SingleAsync(c => c.Id == a.AppraisalCycleId, ct);
            if (cycle.Type == CycleType.Probation && a.ProbationOutcome is null) return "Recommend whether to confirm the employee.";
            a.FinalRating = a.ManagerRating;
            a.IncrementPercent = a.RecommendedIncrementPercent ?? scale.FirstOrDefault(l => l.Value == a.ManagerRating)?.SuggestedIncrementPercent;
            (a.ManagerName, a.ManagerSubmittedAtUtc, a.ReturnNote) = (by, Now, null);
            a.Stage = a.HasSecondReview && a.SecondReviewerId is not null ? AppraisalStage.SecondReview : AppraisalStage.HrReview;
            // The actuals the manager confirmed are the goals' latest results.
            foreach (var item in a.Items.Where(i => i.Actual is not null && i.EmployeeGoalId is not null))
                if (await db.EmployeeGoals.FirstOrDefaultAsync(g => g.Id == item.EmployeeGoalId, ct) is { Measure: GoalMeasure.Target } goal) goal.Actual = item.Actual;
        }
        await db.SaveChangesAsync(ct);
        if (submit && notify is not null) await notify.AppraisalStepAsync(a.Id);
        return null;
    }

    /// <summary>The manager's manager agrees (on to HR) or sends it back to the manager.</summary>
    public async Task<string?> SecondReviewAsync(Appraisal a, string? comment, bool agree, string by, CancellationToken ct = default)
    {
        if (a.Stage != AppraisalStage.SecondReview) return "The second-level review isn't open.";
        if (!agree) return await ReturnAsync(a, comment, by, ct);
        (a.SecondReviewerComment, a.SecondReviewerName, a.SecondSubmittedAtUtc, a.Stage) = (Clean(comment), by, Now, AppraisalStage.HrReview);
        await db.SaveChangesAsync(ct);
        if (notify is not null) await notify.AppraisalStepAsync(a.Id);
        return null;
    }

    /// <summary>Sends an appraisal back one step: manager → employee, second reviewer or HR → manager. A reason is required.</summary>
    public async Task<string?> ReturnAsync(Appraisal a, string? note, string by, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(note)) return "Say why you're sending it back.";
        var to = a.Stage switch
        {
            AppraisalStage.ManagerReview when a.HasSelfReview => AppraisalStage.SelfReview,
            AppraisalStage.SecondReview or AppraisalStage.HrReview => AppraisalStage.ManagerReview,
            _ => (AppraisalStage?)null
        };
        if (to is null) return "It can't be sent back from here.";
        (a.Stage, a.ReturnNote) = (to.Value, $"{by}: {note.Trim()}");
        if (to == AppraisalStage.SelfReview) a.SelfSubmittedAtUtc = null;
        if (to == AppraisalStage.ManagerReview) (a.ManagerSubmittedAtUtc, a.SecondSubmittedAtUtc) = (null, null);
        await db.SaveChangesAsync(ct);
        if (notify is not null) await notify.AppraisalStepAsync(a.Id);
        return null;
    }

    /// <summary>HR sets the final rating and increment. A rating different from the manager's needs a reason, which stays on record.</summary>
    public async Task<string?> CalibrateAsync(Appraisal a, int finalRating, decimal? incrementPercent, string? reason, string? hrComment, string by, CancellationToken ct = default)
    {
        if (a.Stage != AppraisalStage.HrReview) return "Only reviews with HR can be calibrated.";
        var scale = await ScaleAsync(ct);
        if (scale.All(l => l.Value != finalRating)) return "Choose a rating from the scale.";
        if (incrementPercent is < 0 or > 100) return "The increment is a percentage from 0 to 100.";
        if (finalRating != a.ManagerRating && string.IsNullOrWhiteSpace(reason)) return "Give the reason for changing the manager's rating.";
        a.FinalRating = finalRating;
        a.CalibrationReason = finalRating == a.ManagerRating ? null : reason!.Trim();
        a.CalibratedBy = by;
        a.IncrementPercent = incrementPercent;
        a.HrComment = Clean(hrComment);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Shows results to the employees: every review with HR in the cycle, or just the ones given.</summary>
    public async Task<int> ReleaseAsync(AppraisalCycle cycle, IReadOnlyCollection<int>? ids, CancellationToken ct = default)
    {
        var ready = await db.Appraisals.Where(a => a.AppraisalCycleId == cycle.Id && a.Stage == AppraisalStage.HrReview && (ids == null || ids.Contains(a.Id))).ToListAsync(ct);
        foreach (var a in ready) (a.Stage, a.ReleasedAtUtc) = (AppraisalStage.Released, Now);
        // Once nobody is left in progress, the cycle as a whole is released.
        var stillOpen = await db.Appraisals.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .AnyAsync(a => a.AppraisalCycleId == cycle.Id && a.Stage < AppraisalStage.HrReview, ct);
        var unreleased = await db.Appraisals.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .CountAsync(a => a.AppraisalCycleId == cycle.Id && a.Stage == AppraisalStage.HrReview, ct) - ready.Count;
        if (!stillOpen && unreleased == 0 && cycle.Status == CycleStatus.Open) (cycle.Status, cycle.ReleasedAtUtc) = (CycleStatus.Released, Now);
        await db.SaveChangesAsync(ct);
        if (notify is not null) foreach (var a in ready) await notify.AppraisalStepAsync(a.Id);
        return ready.Count;
    }

    public async Task<string?> AcknowledgeAsync(Appraisal a, bool agrees, string? response, CancellationToken ct = default)
    {
        if (a.Stage != AppraisalStage.Released) return "There's nothing to acknowledge yet.";
        if (!agrees && string.IsNullOrWhiteSpace(response)) return "Say what you disagree with, so HR can follow it up.";
        (a.EmployeeAgrees, a.EmployeeResponse, a.AcknowledgedAtUtc, a.Stage) = (agrees, Clean(response), Now, AppraisalStage.Acknowledged);
        await db.SaveChangesAsync(ct);
        if (!agrees && notify is not null) await notify.AppraisalDisputedAsync(a.Id);
        return null;
    }

    /// <summary>
    /// Turns released increments into salary revisions from <paramref name="effectiveFrom"/>, through
    /// the normal salary rules. Only individually agreed salaries: pay-scale staff move by stages and
    /// promotions, not percentages. Each appraisal is applied once.
    /// </summary>
    public async Task<(int Applied, List<string> Skipped)> ApplyIncrementsAsync(AppraisalCycle cycle, DateOnly effectiveFrom, string by, CancellationToken ct = default)
    {
        var due = await db.Appraisals.Include(a => a.Employee)
            .Where(a => a.AppraisalCycleId == cycle.Id && a.Stage >= AppraisalStage.Released && a.IncrementAppliedAtUtc == null && a.IncrementPercent > 0)
            .ToListAsync(ct);
        var scale = await ScaleAsync(ct);
        var (applied, skipped) = (0, new List<string>());
        foreach (var a in due)
        {
            var e = a.Employee!;
            var current = await salaries.CurrentAsync(e.Id, effectiveFrom);
            if (current is null) { skipped.Add($"{e.FullName}: no salary on record."); continue; }
            if (current.Basis != SalarySystem.Individual) { skipped.Add($"{e.FullName}: on a pay scale; use promotions or the annual increment."); continue; }
            var gross = Math.Round(current.GrossSalary * (1 + a.IncrementPercent!.Value / 100m), 0, MidpointRounding.AwayFromZero);
            var rating = scale.FirstOrDefault(l => l.Value == a.FinalRating)?.Name ?? "";
            var error = await salaries.ReviseAsync(e, new SalaryChange(effectiveFrom, SalarySystem.Individual, gross, null, null,
                $"Performance increment {a.IncrementPercent:0.##}% ({cycle.Name}: {rating})"), null, by);
            if (error is not null) { skipped.Add($"{e.FullName}: {error}"); continue; }
            a.IncrementAppliedAtUtc = Now;
            applied++;
        }
        cycle.IncrementEffectiveFrom = effectiveFrom;
        await db.SaveChangesAsync(ct);
        return (applied, skipped);
    }

    public async Task<string?> CloseAsync(AppraisalCycle cycle, CancellationToken ct = default)
    {
        if (cycle.Status != CycleStatus.Released) return "Release the results before closing the cycle.";
        cycle.Status = CycleStatus.Closed;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Copies posted ratings onto the appraisal's lines. Ratings outside the scale are refused.</summary>
    private static string? Apply(Appraisal a, IReadOnlyList<ItemInput> items, bool manager)
    {
        foreach (var input in items)
        {
            var item = a.Items.FirstOrDefault(i => i.Id == input.Id);
            if (item is null) continue;
            if (input.Rating is < 1 or > 5) return "Ratings are from 1 to 5.";
            if (manager) (item.ManagerRating, item.ManagerComment) = (input.Rating, Clean(input.Comment));
            else (item.SelfRating, item.SelfComment) = (input.Rating, Clean(input.Comment));
            if (!item.IsCompetency && item.Measure == GoalMeasure.Target && input.Actual is not null) item.Actual = input.Actual;
        }
        return null;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
