using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Performance;
using Hrms.Web.Infrastructure;

namespace Hrms.Web.Services.Performance;

/// <summary>
/// The app's view of goals and appraisals. What each viewer may see follows the same rules as the
/// web form (Views/MyPerformance/Appraisal.cshtml): the employee sees the manager's part only once
/// released, and never potential, recommendations or calibration reasons.
/// </summary>
public static class PerformanceDtos
{
    /// <summary>Needs Kpi, OrgGoal and AppraisalCycle loaded.</summary>
    public static GoalDto Goal(EmployeeGoal g, bool canEdit, bool canRemove, bool canCheckIn) => new(
        g.Id, g.EmployeeId, g.Title, g.Description, g.Measure, g.Unit, g.Direction, g.Perspective, g.Baseline, g.Target, g.Actual, g.Progress, g.Weight, g.Status, g.Health,
        g.StartDate, g.DueDate, g.KpiId, g.Kpi?.Name, g.OrgGoalId, g.OrgGoal?.Title, g.AppraisalCycleId, g.AppraisalCycle?.Name,
        PerformanceService.ProgressOf(g), g.Measure == GoalMeasure.Target ? AppraisalScoring.Achievement(g.Direction, g.Target, g.Actual) : null,
        canEdit, canRemove, canCheckIn && g.Status == GoalStatus.Active);

    /// <summary>The employee's own goals: theirs to change only until agreed.</summary>
    public static GoalDto OwnGoal(EmployeeGoal g) => Goal(g, g.Status == GoalStatus.Proposed, g.Status == GoalStatus.Proposed, true);

    /// <summary>A team member's goals, as their manager or HR sees them.</summary>
    public static GoalDto ManagedGoal(EmployeeGoal g) => Goal(g, g.Status != GoalStatus.Cancelled, g.Status != GoalStatus.Cancelled, true);

    public static string? DueNote(Appraisal a)
    {
        var c = a.AppraisalCycle!;
        var due = a.Stage switch
        {
            AppraisalStage.GoalSetting => c.GoalSettingDue,
            AppraisalStage.SelfReview => c.SelfReviewDue,
            AppraisalStage.ManagerReview or AppraisalStage.SecondReview => c.ManagerReviewDue,
            _ => null
        };
        return due is { } d ? $"Due {d:d MMM yyyy}" : null;
    }

    /// <summary>Needs AppraisalCycle and Employee loaded. The final rating shows only once it may be seen.</summary>
    public static AppraisalSummaryDto Summary(Appraisal a, IReadOnlyList<RatingLevel> scale, bool reviewerSide)
    {
        var showFinal = a.FinalRating is not null && (a.Stage >= AppraisalStage.Released || (reviewerSide && a.Stage >= AppraisalStage.HrReview));
        var level = showFinal ? scale.FirstOrDefault(l => l.Value == a.FinalRating) : null;
        return new(a.Id, a.EmployeeId, a.Employee!.FullName, a.AppraisalCycle!.Name, a.AppraisalCycle.PeriodStart, a.AppraisalCycle.PeriodEnd,
            a.Stage, PerfUi.StageLabel(a.Stage), showFinal ? a.FinalRating : null, level?.Name, level?.Color, DueNote(a));
    }

    public static FeedbackDto Feedback(PerformanceFeedback f) => new(f.FromName, f.Kind, f.Text, f.CreatedAtUtc);

