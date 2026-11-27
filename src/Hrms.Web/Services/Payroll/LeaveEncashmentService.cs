using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Core.Time;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

public record EncashmentInput(int Year, int LeaveTypeId, int? BranchId, decimal DaysInMonth, DateOnly SalaryOn, decimal? MaxDays, string? Notes);

/// <summary>
/// Leave encashment, run like payroll: everyone's unused days of a leave type for a year, times one
/// day's gross salary, less income tax. Days can be changed per person while it is a draft;
/// approving takes them off the leave balances, so they can't be carried forward or encashed again.
/// People who left during the year are included on leave earned pro rata to the days they worked.
/// </summary>
public class LeaveEncashmentService(HrmsDbContext db, LeaveService leave, PayrollService payroll)
{
    /// <summary>"Annual Leave 2025", or "Annual Leave 2025, Lahore" for one branch.</summary>
    public static string Name(LeaveEncashmentRun run) => $"{run.LeaveType?.Name} {run.Year}" + (run.Branch is { } b ? $", {b.Name}" : "");

    public async Task<(LeaveEncashmentRun? Run, string? Error)> CreateAsync(EncashmentInput input, string by, CancellationToken ct = default)
    {
        if (await ValidateAsync(input, null, ct) is { } error) return (null, error);
        var run = new LeaveEncashmentRun { CreatedBy = by };
        Apply(run, input);
        db.LeaveEncashmentRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return (run, await CalculateAsync(run.Id, by, ct));
    }

    /// <summary>Changes a draft's settings and works it out again; days changed by hand are kept where they still fit.</summary>
    public async Task<string?> UpdateAsync(int runId, EncashmentInput input, string by, CancellationToken ct = default)
    {
        var run = await db.LeaveEncashmentRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Leave encashment not found.";
        if (run.IsLocked) return "This encashment is approved. Reopen it before changing it.";
        if (await ValidateAsync(input, runId, ct) is { } error) return error;
        Apply(run, input);
        await db.SaveChangesAsync(ct);
        return await CalculateAsync(runId, by, ct);
    }

    private static void Apply(LeaveEncashmentRun run, EncashmentInput input)
    {
        (run.Year, run.LeaveTypeId, run.BranchId, run.DaysInMonth) = (input.Year, input.LeaveTypeId, input.BranchId, input.DaysInMonth);
        (run.SalaryOn, run.MaxDays, run.Notes) = (input.SalaryOn, input.MaxDays, string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim());
    }

