using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Hiring;

public record CandidateInput(
    string FirstName, string? LastName, string Email, string? Phone, string? City,
    string? CurrentEmployer, string? CurrentTitle, decimal? ExperienceYears, decimal? ExpectedSalary,
    int? NoticePeriodDays, string? LinkedInUrl, CandidateSource Source, string? CoverLetter, bool Consent);

/// <summary>
/// The hiring rules, shared by the recruiter screens and the public careers page. Works within the
/// tenant of the context it is given; the careers page passes one bound to the company in its URL.
/// </summary>
public class HiringService(HrmsDbContext db, FileStorage storage, TimeProvider time, Email.Notifier? notify = null)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ---- jobs --------------------------------------------------------------------------------

    /// <summary>Reserves the next job reference atomically, as employee codes are.</summary>
    public async Task<string> NextReferenceAsync(CancellationToken ct = default)
    {
        var companyId = db.CurrentCompanyId!.Value;
        var rows = await db.Database.SqlQuery<int>($"""
            UPDATE Companies SET NextJobNumber = NextJobNumber + 1
            OUTPUT deleted.NextJobNumber AS Value
            WHERE Id = {companyId}
            """).ToListAsync(ct);
        return $"JOB-{rows.Single():D4}";
    }

    /// <summary>
    /// Moves a job through its lifecycle. Opening needs an approver; publishing is only possible
    /// while open, and anything that stops a job being open also takes it off the careers page.
    /// </summary>
    public async Task<string?> SetJobStatusAsync(int jobId, JobStatus status, bool canApprove, string by, CancellationToken ct = default)
    {
        var job = await db.JobOpenings.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null) return "Job not found.";
        if (status == JobStatus.Open && !canApprove) return "Only HR or an administrator can open a job. Submit it for approval instead.";
        if (status == JobStatus.PendingApproval && job.Status is not (JobStatus.Draft or JobStatus.OnHold)) return "Only a draft can be submitted for approval.";

        if (status == JobStatus.Open && job.ApprovedAtUtc is null) (job.ApprovedBy, job.ApprovedAtUtc) = (by, Now);
        job.Status = status;
        if (status != JobStatus.Open) job.IsPublished = false;
        await db.SaveChangesAsync(ct);
        if (status == JobStatus.PendingApproval && notify is not null) await notify.JobAwaitingApprovalAsync(job);
        return null;
    }

    public async Task<string?> SetPublishedAsync(int jobId, bool published, CancellationToken ct = default)
    {
        var job = await db.JobOpenings.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null) return "Job not found.";
        if (published && job.Status != JobStatus.Open) return "Open the job before publishing it.";
        if (published && string.IsNullOrWhiteSpace(job.Description)) return "Add a description before publishing.";
        job.IsPublished = published;
        if (published) job.PublishedAtUtc ??= Now;
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ---- applications ------------------------------------------------------------------------

    /// <summary>
    /// Records an application, reusing the candidate's talent-pool record when the email is known.
    /// A repeat application to the same job is refused rather than duplicated.
    /// </summary>
    public async Task<(JobApplication? Application, string? Error)> ApplyAsync(int jobId, CandidateInput input, IFormFile? cv, string recordedBy,
        bool requireOpenJob, int? referredById = null, CancellationToken ct = default)
    {
        var job = await db.JobOpenings.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null) return (null, "This job no longer exists.");
        var today = await TodayAsync(ct);
        if (requireOpenJob && !job.AcceptsApplications(today)) return (null, "This job is no longer accepting applications.");
        if (string.IsNullOrWhiteSpace(input.FirstName)) return (null, "Enter your name.");
        var email = input.Email?.Trim().ToLowerInvariant() ?? "";
        if (!System.Net.Mail.MailAddress.TryCreate(email, out _)) return (null, "Enter a valid email address.");
        if (!input.Consent) return (null, "Please agree to your details being kept for recruitment.");
        if (cv is not null && FileStorage.Validate(cv) is { } problem) return (null, problem);
        if (cv is not null && Path.GetExtension(cv.FileName).ToLowerInvariant() is not (".pdf" or ".doc" or ".docx"))
            return (null, "Upload your CV as a PDF or Word document.");

        var candidate = await db.Candidates.FirstOrDefaultAsync(c => c.Email == email, ct);
        if (candidate is not null && await db.JobApplications.AnyAsync(a => a.JobOpeningId == jobId && a.CandidateId == candidate.Id, ct))
            return (null, "You have already applied for this job. We'll be in touch.");

        if (candidate is null)
        {
            candidate = new Candidate { Email = email, Source = input.Source };
            db.Candidates.Add(candidate);
        }
        // The latest details win: people move jobs and change numbers between applications.
        candidate.FirstName = input.FirstName.Trim();
        candidate.LastName = input.LastName?.Trim();
        candidate.Phone = input.Phone?.Trim() ?? candidate.Phone;
        candidate.City = input.City?.Trim() ?? candidate.City;
        candidate.CurrentEmployer = input.CurrentEmployer?.Trim() ?? candidate.CurrentEmployer;
        candidate.CurrentTitle = input.CurrentTitle?.Trim() ?? candidate.CurrentTitle;
        candidate.ExperienceYears = input.ExperienceYears ?? candidate.ExperienceYears;
        candidate.ExpectedSalary = input.ExpectedSalary ?? candidate.ExpectedSalary;
        candidate.NoticePeriodDays = input.NoticePeriodDays ?? candidate.NoticePeriodDays;
        candidate.LinkedInUrl = input.LinkedInUrl?.Trim() ?? candidate.LinkedInUrl;
        candidate.ConsentAtUtc = Now;
        if (cv is not null)
        {
            storage.Delete(candidate.CvPath);
            candidate.CvPath = await storage.SaveAsync(job.CompanyId, "cv", cv, ct);
            candidate.CvFileName = Path.GetFileName(cv.FileName);
        }

        var application = new JobApplication
        {
            JobOpening = job, Candidate = candidate, StageChangedAtUtc = Now, CoverLetter = input.CoverLetter?.Trim(), ReferredById = referredById
        };
        application.Events.Add(new ApplicationEvent { Type = ApplicationEventType.Applied, Summary = $"Applied for {job.Title} ({input.Source.ToString()})", RecordedBy = recordedBy });
        db.JobApplications.Add(application);
        await db.SaveChangesAsync(ct);
        // Only applicants who applied themselves get an acknowledgement; people entered by a recruiter already know.
        if (input.Source == CandidateSource.CareersPage && notify is not null) await notify.ApplicationReceivedAsync(application);
        return (application, null);
    }

    /// <summary>
    /// Moves an application along the pipeline. Hiring happens only through <see cref="HireAsync"/>,
    /// so every hire has an accepted offer and an employee record behind it.
    /// </summary>
    public async Task<string?> MoveAsync(int applicationId, ApplicationStage stage, string? reason, string by, bool emailCandidate = false, CancellationToken ct = default)
    {
        var app = await db.JobApplications.FirstOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null) return "Application not found.";
        if (app.Stage == stage) return null;
        if (stage == ApplicationStage.Hired) return "Hire from an accepted offer, so the employee record is created with it.";
        if (app.Stage == ApplicationStage.Hired) return "This candidate has been hired; the application is closed.";
        if (stage == ApplicationStage.Rejected && string.IsNullOrWhiteSpace(reason)) return "Give a reason for rejecting.";

        var from = app.Stage;
        app.Stage = stage;
        app.StageChangedAtUtc = Now;
        app.RejectionReason = stage == ApplicationStage.Rejected ? reason!.Trim() : null;
        db.ApplicationEvents.Add(new ApplicationEvent
        {
            JobApplicationId = app.Id, Type = ApplicationEventType.StageChanged,
            Summary = $"Moved from {from} to {stage}" + (emailCandidate && stage == ApplicationStage.Rejected ? " (candidate emailed)" : ""),
            Details = stage == ApplicationStage.Rejected ? reason : null, RecordedBy = by
        });
        await db.SaveChangesAsync(ct);
        if (emailCandidate && stage == ApplicationStage.Rejected && notify is not null) await notify.CandidateRejectedAsync(app);
        return null;
    }

    public async Task AddNoteAsync(int applicationId, string note, string by, CancellationToken ct = default)
    {
        db.ApplicationEvents.Add(new ApplicationEvent { JobApplicationId = applicationId, Type = ApplicationEventType.Note, Summary = note.Trim(), RecordedBy = by });
        await db.SaveChangesAsync(ct);
    }

    // ---- interviews --------------------------------------------------------------------------

    public async Task<string?> ScheduleInterviewAsync(int applicationId, string title, DateTime scheduledAt, int duration, InterviewMode mode,
        string? location, IReadOnlyCollection<int> panel, string by, bool emailCandidate = false, CancellationToken ct = default)
    {
        var app = await db.JobApplications.FirstOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null) return "Application not found.";
        if (!app.IsActive) return "This application is closed.";
        if (panel.Count == 0) return "Choose at least one interviewer.";
        if (duration is < 5 or > 480) return "Choose a duration between 5 minutes and 8 hours.";
        var found = await db.Employees.CountAsync(e => panel.Contains(e.Id) && e.Status != EmployeeStatus.Separated, ct);
        if (found != panel.Distinct().Count()) return "One of the interviewers isn't a current employee.";

        var interview = new Interview
        {
            JobApplicationId = applicationId, Title = string.IsNullOrWhiteSpace(title) ? "Interview" : title.Trim(), ScheduledAt = scheduledAt,
            DurationMinutes = duration, Mode = mode, Location = location?.Trim(), ScheduledBy = by, CandidateInvited = emailCandidate,
            Panel = panel.Distinct().Select(id => new InterviewPanelist { EmployeeId = id }).ToList()
        };
        db.Interviews.Add(interview);
        if (app.Stage is ApplicationStage.Applied or ApplicationStage.Screening)
            (app.Stage, app.StageChangedAtUtc) = (ApplicationStage.Interview, Now);
        db.ApplicationEvents.Add(new ApplicationEvent { JobApplicationId = applicationId, Type = ApplicationEventType.InterviewScheduled, Summary = $"{interview.Title} scheduled for {scheduledAt:ddd dd MMM HH:mm}", RecordedBy = by });
        await db.SaveChangesAsync(ct);
        if (notify is not null) await notify.InterviewScheduledAsync(interview);
        return null;
    }

    public async Task<string?> SetInterviewStatusAsync(int interviewId, InterviewStatus status, CancellationToken ct = default)
    {
        var i = await db.Interviews.FirstOrDefaultAsync(x => x.Id == interviewId, ct);
        if (i is null) return "Interview not found.";
        var wasScheduled = i.Status == InterviewStatus.Scheduled;
        i.Status = status;
        await db.SaveChangesAsync(ct);
        if (wasScheduled && status == InterviewStatus.Cancelled && notify is not null) await notify.InterviewScheduledAsync(i, cancelled: true);
        return null;
    }

    /// <summary>Only someone on the panel can score; resubmitting replaces their earlier scorecard.</summary>
    public async Task<string?> SubmitScorecardAsync(int interviewId, int interviewerId, int rating, Recommendation recommendation,
        string? strengths, string? concerns, string by, CancellationToken ct = default)
    {
        var interview = await db.Interviews.Include(i => i.Panel).Include(i => i.Scorecards).FirstOrDefaultAsync(i => i.Id == interviewId, ct);
        if (interview is null) return "Interview not found.";
        if (interview.Panel.All(p => p.EmployeeId != interviewerId)) return "Only interviewers on the panel can give feedback.";
        if (interview.Status == InterviewStatus.Cancelled) return "This interview was cancelled.";
        if (rating is < 1 or > 5) return "Rate from 1 to 5.";

        var card = interview.Scorecards.FirstOrDefault(s => s.InterviewerId == interviewerId);
        var isNew = card is null;
        card ??= new Scorecard { InterviewId = interviewId, InterviewerId = interviewerId };
        (card.Rating, card.Recommendation, card.Strengths, card.Concerns) = (rating, recommendation, strengths?.Trim(), concerns?.Trim());
        if (isNew) db.Scorecards.Add(card);
        if (interview.Panel.All(p => p.EmployeeId == interviewerId || interview.Scorecards.Any(s => s.InterviewerId == p.EmployeeId)))
            interview.Status = InterviewStatus.Completed;
        db.ApplicationEvents.Add(new ApplicationEvent { JobApplicationId = interview.JobApplicationId, Type = ApplicationEventType.Feedback, Summary = $"{by} gave feedback: {rating}/5, {Humanise(recommendation)}", RecordedBy = by });
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ---- offers ------------------------------------------------------------------------------

    public async Task<string?> SaveOfferAsync(int applicationId, JobOffer input, string by, CancellationToken ct = default)
    {
        var app = await db.JobApplications.Include(a => a.Offers).FirstOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null) return "Application not found.";
        if (!app.IsActive) return "This application is closed.";
        if (input.GrossSalary <= 0) return "Enter the offered gross salary.";
        if (input.JoiningDate < await TodayAsync(ct)) return "The joining date has passed.";
        if (input.ProbationMonths is < 0 or > 24) return "Probation must be 0–24 months.";
        if (app.Offers.Any(o => o.Status is OfferStatus.Sent or OfferStatus.Accepted && o.Id != input.Id))
            return "There is already a live offer. Withdraw it first.";

        var offer = input.Id == 0 ? null : app.Offers.FirstOrDefault(o => o.Id == input.Id);
        if (input.Id != 0 && offer is null) return "Offer not found.";
        if (offer is not null && offer.Status != OfferStatus.Draft) return "Only a draft offer can be edited.";
        if (offer is null)
        {
            offer = new JobOffer { JobApplicationId = applicationId, CreatedBy = by };
            db.JobOffers.Add(offer);
        }
        (offer.DesignationId, offer.DepartmentId, offer.BranchId, offer.EmploymentType) = (input.DesignationId, input.DepartmentId, input.BranchId, input.EmploymentType);
        (offer.GrossSalary, offer.JoiningDate, offer.ProbationMonths, offer.ExpiresOn, offer.Terms) = (input.GrossSalary, input.JoiningDate, input.ProbationMonths, input.ExpiresOn, input.Terms);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Sent → the candidate is at Offer stage. Accepted or declined is recorded by HR as the candidate replies.</summary>
    public async Task<string?> SetOfferStatusAsync(int offerId, OfferStatus status, string? reason, string by, CancellationToken ct = default)
    {
        var offer = await db.JobOffers.Include(o => o.JobApplication).FirstOrDefaultAsync(o => o.Id == offerId, ct);
        if (offer is null) return "Offer not found.";
        var app = offer.JobApplication!;
        var allowed = (offer.Status, status) switch
        {
            (OfferStatus.Draft, OfferStatus.Sent) => true,
            (OfferStatus.Sent, OfferStatus.Accepted or OfferStatus.Declined or OfferStatus.Withdrawn) => true,
            (OfferStatus.Draft, OfferStatus.Withdrawn) => true,
            (OfferStatus.Accepted, OfferStatus.Withdrawn) => app.HiredEmployeeId is null,
            _ => false
        };
        if (!allowed) return $"An offer that is {offer.Status.ToString().ToLowerInvariant()} can't be marked {status.ToString().ToLowerInvariant()}.";
        if (status == OfferStatus.Declined && string.IsNullOrWhiteSpace(reason)) return "Note why the candidate declined.";

        offer.Status = status;
        if (status == OfferStatus.Sent) offer.SentAtUtc = Now;
        if (status is OfferStatus.Accepted or OfferStatus.Declined) offer.RespondedAtUtc = Now;
        if (status == OfferStatus.Declined) offer.DeclineReason = reason?.Trim();
        if (status == OfferStatus.Sent && app.Stage != ApplicationStage.Offer) (app.Stage, app.StageChangedAtUtc) = (ApplicationStage.Offer, Now);
        db.ApplicationEvents.Add(new ApplicationEvent { JobApplicationId = app.Id, Type = ApplicationEventType.Offer, Summary = $"Offer {status.ToString().ToLowerInvariant()}", Details = reason, RecordedBy = by });
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>
    /// Turns an accepted offer into an employee: the record is pre-filled from the candidate and
    /// the offer, and the salary is set from the offer when the user may set pay. The job closes
    /// itself once every opening is filled.
    /// </summary>
    public async Task<(Employee? Employee, string? Error)> HireAsync(int applicationId, bool setSalary, string by, CancellationToken ct = default)
    {
        var app = await db.JobApplications.Include(a => a.Candidate).Include(a => a.JobOpening).Include(a => a.Offers)
            .FirstOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null) return (null, "Application not found.");
        if (app.HiredEmployeeId is not null) return (null, "This candidate is already an employee.");
        var offer = app.Offers.FirstOrDefault(o => o.Status == OfferStatus.Accepted);
        if (offer is null) return (null, "Record the candidate's acceptance of an offer first.");

        var company = await db.Companies.SingleAsync(c => c.Id == app.CompanyId, ct);
        if (await db.AllEmployees.CountAsync(e => e.Status != EmployeeStatus.Separated, ct) >= company.MaxEmployees)
            return (null, $"Your subscription covers {company.MaxEmployees} employees and all are in use.");
        var c = app.Candidate!;
        if (await db.Employees.AnyAsync(e => e.PersonalEmail == c.Email || e.WorkEmail == c.Email, ct))
            return (null, $"An employee with the email {c.Email} already exists. Check it isn't a rehire before continuing.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var numbers = new EmployeeNumberService(db);
        string code;
        do code = await numbers.NextCodeAsync(company.Id, ct);
        while (await db.AllEmployees.AnyAsync(e => e.EmployeeCode == code, ct));

        var employee = new Employee
        {
            EmployeeCode = code, FirstName = c.FirstName, LastName = c.LastName, PersonalEmail = c.Email, Mobile = c.Phone, City = c.City,
            DepartmentId = offer.DepartmentId ?? app.JobOpening!.DepartmentId, DesignationId = offer.DesignationId ?? app.JobOpening!.DesignationId,
            BranchId = offer.BranchId ?? app.JobOpening!.BranchId, ReportsToId = app.JobOpening!.HiringManagerId,
            EmploymentType = offer.ProbationMonths > 0 && offer.EmploymentType == EmploymentType.Permanent ? EmploymentType.Probation : offer.EmploymentType,
            DateOfJoining = offer.JoiningDate,
            ProbationEndDate = offer.ProbationMonths > 0 ? offer.JoiningDate.AddMonths(offer.ProbationMonths) : null,
        };
        db.Employees.Add(employee);
        db.EmployeeEvents.Add(new EmployeeEvent { Employee = employee, Type = EmployeeEventType.Joined, EffectiveDate = offer.JoiningDate, Summary = $"Hired through {app.JobOpening.Reference} ({app.JobOpening.Title})", RecordedBy = by });
        if (setSalary)
            db.EmployeeSalaries.Add(new EmployeeSalary { Employee = employee, EffectiveFrom = offer.JoiningDate, GrossSalary = offer.GrossSalary, Notes = "From accepted offer", RecordedBy = by });
        await db.SaveChangesAsync(ct);

        (app.Stage, app.StageChangedAtUtc, app.HiredEmployeeId) = (ApplicationStage.Hired, Now, employee.Id);
        db.ApplicationEvents.Add(new ApplicationEvent { JobApplicationId = app.Id, Type = ApplicationEventType.Hired, Summary = $"Hired as {employee.EmployeeCode}, joining {offer.JoiningDate:dd MMM yyyy}", RecordedBy = by });
        var hired = await db.JobApplications.CountAsync(a => a.JobOpeningId == app.JobOpeningId && a.Stage == ApplicationStage.Hired, ct) + 1;
        if (hired >= app.JobOpening.Openings) (app.JobOpening.Status, app.JobOpening.IsPublished) = (JobStatus.Closed, false);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (employee, null);
    }

    private static string Humanise(Recommendation r) => r switch
    {
        Recommendation.StrongYes => "strong yes",
        Recommendation.Yes => "yes",
        Recommendation.No => "no",
        _ => "strong no"
    };

    private async Task<DateOnly> TodayAsync(CancellationToken ct) =>
        new CompanyClock(await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId, ct), time).Today;
}
