using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

/// <summary>
/// One level of the company's rating scale (5 = Outstanding … 1 = Unsatisfactory). The scale turns
/// scores into ratings, KPI achievement into suggested ratings, and ratings into suggested increments.
/// </summary>
public class RatingLevel : TenantEntity
{
    /// <summary>1 to 5; higher is better.</summary>
    public int Value { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>The overall score (on the 1–5 scale) from which an appraisal earns this rating.</summary>
    public decimal MinScore { get; set; }
    /// <summary>The KPI achievement % from which a target goal suggests this rating.</summary>
    public decimal MinAchievement { get; set; }
    /// <summary>Starting point for the increment of someone with this rating; HR can change it per person.</summary>
    public decimal SuggestedIncrementPercent { get; set; }
    /// <summary>Roughly what share of people the company expects at this level. Guidance for calibration, never a quota.</summary>
    public decimal? GuidelinePercent { get; set; }
    public string Color { get; set; } = "#4f46e5";
}

/// <summary>A reusable measure, e.g. "Claims settled within SLA (%)". Goals can be set against it.</summary>
public class Kpi : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>How it's measured, e.g. "Claims settled within 15 days ÷ claims settled".</summary>
    public string? Formula { get; set; }
    public KpiUnit Unit { get; set; } = KpiUnit.Percent;
    public KpiDirection Direction { get; set; } = KpiDirection.HigherIsBetter;
    public decimal? DefaultTarget { get; set; }
    public ScorecardPerspective Perspective { get; set; } = ScorecardPerspective.InternalProcess;
    /// <summary>The department it's usually for; null for any.</summary>
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A behaviour rated in appraisals, e.g. Teamwork, with what it looks like in practice.</summary>
public class Competency : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Observable behaviours, one per line, so ratings are about what people do rather than personality.</summary>
    public string? Indicators { get; set; }
    public CompetencyCategory Category { get; set; } = CompetencyCategory.Core;
    public bool IsActive { get; set; } = true;
}

/// <summary>An appraisal form: what's rated, and how the parts add up to the overall score.</summary>
public class AppraisalTemplate : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Share of the overall score from goals and KPIs, 0–100; competencies get the rest.</summary>
    public int GoalsWeight { get; set; } = 70;
    public int CompetenciesWeight => 100 - GoalsWeight;
    public bool SelfReview { get; set; } = true;
    /// <summary>The manager's manager reviews after the manager.</summary>
    public bool SecondLevelReview { get; set; }
    public bool IsActive { get; set; } = true;
    public List<AppraisalTemplateCompetency> Competencies { get; set; } = [];
}

public class AppraisalTemplateCompetency : TenantEntity
{
    public int AppraisalTemplateId { get; set; }
    public AppraisalTemplate? AppraisalTemplate { get; set; }
    public int CompetencyId { get; set; }
    public Competency? Competency { get; set; }
    /// <summary>Relative weight among the form's competencies.</summary>
    public int Weight { get; set; } = 1;
}

/// <summary>
/// A company goal (no department) or a department goal: the top of the cascade that employee goals
/// align to.
/// </summary>
public class OrgGoal : TenantEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Null for a company-wide goal.</summary>
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    /// <summary>The company goal a department goal supports.</summary>
    public int? ParentId { get; set; }
    public OrgGoal? Parent { get; set; }
    public ScorecardPerspective Perspective { get; set; } = ScorecardPerspective.Financial;
    public DateOnly StartDate { get; set; }
    public DateOnly DueDate { get; set; }
    /// <summary>The person accountable, e.g. the department head.</summary>
    public int? OwnerId { get; set; }
    public Employee? Owner { get; set; }
    public GoalStatus Status { get; set; } = GoalStatus.Active;
}

