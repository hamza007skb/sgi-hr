using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Models;
using Hrms.Web.Services.Audit;
using Hrms.Web.Services.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// Who changed what, and when. Company administrators only: the trail includes salary changes,
/// which HR managers are deliberately not shown elsewhere.
/// </summary>
[Permission(Permissions.AuditView)]
[Route("setup/audit/{action=Index}")]
public class AuditController(HrmsDbContext db) : AppController
{
    private const int PageSize = 60;

    public Task<IActionResult> Index([FromQuery] AuditQuery filter) => RenderAsync(this, db, filter, CompanyId, platform: false);

    /// <summary>Shared with the platform screen, which passes no company and may filter by one.</summary>
    public static async Task<IActionResult> RenderAsync(Controller controller, HrmsDbContext db, AuditQuery q, int? companyId, bool platform)
    {
        var company = companyId is { } id ? await db.Companies.AsNoTracking().FirstAsync(c => c.Id == id) : null;
        var clock = company is null ? null : new CompanyClock(company);
        DateTime ToLocal(DateTime utc) => clock?.ToLocal(utc) ?? utc;
        DateTime ToUtc(DateOnly d) => clock?.ToUtc(d.ToDateTime(TimeOnly.MinValue)) ?? d.ToDateTime(TimeOnly.MinValue);

        // Not tenant-filtered: scope by company by hand, always.
        var scope = db.AuditEntries.AsNoTracking();
        if (!platform) scope = scope.Where(a => a.CompanyId == companyId);
        else if (q.CompanyId == 0) scope = scope.Where(a => a.CompanyId == null);
        else if (q.CompanyId is { } chosen) scope = scope.Where(a => a.CompanyId == chosen);

        var rows = scope;
        if (q.From is { } from) { var f = ToUtc(from); rows = rows.Where(a => a.AtUtc >= f); }
        if (q.To is { } to) { var t = ToUtc(to.AddDays(1)); rows = rows.Where(a => a.AtUtc < t); }
        if (AuditDisplay.Kinds.FirstOrDefault(k => k.Key == q.Kind).Actions is { } actions) rows = rows.Where(a => actions.Contains(a.Action));
        if (!string.IsNullOrWhiteSpace(q.Area)) rows = rows.Where(a => a.EntityType == q.Area);
        if (!string.IsNullOrWhiteSpace(q.Area) && !string.IsNullOrWhiteSpace(q.Record)) rows = rows.Where(a => a.EntityId == q.Record);
        if (q.EmployeeId is { } emp) rows = rows.Where(a => a.EmployeeId == emp);
        rows = q.Who switch
        {
            null or "" => rows,
            "support" => rows.Where(a => a.ActorIsSupport),
            "system" => rows.Where(a => a.UserId == null),
            var userId => rows.Where(a => a.UserId == userId)
        };
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            rows = rows.Where(a => a.Label!.Contains(s) || a.ActorName.Contains(s) || a.Changes!.Contains(s));
        }
        if (q.Before is { } before) rows = rows.Where(a => a.Id < before);

        var page = await rows.OrderByDescending(a => a.Id).Take(PageSize + 1).ToListAsync();
        var more = page.Count > PageSize;
        if (more) page.RemoveAt(page.Count - 1);

        // Names for the ids the changes point at, and for the employees the lines are about.
        var parsed = page.ToDictionary(a => a.Id, a => AuditTrail.ReadChanges(a.Changes));
        var wanted = parsed.Values.SelectMany(c => c).Where(c => c.Ref is not null)
            .SelectMany(c => new[] { (c.Ref!, c.Old), (c.Ref!, c.New) }).Where(r => r.Item2 is not null).Select(r => (r.Item1, r.Item2!))
            .Concat(page.Where(a => a.EmployeeId is not null).Select(a => (nameof(Employee), a.EmployeeId!.Value.ToString())))
            .Concat(page.Where(a => a.Label is null && a.EntityType is not null && a.EntityId is not null).Select(a => (a.EntityType!, a.EntityId!)));
        if (q.EmployeeId is { } wantedEmployee) wanted = wanted.Append((nameof(Employee), wantedEmployee.ToString()));
        if (!string.IsNullOrWhiteSpace(q.Area) && !string.IsNullOrWhiteSpace(q.Record)) wanted = wanted.Append((q.Area, q.Record));
        var names = await ResolveAsync(db, wanted.ToList(), companyId);
        string? Name(string type, string? value) => value is null ? null : names.GetValueOrDefault((type, value));

