using System.Text;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Services;
using Hrms.Web.Services.Hiring;
using Hrms.Web.Services.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Data;

/// <summary>Development-only: open jobs with candidates at every stage, interviews, scorecards and offers for Acme.</summary>
public static class DemoHiringData
{
    public static async Task<bool> SeedAsync(HrmsDbContext db, FileStorage storage, TimeProvider time, UserManager<ApplicationUser> users)
    {
        if (await db.JobOpenings.AnyAsync()) return false;
        var company = await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId);
        company.CareersIntro = "We're a fast-growing manufacturer with offices in Lahore, Karachi and Islamabad. We look for curious people who like solving real problems.";
        var hiring = new HiringService(db, storage, time);
        var clock = new CompanyClock(company, time);
        var today = clock.Today;

        var dept = await db.Departments.ToDictionaryAsync(d => d.Code ?? d.Name);
        var desig = await db.Designations.ToDictionaryAsync(d => d.Title);
        var branches = await db.Branches.ToDictionaryAsync(b => b.Code ?? b.Name);
        var employees = await db.Employees.Include(e => e.Department).Include(e => e.Designation).Where(e => e.Status != EmployeeStatus.Separated).ToListAsync();
        var hrHead = employees.First(e => e.UserId != null && e.Department?.Code == "HR");
        var itLead = employees.FirstOrDefault(e => e.Department?.Code == "IT") ?? employees[0];
        var finLead = employees.FirstOrDefault(e => e.Department?.Code == "FIN") ?? employees[0];

        async Task<JobOpening> Job(string title, string deptCode, string designation, string branch, int openings, JobStatus status, bool published,
            decimal? min, decimal? max, bool showSalary, int years, Employee manager, string description, string requirements)
        {
            var job = new JobOpening
            {
                Reference = await hiring.NextReferenceAsync(), Title = title, DepartmentId = dept[deptCode].Id, DesignationId = desig[designation].Id,
                BranchId = branches[branch].Id, Openings = openings, Status = status, IsPublished = published, SalaryMin = min, SalaryMax = max,
                ShowSalary = showSalary, MinExperienceYears = years, HiringManagerId = manager.Id, Description = description, Requirements = requirements,
                RequestedBy = "Acme Recruiter", ClosingDate = today.AddDays(30),
                ApprovedBy = status is JobStatus.Open or JobStatus.Closed ? "Acme Administrator" : null,
                ApprovedAtUtc = status is JobStatus.Open or JobStatus.Closed ? time.GetUtcNow().UtcDateTime.AddDays(-20) : null,
                PublishedAtUtc = published ? time.GetUtcNow().UtcDateTime.AddDays(-18) : null
            };
            db.JobOpenings.Add(job);
            await db.SaveChangesAsync();
            return job;
        }

        var accountant = await Job("Senior Accountant", "FIN", "Accountant", "LHR", 1, JobStatus.Open, true, 180_000, 250_000, true, 4, finLead,
            "You'll own month-end close for our manufacturing business, prepare management accounts, and work with auditors and the tax team.\nYou'll report to the Finance Manager and lead a team of two.",
            "ACCA, ACA or CMA (part-qualified considered)\n4+ years in accounts, ideally manufacturing\nStrong Excel; ERP experience a plus\nComfortable with sales tax and withholding filings");
        var developer = await Job("Software Engineer (.NET)", "IT", "Software Engineer", "LHR", 2, JobStatus.Open, true, 200_000, 350_000, false, 2, itLead,
            "Build and run the internal systems the whole company depends on: ERP integrations, our HR platform and a growing set of web tools.\nSmall team, real ownership, modern stack.",
            "2+ years of C# and ASP.NET Core\nSQL Server and Entity Framework\nComfortable with Git and code review\nBonus: Angular or React, Azure, MAUI");
        await Job("Sales Executive", "SAL", "Sales Executive", "KHI", 3, JobStatus.PendingApproval, false, 90_000, 140_000, true, 1, employees.First(e => e.Department?.Code == "SAL"),
            "Grow our distributor network across Sindh and look after key accounts in Karachi.", "1+ year in B2B sales\nOwn transport\nFluent Urdu and English");
        var assistant = await Job("Office Assistant", "ADM", "Office Assistant", "ISB", 1, JobStatus.Closed, false, 45_000, 55_000, false, 0, employees[0],
            "Support the Islamabad office with front desk, couriers and supplies.", "Intermediate or above\nPolite and organised");

