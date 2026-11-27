using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Performance;

/// <summary>
/// A ready-made set of competencies, KPIs and forms a company can load and then edit, so it isn't
/// starting from a blank page. The KPIs lean towards insurance (underwriting, claims, sales) plus the
/// usual support functions. Loading twice adds nothing twice: anything with the same name is skipped.
/// </summary>
public static class StarterLibrary
{
    private record C(string Name, CompetencyCategory Category, string Description, string Indicators);

    private static readonly C[] Competencies =
    [
        new("Integrity & ethics", CompetencyCategory.Core, "Acts honestly and fairly, and follows the company's rules and the regulator's.",
            "Is honest in what they say and record\nKeeps confidential information confidential\nOwns up to mistakes rather than hiding them\nFollows policies and compliance requirements even under pressure"),
        new("Customer focus", CompetencyCategory.Core, "Understands what customers (external and internal) need and delivers it.",
            "Responds to customers promptly and courteously\nKeeps customers informed without being chased\nResolves complaints at the first contact where possible\nConsiders the effect of decisions on customers"),
        new("Teamwork & collaboration", CompetencyCategory.Core, "Works well with others to reach shared goals.",
            "Shares information and resources willingly\nHelps colleagues during peak workload\nRespects different views and resolves disagreements constructively\nPuts team results ahead of personal credit"),
        new("Communication", CompetencyCategory.Core, "Gets the message across clearly, in writing and in person.",
            "Writes clear, accurate emails and reports\nListens before responding\nAdapts the message to the audience\nRaises issues early with the right people"),
        new("Accountability & ownership", CompetencyCategory.Core, "Takes responsibility for results and follows through.",
            "Meets commitments and deadlines\nFollows tasks through to completion without reminders\nTakes responsibility for outcomes, good or bad\nManages own time and priorities well"),
        new("Quality & attention to detail", CompetencyCategory.Core, "Produces accurate, complete work.",
            "Checks own work before passing it on\nWork rarely needs correction\nKeeps records complete and up to date\nSpots errors and inconsistencies"),
        new("Initiative & problem solving", CompetencyCategory.Core, "Sees what needs doing and finds practical solutions.",
            "Acts without waiting to be told\nIdentifies the root cause, not just the symptom\nSuggests improvements to how work is done\nWeighs options before deciding"),
        new("Adaptability & learning", CompetencyCategory.Core, "Copes with change and keeps developing.",
            "Accepts new systems and ways of working positively\nLearns new skills quickly\nSeeks and acts on feedback\nStays effective under pressure"),
        new("Leading & developing people", CompetencyCategory.Leadership, "Gets the best from the team and grows its capability.",
            "Sets clear expectations and goals for each person\nGives regular, specific feedback\nCoaches and develops team members\nDeals with performance issues promptly and fairly"),
        new("Planning & decision making", CompetencyCategory.Leadership, "Plans ahead and makes sound, timely decisions.",
            "Turns company goals into team plans\nAllocates people and budget sensibly\nMakes decisions on time with the information available\nAnticipates risks and has contingencies"),
    ];

    private record K(string Name, KpiUnit Unit, KpiDirection Direction, decimal? Target, ScorecardPerspective Perspective, string? Department, string Formula);

    private const KpiDirection Up = KpiDirection.HigherIsBetter, Down = KpiDirection.LowerIsBetter;
    private const ScorecardPerspective Fin = ScorecardPerspective.Financial, Cust = ScorecardPerspective.Customer,
        Proc = ScorecardPerspective.InternalProcess, People = ScorecardPerspective.PeopleAndLearning;

