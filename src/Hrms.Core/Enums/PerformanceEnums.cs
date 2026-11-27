namespace Hrms.Core.Enums;

public enum KpiUnit { Percent = 1, Number = 2, Amount = 3, Days = 4, Hours = 5, Score = 6 }

/// <summary>Whether beating the target means a bigger number (sales) or a smaller one (claim settlement days).</summary>
public enum KpiDirection { HigherIsBetter = 1, LowerIsBetter = 2 }

/// <summary>The balanced-scorecard view a KPI or goal belongs to, so a scorecard isn't all money.</summary>
public enum ScorecardPerspective { Financial = 1, Customer = 2, InternalProcess = 3, PeopleAndLearning = 4 }

public enum CompetencyCategory { Core = 1, Functional = 2, Leadership = 3 }

/// <summary>How a goal is measured: against a numeric target (often a KPI), or as a piece of work done in steps.</summary>
public enum GoalMeasure { Target = 1, Milestone = 2 }

public enum GoalStatus
{
    /// <summary>Put forward by the employee; the manager hasn't agreed it yet.</summary>
    Proposed = 1,
    Active = 2,
    Completed = 3,
    Cancelled = 4,
}

public enum GoalHealth { OnTrack = 1, AtRisk = 2, Behind = 3 }

public enum FeedbackKind
{
    Praise = 1,
    Suggestion = 2,
    /// <summary>A manager's own record of something that happened. Never shown to the employee.</summary>
    PrivateNote = 3,
}

public enum CycleType { Annual = 1, MidYear = 2, Quarterly = 3, Probation = 4, Other = 5 }

public enum CycleStatus
{
    /// <summary>Being set up: no one has been asked for anything yet.</summary>
    Draft = 1,
    Open = 2,
    /// <summary>Results are visible to employees.</summary>
    Released = 3,
    /// <summary>Finished and locked.</summary>
    Closed = 4,
}

/// <summary>Where one person's appraisal is, in order.</summary>
public enum AppraisalStage
{
    GoalSetting = 1,
    SelfReview = 2,
    ManagerReview = 3,
    SecondReview = 4,
    /// <summary>With HR for calibration and release.</summary>
    HrReview = 5,
    /// <summary>The employee can see the result and is asked to acknowledge it.</summary>
    Released = 6,
    Acknowledged = 7,
}

public enum Potential { Low = 1, Medium = 2, High = 3 }

public enum ProbationOutcome { Confirm = 1, Extend = 2, DoNotConfirm = 3 }

public enum PlanStatus { Active = 1, Extended = 2, Successful = 3, Unsuccessful = 4, Cancelled = 5 }