/// <summary>One of an employee's goals for a period: a SMART goal or a KPI target, weighted among their goals.</summary>
public class EmployeeGoal : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public GoalMeasure Measure { get; set; } = GoalMeasure.Target;
    public int? KpiId { get; set; }
    public Kpi? Kpi { get; set; }
    public KpiUnit Unit { get; set; } = KpiUnit.Percent;
    public KpiDirection Direction { get; set; } = KpiDirection.HigherIsBetter;
    public decimal? Baseline { get; set; }
    public decimal? Target { get; set; }
    /// <summary>The latest actual, from the last check-in.</summary>
    public decimal? Actual { get; set; }
    /// <summary>For milestone goals: how far through, 0–100.</summary>
    public int Progress { get; set; }
    /// <summary>Share of the employee's goals score, in %; the goals in one appraisal add up to 100.</summary>
    public decimal Weight { get; set; }
    public ScorecardPerspective Perspective { get; set; } = ScorecardPerspective.InternalProcess;
    public DateOnly StartDate { get; set; }
    public DateOnly DueDate { get; set; }
    public GoalStatus Status { get; set; } = GoalStatus.Active;
    public GoalHealth Health { get; set; } = GoalHealth.OnTrack;
    /// <summary>The company or department goal this supports.</summary>
    public int? OrgGoalId { get; set; }
    public OrgGoal? OrgGoal { get; set; }
    /// <summary>The cycle these goals were set for; null for goals set during the year, which count in the cycle whose period they fall due in.</summary>
    public int? AppraisalCycleId { get; set; }
    public AppraisalCycle? AppraisalCycle { get; set; }
    public string? CreatedBy { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public List<GoalCheckIn> CheckIns { get; set; } = [];
}

/// <summary>A dated progress update on a goal, so a review at year end isn't from memory.</summary>
public class GoalCheckIn : TenantEntity, IEmployeeRecord
{
    public int EmployeeGoalId { get; set; }
    public EmployeeGoal? EmployeeGoal { get; set; }
    /// <summary>The goal's owner, copied so data access follows the employee.</summary>
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public decimal? Actual { get; set; }
    public int? Progress { get; set; }
    public GoalHealth Health { get; set; } = GoalHealth.OnTrack;
    public string? Comment { get; set; }
    public string? RecordedBy { get; set; }
}

/// <summary>Feedback about an employee at any time of year: praise, a suggestion, or a manager's private note.</summary>
public class PerformanceFeedback : TenantEntity, IEmployeeRecord
{
    /// <summary>Who it's about.</summary>
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int? FromEmployeeId { get; set; }
    public Employee? FromEmployee { get; set; }
    public string FromName { get; set; } = "";
    public FeedbackKind Kind { get; set; } = FeedbackKind.Praise;
    public string Text { get; set; } = "";
}

