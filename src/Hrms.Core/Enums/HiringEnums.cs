namespace Hrms.Core.Enums;

public enum JobStatus
{
    Draft = 1,
    /// <summary>Submitted by a recruiter or manager; HR or an admin must approve before it opens.</summary>
    PendingApproval = 2,
    Open = 3,
    OnHold = 4,
    Closed = 5,
}

/// <summary>The hiring pipeline, in order. Rejected and Withdrawn are exits, not steps.</summary>
public enum ApplicationStage
{
    Applied = 1,
    Screening = 2,
    Interview = 3,
    Offer = 4,
    Hired = 5,
    Rejected = 6,
    Withdrawn = 7,
}

public enum CandidateSource { CareersPage = 1, Referral = 2, JobBoard = 3, Agency = 4, WalkIn = 5, LinkedIn = 6, Other = 7 }

public enum InterviewMode { InPerson = 1, Video = 2, Phone = 3 }

public enum InterviewStatus { Scheduled = 1, Completed = 2, Cancelled = 3, NoShow = 4 }

public enum Recommendation { StrongNo = 1, No = 2, Yes = 3, StrongYes = 4 }

public enum OfferStatus { Draft = 1, Sent = 2, Accepted = 3, Declined = 4, Withdrawn = 5 }

public enum ApplicationEventType { Applied = 1, StageChanged = 2, Note = 3, InterviewScheduled = 4, Feedback = 5, Offer = 6, Hired = 7 }
