using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services;
using Hrms.Web.Services.Audit;
using Hrms.Web.Services.Hiring;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// Public careers site, one per company at /careers/{code}. Anonymous visitors have no tenant, so
/// each request resolves the company from the URL and works through a context bound to it, which
/// keeps the tenant filter in force: a job id from another company simply isn't found.
/// </summary>
[AllowAnonymous]
[Route("careers/{code}")]
public class CareersController(DbContextOptions<HrmsDbContext> options, FileStorage storage, TimeProvider time, IServiceProvider services) : Controller
{
    public record JobListing(JobOpening Job);

    [HttpGet("")]
    public async Task<IActionResult> Index(string code)
    {
        var (company, db) = await OpenAsync(code);
        if (company is null) return NotFound();
        await using (db)
        {
            var today = new CompanyClock(company, time).Today;
            ViewBag.Company = company;
            var jobs = await db!.JobOpenings.Include(j => j.Department).Include(j => j.Branch)
                .Where(j => j.Status == JobStatus.Open && j.IsPublished && (j.ClosingDate == null || j.ClosingDate >= today))
                .OrderByDescending(j => j.PublishedAtUtc).ToListAsync();
            return View(jobs);
        }
    }

    [HttpGet("jobs/{id:int}")]
    public async Task<IActionResult> Job(string code, int id)
    {
        var (company, db) = await OpenAsync(code);
        if (company is null) return NotFound();
        await using (db)
        {
            var job = await db!.JobOpenings.Include(j => j.Department).Include(j => j.Branch).FirstOrDefaultAsync(j => j.Id == id);
            if (job is null || !job.AcceptsApplications(new CompanyClock(company, time).Today)) return View("Closed", company);
            ViewBag.Company = company;
            return View(job);
        }
    }

    /// <summary>
    /// Rate-limited per address and guarded by a honeypot field, so bots can't flood the pipeline.
    /// The form is anti-forgery protected like every other form in the app.
    /// </summary>
    [HttpPost("jobs/{id:int}")]
    [EnableRateLimiting("careers-apply")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Apply(string code, int id, string firstName, string? lastName, string email, string? phone, string? city,
        string? currentEmployer, string? currentTitle, decimal? experienceYears, decimal? expectedSalary, int? noticePeriodDays,
        string? linkedInUrl, string? coverLetter, bool consent, IFormFile? cv, string? website)
    {
        var (company, db) = await OpenAsync(code);
        if (company is null) return NotFound();
        await using (db)
        {
            // Humans never see the "website" field; anything that fills it in is a bot. Pretend it worked.
            if (!string.IsNullOrEmpty(website)) return RedirectToAction(nameof(Thanks), new { code });

            // The acknowledgement email must be queued through the same company-bound context.
            var notifier = ActivatorUtilities.CreateInstance<Services.Email.Notifier>(services, db!);
            var service = new HiringService(db!, storage, time, notifier);
            var input = new CandidateInput(firstName, lastName, email, phone, city, currentEmployer, currentTitle, experienceYears, expectedSalary,
                noticePeriodDays, linkedInUrl, CandidateSource.CareersPage, coverLetter, consent);
            if (cv is null) { TempData["careers.error"] = "Please attach your CV."; return RedirectToAction(nameof(Job), new { code, id }); }
            HttpContext.SetAuditActor(new Services.Audit.AuditActorInfo(null, $"{firstName} {lastName}".Trim() + " (careers page)"));
            var (_, error) = await service.ApplyAsync(id, input, cv, "Careers page", requireOpenJob: true);
            if (error is not null)
            {
                TempData["careers.error"] = error;
                return RedirectToAction(nameof(Job), new { code, id });
            }
            return RedirectToAction(nameof(Thanks), new { code });
        }
    }

    [HttpGet("thanks")]
    public async Task<IActionResult> Thanks(string code)
    {
        var (company, db) = await OpenAsync(code);
        if (db is not null) await db.DisposeAsync();
        return company is null ? NotFound() : View(company);
    }

    private async Task<(Company? Company, HrmsDbContext? Db)> OpenAsync(string code)
    {
        await using var platform = new HrmsDbContext(options, new FixedTenantContext(null));
        var company = await platform.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code.ToLower() && c.IsActive);
        return company is null ? (null, null) : (company, new HrmsDbContext(options, new FixedTenantContext(company.Id)));
    }
}

/// <summary>Interviews the signed-in employee sits on, and their scorecards. Interviewers see only their own interviews.</summary>
[Authorize(Policy = Policies.CompanyMember)]
[Route("me/interviews/{action=Index}/{id?}")]
public class InterviewsController(HrmsDbContext db, HiringService hiring) : Infrastructure.AppController
{
    public async Task<IActionResult> Index()
    {
        if (User.EmployeeId() is not { } me) return View("~/Views/Me/NoEmployee.cshtml");
        var interviews = await db.Interviews
            .Include(i => i.JobApplication).ThenInclude(a => a!.Candidate)
            .Include(i => i.JobApplication).ThenInclude(a => a!.JobOpening)
            .Include(i => i.Panel).ThenInclude(p => p.Employee)
            .Include(i => i.Scorecards)
            .Where(i => i.Panel.Any(p => p.EmployeeId == me) && i.Status != InterviewStatus.Cancelled)
            .OrderBy(i => i.ScheduledAt).AsSplitQuery().ToListAsync();
        ViewBag.Me = me;
        return View("~/Views/Hiring/MyInterviews.cshtml", interviews);
    }

    [HttpPost]
    public async Task<IActionResult> Feedback(int id, int rating, Recommendation recommendation, string? strengths, string? concerns)
    {
        if (User.EmployeeId() is not { } me) return Forbid();
        var error = await hiring.SubmitScorecardAsync(id, me, rating, recommendation, strengths, concerns, CurrentUserName);
        if (error is null) Success("Thanks, your feedback is in."); else Error(error);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>A panelist may read the candidate's CV for interviews they sit on, and nothing else.</summary>
    public async Task<IActionResult> Cv(int id, [FromServices] FileStorage storage)
    {
        if (User.EmployeeId() is not { } me) return Forbid();
        var candidate = await db.Interviews.Where(i => i.Id == id && i.Panel.Any(p => p.EmployeeId == me))
            .Select(i => i.JobApplication!.Candidate).FirstOrDefaultAsync();
        if (candidate?.CvPath is null || storage.Open(candidate.CvPath) is not { } stream) return NotFound();
        return File(stream, CompanySettingsController.ContentTypeFor(candidate.CvPath), candidate.CvFileName ?? "cv");
    }
}