    /// <summary>One appraisal for one viewer (<paramref name="role"/>); see the class summary for what each may see.</summary>
    public static AppraisalDto Appraisal(Appraisal a, AppraisalRole role, bool writesManager, bool managesGoals, IReadOnlyList<RatingLevel> scale, IEnumerable<EmployeeGoal> goals)
    {
        var e = a.Employee!;
        var c = a.AppraisalCycle!;
        var editSelf = role.IsSelf && a.Stage == AppraisalStage.SelfReview;
        var editManager = writesManager && a.Stage == AppraisalStage.ManagerReview;
        var reviewerSide = role.IsReviewer || role.IsSecondReviewer || role.IsHr;
        var showSelf = a.HasSelfReview && (role.IsSelf || a.SelfSubmittedAtUtc is not null);
        var showManager = role.SeesManagerPart(a) && (a.ManagerSubmittedAtUtc is not null || editManager || (reviewerSide && a.Items.Any(i => i.ManagerRating is not null)));
        var showFinal = a.FinalRating is not null && (a.Stage >= AppraisalStage.Released || (reviewerSide && a.Stage >= AppraisalStage.HrReview));
        var canReturn = (editManager && a.HasSelfReview) || (role.IsSecondReviewer && a.Stage == AppraisalStage.SecondReview) || (role.CanApprove && a.Stage == AppraisalStage.HrReview);
        var startReview = a.Stage == AppraisalStage.GoalSetting && managesGoals && !role.IsSelf;

        var items = a.Items.OrderBy(i => i.SortOrder).Select(i =>
        {
            var achievement = i.Measure == GoalMeasure.Target ? AppraisalScoring.Achievement(i.Direction ?? KpiDirection.HigherIsBetter, i.Target, i.Actual) : null;
            return new AppraisalItemDto(i.Id, i.IsCompetency, i.Title, i.Description, i.Weight, i.Measure, i.Unit, i.Direction, i.Target, i.Actual,
                achievement, AppraisalScoring.SuggestedRating(achievement, scale),
                showSelf ? i.SelfRating : null, showSelf ? i.SelfComment : null,
                showManager ? i.ManagerRating : null, showManager ? i.ManagerComment : null);
        }).ToList();
        var goalDtos = goals.Select(g => role.IsSelf ? OwnGoal(g) : managesGoals ? ManagedGoal(g) : Goal(g, false, false, false)).ToList();

        return new AppraisalDto(a.Id, a.EmployeeId, e.FullName, e.Designation?.Title, e.Department?.Name, c.Name, c.Type, c.PeriodStart, c.PeriodEnd,
            a.Stage, PerfUi.StageLabel(a.Stage), a.Reviewer?.FullName, a.SecondReviewer?.FullName, a.AppraisalTemplate?.Name ?? "",
            a.GoalsWeight, a.HasSelfReview, a.HasSecondReview, a.Stage < AppraisalStage.HrReview ? a.ReturnNote : null, DueNote(a),
            role.IsSelf, editSelf, editManager, role.IsSecondReviewer && a.Stage == AppraisalStage.SecondReview, startReview, managesGoals && !role.IsSelf,
            role.IsSelf && a.Stage == AppraisalStage.Released, canReturn,
            items, goalDtos, scale.OrderByDescending(l => l.Value).Select(l => new RatingLevelDto(l.Value, l.Name, l.Description, l.MinScore, l.Color)).ToList(),
            showSelf ? a.Achievements : null, showSelf ? a.Challenges : null, showSelf ? a.TrainingNeeds : null, showSelf ? a.SelfScore : null,
            showManager ? a.Strengths : null, showManager ? a.Improvements : null, showManager ? a.DevelopmentPlan : null, showManager ? a.ManagerComment : null,
            showManager ? a.ManagerName : null,
            showManager ? a.GoalsScore : null, showManager ? a.CompetenciesScore : null, showManager ? a.ManagerScore : null, showManager ? a.ManagerRating : null,
            reviewerSide ? a.Potential : null, reviewerSide ? a.RecommendedIncrementPercent : null, reviewerSide ? a.RecommendPromotion : null,
            reviewerSide ? a.RecommendImprovementPlan : null, reviewerSide ? a.ProbationOutcome : null,
            reviewerSide ? a.SecondReviewerComment : null, showFinal ? a.FinalRating : null, showFinal ? a.HrComment : null,
            a.EmployeeAgrees, a.EmployeeResponse, a.AcknowledgedAtUtc, a.AppraisalCycleId);
    }
}
