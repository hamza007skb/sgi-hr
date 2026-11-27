using System.ComponentModel.DataAnnotations;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services;
using Hrms.Web.Services.Hiring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.HiringView)]
[Route("hiring/{action=Index}/{id?}")]
public class HiringController(HrmsDbContext db, HiringService hiring, FileStorage storage, Services.Access.AccessService access) : AppController
{
    public record JobRow(JobOpening Job, Dictionary<ApplicationStage, int> Counts, int Total);

    public class JobForm
    {
        public int Id { get; set; }
        [Required, StringLength(200)] public string Title { get; set; } = "";
        [Display(Name = "Department")] public int? DepartmentId { get; set; }
        [Display(Name = "Designation")] public int? DesignationId { get; set; }
        [Display(Name = "Location")] public int? BranchId { get; set; }
        [Display(Name = "Employment type")] public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
        [Range(1, 500)] public int Openings { get; set; } = 1;
        [Required] public string Description { get; set; } = "";
        public string? Requirements { get; set; }
        [Display(Name = "Salary from")] public decimal? SalaryMin { get; set; }
        [Display(Name = "Salary to")] public decimal? SalaryMax { get; set; }
        [Display(Name = "Show salary on the careers page")] public bool ShowSalary { get; set; }
        [Range(0, 50), Display(Name = "Minimum experience (years)")] public int? MinExperienceYears { get; set; }
        [DataType(DataType.Date), Display(Name = "Closing date")] public DateOnly? ClosingDate { get; set; }
        [Display(Name = "Hiring manager")] public int? HiringManagerId { get; set; }
    }

    private bool CanApprove => access.Current.Can(Permissions.HiringApprove);

    // ---- jobs --------------------------------------------------------------------------------

