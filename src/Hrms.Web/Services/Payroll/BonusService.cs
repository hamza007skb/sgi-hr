using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

public record BonusInput(string? Title, int Year, int? BranchId, decimal Bonuses, DateOnly SalaryOn, string? Notes);

/// <summary>
/// Bonuses, run like payroll: everyone's gross salary × the number of bonuses × their days employed
/// in the year ÷ the days in the year, less their monthly income tax worked out the same way. The
/// number and the days can be changed per person while it is a draft. Joiners and people who left
/// during the year are paid for their days only.
/// </summary>
public class BonusService(HrmsDbContext db, PayrollService payroll)
{
    /// <summary>Most bonuses one person can be given in a run.</summary>
    public const decimal MaxBonuses = 24;

    /// <summary>"Eid ul Fitr bonus 2026", or "Eid ul Fitr bonus 2026, Lahore" for one branch.</summary>
    public static string Name(BonusRun run) => $"{run.Title} {run.Year}" + (run.Branch is { } b ? $", {b.Name}" : "");

    public async Task<(BonusRun? Run, string? Error)> CreateAsync(BonusInput input, string by, CancellationToken ct = default)
    {
        if (await ValidateAsync(input, null, ct) is { } error) return (null, error);
        var run = new BonusRun { CreatedBy = by };
        Apply(run, input);
        db.BonusRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return (run, await CalculateAsync(run.Id, by, ct));
    }

    /// <summary>Changes a draft's settings and works it out again; numbers changed by hand are kept.</summary>
    public async Task<string?> UpdateAsync(int runId, BonusInput input, string by, CancellationToken ct = default)
    {
        var run = await db.BonusRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Bonus not found.";
        if (run.IsLocked) return "This bonus is approved. Reopen it before changing it.";
        if (await ValidateAsync(input, runId, ct) is { } error) return error;
        Apply(run, input);
        await db.SaveChangesAsync(ct);
        return await CalculateAsync(runId, by, ct);
    }

    private static void Apply(BonusRun run, BonusInput input)
    {
        (run.Title, run.Year, run.BranchId, run.Bonuses) = (input.Title!.Trim(), input.Year, input.BranchId, input.Bonuses);
        (run.SalaryOn, run.Notes) = (input.SalaryOn, string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim());
    }

