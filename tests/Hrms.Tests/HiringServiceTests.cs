using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services;
using Hrms.Web.Services.Hiring;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace Hrms.Tests;

public sealed class HiringServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "hrms-tests-" + Guid.NewGuid().ToString("N"));
    private readonly int _company, _other, _job, _closedJob, _interviewer, _outsider;

    public HiringServiceTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            platform.Database.EnsureCreated();
            var a = new Company { Name = "A", Code = "a", TimeZoneId = "UTC" };
            var b = new Company { Name = "B", Code = "b", TimeZoneId = "UTC" };
            platform.Companies.AddRange(a, b);
            platform.SaveChanges();
            (_company, _other) = (a.Id, b.Id);
        }
        using var db = Db();
        var open = new JobOpening { Reference = "JOB-0001", Title = "Accountant", Description = "x", Status = JobStatus.Open, IsPublished = true };
        var closed = new JobOpening { Reference = "JOB-0002", Title = "Driver", Description = "x", Status = JobStatus.Closed };
        var interviewer = new Employee { EmployeeCode = "E1", FirstName = "Ida", DateOfJoining = new DateOnly(2020, 1, 1) };
        var outsider = new Employee { EmployeeCode = "E2", FirstName = "Otto", DateOfJoining = new DateOnly(2020, 1, 1) };
        db.AddRange(open, closed, interviewer, outsider);
        db.SaveChanges();
        (_job, _closedJob, _interviewer, _outsider) = (open.Id, closed.Id, interviewer.Id, outsider.Id);
    }

    private HrmsDbContext Db(int? company = null) => new(_options, new FixedTenantContext(company ?? _company));

    private HiringService Service(HrmsDbContext db)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:Root"] = _storageRoot }).Build();
        return new HiringService(db, new FileStorage(config, new TestEnv()), TimeProvider.System);
    }

    private static CandidateInput Person(string email, string first = "Zoe", bool consent = true) =>
        new(first, "Khan", email, "0300", "Lahore", null, null, 3, null, null, null, CandidateSource.CareersPage, null, consent);

    [Fact]
    public async Task A_second_application_reuses_the_candidate_and_a_repeat_is_refused()
    {
        await using var db = Db();
        var hiring = Service(db);
        var (first, _) = await hiring.ApplyAsync(_job, Person("Zoe@Example.com"), null, "test", requireOpenJob: true);
        var (_, repeat) = await hiring.ApplyAsync(_job, Person("zoe@example.com", "Zoey"), null, "test", requireOpenJob: true);
        var (other, _) = await hiring.ApplyAsync(_closedJob, Person("zoe@example.com", "Zoey"), null, "recruiter", requireOpenJob: false);

        Assert.NotNull(first);
        Assert.Contains("already applied", repeat);
        Assert.NotNull(other);
        Assert.Equal(1, await db.Candidates.CountAsync());
        Assert.Equal("Zoey", (await db.Candidates.SingleAsync()).FirstName); // latest details win
    }

    [Fact]
    public async Task Public_applications_need_an_open_published_job_and_consent()
    {
        await using var db = Db();
        var hiring = Service(db);
        Assert.Contains("no longer accepting", (await hiring.ApplyAsync(_closedJob, Person("a@x.com"), null, "test", requireOpenJob: true)).Error);
        Assert.Contains("agree", (await hiring.ApplyAsync(_job, Person("b@x.com", consent: false), null, "test", requireOpenJob: true)).Error);
        Assert.Contains("valid email", (await hiring.ApplyAsync(_job, Person("not-an-email"), null, "test", requireOpenJob: true)).Error);
    }

    [Fact]
    public async Task Another_company_cannot_receive_applications_for_this_job()
    {
        await using var other = Db(_other);
        var (app, error) = await Service(other).ApplyAsync(_job, Person("c@x.com"), null, "test", requireOpenJob: true);
        Assert.Null(app);
        Assert.Contains("no longer exists", error);
    }

    [Fact]
    public async Task Hired_is_only_reachable_through_an_offer_and_rejection_needs_a_reason()
    {
        await using var db = Db();
        var hiring = Service(db);
        var (app, _) = await hiring.ApplyAsync(_job, Person("d@x.com"), null, "test", true);
        Assert.Contains("accepted offer", await hiring.MoveAsync(app!.Id, ApplicationStage.Hired, null, "t"));
        Assert.Contains("reason", await hiring.MoveAsync(app.Id, ApplicationStage.Rejected, " ", "t"));
        Assert.Null(await hiring.MoveAsync(app.Id, ApplicationStage.Screening, null, "t"));
        Assert.Equal(ApplicationStage.Screening, (await db.JobApplications.SingleAsync()).Stage);
    }

    [Fact]
    public async Task Only_panelists_can_score_and_scheduling_moves_the_candidate_to_interview()
    {
        await using var db = Db();
        var hiring = Service(db);
        var (app, _) = await hiring.ApplyAsync(_job, Person("e@x.com"), null, "test", true);
        Assert.Null(await hiring.ScheduleInterviewAsync(app!.Id, "First", DateTime.Today.AddDays(1), 45, InterviewMode.Video, null, [_interviewer], "t"));
        Assert.Equal(ApplicationStage.Interview, (await db.JobApplications.SingleAsync()).Stage);

        var interview = await db.Interviews.SingleAsync();
        Assert.Contains("Only interviewers", await hiring.SubmitScorecardAsync(interview.Id, _outsider, 5, Recommendation.StrongYes, null, null, "Otto"));
        Assert.Null(await hiring.SubmitScorecardAsync(interview.Id, _interviewer, 4, Recommendation.Yes, "good", null, "Ida"));
        Assert.Null(await hiring.SubmitScorecardAsync(interview.Id, _interviewer, 2, Recommendation.No, null, "changed my mind", "Ida"));

        var card = await db.Scorecards.SingleAsync(); // resubmitting replaces, not duplicates
        Assert.Equal(2, card.Rating);
        Assert.Equal(InterviewStatus.Completed, (await db.Interviews.SingleAsync()).Status);
    }

    [Fact]
    public async Task Offer_status_follows_the_allowed_transitions()
    {
        await using var db = Db();
        var hiring = Service(db);
        var (app, _) = await hiring.ApplyAsync(_job, Person("f@x.com"), null, "test", true);
        Assert.Null(await hiring.SaveOfferAsync(app!.Id, new JobOffer { GrossSalary = 100_000, JoiningDate = DateOnly.FromDateTime(DateTime.Today.AddDays(10)) }, "t"));
        var offer = await db.JobOffers.SingleAsync();

        Assert.NotNull(await hiring.SetOfferStatusAsync(offer.Id, OfferStatus.Accepted, null, "t"));   // can't accept a draft
        Assert.Null(await hiring.SetOfferStatusAsync(offer.Id, OfferStatus.Sent, null, "t"));
        Assert.Equal(ApplicationStage.Offer, (await db.JobApplications.SingleAsync()).Stage);
        Assert.Contains("declined", await hiring.SetOfferStatusAsync(offer.Id, OfferStatus.Declined, null, "t"));
        Assert.Contains("live offer", await hiring.SaveOfferAsync(app.Id, new JobOffer { GrossSalary = 1, JoiningDate = DateOnly.FromDateTime(DateTime.Today.AddDays(10)) }, "t"));
        Assert.Null(await hiring.SetOfferStatusAsync(offer.Id, OfferStatus.Accepted, null, "t"));
    }

    [Fact]
    public async Task Jobs_open_only_with_approval_and_leave_the_careers_page_when_they_stop_being_open()
    {
        await using var db = Db();
        var hiring = Service(db);
        var draft = new JobOpening { Reference = "JOB-0009", Title = "Analyst", Description = "x" };
        db.JobOpenings.Add(draft);
        await db.SaveChangesAsync();

        Assert.Contains("Only HR", await hiring.SetJobStatusAsync(draft.Id, JobStatus.Open, canApprove: false, "recruiter"));
        Assert.Contains("Open the job", await hiring.SetPublishedAsync(draft.Id, true));
        Assert.Null(await hiring.SetJobStatusAsync(draft.Id, JobStatus.Open, canApprove: true, "hr"));
        Assert.Null(await hiring.SetPublishedAsync(draft.Id, true));
        Assert.Null(await hiring.SetJobStatusAsync(draft.Id, JobStatus.OnHold, canApprove: true, "hr"));
        Assert.False((await db.JobOpenings.SingleAsync(j => j.Id == draft.Id)).IsPublished);
    }

    public void Dispose()
    {
        _connection.Dispose();
        if (Directory.Exists(_storageRoot)) Directory.Delete(_storageRoot, true);
    }

    private sealed class TestEnv : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Hrms.Tests";
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
