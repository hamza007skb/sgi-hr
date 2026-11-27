using System.Security.Claims;
using Hrms.Core.Common;
using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Performance;
using Hrms.Web.Data;
using Hrms.Web.Services.Access;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Performance;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Tests;

public class AppraisalScoringTests
{
    private static readonly List<RatingLevel> Scale = AppraisalScoring.DefaultScale();

    [Theory]
    [InlineData(KpiDirection.HigherIsBetter, 100, 110, 110)]
    [InlineData(KpiDirection.HigherIsBetter, 100, 80, 80)]
    [InlineData(KpiDirection.HigherIsBetter, 100, 400, 150)] // capped
    [InlineData(KpiDirection.LowerIsBetter, 15, 12, 125)]    // 12 days against a 15-day target
    [InlineData(KpiDirection.LowerIsBetter, 15, 30, 50)]
    [InlineData(KpiDirection.LowerIsBetter, 3, 0, 150)]      // nothing at all: as good as it gets
    public void Achievement_follows_the_direction_and_is_capped(KpiDirection direction, double target, double actual, double expected) =>
        Assert.Equal((decimal)expected, AppraisalScoring.Achievement(direction, (decimal)target, (decimal)actual));

    [Fact]
    public void Achievement_needs_a_target_and_an_actual()
    {
        Assert.Null(AppraisalScoring.Achievement(KpiDirection.HigherIsBetter, null, 5));
        Assert.Null(AppraisalScoring.Achievement(KpiDirection.HigherIsBetter, 10, null));
        Assert.Null(AppraisalScoring.Achievement(KpiDirection.HigherIsBetter, 0, 5));
    }

    [Theory]
    [InlineData(120, 5)]
    [InlineData(110, 5)]
    [InlineData(100, 4)]
    [InlineData(95, 3)]
    [InlineData(80, 2)]
    [InlineData(40, 1)]
    public void Achievement_suggests_a_rating_from_the_scale(double achievement, int rating) =>
        Assert.Equal(rating, AppraisalScoring.SuggestedRating((decimal)achievement, Scale));

    [Theory]
    [InlineData(4.5, 5)]
    [InlineData(4.49, 4)]
    [InlineData(2.5, 3)]
    [InlineData(1.2, 1)]
    public void Scores_become_ratings_at_each_levels_threshold(double score, int rating) =>
        Assert.Equal(rating, AppraisalScoring.RatingFor((decimal)score, Scale));

    [Fact]
    public void Goals_and_competencies_combine_by_the_forms_split()
    {
        var goals = AppraisalScoring.WeightedAverage([(5, 60), (3, 40)]);
        Assert.Equal(4.2m, goals);
        Assert.Equal(4.14m, AppraisalScoring.Overall(goals, 4m, 70));
        // A part with nothing rated hands its share to the other.
        Assert.Equal(4.2m, AppraisalScoring.Overall(goals, null, 70));
        Assert.Equal(4m, AppraisalScoring.Overall(null, 4m, 70));
        // Unrated lines and zero weights don't count.
        Assert.Equal(3m, AppraisalScoring.WeightedAverage([(3, 50), (null, 50), (5, 0)]));
    }
}

