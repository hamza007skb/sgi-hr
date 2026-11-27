using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

/// <summary>A salary as someone set it: an agreed gross, or a grade and stage on its pay scale.</summary>
public record SalaryChange(DateOnly EffectiveFrom, SalarySystem Basis, decimal? Gross, int? GradeId, int? Stage, string? Notes = null);

/// <summary>
/// Every way a salary changes (the employee form, the salary page, the annual increment) goes
/// through here, so the rules are the same everywhere: revisions are dated, never edited after
/// payroll has used them, and each one is written into the service history.
/// </summary>
public class SalaryService(HrmsDbContext db)
{
    public Task<EmployeeSalary?> CurrentAsync(int employeeId, DateOnly on) =>
        db.EmployeeSalaries.Include(s => s.Lines).Include(s => s.Grade)
            .Where(s => s.EmployeeId == employeeId && s.EffectiveFrom <= on)
            .OrderByDescending(s => s.EffectiveFrom).FirstOrDefaultAsync();

    /// <summary>
    /// The first day this employee's pay can still change: the day after the last month their
    /// payroll was approved or paid (or their final settlement), or their joining date if none.
    /// </summary>
    public async Task<DateOnly> FirstOpenDayAsync(Employee e)
    {
        if (e.Id == 0) return e.DateOfJoining;
        var paid = await db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .Where(p => p.EmployeeId == e.Id && (p.PayrollRun!.Status == PayrollRunStatus.Approved || p.PayrollRun.Status == PayrollRunStatus.Paid))
            .MaxAsync(p => (DateOnly?)p.PayrollRun!.PeriodEnd);
        var settled = await db.FinalSettlements.IgnoreQueryFilters([HrmsDbContext.ScopeFilter])
            .Where(s => s.EmployeeId == e.Id && s.Status != PayoutStatus.Draft).MaxAsync(s => (DateOnly?)s.LeftOn);
        var last = new[] { paid, settled }.Max();
        return last is { } d && d >= e.DateOfJoining ? d.AddDays(1) : e.DateOfJoining;
    }

    /// <summary>
    /// When a change made on the employee form takes effect if no date is given: so it reaches the
    /// next payroll. Before any payroll has paid the current revision, the change corrects it (same
    /// date); once one has, it starts with the first month not yet approved. A revision already set
    /// for a later date is left as planned: the change then starts today (or the first open day).
    /// </summary>
    public async Task<DateOnly> DefaultEffectiveFromAsync(Employee e, EmployeeSalary? latest, DateOnly today)
    {
        if (latest is null) return e.DateOfJoining;
        var open = await FirstOpenDayAsync(e);
        if (latest.EffectiveFrom > today) return open > today ? open : today;
        return latest.EffectiveFrom >= open ? latest.EffectiveFrom : open;
    }

    /// <summary>
    /// Checks a change and adds it to the context (the caller saves). Returns why it was refused, or
    /// null. <paramref name="lines"/> are the employee's own fixed amounts; null keeps the ones the
    /// previous revision had. <paramref name="logEvent"/> false leaves the service-history entry to
    /// the caller (a salary change writes one entry for its pay and position together).
    /// </summary>
    public async Task<string?> ReviseAsync(Employee e, SalaryChange change, IReadOnlyList<EmployeeSalaryLine>? lines, string by, bool logEvent = true)
    {
        if (change.EffectiveFrom < e.DateOfJoining) return "A salary cannot start before the joining date.";
        // Their own approved payslips; for someone new, any approved run that would have covered their branch and type.
        var typeBit = PayrollRun.Bit(e.EmploymentType);
        if (e.Id != 0 ? await PayrollService.PayLockedAsync(db, e.Id, change.EffectiveFrom)
                : await db.PayrollRuns.AnyAsync(r => (r.Status == PayrollRunStatus.Approved || r.Status == PayrollRunStatus.Paid) && r.PeriodEnd >= change.EffectiveFrom
                    && (r.BranchId == null || r.BranchId == e.BranchId) && (r.EmploymentTypes == null || (r.EmploymentTypes & typeBit) != 0)))
            return $"Payroll is already approved for a month on or after {change.EffectiveFrom:dd MMM yyyy}. Date the change after it, and pay any arrears as a one-off amount.";

        decimal gross;
        Grade? grade = null;
        int? stage = null;
        if (change.Basis == SalarySystem.PayScale)
        {
            grade = change.GradeId is { } gid ? await db.Grades.FirstOrDefaultAsync(g => g.Id == gid) : null;
            if (grade is null) return "Choose the grade whose pay scale applies.";
            if (PayScale.Of(grade) is not { } scale)
                return $"Grade {grade.Name} has no pay scale yet. Set its minimum, annual increment and maximum under Setup → Grades.";
            if (change.Stage is not { } s || s < 0 || s > scale.Stages) return $"Choose a stage from 0 to {scale.Stages} on {grade.Name}.";
            (gross, stage) = (scale.BasicAt(s), s);
        }
        else
        {
            if (change.Gross is not { } g || g <= 0 || g > 1_000_000_000) return "Enter the monthly gross salary.";
            gross = g;
        }

        var existing = e.Id == 0 ? null : await db.EmployeeSalaries.Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.EmployeeId == e.Id && s.EffectiveFrom == change.EffectiveFrom);
        var previous = e.Id == 0 ? null : await db.EmployeeSalaries.Include(s => s.Lines).Include(s => s.Grade)
            .Where(s => s.EmployeeId == e.Id && s.EffectiveFrom < change.EffectiveFrom).OrderByDescending(s => s.EffectiveFrom).FirstOrDefaultAsync();
        var carried = lines is null ? existing ?? previous : null;
        var newLines = (lines ?? carried?.Lines ?? [])
            .Select(l => new EmployeeSalaryLine { PayComponentId = l.PayComponentId, Amount = l.Amount }).ToList();
        if (carried is { Basis: SalarySystem.Individual, GrossSalary: > 0 } old && change.Basis == SalarySystem.Individual && gross != old.GrossSalary)
            await ScaleOwnSplitAsync(newLines, old.GrossSalary, gross);