    /// <summary>Department hints are matched against the company's department names, so "Claims" finds "Claims Department".</summary>
    private static readonly K[] Kpis =
    [
        new("Underwriting turnaround time", KpiUnit.Days, Down, 2, Proc, "Underwriting", "Average working days from a complete proposal to the policy being issued"),
        new("Policies issued within SLA", KpiUnit.Percent, Up, 95, Cust, "Underwriting", "Policies issued within the service-level time ÷ policies issued × 100"),
        new("Underwriting loss ratio", KpiUnit.Percent, Down, 60, Fin, "Underwriting", "Claims incurred ÷ net earned premium on the portfolio underwritten × 100"),
        new("Gross written premium", KpiUnit.Amount, Up, null, Fin, "Underwriting", "Total gross premium written in the period"),
        new("Renewal retention rate", KpiUnit.Percent, Up, 85, Cust, "Underwriting", "Policies renewed ÷ policies due for renewal × 100"),
        new("Documentation errors per 100 policies", KpiUnit.Number, Down, 2, Proc, "Underwriting", "Policies needing correction or endorsement for an error, per 100 issued"),
        new("Average claim settlement time", KpiUnit.Days, Down, 15, Cust, "Claim", "Average days from complete documents to payment"),
        new("Claims settled within SLA", KpiUnit.Percent, Up, 90, Cust, "Claim", "Claims settled within the service-level time ÷ claims settled × 100"),
        new("Claim files closed", KpiUnit.Number, Up, null, Proc, "Claim", "Claim files settled or repudiated and closed in the period"),
        new("Claims reopened", KpiUnit.Percent, Down, 3, Proc, "Claim", "Closed claims reopened ÷ claims closed × 100"),
        new("Surveys reviewed within 48 hours", KpiUnit.Percent, Up, 95, Proc, "Claim", "Survey reports reviewed within 48 hours of receipt ÷ reports received × 100"),
        new("Customer complaints on claims", KpiUnit.Number, Down, 2, Cust, "Claim", "Written complaints received about claims handling"),
        new("New business premium", KpiUnit.Amount, Up, null, Fin, "Sales|Marketing|Business", "Premium from new clients and new policies in the period"),
        new("New clients acquired", KpiUnit.Number, Up, null, Cust, "Sales|Marketing|Business", "New corporate or retail clients who bought a policy"),
        new("Premium collection ratio", KpiUnit.Percent, Up, 90, Fin, "Sales|Marketing|Business|Finance|Account", "Premium collected ÷ premium due × 100"),
        new("Sales target achievement", KpiUnit.Percent, Up, 100, Fin, "Sales|Marketing|Business", "Premium written ÷ sales target × 100"),
        new("Client visits and meetings", KpiUnit.Number, Up, null, Cust, "Sales|Marketing|Business", "Logged visits and meetings with clients and prospects"),
        new("Month-end close", KpiUnit.Days, Down, 5, Proc, "Finance|Account", "Working days after month end until the books are closed"),
        new("Premium outstanding over 90 days", KpiUnit.Percent, Down, 10, Fin, "Finance|Account", "Premium receivable older than 90 days ÷ total receivable × 100"),
        new("Statutory returns filed on time", KpiUnit.Percent, Up, 100, Proc, "Finance|Account", "Tax and regulatory returns filed by the due date ÷ returns due × 100"),
        new("Audit observations", KpiUnit.Number, Down, 3, Proc, "Finance|Account", "Significant internal or external audit findings"),
        new("Time to fill vacancies", KpiUnit.Days, Down, 45, Proc, "HR|Human", "Average days from a vacancy being approved to an offer accepted"),
        new("Training hours per employee", KpiUnit.Hours, Up, 16, People, "HR|Human", "Training hours delivered ÷ headcount"),
        new("Employee turnover", KpiUnit.Percent, Down, 10, People, "HR|Human", "Leavers ÷ average headcount × 100"),
        new("Payroll processed on time", KpiUnit.Percent, Up, 100, Proc, "HR|Human|Finance|Account", "Months paid on the agreed date ÷ months × 100"),
        new("Admin requests resolved within SLA", KpiUnit.Percent, Up, 90, Cust, "Admin", "Requests closed within the agreed time ÷ requests × 100"),
        new("System uptime", KpiUnit.Percent, Up, 99.5m, Proc, "IT|Information", "Hours core systems were available ÷ scheduled hours × 100"),
        new("IT tickets resolved within SLA", KpiUnit.Percent, Up, 90, Cust, "IT|Information", "Tickets resolved within the agreed time ÷ tickets × 100"),
        new("Backups verified", KpiUnit.Percent, Up, 100, Proc, "IT|Information", "Scheduled backups test-restored successfully ÷ backups scheduled × 100"),
        new("Attendance and punctuality", KpiUnit.Percent, Up, 95, People, null, "Days present on time ÷ working days × 100"),
        new("Customer satisfaction score", KpiUnit.Score, Up, 4.2m, Cust, null, "Average rating out of 5 from customer surveys"),
        new("Training courses completed", KpiUnit.Number, Up, 2, People, null, "Courses or certifications completed in the period"),
    ];