        string[] first = ["Ali", "Sara", "Hamza", "Nida", "Usman", "Maham", "Fahad", "Areeba", "Zain", "Komal", "Talha", "Hiba", "Danish", "Sana", "Raza", "Eman", "Shahzaib", "Laiba"];
        string[] last = ["Ahmed", "Khan", "Malik", "Raza", "Shah", "Iqbal", "Farooq", "Butt", "Aslam", "Nadeem"];
        string[] employers = ["Engro", "Systems Ltd", "Packages", "Netsol", "Unilever", "Jazz", "Interloop", "TRG", "K-Electric", "Lucky Cement"];
        var rng = new Random(23);
        var n = 0;
        async Task<JobApplication> Candidate(JobOpening job, string title, ApplicationStage stage, CandidateSource source = CandidateSource.CareersPage, int? referredBy = null)
        {
            var (f, l) = (first[n % first.Length], last[(n * 7) % last.Length]);
            n++;
            var input = new CandidateInput(f, l, $"{f.ToLowerInvariant()}.{l.ToLowerInvariant()}{n}@example.com", $"+92 3{rng.Next(0, 5)}{rng.Next(0, 9)} {rng.Next(1000000, 9999999)}",
                rng.Next(3) switch { 0 => "Lahore", 1 => "Karachi", _ => "Islamabad" }, employers[rng.Next(employers.Length)], title,
                rng.Next(1, 9), Math.Round((job.SalaryMin ?? 50_000) / 1000 * (decimal)(0.9 + rng.NextDouble() * 0.6)) * 1000, rng.Next(2) == 0 ? 30 : 60,
                null, source, null, true);
            var (app, error) = await hiring.ApplyAsync(job.Id, input, null, source == CandidateSource.CareersPage ? "Careers page" : "Acme Recruiter", requireOpenJob: false, referredBy);
            if (app is null) throw new InvalidOperationException(error);
            app.Candidate!.CvPath = await storage.SaveBytesAsync(company.Id, "cv", ".pdf", SamplePdf($"{f} {l}", title, input.CurrentEmployer!));
            app.Candidate.CvFileName = $"{f}-{l}-CV.pdf";
            app.CreatedAtUtc = time.GetUtcNow().UtcDateTime.AddDays(-rng.Next(1, 16));
            await db.SaveChangesAsync();
            // Walk the path a real candidate would have taken to reach the stage.
            ApplicationStage[] path = stage switch
            {
                ApplicationStage.Screening => [ApplicationStage.Screening],
                ApplicationStage.Interview => [ApplicationStage.Screening, ApplicationStage.Interview],
                ApplicationStage.Rejected => [ApplicationStage.Screening, ApplicationStage.Rejected],
                _ => []
            };
            foreach (var s in path)
                await hiring.MoveAsync(app.Id, s, s == ApplicationStage.Rejected ? "Not enough relevant experience" : null, "Acme Recruiter");
            return app;
        }

        // Senior accountant: a full pipeline, one candidate holding an offer.
        await Candidate(accountant, "Accountant", ApplicationStage.Applied);
        await Candidate(accountant, "Assistant Manager Finance", ApplicationStage.Applied);
        await Candidate(accountant, "Accounts Officer", ApplicationStage.Screening);
        await Candidate(accountant, "Senior Accountant", ApplicationStage.Rejected);
        var accInterview = await Candidate(accountant, "Accountant", ApplicationStage.Interview, CandidateSource.LinkedIn);
        var accOffer = await Candidate(accountant, "Senior Accountant", ApplicationStage.Interview, CandidateSource.Referral, finLead.Id);

        // Software engineer: interviews, scorecards, and an accepted offer ready to hire.
        await Candidate(developer, "Junior Developer", ApplicationStage.Applied);
        await Candidate(developer, "Software Engineer", ApplicationStage.Applied, CandidateSource.JobBoard);
        await Candidate(developer, ".NET Developer", ApplicationStage.Screening);
        await Candidate(developer, "Web Developer", ApplicationStage.Rejected);
        var devUpcoming = await Candidate(developer, "Software Engineer", ApplicationStage.Screening, CandidateSource.LinkedIn);
        var devDone = await Candidate(developer, "Senior Software Engineer", ApplicationStage.Interview);
        var devHire = await Candidate(developer, "Software Engineer", ApplicationStage.Interview, CandidateSource.Referral, itLead.Id);
        await Candidate(assistant, "Receptionist", ApplicationStage.Rejected, CandidateSource.WalkIn);