    public async Task<IActionResult> Index(JobStatus? status)
    {
        var q = db.JobOpenings.Include(j => j.Department).Include(j => j.Branch).AsQueryable();
        q = status is { } s ? q.Where(j => j.Status == s) : q.Where(j => j.Status != JobStatus.Closed);
        var jobs = await q.OrderBy(j => j.Status).ThenByDescending(j => j.CreatedAtUtc).ToListAsync();
        var ids = jobs.Select(j => j.Id).ToList();
        var counts = (await db.JobApplications.Where(a => ids.Contains(a.JobOpeningId)).GroupBy(a => new { a.JobOpeningId, a.Stage })
            .Select(g => new { g.Key.JobOpeningId, g.Key.Stage, Count = g.Count() }).ToListAsync())
            .GroupBy(x => x.JobOpeningId).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.Stage, x => x.Count));
        ViewBag.Status = status;
        ViewBag.CompanyCode = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).Code;
        var weekAgo = DateTime.UtcNow.AddDays(-7);
        ViewBag.NewThisWeek = await db.JobApplications.CountAsync(a => a.CreatedAtUtc >= weekAgo);
        ViewBag.UpcomingInterviews = await db.Interviews.CountAsync(i => i.Status == InterviewStatus.Scheduled && i.ScheduledAt >= DateTime.Today);
        return View(jobs.Select(j => new JobRow(j, counts.GetValueOrDefault(j.Id) ?? [], counts.GetValueOrDefault(j.Id)?.Values.Sum() ?? 0)).ToList());
    }

    [HttpGet, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> EditJob(int? id)
    {
        await JobLookups();
        if (id is null) return View(new JobForm());
        var j = await db.JobOpenings.FindAsync(id);
        if (j is null) return NotFound();
        return View(new JobForm
        {
            Id = j.Id, Title = j.Title, DepartmentId = j.DepartmentId, DesignationId = j.DesignationId, BranchId = j.BranchId,
            EmploymentType = j.EmploymentType, Openings = j.Openings, Description = j.Description, Requirements = j.Requirements,
            SalaryMin = j.SalaryMin, SalaryMax = j.SalaryMax, ShowSalary = j.ShowSalary, MinExperienceYears = j.MinExperienceYears,
            ClosingDate = j.ClosingDate, HiringManagerId = j.HiringManagerId
        });
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> EditJob(JobForm f)
    {
        if (f.SalaryMin > f.SalaryMax) ModelState.AddModelError(nameof(f.SalaryMax), "The maximum is below the minimum.");
        if (f.ShowSalary && f.SalaryMin is null && f.SalaryMax is null) ModelState.AddModelError(nameof(f.ShowSalary), "Enter a salary range to show it.");
        if (f.DepartmentId is { } d && !await db.Departments.AnyAsync(x => x.Id == d)) ModelState.AddModelError(nameof(f.DepartmentId), "Unknown department.");
        if (f.DesignationId is { } g && !await db.Designations.AnyAsync(x => x.Id == g)) ModelState.AddModelError(nameof(f.DesignationId), "Unknown designation.");
        if (f.BranchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b)) ModelState.AddModelError(nameof(f.BranchId), "Unknown location.");
        if (f.HiringManagerId is { } m && !await db.Employees.AnyAsync(x => x.Id == m)) ModelState.AddModelError(nameof(f.HiringManagerId), "Unknown employee.");
        // Formatted text from the editor, cleaned to formatting only (it goes on the public careers page).
        var description = RichText.Clean(f.Description);
        if (description is null) ModelState.AddModelError(nameof(f.Description), "Describe the role.");
        var requirements = RichText.Clean(f.Requirements);
        if (!ModelState.IsValid) { await JobLookups(); return View(f); }

        JobOpening job;
        if (f.Id == 0)
        {
            job = new JobOpening { Reference = await hiring.NextReferenceAsync(), RequestedBy = CurrentUserName };
            db.JobOpenings.Add(job);
        }
        else job = await db.JobOpenings.FindAsync(f.Id) ?? throw new InvalidOperationException();
        (job.Title, job.DepartmentId, job.DesignationId, job.BranchId, job.EmploymentType) = (f.Title.Trim(), f.DepartmentId, f.DesignationId, f.BranchId, f.EmploymentType);
        (job.Openings, job.Description, job.Requirements) = (f.Openings, description!, requirements);
        (job.SalaryMin, job.SalaryMax, job.ShowSalary, job.MinExperienceYears) = (f.SalaryMin, f.SalaryMax, f.ShowSalary, f.MinExperienceYears);
        (job.ClosingDate, job.HiringManagerId) = (f.ClosingDate, f.HiringManagerId);
        await db.SaveChangesAsync();
        Success(f.Id == 0 ? $"{job.Reference} created as a draft." : $"{job.Reference} saved.");
        return RedirectToAction(nameof(Job), new { id = job.Id });
    }

    /// <summary>The pipeline: one column per stage, a card per candidate.</summary>
    public async Task<IActionResult> Job(int id)
    {
        var job = await db.JobOpenings.Include(j => j.Department).Include(j => j.Branch).Include(j => j.Designation).Include(j => j.HiringManager)
            .FirstOrDefaultAsync(j => j.Id == id);
        if (job is null) return NotFound();
        var apps = await db.JobApplications.Include(a => a.Candidate).Include(a => a.Interviews).ThenInclude(i => i.Scorecards)
            .Where(a => a.JobOpeningId == id).OrderByDescending(a => a.StageChangedAtUtc).AsSplitQuery().ToListAsync();
        ViewBag.Applications = apps;
        ViewBag.CanApprove = CanApprove;
        ViewBag.CompanyCode = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).Code;
        return View(job);
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> SetStatus(int id, JobStatus status)
    {
        var error = await hiring.SetJobStatusAsync(id, status, CanApprove, CurrentUserName);
        if (error is null) Success(status switch
        {
            JobStatus.Open => "Job approved and open. Publish it to list it on the careers page.",
            JobStatus.PendingApproval => "Sent to HR for approval.",
            _ => $"Job is now {status.Humanize().ToLowerInvariant()}."
        });
        else Error(error);
        return RedirectToAction(nameof(Job), new { id });
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> Publish(int id, bool publish)
    {
        var error = await hiring.SetPublishedAsync(id, publish);
        if (error is null) Success(publish ? "Published on the careers page." : "Taken off the careers page."); else Error(error);
        return RedirectToAction(nameof(Job), new { id });
    }

    // ---- applications ------------------------------------------------------------------------

    public async Task<IActionResult> Application(int id)
    {
        var app = await db.JobApplications.Include(a => a.Candidate).Include(a => a.JobOpening).Include(a => a.ReferredBy).Include(a => a.HiredEmployee)
            .Include(a => a.Events.OrderByDescending(e => e.CreatedAtUtc))
            .Include(a => a.Interviews).ThenInclude(i => i.Panel).ThenInclude(p => p.Employee)
            .Include(a => a.Interviews).ThenInclude(i => i.Scorecards).ThenInclude(s => s.Interviewer)
            .Include(a => a.Offers).ThenInclude(o => o.Designation)
            .AsSplitQuery().FirstOrDefaultAsync(a => a.Id == id);
        if (app is null) return NotFound();
        ViewBag.OtherApplications = await db.JobApplications.Include(a => a.JobOpening)
            .Where(a => a.CandidateId == app.CandidateId && a.Id != id).ToListAsync();
        ViewBag.Employees = new SelectList(await db.Employees.Where(e => e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " · " + (e.Designation == null ? "" : e.Designation.Title) }).ToListAsync(), "Id", "Name");
        await OfferLookups();
        ViewBag.CanSetPay = access.Current.Can(Permissions.SalariesView);
        return View(app);
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> Move(int id, ApplicationStage stage, string? reason, string? returnTo, bool emailCandidate = false)
    {
        var error = await hiring.MoveAsync(id, stage, reason, CurrentUserName, emailCandidate);
        // The kanban moves cards with fetch() and only needs to know whether it worked.
        if (Request.Headers.Accept.ToString().Contains("application/json"))
            return error is null ? Ok(new { ok = true }) : BadRequest(new { error });
        if (error is null) Success($"Moved to {stage}."); else Error(error);
        if (returnTo == "job")
        {
            var jobId = await db.JobApplications.Where(a => a.Id == id).Select(a => a.JobOpeningId).FirstAsync();
            return RedirectToAction(nameof(Job), new { id = jobId });
        }
        return RedirectToAction(nameof(Application), new { id });
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> Note(int id, string? note)
    {
        if (!await db.JobApplications.AnyAsync(a => a.Id == id)) return NotFound();
        if (!string.IsNullOrWhiteSpace(note)) { await hiring.AddNoteAsync(id, note, CurrentUserName); Success("Note added."); }
        return RedirectToAction(nameof(Application), new { id });
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> Schedule(int id, string? title, DateTime scheduledAt, int durationMinutes, InterviewMode mode, string? location, List<int>? panel, bool emailCandidate = false)
    {
        var error = await hiring.ScheduleInterviewAsync(id, title ?? "", scheduledAt, durationMinutes, mode, location, panel ?? [], CurrentUserName, emailCandidate);
        if (error is null) Success(emailCandidate ? "Interview scheduled; calendar invitations sent to the panel and the candidate." : "Interview scheduled; calendar invitations sent to the panel."); else Error(error);
        return RedirectToAction(nameof(Application), new { id });
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> ChangeInterview(int id, InterviewStatus status, int applicationId)
    {
        var error = await hiring.SetInterviewStatusAsync(id, status);
        if (error is null) Success($"Interview marked {status.Humanize().ToLowerInvariant()}."); else Error(error);
        return RedirectToAction(nameof(Application), new { id = applicationId });
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> SaveOffer(int id, int offerId, int? designationId, int? departmentId, int? branchId, EmploymentType employmentType,
        decimal grossSalary, DateOnly joiningDate, int probationMonths, DateOnly? expiresOn, string? terms)
    {
        var error = await hiring.SaveOfferAsync(id, new JobOffer
        {
            Id = offerId, DesignationId = designationId, DepartmentId = departmentId, BranchId = branchId, EmploymentType = employmentType,
            GrossSalary = grossSalary, JoiningDate = joiningDate, ProbationMonths = probationMonths, ExpiresOn = expiresOn, Terms = terms
        }, CurrentUserName);
        if (error is null) Success("Offer saved as a draft. Review the letter, then mark it sent."); else Error(error);
        return RedirectToAction(nameof(Application), new { id });
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> OfferStatus(int id, OfferStatus status, string? reason, int applicationId)
    {
        var error = await hiring.SetOfferStatusAsync(id, status, reason, CurrentUserName);
        if (error is null) Success($"Offer marked {status.ToString().ToLowerInvariant()}."); else Error(error);
        return RedirectToAction(nameof(Application), new { id = applicationId });
    }

    /// <summary>Printable offer letter (save as PDF from the browser), on the company's letterhead.</summary>
    public async Task<IActionResult> OfferLetter(int id)
    {
        var offer = await db.JobOffers.Include(o => o.JobApplication).ThenInclude(a => a!.Candidate).Include(o => o.JobApplication).ThenInclude(a => a!.JobOpening)
            .Include(o => o.Designation).Include(o => o.Department).Include(o => o.Branch).FirstOrDefaultAsync(o => o.Id == id);
        if (offer is null) return NotFound();
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        return View(offer);
    }

    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> Hire(int id, bool setSalary)
    {
        var canSetPay = access.Current.Can(Permissions.SalariesView);
        var (employee, error) = await hiring.HireAsync(id, setSalary && canSetPay, CurrentUserName);
        if (error is not null) { Error(error); return RedirectToAction(nameof(Application), new { id }); }
        Success($"{employee!.FullName} is now employee {employee.EmployeeCode}. Complete their record: bank details, national ID, shift.");
        return RedirectToAction("Edit", "Employees", new { id = employee.Id });
    }

    // ---- candidates --------------------------------------------------------------------------

    public async Task<IActionResult> Candidates(string? q)
    {
        var query = db.Candidates.Include(c => c.Applications).ThenInclude(a => a.JobOpening).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
            query = query.Where(c => (c.FirstName + " " + c.LastName).Contains(q) || c.Email.Contains(q) || (c.CurrentTitle != null && c.CurrentTitle.Contains(q))
                || (c.CurrentEmployer != null && c.CurrentEmployer.Contains(q)) || (c.City != null && c.City.Contains(q)) || (c.Tags != null && c.Tags.Contains(q)));
        ViewBag.Q = q;
        return View(await query.OrderByDescending(c => c.CreatedAtUtc).Take(300).ToListAsync());
    }

    [HttpGet, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> AddCandidate(int? jobId)
    {
        ViewBag.Jobs = new SelectList(await db.JobOpenings.Where(j => j.Status != JobStatus.Closed).OrderBy(j => j.Title)
            .Select(j => new { j.Id, Name = j.Reference + " · " + j.Title }).ToListAsync(), "Id", "Name", jobId);
        ViewBag.Employees = new SelectList(await db.Employees.Where(e => e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
        return View();
    }

    /// <summary>Recruiter enters a candidate who didn't come through the careers page (referral, agency, walk-in).</summary>
    [HttpPost, Permission(Permissions.HiringManage)]
    public async Task<IActionResult> AddCandidate(int jobId, string firstName, string? lastName, string email, string? phone, string? city,
        string? currentEmployer, string? currentTitle, decimal? experienceYears, decimal? expectedSalary, int? noticePeriodDays,
        CandidateSource source, int? referredById, string? notes, IFormFile? cv, bool consent)
    {
        var input = new CandidateInput(firstName, lastName, email, phone, city, currentEmployer, currentTitle, experienceYears, expectedSalary,
            noticePeriodDays, null, source, notes, consent);
        var (app, error) = await hiring.ApplyAsync(jobId, input, cv, CurrentUserName, requireOpenJob: false, referredById);
        if (error is not null) { Error(error); return RedirectToAction(nameof(AddCandidate), new { jobId }); }
        Success($"{app!.Candidate!.FullName} added to {app.JobOpening!.Title}.");
        return RedirectToAction(nameof(Application), new { id = app.Id });
    }

    public async Task<IActionResult> Cv(int id)
    {
        var c = await db.Candidates.FirstOrDefaultAsync(x => x.Id == id);
        if (c?.CvPath is null || storage.Open(c.CvPath) is not { } stream) return NotFound();
        return File(stream, CompanySettingsController.ContentTypeFor(c.CvPath), c.CvFileName ?? Path.GetFileName(c.CvPath));
    }

    /// <summary>
    /// Erases a candidate and their CV, for a person who asks to be forgotten or whose data is past
    /// its retention period. Not possible once they have been hired: their history lives on as an employee.
    /// </summary>
    [HttpPost, Permission(Permissions.HiringApprove)]
    public async Task<IActionResult> EraseCandidate(int id)
    {
        if (!CanApprove) return Forbid();
        var c = await db.Candidates.Include(x => x.Applications).FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        if (c.Applications.Any(a => a.HiredEmployeeId is not null)) { Error("This candidate was hired; their record can't be erased."); return RedirectToAction(nameof(Candidates)); }
        storage.Delete(c.CvPath);
        db.JobApplications.RemoveRange(c.Applications);
        db.Candidates.Remove(c);
        await db.SaveChangesAsync();
        Success($"{c.FullName}'s data has been erased.");
        return RedirectToAction(nameof(Candidates));
    }

    private async Task JobLookups()
    {
        ViewBag.Departments = new SelectList(await db.Departments.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
        ViewBag.Designations = new SelectList(await db.Designations.Where(x => x.IsActive).OrderBy(x => x.Title).ToListAsync(), "Id", "Title");
        ViewBag.Branches = new SelectList(await db.Branches.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
        ViewBag.Managers = new SelectList(await db.AllEmployees.Where(e => e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name");
    }

    private async Task OfferLookups()
    {
        ViewBag.Departments = new SelectList(await db.Departments.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
        ViewBag.Designations = new SelectList(await db.Designations.Where(x => x.IsActive).OrderBy(x => x.Title).ToListAsync(), "Id", "Title");
        ViewBag.Branches = new SelectList(await db.Branches.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(), "Id", "Name");
    }
}