        var revision = existing ?? new EmployeeSalary();
        revision.EffectiveFrom = change.EffectiveFrom;
        revision.Basis = change.Basis;
        revision.GrossSalary = gross;
        revision.GradeId = grade?.Id;
        revision.Grade = grade;
        revision.Stage = stage;
        revision.Notes = string.IsNullOrWhiteSpace(change.Notes) ? null : change.Notes.Trim();
        revision.RecordedBy = by;
        if (existing is not null)
        {
            // Same date: a correction of that revision, not a new one.
            db.EmployeeSalaryLines.RemoveRange(existing.Lines);
            existing.Lines = newLines;
            return null;
        }

        revision.Lines = newLines;
        if (e.Id == 0) revision.Employee = e; else revision.EmployeeId = e.Id;
        db.EmployeeSalaries.Add(revision);
        if (!logEvent) return null;
        var summary = previous is null ? $"Salary set: {Describe(revision)}" : $"Salary revised from {Describe(previous)} to {Describe(revision)}";
        var promoted = previous?.GradeId is { } before && revision.GradeId is { } after && before != after;
        var evt = new EmployeeEvent
        {
            Type = previous is null ? EmployeeEventType.Note : promoted ? EmployeeEventType.Promotion : EmployeeEventType.Increment,
            EffectiveDate = change.EffectiveFrom, Summary = summary.Length > 300 ? summary[..300] : summary, Details = revision.Notes, RecordedBy = by
        };
        if (e.Id == 0) evt.Employee = e; else evt.EmployeeId = e.Id;
        db.EmployeeEvents.Add(evt);
        return null;
    }

    /// <summary>
    /// An increment carried onto figures set by hand: when the employee's own basic, house rent and
    /// the rest of the gross's split add up to the old gross, each moves in proportion to the new one
    /// (whole amounts, the last rupee or two on the largest so they still add up). Without this a
    /// raise would change the gross on record and nothing on the payslip. A partial set of own figures
    /// is left as it is: the rules work the rest out from the new gross.
    /// </summary>
    private async Task ScaleOwnSplitAsync(List<EmployeeSalaryLine> lines, decimal oldGross, decimal newGross)
    {
        var split = PayrollEngine.GrossSplit(await db.PayComponents.ToListAsync());
        var own = lines.Where(l => split.Contains(l.PayComponentId)).ToList();
        if (own.Count == 0 || Math.Abs(own.Sum(l => l.Amount) - oldGross) > 1) return;
        foreach (var l in own) l.Amount = Math.Round(l.Amount * newGross / oldGross, 0, MidpointRounding.AwayFromZero);
        own.MaxBy(l => l.Amount)!.Amount += newGross - own.Sum(l => l.Amount);
    }

    /// <summary>
    /// Moves everyone on a pay scale up one stage from <paramref name="effectiveFrom"/>. People
    /// already at the top of their scale, or already revised on or after that date, are left alone.
    /// </summary>
    public async Task<(int Granted, int AtMaximum, List<string> Problems)> GrantAnnualIncrementAsync(DateOnly effectiveFrom, string by)
    {
        var employees = await db.Employees.Where(e => e.Status != EmployeeStatus.Separated && e.DateOfJoining <= effectiveFrom).ToListAsync();
        var ids = employees.Select(e => e.Id).ToList();
        var revisions = (await db.EmployeeSalaries.Include(s => s.Grade).Where(s => ids.Contains(s.EmployeeId)).ToListAsync())
            .GroupBy(s => s.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.EffectiveFrom).ToList());

        var (granted, atMax, problems) = (0, 0, new List<string>());
        foreach (var e in employees)
        {
            var history = revisions.GetValueOrDefault(e.Id) ?? [];
            if (history.Any(s => s.EffectiveFrom >= effectiveFrom)) continue; // already decided for this date
            var current = history.FirstOrDefault();
            if (current is not { Basis: SalarySystem.PayScale, Stage: { } stage } || PayScale.Of(current.Grade) is not { } scale) continue;
            if (stage >= scale.Stages) { atMax++; continue; }
            var error = await ReviseAsync(e, new SalaryChange(effectiveFrom, SalarySystem.PayScale, null, current.GradeId, stage + 1, "Annual increment"), null, by);
            if (error is null) granted++;
            else problems.Add($"{e.EmployeeCode} {e.FullName}: {error}");
        }
        await db.SaveChangesAsync();
        return (granted, atMax, problems);
    }

    public static string Describe(EmployeeSalary s) => s.Basis == SalarySystem.PayScale
        ? $"{s.Grade?.Name ?? "pay scale"} stage {s.Stage} (basic {s.GrossSalary:N0})"
        : $"{s.GrossSalary:N0}";
}
