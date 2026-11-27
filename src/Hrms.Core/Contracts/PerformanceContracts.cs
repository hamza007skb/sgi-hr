using Hrms.Core.Enums;

namespace Hrms.Core.Contracts;

// ---- goals ------------------------------------------------------------------------------------

/// <summary>One goal as the app shows it. <see cref="ProgressPercent"/> is 0–100 for a progress bar.</summary>
public record GoalDto(int Id, int EmployeeId, string Title, string? Description, GoalMeasure Measure, KpiUnit Unit, KpiDirection Direction, ScorecardPerspective Perspective, decimal? Baseline,
    decimal? Target, decimal? Actual, int Progress, decimal Weight, GoalStatus Status, GoalHealth Health, DateOnly StartDate, DateOnly DueDate,
    int? KpiId, string? Kpi, int? OrgGoalId, string? Supports, int? AppraisalCycleId, string? Cycle, int ProgressPercent, decimal? Achievement,
    bool CanEdit, bool CanRemove, bool CanCheckIn);

public record KpiOptionDto(int Id, string Name, string? Department, KpiUnit Unit, KpiDirection Direction, decimal? DefaultTarget, string? Formula, ScorecardPerspective Perspective);

public record OptionDto(int Id, string Name);

/// <summary>What the goal form offers: KPIs (the person's department first), open cycles and the goals a goal can support.</summary>
public record GoalFormDto(int EmployeeId, string EmployeeName, bool IsOwner, decimal OtherWeight, List<KpiOptionDto> Kpis, List<OptionDto> Cycles, List<OptionDto> Supports);

public record SaveGoalRequest(int EmployeeId, string Title, string? Description, GoalMeasure Measure, int? KpiId, KpiUnit Unit, KpiDirection Direction,
    decimal? Baseline, decimal? Target, int Progress, decimal Weight, ScorecardPerspective Perspective, DateOnly StartDate, DateOnly DueDate,
    int? OrgGoalId, int? AppraisalCycleId, GoalStatus? Status = null);

public record CheckInRequest(decimal? Actual, int? Progress, GoalHealth Health, string? Comment);

// ---- my performance ---------------------------------------------------------------------------

public record AppraisalSummaryDto(int Id, int EmployeeId, string EmployeeName, string Cycle, DateOnly PeriodStart, DateOnly PeriodEnd,
    AppraisalStage Stage, string StageLabel, int? FinalRating, string? FinalRatingName, string? FinalRatingColor, string? DueNote);

public record FeedbackDto(string From, FeedbackKind Kind, string Text, DateTime AtUtc);

public record PeerRequestDto(int Id, int AppraisalId, string About, string? AboutDesignation, string? Cycle, string? RequestedBy, bool Answered);

/// <summary>Everything the app's Performance screen shows. <see cref="Waiting"/> = what needs this person, as on the web's badge.</summary>
public record PerformanceHomeDto(List<GoalDto> Goals, List<AppraisalSummaryDto> Appraisals, List<FeedbackDto> Feedback,
    List<PeerRequestDto> PeerRequests, bool HasTeam, int TeamWaiting, int Waiting);

// ---- the appraisal form -----------------------------------------------------------------------

public record RatingLevelDto(int Value, string Name, string? Description, decimal MinScore, string Color);

/// <summary>A rated line. Ratings and comments the viewer may not see yet come as null.</summary>
public record AppraisalItemDto(int Id, bool IsCompetency, string Title, string? Description, decimal Weight, GoalMeasure? Measure, KpiUnit? Unit,
    KpiDirection? Direction, decimal? Target, decimal? Actual, decimal? Achievement, int? SuggestedRating,
    int? SelfRating, string? SelfComment, int? ManagerRating, string? ManagerComment);

/// <summary>
/// One appraisal for one viewer. The Can… flags say what this person may do now; fields they
/// may not see (the manager's part before release, potential and recommendations for the
/// employee) are null.
/// </summary>
public record AppraisalDto(int Id, int EmployeeId, string EmployeeName, string? Designation, string? Department, string Cycle, CycleType CycleType,
    DateOnly PeriodStart, DateOnly PeriodEnd, AppraisalStage Stage, string StageLabel, string? Reviewer, string? SecondReviewer, string Form,
    int GoalsWeight, bool HasSelfReview, bool HasSecondReview, string? ReturnNote, string? DueNote,
    bool IsSelf, bool CanEditSelf, bool CanEditManager, bool CanSecondReview, bool CanStartReview, bool CanManageGoals, bool CanAcknowledge, bool CanReturn,
    List<AppraisalItemDto> Items, List<GoalDto> Goals, List<RatingLevelDto> Scale,
    string? Achievements, string? Challenges, string? TrainingNeeds, decimal? SelfScore,
    string? Strengths, string? Improvements, string? DevelopmentPlan, string? ManagerComment, string? ManagerName,
    decimal? GoalsScore, decimal? CompetenciesScore, decimal? ManagerScore, int? ManagerRating,
    Potential? Potential, decimal? RecommendedIncrementPercent, bool? RecommendPromotion, bool? RecommendImprovementPlan, ProbationOutcome? ProbationOutcome,
    string? SecondReviewerComment, int? FinalRating, string? HrComment,
    bool? EmployeeAgrees, string? EmployeeResponse, DateTime? AcknowledgedAtUtc, int CycleId = 0);

public record ItemRatingDto(int Id, int? Rating, string? Comment, decimal? Actual);

public record SelfReviewRequest(List<ItemRatingDto> Items, string? Achievements, string? Challenges, string? TrainingNeeds, bool Submit);

public record ManagerReviewRequest(List<ItemRatingDto> Items, string? Strengths, string? Improvements, string? DevelopmentPlan, string? Comment,
    Potential? Potential, decimal? RecommendedIncrementPercent, bool RecommendPromotion, bool RecommendImprovementPlan, ProbationOutcome? ProbationOutcome, bool Submit);

public record SecondReviewRequest(string? Comment, bool Agree);

public record ReturnRequest(string? Note);

public record AcknowledgeRequest(bool Agrees, string? Response);

// ---- my team ----------------------------------------------------------------------------------

public record TeamMemberDto(int EmployeeId, string Name, string? Designation, int Goals, int Proposed, int ProgressPercent, int? AppraisalId, AppraisalStage? Stage, string? StageLabel);

public record TeamDto(List<AppraisalSummaryDto> Waiting, List<TeamMemberDto> Members);

public record TeamMemberDetailDto(int EmployeeId, string Name, string? Designation, List<GoalDto> Goals, List<FeedbackDto> Feedback, List<AppraisalSummaryDto> Appraisals);

// ---- feedback ---------------------------------------------------------------------------------

public record PersonDto(int Id, string Name, string Code, bool CanNote);

public record GiveFeedbackRequest(int EmployeeId, FeedbackKind Kind, string Text);

public record PeerFeedbackDto(int? Rating, string? Strengths, string? Improvements, bool Decline);

/// <summary>For the Today screen's banner: how many performance tasks wait, and the first in words.</summary>
public record PerformanceWaitingDto(int Count, string? Message);