    public record Result(int Competencies, int Kpis, int Templates);

    public static async Task<Result> LoadAsync(HrmsDbContext db, CancellationToken ct = default)
    {
        var haveCompetencies = (await db.Competencies.Select(c => c.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newCompetencies = Competencies.Where(c => !haveCompetencies.Contains(c.Name))
            .Select(c => new Competency { Name = c.Name, Category = c.Category, Description = c.Description, Indicators = c.Indicators }).ToList();
        db.Competencies.AddRange(newCompetencies);

        var departments = await db.Departments.Select(d => new { d.Id, d.Name }).ToListAsync(ct);
        int? DepartmentFor(string? hint) => hint is null ? null : departments
            .FirstOrDefault(d => hint.Split('|').Any(h => d.Name.Contains(h, StringComparison.OrdinalIgnoreCase)))?.Id;
        var haveKpis = (await db.Kpis.Select(k => k.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newKpis = Kpis.Where(k => !haveKpis.Contains(k.Name)).Select(k => new Kpi
        {
            Name = k.Name, Unit = k.Unit, Direction = k.Direction, DefaultTarget = k.Target, Perspective = k.Perspective,
            Formula = k.Formula, DepartmentId = DepartmentFor(k.Department)
        }).ToList();
        db.Kpis.AddRange(newKpis);
        await db.SaveChangesAsync(ct);

        var all = await db.Competencies.Where(c => c.IsActive).ToListAsync(ct);
        var core = all.Where(c => c.Category == CompetencyCategory.Core && Competencies.Any(s => s.Name == c.Name)).ToList();
        var leadership = all.Where(c => c.Category == CompetencyCategory.Leadership && Competencies.Any(s => s.Name == c.Name)).ToList();
        var haveTemplates = (await db.AppraisalTemplates.Select(t => t.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var templates = new List<AppraisalTemplate>();
        if (!haveTemplates.Contains("Staff"))
            templates.Add(new AppraisalTemplate
            {
                Name = "Staff", GoalsWeight = 70, SelfReview = true,
                Description = "For officers and staff: 70% goals and KPIs, 30% core competencies. Self-review, then the line manager.",
                Competencies = core.Select(c => new AppraisalTemplateCompetency { CompetencyId = c.Id, Weight = 1 }).ToList()
            });
        if (!haveTemplates.Contains("Managers"))
            templates.Add(new AppraisalTemplate
            {
                Name = "Managers", GoalsWeight = 60, SelfReview = true, SecondLevelReview = true,
                Description = "For managers and heads of department: 60% goals and KPIs, 40% competencies with leadership weighted double. Self-review, line manager, then the next level up.",
                Competencies = core.Select(c => new AppraisalTemplateCompetency { CompetencyId = c.Id, Weight = 1 })
                    .Concat(leadership.Select(c => new AppraisalTemplateCompetency { CompetencyId = c.Id, Weight = 2 })).ToList()
            });
        if (!haveTemplates.Contains("Probation review"))
            templates.Add(new AppraisalTemplate
            {
                Name = "Probation review", GoalsWeight = 50, SelfReview = false,
                Description = "End-of-probation review by the line manager: 50% goals, 50% core competencies, with a confirm / extend recommendation.",
                Competencies = core.Select(c => new AppraisalTemplateCompetency { CompetencyId = c.Id, Weight = 1 }).ToList()
            });
        db.AppraisalTemplates.AddRange(templates);
        await db.SaveChangesAsync(ct);
        return new Result(newCompetencies.Count, newKpis.Count, templates.Count);
    }
}