    private async Task<string?> ValidateAsync(BonusInput input, int? runId, CancellationToken ct)
    {
        var title = input.Title?.Trim();
        if (string.IsNullOrEmpty(title)) return "Enter what the bonus is for, e.g. Eid ul Fitr bonus.";
        if (title.Length > 150) return "Keep the title to 150 characters.";
        if (input.Year is < 2000 or > 2100) return "Choose the year.";
        if (input.BranchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b, ct)) return "Choose the branch.";
        if (input.Bonuses is <= 0 or > MaxBonuses) return $"The number of bonuses must be more than 0 and at most {MaxBonuses:0}.";
        if (input.Bonuses != Math.Round(input.Bonuses, 2)) return "Use at most two decimals for the number of bonuses.";
        // The same bonus twice over the same people would pay it twice.
        var lower = title.ToLower();
        var clash = await db.BonusRuns.Include(r => r.Branch)
            .FirstOrDefaultAsync(r => r.Id != runId && r.Year == input.Year && r.Title.ToLower() == lower
                && (r.BranchId == null || input.BranchId == null || r.BranchId == input.BranchId), ct);
        return clash is null ? null : $"{Name(clash)} already covers the same people. Open it instead, or give this bonus another title.";
    }

    /// <summary>
    /// Works the draft out again from the salaries on its date: current staff, and anyone whose last
    /// day falls in the year. Numbers changed by hand are kept.
    /// </summary>
    public async Task<string?> CalculateAsync(int runId, string by, CancellationToken ct = default)
    {
        var run = await db.BonusRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Bonus not found.";
        if (run.IsLocked) return "This bonus is approved. Reopen it before recalculating.";
        var (yearStart, yearEnd) = (new DateOnly(run.Year, 1, 1), new DateOnly(run.Year, 12, 31));
        var people = await db.Employees.Include(e => e.Designation).Include(e => e.Department).Include(e => e.Branch)
            .Where(e => e.DateOfJoining <= yearEnd && (run.BranchId == null || e.BranchId == run.BranchId)
                && (e.DateOfLeaving == null ? e.Status != EmployeeStatus.Separated : e.DateOfLeaving >= yearStart))
            .ToListAsync(ct);
        var decimals = (await db.Companies.SingleAsync(c => c.Id == run.CompanyId, ct)).PayrollDecimals;

        // Salaries on the run's date; a leaver's on their last day if that came first.
        DateOnly? LeftInYear(Employee e) => e.DateOfLeaving is { } d && d.Year == run.Year ? d : null;
        DateOnly SalaryDate(Employee e) => LeftInYear(e) is { } left && left < run.SalaryOn ? left : run.SalaryOn;
        var pay = new Dictionary<int, PayResult>();
        foreach (var g in people.GroupBy(SalaryDate))
            foreach (var (id, result) in await payroll.FullMonthPayAsync(g.Select(e => e.Id).ToList(), g.Key, ct)) pay[id] = result;

        var lines = run.Lines.ToDictionary(l => l.EmployeeId);
        foreach (var e in people)
        {
            if (!lines.TryGetValue(e.Id, out var line)) run.Lines.Add(line = new BonusLine { EmployeeId = e.Id });
            var left = LeftInYear(e);
            // Days employed in the year, from joining (or 1 January) to the last day (or 31 December).
            var from = e.DateOfJoining > yearStart ? e.DateOfJoining : yearStart;
            var to = left ?? yearEnd;
            var worked = Math.Max(0, to.DayNumber - from.DayNumber + 1);
            (line.LeftOn, line.DaysEmployed, line.Entitled) = (left, worked, run.Bonuses);
            line.Days = line.DaysChanged ? Math.Min(line.Days, DaysInYear(run)) : worked;
            if (!line.BonusesChanged) line.Bonuses = line.Entitled;
            (line.EmployeeCode, line.EmployeeName, line.Designation, line.Department, line.Branch) = (e.EmployeeCode, e.FullName, e.Designation?.Title, e.Department?.Name, e.Branch?.Name);
            (line.PaymentMode, line.BankName, line.BankAccountTitle, line.BankAccountNo, line.Iban) = (e.PaymentMode, e.BankName, e.BankAccountTitle, e.BankAccountNo, e.Iban);
            // The gross and the income tax the employee record shows for their salary.
            (line.MonthlyAmount, line.MonthlyTax, line.Message) = pay.TryGetValue(e.Id, out var month)
                ? (month.TotalEarnings, month.IncomeTax, (string?)null)
                : ((decimal?)null, (decimal?)null, $"No salary on {SalaryDate(e):dd MMM yyyy}.");
            Price(run, line, decimals);
        }
        var ids = people.Select(e => e.Id).ToHashSet();
        foreach (var gone in run.Lines.Where(l => !ids.Contains(l.EmployeeId)).ToList())
        {
            run.Lines.Remove(gone);
            db.BonusLines.Remove(gone);
        }
        Totals(run);
        (run.CalculatedAtUtc, run.CalculatedBy) = (DateTime.UtcNow, by);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>
    /// Sets the number of bonuses (0 to <see cref="MaxBonuses"/>, to two decimals) and the days (0 to
    /// the days in the year, whole days) per employee id; blank leaves a person as they are. Nothing
    /// is saved if any isn't valid.
    /// </summary>
    public async Task<string?> SetBonusesAsync(int runId, IReadOnlyDictionary<int, decimal?> bonuses, IReadOnlyDictionary<int, decimal?>? days = null, CancellationToken ct = default)
    {
        var run = await db.BonusRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Bonus not found.";
        if (run.IsLocked) return "This bonus is approved. Reopen it before changing it.";
        var decimals = (await db.Companies.SingleAsync(c => c.Id == run.CompanyId, ct)).PayrollDecimals;
        var yearDays = DaysInYear(run);
        var problems = new List<string>();
        foreach (var line in run.Lines)
        {
            if (bonuses.TryGetValue(line.EmployeeId, out var n) && n is { } value)
            {
                if (value < 0 || value > MaxBonuses) problems.Add($"{line.EmployeeName} can have 0 to {MaxBonuses:0} bonuses.");
                else if (value != Math.Round(value, 2)) problems.Add($"{line.EmployeeName}: use at most two decimals for bonuses.");
                else (line.Bonuses, line.BonusesChanged) = (value, value != line.Entitled);
            }
            if (days is not null && days.TryGetValue(line.EmployeeId, out var dd) && dd is { } d)
            {
                if (d < 0 || d > yearDays) problems.Add($"{line.EmployeeName} can have 0 to {yearDays} days.");
                else if (d != Math.Round(d)) problems.Add($"{line.EmployeeName}: use whole days.");
                else (line.Days, line.DaysChanged) = (d, d != line.DaysEmployed);
            }
            Price(run, line, decimals);
        }
        if (problems.Count > 0) return string.Join(" ", problems);
        Totals(run);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> ApproveAsync(int runId, string by, CancellationToken ct = default)
    {
        var run = await db.BonusRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Bonus not found.";
        if (run.IsLocked) return "This bonus is already approved.";
        var paying = run.Lines.Where(l => l.Bonuses > 0).ToList();
        if (paying.Count == 0) return "Nobody is getting a bonus.";
        if (paying.Where(l => l.MonthlyAmount is null).Select(l => l.EmployeeName).ToList() is { Count: > 0 } unpriced)
            return $"No salary for {string.Join(", ", unpriced)}. Set their salary and recalculate, or make their bonuses 0.";
        (run.Status, run.ApprovedAtUtc, run.ApprovedBy) = (PayoutStatus.Approved, DateTime.UtcNow, by);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> ReopenAsync(int runId, CancellationToken ct = default)
    {
        var run = await db.BonusRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Bonus not found.";
        if (run.Status == PayoutStatus.Paid) return "A paid bonus cannot be reopened.";
        if (run.Status != PayoutStatus.Approved) return "Only an approved bonus can be reopened.";
        (run.Status, run.ApprovedAtUtc, run.ApprovedBy) = (PayoutStatus.Draft, null, null);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> MarkPaidAsync(int runId, DateOnly paidOn, CancellationToken ct = default)
    {
        var run = await db.BonusRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Bonus not found.";
        if (run.Status != PayoutStatus.Approved) return "Approve the bonus before marking it paid.";
        (run.Status, run.PaidOn) = (PayoutStatus.Paid, paidOn);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> DeleteAsync(int runId, CancellationToken ct = default)
    {
        var run = await db.BonusRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Bonus not found.";
        if (run.IsLocked) return "An approved bonus cannot be deleted. Reopen it first.";
        db.BonusRuns.Remove(run);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public static int DaysInYear(BonusRun run) => DateTime.IsLeapYear(run.Year) ? 366 : 365;

    /// <summary>
    /// Pro rata to the days: amount = gross salary × bonuses × days ÷ the days in the year; tax =
    /// monthly income tax worked out the same way. Someone employed all year gets the full number.
    /// </summary>
    private static void Price(BonusRun run, BonusLine line, int decimals)
    {
        decimal Times(decimal monthly) => Math.Round(monthly * line.Bonuses * line.Days / DaysInYear(run), decimals, MidpointRounding.AwayFromZero);
        line.Amount = line.MonthlyAmount is { } gross ? Times(gross) : 0;
        line.Tax = line.MonthlyTax is { } tax ? Times(tax) : 0;
        line.NetAmount = line.Amount - line.Tax;
    }

    private static void Totals(BonusRun run)
    {
        var paying = run.Lines.Where(l => l.Bonuses > 0).ToList();
        (run.EmployeeCount, run.TotalBonuses) = (paying.Count, paying.Sum(l => l.Bonuses));
        (run.TotalAmount, run.TotalTax, run.TotalNet) = (paying.Sum(l => l.Amount), paying.Sum(l => l.Tax), paying.Sum(l => l.NetAmount));
    }
}