    private async Task<string?> ValidateAsync(EncashmentInput input, int? runId, CancellationToken ct)
    {
        if (input.Year is < 2000 or > 2100) return "Choose the leave year.";
        var type = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == input.LeaveTypeId && t.IsActive, ct);
        if (type is null) return "Choose the leave type.";
        if (LeaveCalculator.IsUnlimited(type)) return $"{type.Name} has no balance to encash.";
        if (input.BranchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b, ct)) return "Choose the branch.";
        if (input.DaysInMonth is < 1 or > 31) return "Days in a month must be between 1 and 31.";
        if (input.MaxDays is <= 0) return "Leave the most days blank, or enter more than 0.";
        // Two drafts over the same people would both pay the same unused days.
        var clash = await db.LeaveEncashmentRuns.Include(r => r.LeaveType).Include(r => r.Branch)
            .FirstOrDefaultAsync(r => r.Id != runId && r.Year == input.Year && r.LeaveTypeId == type.Id && r.Status == PayoutStatus.Draft
                && (r.BranchId == null || input.BranchId == null || r.BranchId == input.BranchId), ct);
        return clash is null ? null : $"The draft {Name(clash)} encashment covers the same people. Approve or delete it first.";
    }

    /// <summary>
    /// Works the draft out again from today's leave balances and the salaries on its date. Anyone
    /// with unused days is on it, including people who left during the year; days changed by hand
    /// are kept, within the balance.
    /// </summary>
    public async Task<string?> CalculateAsync(int runId, string by, CancellationToken ct = default)
    {
        var run = await db.LeaveEncashmentRuns.Include(r => r.Lines).Include(r => r.LeaveType).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Leave encashment not found.";
        if (run.IsLocked) return "This encashment is approved. Reopen it before recalculating.";
        var type = run.LeaveType!;
        var (yearStart, yearEnd) = (new DateOnly(run.Year, 1, 1), new DateOnly(run.Year, 12, 31));
        // Current staff, and anyone whose last day falls in the year.
        var people = await db.Employees.Include(e => e.Designation).Include(e => e.Department).Include(e => e.Branch)
            .Where(e => e.DateOfJoining <= yearEnd && (run.BranchId == null || e.BranchId == run.BranchId)
                && (type.OnlyForGender == null || e.Gender == type.OnlyForGender)
                && (e.DateOfLeaving == null ? e.Status != EmployeeStatus.Separated : e.DateOfLeaving >= yearStart))
            .ToListAsync(ct);
        var carried = await CarriedAsync(run, ct);
        var decimals = (await db.Companies.SingleAsync(c => c.Id == run.CompanyId, ct)).PayrollDecimals;

        // Salaries on the run's date; a leaver's on their last day if that came first.
        DateOnly SalaryDate(Employee e) => LeftInYear(run, e) is { } left && left < run.SalaryOn ? left : run.SalaryOn;
        var pay = new Dictionary<int, PayResult>();
        foreach (var g in people.GroupBy(SalaryDate))
            foreach (var (id, result) in await payroll.FullMonthPayAsync(g.Select(e => e.Id).ToList(), g.Key, ct)) pay[id] = result;

        var lines = run.Lines.ToDictionary(l => l.EmployeeId);
        var on = new HashSet<int>();
        foreach (var e in people)
        {
            var left = LeftInYear(run, e);
            var (entitled, worked, balance) = await BalanceAsync(run, e, left, carried, ct);
            if (balance <= 0) continue;
            on.Add(e.Id);
            if (!lines.TryGetValue(e.Id, out var line)) run.Lines.Add(line = new LeaveEncashmentLine { EmployeeId = e.Id });
            (line.LeftOn, line.Entitled, line.DaysEmployed, line.Balance) = (left, entitled, worked, balance);
            line.Days = line.DaysChanged ? Math.Min(line.Days, Cap(run, line)) : Cap(run, line);
            (line.EmployeeCode, line.EmployeeName, line.Designation, line.Department, line.Branch) = (e.EmployeeCode, e.FullName, e.Designation?.Title, e.Department?.Name, e.Branch?.Name);
            (line.PaymentMode, line.BankName, line.BankAccountTitle, line.BankAccountNo, line.Iban) = (e.PaymentMode, e.BankName, e.BankAccountTitle, e.BankAccountNo, e.Iban);
            // The gross and the income tax the employee record shows for their salary.
            (line.MonthlyAmount, line.MonthlyTax, line.Message) = pay.TryGetValue(e.Id, out var month)
                ? (month.TotalEarnings, month.IncomeTax, (string?)null)
                : ((decimal?)null, (decimal?)null, $"No salary on {SalaryDate(e):dd MMM yyyy}.");
            Price(run, line, decimals);
        }
        foreach (var gone in run.Lines.Where(l => !on.Contains(l.EmployeeId)).ToList())
        {
            run.Lines.Remove(gone);
            db.LeaveEncashmentLines.Remove(gone);
        }
        Totals(run);
        (run.CalculatedAtUtc, run.CalculatedBy) = (DateTime.UtcNow, by);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>
    /// Sets the days to encash per employee id (blank leaves a person as they are). Each must be
    /// between 0 and what they can encash, to two decimals; nothing is saved if any isn't.
    /// </summary>
    public async Task<string?> SetDaysAsync(int runId, IReadOnlyDictionary<int, decimal?> days, CancellationToken ct = default)
    {
        var run = await db.LeaveEncashmentRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Leave encashment not found.";
        if (run.IsLocked) return "This encashment is approved. Reopen it before changing days.";
        var decimals = (await db.Companies.SingleAsync(c => c.Id == run.CompanyId, ct)).PayrollDecimals;
        var problems = new List<string>();
        foreach (var line in run.Lines)
        {
            if (!days.TryGetValue(line.EmployeeId, out var d) || d is not { } value) continue;
            var cap = Cap(run, line);
            if (value < 0 || value > cap) { problems.Add($"{line.EmployeeName} can encash 0 to {cap:0.##} days."); continue; }
            if (value != Math.Round(value, 2)) { problems.Add($"{line.EmployeeName}: use at most two decimals."); continue; }
            (line.Days, line.DaysChanged) = (value, value != cap);
            Price(run, line, decimals);
        }
        if (problems.Count > 0) return string.Join(" ", problems);
        Totals(run);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Locks the encashment and takes each person's days off their leave balance for the year.</summary>
    public async Task<string?> ApproveAsync(int runId, string by, CancellationToken ct = default)
    {
        var run = await db.LeaveEncashmentRuns.Include(r => r.Lines).Include(r => r.LeaveType).Include(r => r.Branch).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Leave encashment not found.";
        if (run.IsLocked) return "This encashment is already approved.";
        var paying = run.Lines.Where(l => l.Days > 0).ToList();
        if (paying.Count == 0) return "Nobody has any days to encash.";
        if (paying.Where(l => l.MonthlyAmount is null).Select(l => l.EmployeeName).ToList() is { Count: > 0 } unpriced)
            return $"No day's pay for {string.Join(", ", unpriced)}. Set their salary and recalculate, or make their days 0.";
        // Leave taken or carried forward since it was worked out would leave the balance short.
        var carried = await CarriedAsync(run, ct);
        var employees = await db.Employees.Where(e => paying.Select(l => l.EmployeeId).Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var short_ = new List<string>();
        foreach (var l in paying)
            if ((await BalanceAsync(run, employees[l.EmployeeId], LeftInYear(run, employees[l.EmployeeId]), carried, ct)).Balance < l.Days) short_.Add(l.EmployeeName);
        if (short_.Count > 0) return $"Leave balances have changed for {string.Join(", ", short_)}. Recalculate, then approve.";

        foreach (var l in paying)
        {
            l.LeaveAdjustment = new LeaveAdjustment
            {
                EmployeeId = l.EmployeeId, LeaveTypeId = run.LeaveTypeId, Year = run.Year, Days = -l.Days,
                Reason = $"Encashed: {Name(run)}", RecordedBy = by,
            };
        }
        (run.Status, run.ApprovedAtUtc, run.ApprovedBy) = (PayoutStatus.Approved, DateTime.UtcNow, by);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Back to a draft: the days go back on the leave balances. Not once paid.</summary>
    public async Task<string?> ReopenAsync(int runId, CancellationToken ct = default)
    {
        var run = await db.LeaveEncashmentRuns.Include(r => r.Lines).ThenInclude(l => l.LeaveAdjustment).FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Leave encashment not found.";
        if (run.Status == PayoutStatus.Paid) return "A paid encashment cannot be reopened.";
        if (run.Status != PayoutStatus.Approved) return "Only an approved encashment can be reopened.";
        foreach (var l in run.Lines.Where(l => l.LeaveAdjustment is not null))
        {
            db.LeaveAdjustments.Remove(l.LeaveAdjustment!);
            (l.LeaveAdjustment, l.LeaveAdjustmentId) = (null, null);
        }
        (run.Status, run.ApprovedAtUtc, run.ApprovedBy) = (PayoutStatus.Draft, null, null);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> MarkPaidAsync(int runId, DateOnly paidOn, CancellationToken ct = default)
    {
        var run = await db.LeaveEncashmentRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Leave encashment not found.";
        if (run.Status != PayoutStatus.Approved) return "Approve the encashment before marking it paid.";
        (run.Status, run.PaidOn) = (PayoutStatus.Paid, paidOn);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> DeleteAsync(int runId, CancellationToken ct = default)
    {
        var run = await db.LeaveEncashmentRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return "Leave encashment not found.";
        if (run.IsLocked) return "An approved encashment cannot be deleted. Reopen it first.";
        db.LeaveEncashmentRuns.Remove(run);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Most one person can encash: their balance, or the run's maximum if lower.</summary>
    public static decimal Cap(LeaveEncashmentRun run, LeaveEncashmentLine line) => run.MaxDays is { } m ? Math.Min(line.Balance, m) : line.Balance;

    /// <summary>The last day, for someone leaving during the run's year; null for anyone staying past it.</summary>
    private static DateOnly? LeftInYear(LeaveEncashmentRun run, Employee e) => e.DateOfLeaving is { } d && d.Year == run.Year ? d : null;

    /// <summary>
    /// One day's pay is the month's gross ÷ the days in a month, rounded to a whole amount, and the
    /// amount is that × the days, so the sheet adds up by hand. Tax is a month's income tax for the days.
    /// </summary>
    private static void Price(LeaveEncashmentRun run, LeaveEncashmentLine line, int decimals)
    {
        decimal Round(decimal v, int places) => Math.Round(v, places, MidpointRounding.AwayFromZero);
        line.PerDay = line.MonthlyAmount is { } m ? Round(m / run.DaysInMonth, 0) : null;
        line.Amount = line.PerDay is { } perDay ? Round(perDay * line.Days, decimals) : 0;
        line.Tax = line.MonthlyTax is { } tax ? Round(tax * line.Days / run.DaysInMonth, decimals) : 0;
        line.NetAmount = line.Amount - line.Tax;
    }

    private static void Totals(LeaveEncashmentRun run)
    {
        var paying = run.Lines.Where(l => l.Days > 0).ToList();
        (run.EmployeeCount, run.TotalDays) = (paying.Count, paying.Sum(l => l.Days));
        (run.TotalAmount, run.TotalTax, run.TotalNet) = (paying.Sum(l => l.Amount), paying.Sum(l => l.Tax), paying.Sum(l => l.NetAmount));
    }

    /// <summary>Days already carried from the run's year into the next, by employee: those can't be encashed too.</summary>
    private Task<Dictionary<int, decimal>> CarriedAsync(LeaveEncashmentRun run, CancellationToken ct) =>
        db.LeaveAdjustments.Where(a => a.Year == run.Year + 1 && a.LeaveTypeId == run.LeaveTypeId && a.IsCarryForward)
            .GroupBy(a => a.EmployeeId).Select(g => new { g.Key, Days = g.Sum(a => a.Days) }).ToDictionaryAsync(x => x.Key, x => x.Days, ct);

    /// <summary>
    /// What someone earns in the year and has left to encash. Someone staying gets the whole year's
    /// leave, even before the year is out (leave earned month by month counts to December). A leaver
    /// earns pro rata to the days they worked instead. Adjustments, leave taken or pending, and days
    /// carried forward come off either way.
    /// </summary>
    private async Task<(decimal Entitled, int? DaysWorked, decimal Balance)> BalanceAsync(LeaveEncashmentRun run, Employee e, DateOnly? left,
        Dictionary<int, decimal> carried, CancellationToken ct)
    {
        var b = (await leave.BalancesAsync(e.Id, run.Year, ct)).FirstOrDefault(x => x.LeaveTypeId == run.LeaveTypeId);
        if (b is null) return (0, null, 0);
        var (entitled, worked) = left is { } d
            ? LeaveCalculator.ProRata(run.LeaveType!, e.DateOfJoining, d, run.Year)
            : (LeaveCalculator.Entitlement(run.LeaveType!, e.DateOfJoining, run.Year, new DateOnly(run.Year, 12, 31)), (int?)null);
        return (entitled, worked, Math.Max(0, entitled + b.Adjustments - b.Used - b.Pending - carried.GetValueOrDefault(e.Id)));
    }
}
