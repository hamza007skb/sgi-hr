using Hrms.Core.Common;
using Hrms.Core.Enums;

namespace Hrms.Core.Entities;

public class JobOpening : TenantEntity
{
    /// <summary>Public reference shown to candidates, e.g. JOB-0007.</summary>
    public string Reference { get; set; } = "";
    public string Title { get; set; } = "";
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int? DesignationId { get; set; }
    public Designation? Designation { get; set; }
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
    public int Openings { get; set; } = 1;
    public string Description { get; set; } = "";
    public string? Requirements { get; set; }
    public decimal? SalaryMin { get; set; }
    public decimal? SalaryMax { get; set; }
    /// <summary>Show the salary range on the careers page.</summary>
    public bool ShowSalary { get; set; }
    public int? MinExperienceYears { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Draft;
    /// <summary>Listed on the public careers page. Only possible while the job is open.</summary>
    public bool IsPublished { get; set; }
    public DateOnly? ClosingDate { get; set; }
    public int? HiringManagerId { get; set; }
    public Employee? HiringManager { get; set; }
    public string? RequestedBy { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public DateTime? PublishedAtUtc { get; set; }

    public List<JobApplication> Applications { get; set; } = [];

    /// <summary>Open, published and not past its closing date.</summary>
    public bool AcceptsApplications(DateOnly today) => Status == JobStatus.Open && IsPublished && (ClosingDate is null || ClosingDate >= today);
}

/// <summary>A person in the talent pool. One record per email address per company, however many jobs they apply for.</summary>
public class Candidate : TenantEntity
{
    public string FirstName { get; set; } = "";
    public string? LastName { get; set; }
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string? City { get; set; }
    public string? CurrentEmployer { get; set; }
    public string? CurrentTitle { get; set; }
    public decimal? ExperienceYears { get; set; }
    public decimal? ExpectedSalary { get; set; }
    public int? NoticePeriodDays { get; set; }
    public string? LinkedInUrl { get; set; }
    public CandidateSource Source { get; set; } = CandidateSource.CareersPage;
    public string? CvPath { get; set; }
    public string? CvFileName { get; set; }
    public string? Tags { get; set; }
    /// <summary>When the candidate agreed to their data being kept for recruitment.</summary>
    public DateTime? ConsentAtUtc { get; set; }

    public List<JobApplication> Applications { get; set; } = [];

    public string FullName => string.IsNullOrWhiteSpace(LastName) ? FirstName : $"{FirstName} {LastName}";
}

public class JobApplication : TenantEntity
{
    public int JobOpeningId { get; set; }
    public JobOpening? JobOpening { get; set; }
    public int CandidateId { get; set; }
    public Candidate? Candidate { get; set; }
    public ApplicationStage Stage { get; set; } = ApplicationStage.Applied;
    public DateTime StageChangedAtUtc { get; set; }
    public string? CoverLetter { get; set; }
    public string? RejectionReason { get; set; }
    public int? ReferredById { get; set; }
    public Employee? ReferredBy { get; set; }
    /// <summary>Set once the candidate has been turned into an employee record.</summary>
    public int? HiredEmployeeId { get; set; }
    public Employee? HiredEmployee { get; set; }

    public List<ApplicationEvent> Events { get; set; } = [];
    public List<Interview> Interviews { get; set; } = [];
    public List<JobOffer> Offers { get; set; } = [];

    public bool IsActive => Stage is not (ApplicationStage.Hired or ApplicationStage.Rejected or ApplicationStage.Withdrawn);
}

public class ApplicationEvent : TenantEntity
{
    public int JobApplicationId { get; set; }
    public JobApplication? JobApplication { get; set; }
    public ApplicationEventType Type { get; set; }
    public string Summary { get; set; } = "";
    public string? Details { get; set; }
    public string? RecordedBy { get; set; }
}

public class Interview : TenantEntity
{
    public int JobApplicationId { get; set; }
    public JobApplication? JobApplication { get; set; }
    public string Title { get; set; } = "Interview";
    /// <summary>Company-local time.</summary>
    public DateTime ScheduledAt { get; set; }
    public int DurationMinutes { get; set; } = 45;
    public InterviewMode Mode { get; set; } = InterviewMode.InPerson;
    /// <summary>Room, address or meeting link.</summary>
    public string? Location { get; set; }
    public InterviewStatus Status { get; set; } = InterviewStatus.Scheduled;
    public string? ScheduledBy { get; set; }
    /// <summary>The candidate was sent the calendar invitation too (so they also get any cancellation).</summary>
    public bool CandidateInvited { get; set; }

    public List<InterviewPanelist> Panel { get; set; } = [];
    public List<Scorecard> Scorecards { get; set; } = [];
}

public class InterviewPanelist : TenantEntity
{
    public int InterviewId { get; set; }
    public Interview? Interview { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
}

/// <summary>One interviewer's written feedback. Submitted independently, so panelists aren't swayed by each other.</summary>
public class Scorecard : TenantEntity
{
    public int InterviewId { get; set; }
    public Interview? Interview { get; set; }
    public int InterviewerId { get; set; }
    public Employee? Interviewer { get; set; }
    /// <summary>1 to 5.</summary>
    public int Rating { get; set; }
    public Recommendation Recommendation { get; set; }
    public string? Strengths { get; set; }
    public string? Concerns { get; set; }
}

public class JobOffer : TenantEntity
{
    public int JobApplicationId { get; set; }
    public JobApplication? JobApplication { get; set; }
    public int? DesignationId { get; set; }
    public Designation? Designation { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
    public decimal GrossSalary { get; set; }
    public DateOnly JoiningDate { get; set; }
    public int ProbationMonths { get; set; } = 3;
    public DateOnly? ExpiresOn { get; set; }
    public string? Terms { get; set; }
    public OfferStatus Status { get; set; } = OfferStatus.Draft;
    public DateTime? SentAtUtc { get; set; }
    public DateTime? RespondedAtUtc { get; set; }
    public string? DeclineReason { get; set; }
    public string? CreatedBy { get; set; }
}