        var companyNames = platform
            ? await db.Companies.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name)
            : [];

        var groups = new List<AuditGroup>();
        foreach (var a in page)
        {
            var subject = a.Label ?? (a.EntityType is null ? null : Name(a.EntityType, a.EntityId));
            if (a.EmployeeId is { } e && a.EntityType is not (nameof(Employee) or null) && Name(nameof(Employee), e.ToString()) is { } who && subject?.Contains(who) != true)
                subject = subject is null ? who : $"{subject} · {who}";
            var line = new AuditLine
            {
                Entry = a,
                Subject = subject,
                CanFilterRecord = a.EntityType is not null && a.EntityId is not null && a.Action is AuditAction.Created or AuditAction.Updated or AuditAction.Deleted,
                Changes = parsed[a.Id].Select(c => (AuditDisplay.FieldName(c),
                    c.Ref is null ? c.Old : Name(c.Ref, c.Old) ?? (c.Old is null ? null : $"#{c.Old}"),
                    c.Ref is null ? c.New : Name(c.Ref, c.New) ?? (c.New is null ? null : $"#{c.New}"))).ToList()
            };
            var last = groups.LastOrDefault();
            if (last is not null && a.RequestId is not null && last.Head.RequestId == a.RequestId && last.Head.UserId == a.UserId)
                last.Lines.Add(line);
            else
                groups.Add(new AuditGroup
                {
                    Head = a,
                    Local = ToLocal(a.AtUtc),
                    CompanyName = a.CompanyId is { } cid ? companyNames.GetValueOrDefault(cid) : platform ? "No company" : null,
                    Lines = [line]
                });
        }

        var people = new List<SelectListItem>();
        if (!platform)
        {
            people.AddRange((await db.Users.AsNoTracking().Where(u => u.CompanyId == companyId).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync())
                .Select(u => new SelectListItem(u.FullName, u.Id, u.Id == q.Who)));
        }
        people.Add(new SelectListItem("Platform support", "support", q.Who == "support"));
        people.Add(new SelectListItem("System and anonymous", "system", q.Who == "system"));

        var areas = (await scope.Where(a => a.EntityType != null).Select(a => a.EntityType!).Distinct().ToListAsync())
            .Select(t => new SelectListItem(AuditDisplay.TypeName(t), t, t == q.Area)).OrderBy(i => i.Text).ToList();

        var companies = platform
            ? companyNames.OrderBy(c => c.Value).Select(c => new SelectListItem(c.Value, c.Key.ToString(), c.Key == q.CompanyId))
                .Prepend(new SelectListItem("No company (platform)", "0", q.CompanyId == 0)).ToList()
            : [];

        var vm = new AuditPageViewModel
        {
            Query = q,
            Platform = platform,
            Groups = groups,
            OlderThan = more ? page[^1].Id : null,
            ZoneLabel = company is null ? "UTC" : company.TimeZoneId,
            People = people,
            Areas = areas,
            Companies = companies,
            EmployeeName = q.EmployeeId is { } eid ? Name(nameof(Employee), eid.ToString()) ?? $"Employee #{eid}" : null,
            RecordName = !string.IsNullOrWhiteSpace(q.Area) && !string.IsNullOrWhiteSpace(q.Record)
                ? $"{AuditDisplay.TypeName(q.Area)}: {Name(q.Area, q.Record) ?? page.FirstOrDefault(a => a.Label is not null)?.Label ?? "#" + q.Record}" : null
        };
        return controller.View("~/Views/Audit/Index.cshtml", vm);
    }

    /// <summary>
    /// Current names for (entity type, id) pairs. Records deleted since show their id; the line's
    /// own label still says what they were called at the time.
    /// </summary>
    private static async Task<Dictionary<(string Type, string Id), string>> ResolveAsync(HrmsDbContext db, List<(string Type, string Id)> refs, int? companyId)
    {
        var result = new Dictionary<(string, string), string>();
        foreach (var group in refs.Distinct().GroupBy(r => r.Type))
        {
            var ids = group.Select(r => int.TryParse(r.Id, out var i) ? i : (int?)null).OfType<int>().Distinct().ToList();
            switch (group.Key)
            {
                case nameof(ApplicationUser):
                    var userIds = group.Select(r => r.Id).ToList();
                    foreach (var u in await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id) && (companyId == null || u.CompanyId == companyId)).ToListAsync())
                        result[(group.Key, u.Id)] = u.FullName;
                    continue;
                case nameof(Company):
                    foreach (var c in await db.Companies.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync())
                        result[(group.Key, c.Id.ToString())] = c.Name;
                    continue;
                case nameof(JobApplication):
                    await Load(db.JobApplications.Include(a => a.Candidate).Include(a => a.JobOpening));
                    continue;
                case nameof(Employee): await Load(db.Employees); continue;
                case nameof(Branch): await Load(db.Branches); continue;
                case nameof(Department): await Load(db.Departments); continue;
                case nameof(Designation): await Load(db.Designations); continue;
                case nameof(Grade): await Load(db.Grades); continue;
                case nameof(Shift): await Load(db.Shifts); continue;
                case nameof(Holiday): await Load(db.Holidays); continue;
                case nameof(LeaveType): await Load(db.LeaveTypes); continue;
                case nameof(LeaveRequest): await Load(db.LeaveRequests); continue;
                case nameof(AttendanceRegularization): await Load(db.AttendanceRegularizations); continue;
                case nameof(BiometricDevice): await Load(db.BiometricDevices); continue;
                case nameof(PayComponent): await Load(db.PayComponents); continue;
                case nameof(TaxTable): await Load(db.TaxTables); continue;
                case nameof(EmployeeSalary): await Load(db.EmployeeSalaries); continue;
                case nameof(Loan): await Load(db.Loans); continue;
                case nameof(PayrollRun): await Load(db.PayrollRuns); continue;
                case nameof(JobOpening): await Load(db.JobOpenings); continue;
                case nameof(Candidate): await Load(db.Candidates); continue;
                case nameof(Interview): await Load(db.Interviews); continue;
            }

            async Task Load<T>(IQueryable<T> set) where T : TenantEntity
            {
                if (ids.Count == 0) return;
                foreach (var e in await set.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.Id) && (companyId == null || e.CompanyId == companyId)).ToListAsync())
                    if (AuditTrail.LabelOf(e) is { } label) result[(typeof(T).Name, e.Id.ToString())] = label;
            }
        }
        return result;
    }
}
