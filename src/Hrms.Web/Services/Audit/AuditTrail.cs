using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Hrms.Web.Services.Audit;

/// <summary>
/// Turns the change tracker's pending writes into audit lines. Called from SaveChanges, so every
/// write through the context is covered without each controller remembering to log it.
/// Bulk <c>ExecuteUpdate</c>/<c>ExecuteDelete</c> statements bypass it; keep those to bookkeeping.
/// </summary>
public static class AuditTrail
{
    /// <summary>Rows that are derived from an audited change (the payroll run, the leave decision), or keep their own log.</summary>
    private static readonly HashSet<Type> NotAudited =
    [
        typeof(AuditEntry), typeof(EmailMessage), typeof(AttendanceDay), typeof(Payslip), typeof(PayslipLine),
        typeof(EmployeeEvent), typeof(ApplicationEvent), typeof(LoanRepayment)
    ];

    /// <summary>Bookkeeping that changes by itself: timestamps, counters, last-seen stamps, Identity internals.</summary>
    private static readonly HashSet<string> Ignored =
    [
        nameof(Entity.CreatedAtUtc), nameof(Entity.UpdatedAtUtc), nameof(ITenantOwned.CompanyId),
        "ConcurrencyStamp", "SecurityStamp", "NormalizedEmail", "NormalizedUserName", "AccessFailedCount", "LockoutEnd", "LastLoginUtc",
        "NextEmployeeNumber", "NextJobNumber", "LastSeenUtc", "LastSeenIp", "LastPunchUtc"
    ];

    public const string HiddenValue = "(hidden)";

    internal static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private static bool IsSecret(string property) =>
        property.Contains("Password", StringComparison.OrdinalIgnoreCase) || property.Contains("Secret", StringComparison.OrdinalIgnoreCase);