/// <summary>One appraisal round: a period, the people in it and the stage dates.</summary>
public class AppraisalCycle : TenantEntity
{
    public string Name { get; set; } = "";
    public CycleType Type { get; set; } = CycleType.Annual;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    /// <summary>Appraisals start by agreeing goals; otherwise they start at the reviews, using goals already set.</summary>
    public bool StartWithGoalSetting { get; set; } = true;
    public DateOnly? GoalSettingDue { get; set; }
    public DateOnly? SelfReviewDue { get; set; }
    public DateOnly? ManagerReviewDue { get; set; }
    public int AppraisalTemplateId { get; set; }
    public AppraisalTemplate? AppraisalTemplate { get; set; }
    public CycleStatus Status { get; set; } = CycleStatus.Draft;
    /// <summary>When performance increments are effective once applied, e.g. 1 July.</summary>
    public DateOnly? IncrementEffectiveFrom { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? LaunchedAtUtc { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    public List<Appraisal> Appraisals { get; set; } = [];
}

/// <summary>One person's review in a cycle.</summary>
public class Appraisal : TenantEntity, IEmployeeRecord
{
    public int AppraisalCycleId { get; set; }
    public AppraisalCycle? AppraisalCycle { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int AppraisalTemplateId { get; set; }
    public AppraisalTemplate? AppraisalTemplate { get; set; }
    /// <summary>The line manager who reviews, taken from Reports to at launch. Null: HR reviews.</summary>
    public int? ReviewerId { get; set; }
    public Employee? Reviewer { get; set; }
    public int? SecondReviewerId { get; set; }
    public Employee? SecondReviewer { get; set; }
    public AppraisalStage Stage { get; set; } = AppraisalStage.GoalSetting;
    /// <summary>The form's split, copied at launch so editing the form later doesn't change running reviews.</summary>
    public int GoalsWeight { get; set; }
    public bool HasSelfReview { get; set; }
    public bool HasSecondReview { get; set; }

    // Self-review
    public string? Achievements { get; set; }
    public string? Challenges { get; set; }
    public string? TrainingNeeds { get; set; }
    public decimal? SelfScore { get; set; }
    public DateTime? SelfSubmittedAtUtc { get; set; }

    // Manager review
    public string? Strengths { get; set; }
    public string? Improvements { get; set; }
    public string? DevelopmentPlan { get; set; }
    public string? ManagerComment { get; set; }
    public decimal? GoalsScore { get; set; }
    public decimal? CompetenciesScore { get; set; }
    public decimal? ManagerScore { get; set; }
    /// <summary>The rating the manager's scores add up to.</summary>
    public int? ManagerRating { get; set; }
    public Potential? Potential { get; set; }
    public decimal? RecommendedIncrementPercent { get; set; }
    public bool RecommendPromotion { get; set; }
    public bool RecommendImprovementPlan { get; set; }
    public ProbationOutcome? ProbationOutcome { get; set; }
    public string? ManagerName { get; set; }
    public DateTime? ManagerSubmittedAtUtc { get; set; }

    // Second-level review
    public string? SecondReviewerComment { get; set; }
    public string? SecondReviewerName { get; set; }
    public DateTime? SecondSubmittedAtUtc { get; set; }

    // HR
    /// <summary>The rating after calibration; the manager's rating until HR changes it.</summary>
    public int? FinalRating { get; set; }
    public string? CalibrationReason { get; set; }
    public string? CalibratedBy { get; set; }
    public string? HrComment { get; set; }
    public decimal? IncrementPercent { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    public DateTime? IncrementAppliedAtUtc { get; set; }

    // Employee's acknowledgement
    public bool? EmployeeAgrees { get; set; }
    public string? EmployeeResponse { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }

    /// <summary>Who sent it back, and why, when a reviewer returned it a stage.</summary>
    public string? ReturnNote { get; set; }

    public List<AppraisalItem> Items { get; set; } = [];
    public List<PeerFeedbackRequest> PeerRequests { get; set; } = [];
}

/// <summary>One rated line of an appraisal: a goal or a competency, as it stood when the review began.</summary>
public class AppraisalItem : TenantEntity
{
    public int AppraisalId { get; set; }
    public Appraisal? Appraisal { get; set; }
    public bool IsCompetency { get; set; }
    public int? EmployeeGoalId { get; set; }
    public EmployeeGoal? EmployeeGoal { get; set; }
    public int? CompetencyId { get; set; }
    public Competency? Competency { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public decimal Weight { get; set; }
    public GoalMeasure? Measure { get; set; }
    public KpiUnit? Unit { get; set; }
    public KpiDirection? Direction { get; set; }
    public decimal? Target { get; set; }
    public decimal? Actual { get; set; }
    public int? SelfRating { get; set; }
    public string? SelfComment { get; set; }
    public int? ManagerRating { get; set; }
    public string? ManagerComment { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A colleague's input to someone's review, asked for by the reviewer (360° feedback).</summary>
public class PeerFeedbackRequest : TenantEntity
{
    public int AppraisalId { get; set; }
    public Appraisal? Appraisal { get; set; }
    public int PeerId { get; set; }
    public Employee? Peer { get; set; }
    public string? RequestedBy { get; set; }
    /// <summary>1–5 overall, optional.</summary>
    public int? Rating { get; set; }
    public string? Strengths { get; set; }
    public string? Improvements { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public bool Declined { get; set; }
}

/// <summary>A performance improvement plan: what must change, by when, the support given, and how it ended.</summary>
public class ImprovementPlan : TenantEntity, IEmployeeRecord
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    /// <summary>The appraisal that led to it, if any.</summary>
    public int? AppraisalId { get; set; }
    public Appraisal? Appraisal { get; set; }
    /// <summary>Who runs it with the employee.</summary>
    public int? ManagerId { get; set; }
    public Employee? Manager { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    /// <summary>The performance problem, with examples.</summary>
    public string Concerns { get; set; } = "";
    /// <summary>Measurable objectives that mean success, one per line.</summary>
    public string Objectives { get; set; } = "";
    /// <summary>Training, coaching or resources the company provides.</summary>
    public string? Support { get; set; }
    public PlanStatus Status { get; set; } = PlanStatus.Active;
    public string? Outcome { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }
    public string? EmployeeResponse { get; set; }
    public List<ImprovementPlanReview> Reviews { get; set; } = [];

    public bool IsOpen => Status is PlanStatus.Active or PlanStatus.Extended;
}

public class ImprovementPlanReview : TenantEntity
{
    public int ImprovementPlanId { get; set; }
    public ImprovementPlan? ImprovementPlan { get; set; }
    public DateOnly Date { get; set; }
    public GoalHealth Progress { get; set; } = GoalHealth.OnTrack;
    public string Note { get; set; } = "";
    public string? RecordedBy { get; set; }
}