        var at = (int days, int hour) => today.AddDays(days).ToDateTime(new TimeOnly(hour, 0));
        // Upcoming: on the HR manager's own list, so "My interviews" has something in it.
        await hiring.ScheduleInterviewAsync(devUpcoming.Id, "Technical interview", at(2, 11), 60, InterviewMode.Video, "Google Meet (link sent by email)", [itLead.Id, hrHead.Id], "Acme Recruiter");
        await hiring.ScheduleInterviewAsync(accInterview.Id, "First interview", at(1, 15), 45, InterviewMode.InPerson, "Board room, Head Office", [finLead.Id, hrHead.Id], "Acme Recruiter");

        async Task Interviewed(JobApplication app, int daysAgo, params (Employee Who, int Rating, Recommendation Rec, string Plus, string Minus)[] cards)
        {
            await hiring.ScheduleInterviewAsync(app.Id, "First interview", at(-daysAgo, 11), 45, InterviewMode.InPerson, "Meeting room 2", cards.Select(c => c.Who.Id).ToList(), "Acme Recruiter");
            var interview = await db.Interviews.Where(i => i.JobApplicationId == app.Id).OrderByDescending(i => i.Id).FirstAsync();
            foreach (var c in cards) await hiring.SubmitScorecardAsync(interview.Id, c.Who.Id, c.Rating, c.Rec, c.Plus, c.Minus, c.Who.FullName);
        }
        await Interviewed(devDone, 5, (itLead, 3, Recommendation.Yes, "Solid C#, clear communicator", "Limited SQL tuning experience"), (hrHead, 4, Recommendation.Yes, "Good culture fit", "Notice period is 60 days"));
        await Interviewed(devHire, 9, (itLead, 5, Recommendation.StrongYes, "Excellent design skills, shipped a similar system", "None significant"), (hrHead, 4, Recommendation.StrongYes, "Very motivated", "Salary expectation at top of band"));
        await Interviewed(accOffer, 7, (finLead, 4, Recommendation.Yes, "Strong on month-end and tax", "Less team-lead experience"));

        var joining = today.AddDays(21);
        await hiring.SaveOfferAsync(accOffer.Id, new JobOffer { DesignationId = desig["Accountant"].Id, DepartmentId = dept["FIN"].Id, BranchId = branches["LHR"].Id, GrossSalary = 230_000, JoiningDate = joining, ProbationMonths = 3, ExpiresOn = today.AddDays(5), Terms = "Medical cover for self and family. One month's notice during probation." }, "Acme Recruiter");
        var accOfferId = await db.JobOffers.Where(o => o.JobApplicationId == accOffer.Id).Select(o => o.Id).SingleAsync();
        await hiring.SetOfferStatusAsync(accOfferId, OfferStatus.Sent, null, "Acme Recruiter");

        await hiring.SaveOfferAsync(devHire.Id, new JobOffer { DesignationId = desig["Software Engineer"].Id, DepartmentId = dept["IT"].Id, BranchId = branches["LHR"].Id, GrossSalary = 320_000, JoiningDate = joining, ProbationMonths = 3, ExpiresOn = today.AddDays(5), Terms = "Laptop and medical cover provided." }, "Acme Recruiter");
        var devOfferId = await db.JobOffers.Where(o => o.JobApplicationId == devHire.Id).Select(o => o.Id).SingleAsync();
        await hiring.SetOfferStatusAsync(devOfferId, OfferStatus.Sent, null, "Acme Recruiter");
        await hiring.SetOfferStatusAsync(devOfferId, OfferStatus.Accepted, null, "Acme Recruiter");

        // A recruiter login, to show the role: hiring only, no employee records or pay. Password in README.md.
        if (await users.FindByEmailAsync("recruiter@acme.local") is null)
            await DbInitializer.CreateUserAsync(users, "recruiter@acme.local", "Recruiter@123", "Acme Recruiter", company.Id, null, Roles.Recruiter);
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>A minimal one-page PDF, so demo candidates have a CV to open.</summary>
    private static byte[] SamplePdf(string name, string title, string employer)
    {
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var text = $"BT /F1 22 Tf 60 760 Td ({Esc(name)}) Tj ET\nBT /F1 13 Tf 60 730 Td ({Esc(title)} at {Esc(employer)}) Tj ET\n" +
                   "BT /F1 11 Tf 60 690 Td (Sample CV generated for the HRMS demo.) Tj ET\n";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(text)} >>\nstream\n{text}endstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }
}