    public static List<AuditDraft> Collect(HrmsDbContext db, AuditActorInfo actor, DateTime now)
    {
        var drafts = new List<AuditDraft>();
        var roleChanges = new List<EntityEntry>();
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (entry.Entity is IdentityUserRole<string>) { roleChanges.Add(entry); continue; }
            if (!IsAudited(entry.Entity)) continue;
            if (Describe(db, entry, actor, now) is { } draft) drafts.Add(draft);
        }
        if (roleChanges.Count > 0) drafts.AddRange(DescribeRoles(db, roleChanges, actor, now));
        return drafts;
    }

    private static bool IsAudited(object entity) => entity switch
    {
        ApplicationUser => true,
        // Clock-ins are the attendance record itself; only a punch HR typed in is an edit worth tracing.
        AttendancePunch p => p.Source == PunchSource.Manual,
        Entity e => !NotAudited.Contains(e.GetType()),
        _ => false // Identity's roles, claims, logins and tokens
    };

    private static AuditDraft? Describe(HrmsDbContext db, EntityEntry entry, AuditActorInfo actor, DateTime now)
    {
        var action = entry.State switch { EntityState.Added => AuditAction.Created, EntityState.Deleted => AuditAction.Deleted, _ => AuditAction.Updated };
        var draft = new AuditDraft(NewRow(actor, now, action));
        var row = draft.Row;
        row.EntityType = entry.Metadata.ClrType.Name;
        row.Label = Truncate(LabelOf(entry.Entity), 300);

        var key = entry.Property(entry.Metadata.FindPrimaryKey()!.Properties[0].Name);
        if (IsLate(entry, key)) draft.LateId = key;
        else row.EntityId = Format(key.CurrentValue);

        switch (entry.Entity)
        {
            case ITenantOwned owned: row.CompanyId = owned.CompanyId; break;
            case Company when draft.LateId is not null: draft.LateCompanyId = key; break;
            case Company c: row.CompanyId = c.Id; break;
            case ApplicationUser u: row.CompanyId = u.CompanyId; break;
            case EmailSettingsRecord s: row.CompanyId = s.CompanyId; break; // a company's mail server: its own log, whoever is acting as which company
            case PushSettingsRecord p: row.CompanyId = p.CompanyId; break;
            default: row.CompanyId = db.CurrentCompanyId; break;
        }

        var employeeId = entry.Entity switch
        {
            Employee => key,
            _ when entry.Metadata.FindProperty("EmployeeId") is not null => entry.Property("EmployeeId"),
            // A salary line or tax bracket has no employee of its own: use its parent's.
            _ => entry.References.Select(r => r.TargetEntry).FirstOrDefault(t => t?.Metadata.FindProperty("EmployeeId") is not null)?.Property("EmployeeId")
        };
        if (employeeId is not null)
        {
            if (IsLate(entry, employeeId) || (employeeId.EntityEntry != entry && IsLate(employeeId.EntityEntry, employeeId))) draft.LateEmployeeId = employeeId;
            else row.EmployeeId = employeeId.CurrentValue as int?;
        }

        foreach (var p in entry.Properties)
        {
            var m = p.Metadata;
            if (m.IsPrimaryKey() || m.IsShadowProperty() || Ignored.Contains(m.Name)) continue;
            if (entry.State == EntityState.Modified && !p.IsModified) continue;
            var late = entry.State != EntityState.Deleted && IsLate(entry, p) && !(entry.State == EntityState.Added && p.CurrentValue is null);
            var before = entry.State == EntityState.Added ? null : Format(p.OriginalValue, m.Name);
            var after = entry.State == EntityState.Deleted || late ? null : Format(p.CurrentValue, m.Name);
            if (!late && before == after) continue;

            var secret = IsSecret(m.Name);
            var change = new AuditChange
            {
                Field = m.Name,
                Old = secret && before is not null ? HiddenValue : before,
                New = secret && after is not null ? HiddenValue : after,
                Ref = m.GetContainingForeignKeys().FirstOrDefault()?.PrincipalEntityType.ClrType.Name
            };
            draft.Changes.Add(change);
            if (late) draft.LateValues.Add((change, p));
        }
        return action == AuditAction.Updated && draft.Changes.Count == 0 ? null : draft;
    }

    /// <summary>Role grants are rows of their own in Identity; they read better as a change to the user.</summary>
    private static IEnumerable<AuditDraft> DescribeRoles(HrmsDbContext db, List<EntityEntry> entries, AuditActorInfo actor, DateTime now)
    {
        var links = entries.Where(e => e.State != EntityState.Modified).Select(e => (Entry: e, Link: (IdentityUserRole<string>)e.Entity)).ToList();
        var roleIds = links.Select(l => l.Link.RoleId).Distinct().ToList();
        var names = db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionary(r => r.Id, r => r.Name ?? r.Id);
        foreach (var group in links.GroupBy(l => l.Link.UserId))
        {
            var user = db.ChangeTracker.Entries<ApplicationUser>().FirstOrDefault(u => u.Entity.Id == group.Key)?.Entity
                       ?? db.Users.AsNoTracking().FirstOrDefault(u => u.Id == group.Key);
            var draft = new AuditDraft(NewRow(actor, now, AuditAction.Updated));
            draft.Row.EntityType = nameof(ApplicationUser);
            draft.Row.EntityId = group.Key;
            draft.Row.CompanyId = user?.CompanyId;
            draft.Row.EmployeeId = user?.EmployeeId;
            draft.Row.Label = user is null ? null : Truncate(LabelOf(user), 300);
            foreach (var (entry, link) in group)
            {
                var role = Roles.Describe(names.GetValueOrDefault(link.RoleId, link.RoleId));
                draft.Changes.Add(entry.State == EntityState.Added ? new AuditChange { Field = "Role", New = role } : new AuditChange { Field = "Role", Old = role });
            }
            yield return draft;
        }
    }

    /// <summary>A database-generated key (or a reference to one) that only exists once the insert has run.</summary>
    private static bool IsLate(EntityEntry entry, PropertyEntry p) =>
        (p.Metadata.IsForeignKey() && p.IsTemporary)
        || (entry.State == EntityState.Added && (p.Metadata.IsKey() || p.Metadata.IsForeignKey())
            && (p.IsTemporary || p.CurrentValue is int and <= 0 or long and <= 0));

    public static AuditEntry NewRow(AuditActorInfo actor, DateTime now, AuditAction action) => new()
    {
        AtUtc = now,
        Action = action,
        UserId = actor.UserId,
        ActorName = Truncate(actor.Name, 200) ?? "",
        ActorIsSupport = actor.IsSupport,
        IpAddress = Truncate(actor.IpAddress, 45),
        RequestId = Truncate(actor.RequestId, 100)
    };

    public static string? LabelOf(object entity) => entity switch
    {
        Employee e => $"{e.EmployeeCode} {e.FullName}".Trim(),
        ApplicationUser u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email : $"{u.FullName} ({u.Email})",
        PayrollRun r when r.Month is >= 1 and <= 12 => new DateOnly(r.Year, r.Month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture),
        JobOpening j => $"{j.Reference} {j.Title}".Trim(),
        Candidate c => c.FullName,
        EmployeeSalary s => $"Salary from {s.EffectiveFrom:yyyy-MM-dd}",
        LeaveRequest r => r.FromDate == r.ToDate ? $"Leave on {r.FromDate:yyyy-MM-dd}" : $"Leave {r.FromDate:yyyy-MM-dd} to {r.ToDate:yyyy-MM-dd}",
        AttendanceRegularization r => $"Correction for {r.Date:yyyy-MM-dd}",
        Loan l => $"Loan of {l.Amount:#,0.##}",
        JobApplication a when a.Candidate is not null => a.JobOpening is null ? a.Candidate.FullName : $"{a.Candidate.FullName} for {a.JobOpening.Title}",
        _ => new[] { "Name", "Title", "Code" }.Select(n => entity.GetType().GetProperty(n)?.GetValue(entity) as string).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
    };

    /// <summary>Values as stable, culture-free text. UTC times say so, because the viewer shows them as written.</summary>
    public static string? Format(object? value, string? property = null) => value switch
    {
        null => null,
        string s => s.Length == 0 ? null : s.Length > 500 ? s[..500] + "…" : s,
        bool b => b ? "Yes" : "No",
        DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + (property?.EndsWith("Utc") == true ? " UTC" : ""),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly t => t.ToString("HH:mm", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.############", CultureInfo.InvariantCulture),
        double x => x.ToString("0.######", CultureInfo.InvariantCulture),
        Enum e => Ui.Humanize(e),
        byte[] => "(binary)",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    public static string? Truncate(string? s, int max) => s is null || s.Length <= max ? s : s[..max];

    public static List<AuditChange> ReadChanges(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonSerializer.Deserialize<List<AuditChange>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }
}

/// <summary>An audit line being prepared. Inserted rows get their keys filled in after the insert.</summary>
public sealed class AuditDraft(AuditEntry row)
{
    public AuditEntry Row { get; } = row;
    public List<AuditChange> Changes { get; } = [];
    internal List<(AuditChange Change, PropertyEntry Property)> LateValues { get; } = [];
    internal PropertyEntry? LateId { get; set; }
    internal PropertyEntry? LateEmployeeId { get; set; }
    internal PropertyEntry? LateCompanyId { get; set; }

    public bool NeedsKeys => LateId is not null || LateEmployeeId is not null || LateCompanyId is not null || LateValues.Count > 0;

    public AuditEntry Complete()
    {
        if (LateId is not null) Row.EntityId = AuditTrail.Format(LateId.CurrentValue);
        if (LateEmployeeId?.CurrentValue is int employee) Row.EmployeeId = employee;
        if (LateCompanyId?.CurrentValue is int company) Row.CompanyId = company;
        foreach (var (change, p) in LateValues) change.New = AuditTrail.Format(p.CurrentValue, p.Metadata.Name);
        Row.Changes = Changes.Count == 0 ? null : JsonSerializer.Serialize(Changes, AuditTrail.Json);
        return Row;
    }
}
