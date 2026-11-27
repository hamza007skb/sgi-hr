using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hrms.Web.Services.Email;

/// <summary>
/// Turns business events into queued emails: who gets told, and what they're told. Each method
/// writes to the outbox and saves; the dispatcher sends. A notification problem never throws back
/// into the caller, because a missing email must not undo an approval.
/// </summary>
public class Notifier(
    HrmsDbContext db,
    IEmailSettings email,
    IOptionsMonitor<AppOptions> app,
    IHttpContextAccessor http,
    EmailSignal signal,
    TimeProvider time,
    ILogger<Notifier> log,
    Push.PushQueue? push = null)
{
    private record Recipient(string Email, string? Name);

    // ---- leave -------------------------------------------------------------------------------

    public Task LeaveRequestedAsync(LeaveRequest r) => Safely(async () =>
    {
        var e = await EmployeeAsync(r.EmployeeId);
        var type = await db.LeaveTypes.Where(t => t.Id == r.LeaveTypeId).Select(t => t.Name).FirstAsync();
        var approvers = await ApproversAsync(e, Permissions.LeaveApprove);
        foreach (var to in approvers)
            await QueueAsync(e.CompanyId, EmailCategory.LeaveRequests, to, $"Leave request from {e.FullName}", $"{e.FullName} has asked for leave",
                c => c.Greeting(to.Name).Para($"{e.FullName} has applied for {type} and is waiting for your decision.")
                    .Details(("Dates", Dates(r.FromDate, r.ToDate, r.IsHalfDay, r.HalfDaySession)), ("Days", $"{r.Days:0.#}"), ("Type", type))
                    .Quote(r.Reason).Button("Review request", Url("/approvals")));
        await PushAsync(e.CompanyId, approvers, $"Leave request from {e.FullName}",
            $"{type}, {Dates(r.FromDate, r.ToDate, r.IsHalfDay, r.HalfDaySession)} ({r.Days:0.#} day{(r.Days == 1 ? "" : "s")})", Push.PushRoutes.Approvals);
    });

    public Task LeaveDecidedAsync(LeaveRequest r) => Safely(async () =>
    {
        var e = await EmployeeAsync(r.EmployeeId);
        var type = await db.LeaveTypes.Where(t => t.Id == r.LeaveTypeId).Select(t => t.Name).FirstAsync();
        var (word, heading) = r.Status switch
        {
            RequestStatus.Approved => ("approved", "Your leave is approved"),
            RequestStatus.Rejected => ("not approved", "Your leave request wasn't approved"),
            _ => ("cancelled", "Your leave has been cancelled")
        };
        PushTo(e, heading, $"{type}, {Dates(r.FromDate, r.ToDate, r.IsHalfDay, r.HalfDaySession)}", Push.PushRoutes.Leave);
        if (await EmployeeRecipientAsync(e) is not { } to) return;
        await QueueAsync(e.CompanyId, EmailCategory.LeaveDecisions, to, $"Leave {word}: {Dates(r.FromDate, r.ToDate, r.IsHalfDay, r.HalfDaySession)}", heading,
            c => c.Greeting(e.FirstName).Para($"Your {type} request has been {word} by {r.DecidedBy}.")
                .Details(("Dates", Dates(r.FromDate, r.ToDate, r.IsHalfDay, r.HalfDaySession)), ("Days", $"{r.Days:0.#}"))
                .Quote(r.Status == RequestStatus.Cancelled ? null : r.DecisionNote).Button("See my leave", Url("/me/Leave")));
    });

    // ---- attendance corrections --------------------------------------------------------------

    public Task CorrectionRequestedAsync(AttendanceRegularization r) => Safely(async () =>
    {
        var e = await EmployeeAsync(r.EmployeeId);
        var approvers = await ApproversAsync(e, Permissions.AttendanceApprove);
        foreach (var to in approvers)
            await QueueAsync(e.CompanyId, EmailCategory.AttendanceCorrections, to, $"Attendance correction from {e.FullName}", $"{e.FullName} asked to correct a day",
                c => c.Greeting(to.Name).Para($"{e.FullName} says their attendance for {r.Date:dddd d MMMM} is wrong and has given the actual times.")
                    .Details(("Date", r.Date.ToString("ddd d MMM yyyy")), ("Check-in", r.CheckIn?.ToString("HH:mm")), ("Check-out", r.CheckOut?.ToString("HH:mm")))
                    .Quote(r.Reason).Button("Review correction", Url("/approvals")));
        await PushAsync(e.CompanyId, approvers, $"Attendance correction from {e.FullName}", $"For {r.Date:dddd d MMMM}", Push.PushRoutes.Approvals);
    });

    public Task CorrectionDecidedAsync(AttendanceRegularization r) => Safely(async () =>
    {
        var e = await EmployeeAsync(r.EmployeeId);
        var approved = r.Status == RequestStatus.Approved;
        PushTo(e, approved ? "Your attendance correction is approved" : "Your attendance correction wasn't approved", $"For {r.Date:dddd d MMMM}", Push.PushRoutes.Attendance);
        if (await EmployeeRecipientAsync(e) is not { } to) return;
        await QueueAsync(e.CompanyId, EmailCategory.AttendanceCorrections, to, $"Attendance correction {(approved ? "approved" : "not approved")}: {r.Date:d MMM}",
            approved ? "Your attendance correction is approved" : "Your attendance correction wasn't approved",
            c => c.Greeting(e.FirstName).Para(approved
                    ? $"{r.DecidedBy} approved your correction for {r.Date:dddd d MMMM}. The day has been recalculated."
                    : $"{r.DecidedBy} didn't approve your correction for {r.Date:dddd d MMMM}.")
                .Quote(r.DecisionNote).Button("See my attendance", Url($"/me/Attendance?year={r.Date.Year}&month={r.Date.Month}")));
    });

    // ---- payroll -----------------------------------------------------------------------------

    /// <summary>Tells each paid employee their payslip is ready. Deliberately no amounts in the email: just a link behind the login.</summary>
    public Task PayslipsReadyAsync(PayrollRun run) => Safely(async () =>
    {
        var slips = await db.Payslips.Where(p => p.PayrollRunId == run.Id && p.Status == PayslipStatus.Ok).Select(p => new { p.Id, p.EmployeeId }).ToListAsync();
        var employees = await db.Employees.Where(e => slips.Select(s => s.EmployeeId).Contains(e.Id)).ToDictionaryAsync(e => e.Id);
        var month = run.PeriodStart.ToString("MMMM yyyy");
        push?.Enqueue(new Push.PushNote(run.CompanyId, employees.Values.Where(e => e.UserId is not null).Select(e => e.UserId!).ToList(),
            "Your payslip is ready", $"Your payslip for {month} is ready to view.", Push.PushRoutes.Payslips));
        foreach (var s in slips)
        {
            if (!employees.TryGetValue(s.EmployeeId, out var e) || await EmployeeRecipientAsync(e) is not { } to) continue;
            await QueueAsync(e.CompanyId, EmailCategory.Payslips, to, $"Your payslip for {month} is ready", $"Your {month} payslip is ready",
                c => c.Greeting(e.FirstName).Para($"Your payslip for {month} is now available. Sign in to view or download it.")
                    .Button("View payslip", Url($"/me/Payslip/{s.Id}"))
                    .Small("For your privacy, pay details are never included in emails."), save: false);
        }
        await SaveAsync();
    });

    // ---- hiring ------------------------------------------------------------------------------

    public Task JobAwaitingApprovalAsync(JobOpening job) => Safely(async () =>
    {
        foreach (var to in await UsersWithPermissionAsync(job.CompanyId, Permissions.HiringApprove))
            await QueueAsync(job.CompanyId, EmailCategory.JobApprovals, to, $"Job awaiting approval: {job.Title}", "A job opening needs your approval",
                c => c.Greeting(to.Name).Para($"{job.RequestedBy} has submitted {job.Title} ({job.Reference}) for approval. It can't be advertised until it's approved.")
                    .Details(("Openings", job.Openings.ToString()), ("Employment", job.EmploymentType.ToString()))
                    .Button("Review job", Url($"/hiring/Job/{job.Id}")));
    });

    /// <summary>Acknowledges an application made through the careers page.</summary>
    public Task ApplicationReceivedAsync(JobApplication a) => Safely(async () =>
    {
        var (candidate, job) = await CandidateAndJobAsync(a.Id);
        var company = await CompanyAsync(job.CompanyId);
        await QueueAsync(job.CompanyId, EmailCategory.CandidateEmails, new Recipient(candidate.Email, candidate.FullName),
            $"We've received your application: {job.Title}", "Thanks for applying",
            c => c.Greeting(candidate.FirstName).Para($"Thank you for applying for {job.Title} at {company.Name}. Our hiring team will review your application and get in touch if your experience is a match.")
                .Small("You don't need to reply to this email."));
    });

    public Task CandidateRejectedAsync(JobApplication a) => Safely(async () =>
    {
        var (candidate, job) = await CandidateAndJobAsync(a.Id);
        var company = await CompanyAsync(job.CompanyId);
        await QueueAsync(job.CompanyId, EmailCategory.CandidateEmails, new Recipient(candidate.Email, candidate.FullName),
            $"Your application for {job.Title}", "An update on your application",
            c => c.Greeting(candidate.FirstName).Para($"Thank you for your interest in {job.Title} at {company.Name} and for the time you spent on your application.")
                .Para("After careful consideration we've decided not to take your application further on this occasion. We'll keep your details on file and may contact you about future roles.")
                .Para("We wish you every success."));
    });

    /// <summary>Calendar invitations to the panel and, if asked, the candidate. The rejection reason is never shown to candidates.</summary>
    public Task InterviewScheduledAsync(Interview interview, bool cancelled = false) => Safely(async () =>
    {
        var i = await db.Interviews.Include(x => x.Panel).ThenInclude(p => p.Employee)
            .Include(x => x.JobApplication).ThenInclude(a => a!.Candidate).Include(x => x.JobApplication).ThenInclude(a => a!.JobOpening)
            .SingleAsync(x => x.Id == interview.Id);
        var candidate = i.JobApplication!.Candidate!;
        var job = i.JobApplication.JobOpening!;
        var company = await CompanyAsync(i.CompanyId);
        var clock = new CompanyClock(company, time);
        var startUtc = clock.ToUtc(i.ScheduledAt);
        var endUtc = startUtc.AddMinutes(i.DurationMinutes);
        var when = $"{i.ScheduledAt:dddd d MMMM yyyy, HH:mm} ({company.TimeZoneId})";

        var panel = new List<(Employee E, Recipient To)>();
        foreach (var p in i.Panel)
            if (p.Employee is { } pe && await EmployeeRecipientAsync(pe) is { } to) panel.Add((pe, to));
        var attendees = panel.Select(p => (p.To.Email, p.To.Name)).ToList();
        if (i.CandidateInvited) attendees.Add((candidate.Email, candidate.FullName));

        string Ics(string summary) => CalendarInvite.Build($"interview-{i.Id}@hrms", cancelled ? 1 : 0, cancelled, startUtc, endUtc, summary, i.Location,
            $"{i.Title} with {candidate.FullName} for {job.Title}.", OrganizerAddress(i.CompanyId), company.Name, attendees);

        foreach (var (pe, to) in panel)
            await QueueAsync(i.CompanyId, EmailCategory.Interviews, to,
                cancelled ? $"Cancelled: interview with {candidate.FullName}" : $"Interview: {candidate.FullName} for {job.Title}",
                cancelled ? "Interview cancelled" : "You're on an interview panel",
                c => (cancelled
                        ? c.Greeting(pe.FirstName).Para($"The {i.Title.ToLowerInvariant()} with {candidate.FullName} for {job.Title} has been cancelled.")
                        : c.Greeting(pe.FirstName).Para($"You're interviewing {candidate.FullName} for {job.Title}. A calendar invitation is attached."))
                    .Details(("When", when), ("Length", $"{i.DurationMinutes} minutes"), ("How", i.Mode.ToString()), ("Where", i.Location))
                    .Button(cancelled ? "My interviews" : "Open the interview and CV", Url("/me/interviews")),
                attachment: ("invite.ics", $"text/calendar; method={(cancelled ? "CANCEL" : "REQUEST")}; charset=utf-8", Ics($"Interview: {candidate.FullName} ({job.Title})")), save: false);

        if (i.CandidateInvited)
            await QueueAsync(i.CompanyId, EmailCategory.CandidateEmails, new Recipient(candidate.Email, candidate.FullName),
                cancelled ? $"Interview cancelled: {job.Title}" : $"Interview invitation: {job.Title} at {company.Name}",
                cancelled ? "Your interview has been cancelled" : "We'd like to meet you",
                c => (cancelled
                        ? c.Greeting(candidate.FirstName).Para($"Unfortunately we need to cancel your interview for {job.Title}. We'll be in touch about a new time.")
                        : c.Greeting(candidate.FirstName).Para($"Thank you for applying for {job.Title}. We'd like to invite you to an interview. The calendar invitation is attached."))
                    .Details(("When", when), ("Length", $"{i.DurationMinutes} minutes"), ("How", i.Mode.ToString()), ("Where", i.Location))
                    .Small(cancelled ? "" : "If the time doesn't suit you, reply to this email and we'll find another."),
                attachment: ("interview.ics", $"text/calendar; method={(cancelled ? "CANCEL" : "REQUEST")}; charset=utf-8", Ics($"Interview at {company.Name}: {job.Title}")), save: false);
        await SaveAsync();
    });

    // ---- performance -------------------------------------------------------------------------

    /// <summary>
    /// Tells whoever an appraisal now waits for: the employee (goals, self-review, result), the
    /// manager, or the second reviewer. HR isn't emailed per person; the cycle page shows what's with HR.
    /// </summary>
    public Task AppraisalStepAsync(int appraisalId) => Safely(async () =>
    {
        var a = await db.Appraisals.Include(x => x.AppraisalCycle).Include(x => x.Employee).SingleAsync(x => x.Id == appraisalId);
        var (e, cycle) = (a.Employee!, a.AppraisalCycle!);
        var link = Url($"/me/performance/Appraisal/{a.Id}");
        var returned = a.ReturnNote is null ? null : $"It was sent back: {a.ReturnNote}";
        var route = Push.PushRoutes.Appraisal(a.Id);
        switch (a.Stage)
        {
            case AppraisalStage.GoalSetting:
                PushTo(e, $"{cycle.Name}: set your goals", "Agree your goals for the year with your manager.", route);
                if (await EmployeeRecipientAsync(e) is { } goalsTo)
                    await QueueAsync(e.CompanyId, EmailCategory.Performance, goalsTo, $"{cycle.Name}: set your goals", "Time to set your goals",
                        c => c.Greeting(e.FirstName).Para($"The {cycle.Name} appraisal has started. Agree your goals for {Period(cycle)} with your manager: add them under My performance and your manager will confirm them.")
                            .Details(("Goals due", cycle.GoalSettingDue?.ToString("d MMM yyyy"))).Button("Set my goals", Url("/me/performance")));
                break;
            case AppraisalStage.SelfReview:
                PushTo(e, a.ReturnNote is null ? "Your self-review is open" : "Your self-review was sent back", cycle.Name, route);
                if (await EmployeeRecipientAsync(e) is { } selfTo)
                    await QueueAsync(e.CompanyId, EmailCategory.Performance, selfTo, $"{cycle.Name}: your self-review is open", "Your self-review is open",
                        c => c.Greeting(e.FirstName).Para($"Rate yourself against your goals and competencies for {Period(cycle)}, and tell your manager what you achieved.")
                            .Details(("Due", cycle.SelfReviewDue?.ToString("d MMM yyyy"))).Quote(returned).Button("Start my self-review", link));
                break;
            case AppraisalStage.ManagerReview:
                List<Recipient> reviewers = a.ReviewerId is { } r && await db.Employees.FirstOrDefaultAsync(x => x.Id == r) is { } reviewer
                    && await EmployeeRecipientAsync(reviewer) is { } reviewerTo
                    ? [reviewerTo] : await UsersWithPermissionAsync(e.CompanyId, Permissions.PerformanceManage, e);
                await PushAsync(e.CompanyId, reviewers, $"Review {e.FullName}", cycle.Name, route);
                foreach (var to in reviewers)
                    await QueueAsync(e.CompanyId, EmailCategory.Performance, to, $"{cycle.Name}: review {e.FullName}", $"{e.FullName} is ready for your review",
                        c => c.Greeting(to.Name).Para(a.HasSelfReview && a.SelfSubmittedAtUtc is not null
                                ? $"{e.FullName} has submitted their self-review. Rate their goals and competencies and add your comments."
                                : $"Rate {e.FullName}'s goals and competencies for {Period(cycle)} and add your comments.")
                            .Details(("Due", cycle.ManagerReviewDue?.ToString("d MMM yyyy"))).Quote(returned).Button("Review now", link), save: false);
                await SaveAsync();
                break;
            case AppraisalStage.SecondReview:
                if (a.SecondReviewerId is { } s && await db.Employees.FirstOrDefaultAsync(x => x.Id == s) is { } second)
                {
                    PushTo(second, $"Sign off {e.FullName}'s review", cycle.Name, route);
                    if (await EmployeeRecipientAsync(second) is not { } secondTo) break;
                    await QueueAsync(e.CompanyId, EmailCategory.Performance, secondTo, $"{cycle.Name}: second-level review of {e.FullName}", "A review needs your sign-off",
                        c => c.Greeting(second.FirstName).Para($"{a.ManagerName} has reviewed {e.FullName}. As the next level up, agree the review or send it back with your comments.")
                            .Button("Open the review", link));
                }
                break;
            case AppraisalStage.Released:
                PushTo(e, "Your appraisal result is ready", $"{cycle.Name}: read it and acknowledge it.", route);
                if (await EmployeeRecipientAsync(e) is { } resultTo)
                    await QueueAsync(e.CompanyId, EmailCategory.Performance, resultTo, $"{cycle.Name}: your appraisal result", "Your appraisal result is ready",
                        c => c.Greeting(e.FirstName).Para($"Your {cycle.Name} appraisal is complete. Read your manager's comments and your final rating, then acknowledge it.")
                            .Button("See my appraisal", link).Small("Ratings are never included in emails."));
                break;
        }
    });

    /// <summary>HR hears when someone records that they disagree with their appraisal.</summary>
    public Task AppraisalDisputedAsync(int appraisalId) => Safely(async () =>
    {
        var a = await db.Appraisals.Include(x => x.AppraisalCycle).Include(x => x.Employee).SingleAsync(x => x.Id == appraisalId);
        var e = a.Employee!;
        foreach (var to in await UsersWithPermissionAsync(e.CompanyId, Permissions.PerformanceApprove, e))
            await QueueAsync(e.CompanyId, EmailCategory.Performance, to, $"{e.FullName} disagrees with their appraisal", "An appraisal is disputed",
                c => c.Greeting(to.Name).Para($"{e.FullName} acknowledged their {a.AppraisalCycle!.Name} appraisal but disagrees with it.")
                    .Quote(a.EmployeeResponse).Button("Open the appraisal", Url($"/me/performance/Appraisal/{a.Id}")), save: false);
        await SaveAsync();
    });

    public Task GoalsProposedAsync(int employeeId, int count) => Safely(async () =>
    {
        var e = await EmployeeAsync(employeeId);
        if (e.ReportsToId is not { } m || await db.Employees.FirstOrDefaultAsync(x => x.Id == m) is not { } manager) return;
        PushTo(manager, $"Goals to agree: {e.FullName}", $"{count} goal(s) proposed", Push.PushRoutes.Team);
        if (await EmployeeRecipientAsync(manager) is not { } to) return;
        await QueueAsync(e.CompanyId, EmailCategory.Performance, to, $"Goals to agree: {e.FullName}", $"{e.FullName} has proposed goals",
            c => c.Greeting(manager.FirstName).Para($"{e.FullName} has proposed {count} goal(s). Check the targets and weights, change them if needed, and agree them.")
                .Button("Review goals", Url($"/me/performance/Team?employeeId={e.Id}")));
    });

    public Task GoalsAgreedAsync(int employeeId, int count, string by) => Safely(async () =>
    {
        var e = await EmployeeAsync(employeeId);
        PushTo(e, "Your goals are agreed", $"{by} agreed {count} of your goals.", Push.PushRoutes.Performance);
        if (await EmployeeRecipientAsync(e) is not { } to) return;
        await QueueAsync(e.CompanyId, EmailCategory.Performance, to, "Your goals are agreed", "Your goals are agreed",
            c => c.Greeting(e.FirstName).Para($"{by} has agreed {count} of your goals. Update your progress during the year so your review reflects it.")
                .Button("My goals", Url("/me/performance")));
    });

    public Task PeerFeedbackRequestedAsync(int requestId) => Safely(async () =>
    {
        var r = await db.PeerFeedbackRequests.Include(x => x.Peer).Include(x => x.Appraisal).ThenInclude(a => a!.Employee).SingleAsync(x => x.Id == requestId);
        var about = r.Appraisal!.Employee!;
        PushTo(r.Peer!, $"Feedback requested about {about.FullName}", $"From {r.RequestedBy}", Push.PushRoutes.Peer(r.Id));
        if (await EmployeeRecipientAsync(r.Peer!) is not { } to) return;
        await QueueAsync(r.CompanyId, EmailCategory.Performance, to, $"Feedback requested about {about.FullName}", "Your feedback is requested",
            c => c.Greeting(r.Peer!.FirstName).Para($"{r.RequestedBy} is reviewing {about.FullName} and would value your view of their work. It takes a couple of minutes.")
                .Button("Give feedback", Url($"/me/performance/Peer/{r.Id}")).Small("Your feedback goes to the reviewer and HR, not to the employee."));
    });

    public Task FeedbackReceivedAsync(PerformanceFeedback f) => Safely(async () =>
    {
        if (f.Kind == FeedbackKind.PrivateNote) return;
        var e = await EmployeeAsync(f.EmployeeId);
        PushTo(e, f.Kind == FeedbackKind.Praise ? $"{f.FromName} praised your work" : $"Feedback from {f.FromName}",
            f.Text.Length > 120 ? f.Text[..117] + "…" : f.Text, Push.PushRoutes.Performance);
        if (await EmployeeRecipientAsync(e) is not { } to) return;
        await QueueAsync(e.CompanyId, EmailCategory.Performance, to, f.Kind == FeedbackKind.Praise ? $"{f.FromName} praised your work" : $"Feedback from {f.FromName}",
            f.Kind == FeedbackKind.Praise ? "You've been recognised" : "You have new feedback",
            c => c.Greeting(e.FirstName).Quote(f.Text).Button("My performance", Url("/me/performance")));
    });

    /// <summary>The app only, no email: a payout reached each person's account. No amounts, like every push.</summary>
    public Task ExpensesPaidAsync(int payoutId) => Safely(async () =>
    {
        var payout = await db.ExpensePayouts.Include(p => p.ExpenseHead).SingleAsync(p => p.Id == payoutId);
        var what = payout.ExpenseHead?.Name ?? "Expenses";
        var month = new DateOnly(payout.Year, payout.Month, 1);
        foreach (var e in await db.ExpensePayoutLines.Where(l => l.ExpensePayoutId == payoutId).Select(l => l.Employee!).ToListAsync())
            PushTo(e, payout.ExpenseHead is null ? "Your expenses have been paid" : $"Your {what} claims have been paid", $"{what} claims up to {month:MMMM yyyy}, paid {payout.PaidOn:d MMM}. Tap for the details.", Push.PushRoutes.Expenses);
    });

    public Task ImprovementPlanStartedAsync(int planId) => Safely(async () =>
    {
        var p = await db.ImprovementPlans.Include(x => x.Employee).SingleAsync(x => x.Id == planId);
        var e = p.Employee!;
        if (await EmployeeRecipientAsync(e) is not { } to) return;
        await QueueAsync(e.CompanyId, EmailCategory.Performance, to, "Your performance improvement plan", "A performance improvement plan has been set",
            c => c.Greeting(e.FirstName).Para("A performance improvement plan has been agreed for you. It sets out what needs to change, the support you'll get and when progress will be reviewed. Please read and acknowledge it.")
                .Details(("From", p.StartDate.ToString("d MMM yyyy")), ("To", p.EndDate.ToString("d MMM yyyy")))
                .Button("Read the plan", Url($"/me/performance/Plan/{p.Id}")));
    });

    private static string Period(AppraisalCycle c) => $"{c.PeriodStart:d MMM yyyy} – {c.PeriodEnd:d MMM yyyy}";

    // ---- accounts ----------------------------------------------------------------------------

    public Task PasswordResetAsync(ApplicationUser user, string link) => Safely(() =>
        QueueAsync(user.CompanyId, EmailCategory.Accounts, new Recipient(user.Email!, user.FullName), "Reset your password", "Reset your password",
            c => c.Greeting(user.FullName).Para("Someone, hopefully you, asked to reset the password for your account. Use the button below to choose a new one.")
                .Button("Choose a new password", link)
                .Small("The link works once and expires in 24 hours. If you didn't ask for this, you can ignore this email; your password hasn't changed.")));

    /// <summary>
    /// The portal address, sign-in email and the password someone else chose, for a new login
    /// (<paramref name="isNew"/>) or after an administrator set a new password. The owner must
    /// replace the password at their first sign-in (<see cref="ApplicationUser.MustChangePassword"/>).
    /// </summary>
    public Task SignInDetailsAsync(ApplicationUser user, string password, bool isNew) => Safely(async () =>
    {
        var company = user.CompanyId is { } id ? await CompanyAsync(id) : null;
        var at = company is null ? "" : $" at {company.Name}";
        await QueueAsync(user.CompanyId, EmailCategory.Accounts, new Recipient(user.Email!, user.FullName),
            isNew ? $"Your {company?.Name ?? "HRMS"} account" : $"Your {company?.Name ?? "HRMS"} password has been reset",
            isNew ? "Your account is ready" : "Your password has been reset",
            c => c.Greeting(user.FullName)
                .Para(isNew ? $"An account has been created for you{at}. Use these details to sign in:" : $"An administrator has set a new password for your account{at}. Use these details to sign in:")
                .Details(("Portal", Url("/")), ("Sign-in email", user.Email), ("Temporary password", password))
                .Button("Sign in", Url("/account/login"))
                .Small("You'll be asked to choose your own password when you first sign in. Keep these details private."
                    + (user.EmployeeId is null ? "" : " After that you can also use the HRMS mobile app with the same email and your new password.")));
    });

    /// <summary>Whether queued emails actually leave the server. When off, an administrator has to pass sign-in details on by hand.</summary>
    public bool IsSending(int? companyId) => email.For(companyId).Mode != EmailMode.Disabled;

    /// <summary>A real message to the caller, so an administrator can check the mail settings end to end.</summary>
    public async Task QueueTestAsync(int? companyId, string to, string? name)
    {
        await QueueAsync(companyId, EmailCategory.Accounts, new Recipient(to, name), "HRMS test email", "Email is working",
            c => c.Greeting(name).Para("This is a test message from HRMS. If you can read it, email notifications are set up correctly.")
                .Details(("Sent", DateTime.UtcNow.ToString("dd MMM yyyy HH:mm 'UTC'")), ("Mode", email.For(companyId).Mode.ToString())));
    }

    // ---- push to the app ---------------------------------------------------------------------

    /// <summary>
    /// The same news on the employee's phone: shorter, with a tap that opens the right screen. Sent
    /// whatever the company's email switches say: it goes only to their own phone. Never amounts.
    /// </summary>
    private void PushTo(Employee e, string title, string body, string route)
    {
        if (push is not null && e.UserId is { } id) push.Enqueue(new Push.PushNote(e.CompanyId, [id], title, body, route));
    }

    /// <summary>For people found by email (approvers): their logins in the company.</summary>
    private async Task PushAsync(int companyId, IEnumerable<Recipient> to, string title, string body, string route)
    {
        if (push is null) return;
        var emails = to.Select(r => r.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (emails.Count == 0) return;
        var ids = await db.Users.Where(u => u.CompanyId == companyId && u.IsActive && u.Email != null && emails.Contains(u.Email)).Select(u => u.Id).ToListAsync();
        push.Enqueue(new Push.PushNote(companyId, ids, title, body, route));
    }

    // ---- plumbing ----------------------------------------------------------------------------

    private async Task QueueAsync(int? companyId, EmailCategory category, Recipient to, string subject, string heading,
        Func<EmailContent, EmailContent> build, (string Name, string Type, string Content)? attachment = null, bool save = true)
    {
        if (string.IsNullOrWhiteSpace(to.Email)) return;
        Company? company = companyId is { } id ? await CompanyAsync(id) : null;
        if (company is not null && category != EmailCategory.Accounts && company.DisabledEmails.HasFlag(category)) return;

        var name = company?.Name ?? "HRMS";
        var (html, text) = build(new EmailContent()).Render(name, heading,
            company is null ? "Sent by HRMS." : $"Sent by {company.Name} using HRMS. This is an automatic message.");
        db.EmailMessages.Add(new EmailMessage
        {
            CompanyId = companyId, Category = category, ToAddress = to.Email.Trim(), ToName = to.Name,
            FromName = Sender(companyId, company),
            ReplyTo = string.IsNullOrWhiteSpace(company?.Email) ? null : company.Email,
            Subject = subject, HtmlBody = html, TextBody = text,
            AttachmentName = attachment?.Name, AttachmentContentType = attachment?.Type, AttachmentContent = attachment?.Content,
            NextAttemptAtUtc = time.GetUtcNow().UtcDateTime
        });
        if (save) await SaveAsync();
    }

    private async Task SaveAsync()
    {
        await db.SaveChangesAsync();
        signal.Wake();
    }

    private async Task Safely(Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex)
        {
            // Drop anything half-queued so it isn't saved by the caller's next SaveChanges.
            foreach (var entry in db.ChangeTracker.Entries<EmailMessage>().Where(e => e.State == EntityState.Added).ToList()) entry.State = EntityState.Detached;
            log.LogError(ex, "Could not queue a notification.");
        }
    }

    private Task<Company> CompanyAsync(int id) => db.Companies.SingleAsync(c => c.Id == id);

    private Task<Employee> EmployeeAsync(int id) => db.Employees.SingleAsync(e => e.Id == id);

    private async Task<(Candidate, JobOpening)> CandidateAndJobAsync(int applicationId)
    {
        var a = await db.JobApplications.Include(x => x.Candidate).Include(x => x.JobOpening).SingleAsync(x => x.Id == applicationId);
        return (a.Candidate!, a.JobOpening!);
    }

    /// <summary>The address an employee reads: their login email, else work, else personal.</summary>
    private async Task<Recipient?> EmployeeRecipientAsync(Employee e)
    {
        var login = e.UserId is null ? null : await db.Users.Where(u => u.Id == e.UserId && u.IsActive).Select(u => u.Email).FirstOrDefaultAsync();
        var address = login ?? e.WorkEmail ?? e.PersonalEmail;
        return string.IsNullOrWhiteSpace(address) ? null : new Recipient(address, e.FullName);
    }

    /// <summary>The line manager when there is one with an address; otherwise everyone who may approve it for this employee.</summary>
    private async Task<List<Recipient>> ApproversAsync(Employee e, string permission)
    {
        if (e.ReportsToId is { } m && await db.Employees.FirstOrDefaultAsync(x => x.Id == m && x.Status != EmployeeStatus.Separated) is { } manager
            && await EmployeeRecipientAsync(manager) is { } to)
            return [to];
        return await UsersWithPermissionAsync(e.CompanyId, permission, e);
    }

    /// <summary>
    /// Active logins of the company whose roles grant the permission and, when an employee is
    /// given, whose data access covers that employee.
    /// </summary>
    private async Task<List<Recipient>> UsersWithPermissionAsync(int companyId, string permission, Employee? about = null)
    {
        var rows = await (from link in db.UserAccessRoles.IgnoreQueryFilters()
                          join u in db.Users on link.UserId equals u.Id
                          where link.CompanyId == companyId && u.CompanyId == companyId && u.IsActive && u.Email != null
                          select new { u.Id, u.Email, u.FullName, u.AccessBranchIds, u.AccessDepartmentIds, link.AccessRole!.Permissions, link.AccessRole.IsLocked })
            .ToListAsync();
        return rows.GroupBy(r => r.Id)
            .Select(g => (Login: g.First(), Access: new Access.UserAccess
            {
                CompanyId = companyId, IsCompanyAdmin = g.Any(x => x.IsLocked),
                CompanyPermissions = g.SelectMany(x => Permissions.Parse(x.Permissions)).ToHashSet(),
                BranchIds = Access.UserAccess.ParseIds(g.First().AccessBranchIds), DepartmentIds = Access.UserAccess.ParseIds(g.First().AccessDepartmentIds),
            }))
            .Where(x => x.Access.Can(permission) && (about is null || x.Access.Covers(about.BranchId, about.DepartmentId)))
            .Select(x => new Recipient(x.Login.Email!, x.Login.FullName)).ToList();
    }

    private string OrganizerAddress(int companyId) => email.For(companyId).FromAddress is { Length: > 0 } a ? a : "noreply@hrms.local";

    /// <summary>The sender name chosen for the company's mail server, or the company's name when none was chosen.</summary>
    private string Sender(int? companyId, Company? company) => email.For(companyId).FromName is { Length: > 0 } n ? n : company?.Name ?? "HRMS";

    /// <summary>Absolute link for an email. Uses App:BaseUrl, or the address of the request that caused the email.</summary>
    public string Url(string path)
    {
        var baseUrl = app.CurrentValue.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl) && http.HttpContext?.Request is { } req) baseUrl = $"{req.Scheme}://{req.Host}{req.PathBase}";
        return $"{(baseUrl ?? "").TrimEnd('/')}{path}";
    }

    private static string Dates(DateOnly from, DateOnly to, bool half, HalfDaySession? session) =>
        half ? $"{from:ddd d MMM yyyy} ({(session == HalfDaySession.SecondHalf ? "afternoon" : "morning")})"
        : from == to ? from.ToString("ddd d MMM yyyy") : $"{from:ddd d MMM} – {to:ddd d MMM yyyy}";
}