/// <summary>One appraisal from launch to the salary increment, and the checks along the way.</summary>
public sealed class PerformanceWorkflowTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<HrmsDbContext> _options;
    private readonly int _company, _boss, _manager, _staff, _template;

    public PerformanceWorkflowTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            platform.Database.EnsureCreated();
            var c = new Company { Name = "A", Code = "a" };
            platform.Companies.Add(c);
            platform.SaveChanges();
            _company = c.Id;
        }
        using var db = Db();
        var boss = new Employee { EmployeeCode = "E1", FirstName = "Bina", DateOfJoining = new DateOnly(2015, 1, 1) };
        db.Employees.Add(boss);
        db.SaveChanges();
        var manager = new Employee { EmployeeCode = "E2", FirstName = "Mona", DateOfJoining = new DateOnly(2018, 1, 1), ReportsToId = boss.Id };
        db.Employees.Add(manager);
        db.SaveChanges();
        var staff = new Employee { EmployeeCode = "E3", FirstName = "Sami", DateOfJoining = new DateOnly(2022, 1, 1), ReportsToId = manager.Id };
        db.Employees.Add(staff);
        var teamwork = new Competency { Name = "Teamwork" };
        db.Competencies.Add(teamwork);
        db.SaveChanges();
        var template = new AppraisalTemplate { Name = "Staff", GoalsWeight = 70, SelfReview = true, SecondLevelReview = true,
            Competencies = [new AppraisalTemplateCompetency { CompetencyId = teamwork.Id, Weight = 1 }] };
        db.AppraisalTemplates.Add(template);
        db.EmployeeSalaries.Add(new EmployeeSalary { EmployeeId = staff.Id, EffectiveFrom = new DateOnly(2022, 1, 1), GrossSalary = 100_000 });
        db.SaveChanges();
        (_boss, _manager, _staff, _template) = (boss.Id, manager.Id, staff.Id, template.Id);
    }

    private HrmsDbContext Db() => new(_options, new FixedTenantContext(_company));

    private static PerformanceService Service(HrmsDbContext db) =>
        new(db, TimeProvider.System, new SalaryService(db), new AccessService(db, new HttpContextAccessor()));

    private async Task<AppraisalCycle> LaunchedCycleAsync(HrmsDbContext db, PerformanceService p)
    {
        var cycle = new AppraisalCycle { Name = "Annual 2026", PeriodStart = new DateOnly(2026, 1, 1), PeriodEnd = new DateOnly(2026, 12, 31), AppraisalTemplateId = _template };
        db.AppraisalCycles.Add(cycle);
        await db.SaveChangesAsync();
        Assert.Equal(1, await p.AddParticipantsAsync(cycle, [_staff]));
        Assert.Null(await p.LaunchAsync(cycle, "HR"));
        return cycle;
    }

    private static EmployeeGoal Goal(int employee, int cycle, string title, decimal weight, GoalStatus status, GoalMeasure measure = GoalMeasure.Target) => new()
    {
        EmployeeId = employee, AppraisalCycleId = cycle, Title = title, Weight = weight, Status = status, Measure = measure,
        Target = measure == GoalMeasure.Target ? 100 : null, StartDate = new DateOnly(2026, 1, 1), DueDate = new DateOnly(2026, 12, 31)
    };

    [Fact]
    public async Task An_appraisal_runs_from_goals_to_an_applied_increment()
    {
        await using var db = Db();
        var p = Service(db);
        await p.ScaleAsync();
        var cycle = await LaunchedCycleAsync(db, p);
        var a = await db.Appraisals.SingleAsync();
        Assert.Equal((AppraisalStage.GoalSetting, _manager, _boss), (a.Stage, a.ReviewerId, a.SecondReviewerId));

        // Goals: a proposed goal blocks the start; then the weights must add up to 100.
        var sales = Goal(_staff, cycle.Id, "Premium", 60, GoalStatus.Proposed);
        var project = Goal(_staff, cycle.Id, "New claims portal", 30, GoalStatus.Active, GoalMeasure.Milestone);
        db.EmployeeGoals.AddRange(sales, project);
        await db.SaveChangesAsync();
        Assert.Contains("waiting to be agreed", await p.StartReviewAsync(a));
        Assert.Equal(1, await p.ApproveGoalsAsync(_staff, null, "Mona"));
        Assert.Contains("add up to 90%", await p.StartReviewAsync(a));
        project.Weight = 40;
        await db.SaveChangesAsync();
        Assert.Null(await p.StartReviewAsync(a));
        a = (await p.LoadAsync(a.Id))!;
        Assert.Equal(AppraisalStage.SelfReview, a.Stage);
        Assert.Equal(3, a.Items.Count);

        // Self-review: every line rated before it can go.
        var ids = a.Items.OrderBy(i => i.SortOrder).Select(i => i.Id).ToList();
        Assert.Contains("Rate every line", await p.SaveSelfAsync(a, [new(ids[0], 4, null, 105)], new("Grew premium", null, null), submit: true));
        Assert.Null(await p.SaveSelfAsync(a, [new(ids[0], 4, null, 105), new(ids[1], 4, null, null), new(ids[2], 4, null, null)], new("Grew premium", null, "Excel"), submit: true));
        Assert.Equal((AppraisalStage.ManagerReview, 4m), (a.Stage, a.SelfScore));

        // Manager: 5 and 3 on goals (60/40) = 4.2, 4 on competencies; 70/30 = 4.14, "Exceeds expectations".
        List<ItemInput> ratings = [new(ids[0], 5, "Beat target", 110), new(ids[1], 3, null, null), new(ids[2], 4, null, null)];
        var review = new ManagerReviewInput("Clients", "Delegation", null, "A strong year", null, null, true, false, null);
        Assert.Contains("potential", await p.SaveManagerAsync(a, ratings, review, submit: true, "Mona"));
        Assert.Null(await p.SaveManagerAsync(a, ratings, review with { Potential = Potential.High }, submit: true, "Mona"));
        Assert.Equal((4.2m, 4m, 4.14m, 4), (a.GoalsScore!.Value, a.CompetenciesScore!.Value, a.ManagerScore!.Value, a.ManagerRating!.Value));
        Assert.Equal((AppraisalStage.SecondReview, 9m), (a.Stage, a.IncrementPercent!.Value)); // the scale's suggestion for a 4
        Assert.Equal(110m, sales.Actual); // the confirmed actual is the goal's latest result

        Assert.Null(await p.SecondReviewAsync(a, null, agree: true, "Bina"));
        Assert.Equal(AppraisalStage.HrReview, a.Stage);

        // Calibration: a changed rating needs a reason, which is kept.
        Assert.Contains("reason", await p.CalibrateAsync(a, 5, 12, null, null, "HR"));
        Assert.Null(await p.CalibrateAsync(a, 5, 12, "Top performer across branches", null, "HR"));
        Assert.Equal(1, await p.ReleaseAsync(cycle, null));
        Assert.Equal((AppraisalStage.Released, CycleStatus.Released), (a.Stage, cycle.Status));

        Assert.Contains("disagree", await p.AcknowledgeAsync(a, agrees: false, null));
        Assert.Null(await p.AcknowledgeAsync(a, agrees: true, null));
        Assert.Equal(AppraisalStage.Acknowledged, a.Stage);

        // The increment becomes a dated salary revision, once.
        var (applied, skipped) = await p.ApplyIncrementsAsync(cycle, new DateOnly(2027, 1, 1), "HR");
        Assert.Equal(1, applied);
        Assert.Empty(skipped);
        var salary = await db.EmployeeSalaries.Where(s => s.EmployeeId == _staff).OrderByDescending(s => s.EffectiveFrom).FirstAsync();
        Assert.Equal((new DateOnly(2027, 1, 1), 112_000m), (salary.EffectiveFrom, salary.GrossSalary));
        Assert.Equal(0, (await p.ApplyIncrementsAsync(cycle, new DateOnly(2027, 1, 1), "HR")).Applied);
    }

    [Fact]
    public async Task Sending_back_needs_a_reason_and_reopens_the_previous_step()
    {
        await using var db = Db();
        var p = Service(db);
        var cycle = await LaunchedCycleAsync(db, p);
        db.EmployeeGoals.Add(Goal(_staff, cycle.Id, "Premium", 100, GoalStatus.Active));
        await db.SaveChangesAsync();
        var a = (await p.LoadAsync((await db.Appraisals.SingleAsync()).Id))!;
        Assert.Null(await p.StartReviewAsync(a));
        a = (await p.LoadAsync(a.Id))!;
        Assert.Null(await p.SaveSelfAsync(a, a.Items.Select(i => new ItemInput(i.Id, 3, null, null)).ToList(), new("Done", null, null), submit: true));

        Assert.Contains("why", await p.ReturnAsync(a, " ", "Mona"));
        Assert.Null(await p.ReturnAsync(a, "Add your actuals", "Mona"));
        Assert.Equal((AppraisalStage.SelfReview, (DateTime?)null), (a.Stage, a.SelfSubmittedAtUtc));
        Assert.Contains("Add your actuals", a.ReturnNote);
        // The employee's ratings are kept for them to adjust.
        Assert.All(a.Items, i => Assert.Equal(3, i.SelfRating));
    }

    [Fact]
    public async Task Only_people_not_yet_in_the_cycle_are_added_and_separated_staff_never()
    {
        await using var db = Db();
        var p = Service(db);
        var cycle = new AppraisalCycle { Name = "Mid-year", PeriodStart = new DateOnly(2026, 1, 1), PeriodEnd = new DateOnly(2026, 6, 30), AppraisalTemplateId = _template };
        db.AppraisalCycles.Add(cycle);
        var gone = new Employee { EmployeeCode = "E9", FirstName = "Gul", DateOfJoining = new DateOnly(2020, 1, 1), Status = EmployeeStatus.Separated };
        db.Employees.Add(gone);
        await db.SaveChangesAsync();
        Assert.Equal(2, await p.AddParticipantsAsync(cycle, [_staff, _manager, gone.Id]));
        Assert.Equal(0, await p.AddParticipantsAsync(cycle, [_staff, _manager]));
        // The boss has no manager: HR reviews, and there's nobody above for a second level.
        Assert.Equal(1, await p.AddParticipantsAsync(cycle, [_boss]));
        var boss = await db.Appraisals.SingleAsync(a => a.EmployeeId == _boss);
        Assert.Equal((null, null), (boss.ReviewerId, boss.SecondReviewerId));
    }

    [Fact]
    public async Task Another_companys_appraisals_are_invisible()
    {
        int other;
        using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            var c = new Company { Name = "B", Code = "b" };
            platform.Companies.Add(c);
            platform.SaveChanges();
            other = c.Id;
        }
        await using (var db = Db())
        {
            var p = Service(db);
            await LaunchedCycleAsync(db, p);
            await p.ScaleAsync();
        }
        await using var theirs = new HrmsDbContext(_options, new FixedTenantContext(other));
        Assert.Empty(await theirs.Appraisals.ToListAsync());
        Assert.Empty(await theirs.AppraisalCycles.ToListAsync());
        // Their own scale is created for them, not borrowed.
        Assert.Equal(5, (await Service(theirs).ScaleAsync()).Count);
        Assert.Equal(5, await theirs.RatingLevels.CountAsync());
    }

    [Fact]
    public async Task The_starter_library_loads_once()
    {
        await using var db = Db();
        var first = await StarterLibrary.LoadAsync(db);
        var second = await StarterLibrary.LoadAsync(db);
        // "Staff" already exists here, so only Managers and Probation review are added.
        Assert.True(first.Kpis >= 30 && first.Competencies >= 10 && first.Templates == 2);
        Assert.Equal(new StarterLibrary.Result(0, 0, 0), second);
        var managers = await db.AppraisalTemplates.Include(t => t.Competencies).SingleAsync(t => t.Name == "Managers");
        Assert.Equal(60, managers.GoalsWeight);
        Assert.Contains(managers.Competencies, c => c.Weight == 2);
    }

    /// <summary>A signed-in employee with no HR roles: what a plain staff member or line manager has.</summary>
    private ClaimsPrincipal Person(int employeeId) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, $"user-{employeeId}"),
        new Claim(HrmsClaims.CompanyId, _company.ToString()),
        new Claim(HrmsClaims.EmployeeId, employeeId.ToString()),
    ], "test"));

    private EmployeeGoal NewGoal(int cycle = 0) => new()
    {
        Title = "Premium", Measure = GoalMeasure.Target, Target = 100, Weight = 100, StartDate = new DateOnly(2026, 1, 1), DueDate = new DateOnly(2026, 12, 31),
        AppraisalCycleId = cycle == 0 ? null : cycle
    };

    [Fact]
    public async Task Employees_propose_goals_and_only_their_manager_agrees_or_changes_them()
    {
        await using var db = Db();
        var p = Service(db);
        var own = await p.SaveGoalAsync(Person(_staff), 0, _staff, NewGoal(), "Sami");
        Assert.Equal(GoalStatus.Proposed, own.Goal!.Status);
        // The boss is two levels up: not the line manager, and no HR role.
        Assert.True((await p.SaveGoalAsync(Person(_boss), own.Goal.Id, _staff, NewGoal(), "Bina")).Forbidden);
        Assert.True((await p.SaveGoalAsync(Person(_boss), 0, _staff, NewGoal(), "Bina")).Forbidden);

        Assert.Equal(1, await p.ApproveGoalsAsync(_staff, null, "Mona"));
        // Once agreed, the employee can no longer change it; the manager can.
        Assert.True((await p.SaveGoalAsync(Person(_staff), own.Goal.Id, _staff, NewGoal(), "Sami")).Forbidden);
        var higher = NewGoal();
        higher.Target = 120;
        var changed = await p.SaveGoalAsync(Person(_manager), own.Goal.Id, _staff, higher, "Mona");
        Assert.Equal((GoalStatus.Active, 120m), (changed.Goal!.Status, changed.Goal.Target));
        // A goal the manager sets is agreed at once.
        Assert.Equal(GoalStatus.Active, (await p.SaveGoalAsync(Person(_manager), 0, _staff, NewGoal(), "Mona")).Goal!.Status);
        Assert.True(await p.CanCheckInAsync(Person(_staff), own.Goal));
        Assert.False(await p.CanCheckInAsync(Person(_boss), own.Goal));
    }

    [Fact]
    public async Task Private_notes_are_for_the_line_manager_and_feedback_is_for_others()
    {
        await using var db = Db();
        var p = Service(db);
        Assert.Contains("other people", (await p.GiveFeedbackAsync(Person(_staff), _staff, FeedbackKind.Praise, "Me!", "Sami")).Error);
        Assert.True((await p.GiveFeedbackAsync(Person(_staff), _manager, FeedbackKind.PrivateNote, "Hmm", "Sami")).Forbidden);
        Assert.NotNull((await p.GiveFeedbackAsync(Person(_staff), _manager, FeedbackKind.Praise, "Great coaching", "Sami")).Feedback);
        Assert.NotNull((await p.GiveFeedbackAsync(Person(_manager), _staff, FeedbackKind.PrivateNote, "Late twice in March", "Mona")).Feedback);
        Assert.Contains("Write", (await p.GiveFeedbackAsync(Person(_manager), _staff, FeedbackKind.Praise, "  ", "Mona")).Error);
    }

    [Fact]
    public async Task The_app_shows_the_employee_the_managers_part_only_once_released()
    {
        await using var db = Db();
        var p = Service(db);
        var cycle = await LaunchedCycleAsync(db, p);
        db.EmployeeGoals.Add(Goal(_staff, cycle.Id, "Premium", 100, GoalStatus.Active));
        await db.SaveChangesAsync();
        var a = (await p.LoadAsync((await db.Appraisals.SingleAsync()).Id))!;
        Assert.Null(await p.StartReviewAsync(a));
        a = (await p.LoadAsync(a.Id))!;
        Assert.Null(await p.SaveSelfAsync(a, a.Items.Select(i => new ItemInput(i.Id, 3, "ok", null)).ToList(), new("Done", null, null), submit: true));
        Assert.Null(await p.SaveManagerAsync(a, a.Items.Select(i => new ItemInput(i.Id, 4, "good", null)).ToList(),
            new ManagerReviewInput("S", "I", null, "Solid", Potential.High, 7, true, false, null), submit: true, "Mona"));

        async Task<AppraisalDto> AsSeenBy(int employeeId)
        {
            var loaded = (await p.LoadAsync(a.Id))!;
            var user = Person(employeeId);
            var role = await p.RoleAsync(user, loaded);
            return PerformanceDtos.Appraisal(loaded, role, p.WritesManagerReview(role, loaded, user), await p.ManagesGoalsOfAsync(user, loaded.EmployeeId),
                await p.ScaleAsync(), []);
        }

        var employee = await AsSeenBy(_staff);
        Assert.All(employee.Items, i => Assert.Equal((3, (int?)null), (i.SelfRating!.Value, i.ManagerRating)));
        Assert.Null(employee.ManagerComment);
        var manager = await AsSeenBy(_manager);
        Assert.All(manager.Items, i => Assert.Equal(4, i.ManagerRating));
        Assert.Equal((Potential.High, 7m), (manager.Potential!.Value, manager.RecommendedIncrementPercent!.Value));

        // Second level, then HR, then released: now the employee sees the result, but never the recommendations.
        Assert.Null(await p.SecondReviewAsync((await p.LoadAsync(a.Id))!, null, agree: true, "Bina"));
        await p.ReleaseAsync(cycle, null);
        employee = await AsSeenBy(_staff);
        Assert.All(employee.Items, i => Assert.Equal(4, i.ManagerRating));
        Assert.Equal(("Solid", (Potential?)null, (decimal?)null), (employee.ManagerComment, employee.Potential, employee.RecommendedIncrementPercent));
        Assert.True(employee.CanAcknowledge);
        Assert.NotNull(employee.FinalRating);
    }

    public void Dispose() => _connection.Dispose();
}

