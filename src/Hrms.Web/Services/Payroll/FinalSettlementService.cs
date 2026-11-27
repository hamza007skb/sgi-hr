using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

/// <summary>
/// What payroll staff change on a draft settlement. Null keeps what is worked out; an amount equal
/// to the worked-out one goes back to following it.
/// </summary>
public record SettlementEdits(decimal? UnpaidDays, int? NoticeDays, decimal? NoticeShortDays, decimal? GratuityYears, string? Notes,
    IReadOnlyDictionary<int, (bool Returned, decimal Deduction)> Assets, IReadOnlyList<(SettlementItemKind Kind, string Description, decimal Amount)> Other)
{
    /// <summary>Amounts of salary, loan and expense lines by line id.</summary>
    public IReadOnlyDictionary<int, decimal?> Amounts { get; init; } = new Dictionary<int, decimal?>();
    public decimal? Gratuity { get; init; }
    public decimal? NoticeDeduction { get; init; }
    public decimal? PfPayout { get; init; }
}

/// <summary>
/// A leaver's final settlement. Worked out from what HRMS already holds: the last month's pay as
/// payroll would work it out (the monthly payroll leaves them out), gratuity on the last basic
/// salary, the provident fund ledger, loans, unpaid expenses and assets in their hands. Approving
/// recovers the loans, marks the expenses paid and pays the fund out; reopening undoes all three.
/// </summary>
public class FinalSettlementService(HrmsDbContext db, PayrollService payroll, ProvidentFundService fund, TimeProvider time)
{
    /// <summary>Years of service before gratuity is paid.</summary>
    public const int GratuityAfterYears = 4;
    /// <summary>A day's pay for notice: a month's gross divided by this, as leave encashment does.</summary>
    public const decimal DaysInMonth = 30;
    private static readonly string[] AllScopes = [HrmsDbContext.ScopeFilter];

    /// <summary>People with a last working day and no settlement yet, latest leaver first.</summary>
    public Task<List<Employee>> LeaversAsync(CancellationToken ct = default) =>
        db.Employees.Include(e => e.Designation).Include(e => e.Department)
            .Where(e => e.DateOfLeaving != null && !db.FinalSettlements.Any(s => s.EmployeeId == e.Id))
            .OrderByDescending(e => e.DateOfLeaving).ThenBy(e => e.FirstName).ToListAsync(ct);

    public async Task<(FinalSettlement? Settlement, string? Error)> CreateAsync(int employeeId, string by, CancellationToken ct = default)
    {
        var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == employeeId, ct);
        if (e is null) return (null, "Choose the employee.");
        if (e.DateOfLeaving is null) return (null, $"{e.FullName} has no last working day. Record their separation on the employee record first.");
        if (await db.FinalSettlements.IgnoreQueryFilters(AllScopes).AnyAsync(s => s.EmployeeId == e.Id, ct)) return (null, $"{e.FullName} already has a final settlement.");
        var s = new FinalSettlement { EmployeeId = e.Id, CreatedBy = by, NoticeDays = e.ResignationNoticeDays };
        db.FinalSettlements.Add(s);
        await db.SaveChangesAsync(ct);
        return (s, await CalculateAsync(s.Id, by, ct));
    }

    /// <summary>
    /// Works the draft out again from today's figures. What was set by hand stays: unpaid days,
    /// notice, gratuity years, any amount changed (management may decide other figures), what
    /// happened to each asset, and the lines added by hand.
    /// </summary>
    public async Task<string?> CalculateAsync(int id, string by, CancellationToken ct = default)
    {
        var s = await db.FinalSettlements.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return "Final settlement not found.";
        if (s.IsLocked) return "This settlement is approved. Reopen it before recalculating.";
        var e = await db.Employees.Include(x => x.Designation).Include(x => x.Department).Include(x => x.Branch).FirstAsync(x => x.Id == s.EmployeeId, ct);
        if (e.DateOfLeaving is not { } left) return $"{e.FullName} no longer has a last working day. Record it on the employee record, or delete this settlement.";
        var company = await db.Companies.SingleAsync(c => c.Id == s.CompanyId, ct);
        decimal Round(decimal v, int places = -1) => Math.Round(v, places < 0 ? company.PayrollDecimals : places, MidpointRounding.AwayFromZero);

        Snapshot(s, e);
        var full = (await payroll.FullMonthPayAsync([e.Id], left, ct)).GetValueOrDefault(e.Id);
        s.MonthlyGross = full?.TotalEarnings;
        s.Basic = full?.Lines.FirstOrDefault(l => l.Kind == ComponentKind.Earning && l.Code == "BASIC")?.FullAmount;

        // Last month's salary, unless that month's payroll was approved with them in it.
        var salaryLines = new List<PayLine>();
        var paidIn = await db.Payslips.IgnoreQueryFilters(AllScopes).Include(p => p.PayrollRun)
            .FirstOrDefaultAsync(p => p.EmployeeId == e.Id && p.Status == PayslipStatus.Ok && p.PayrollRun!.Year == left.Year && p.PayrollRun.Month == left.Month
                && (p.PayrollRun.Status == PayrollRunStatus.Approved || p.PayrollRun.Status == PayrollRunStatus.Paid), ct);
        var settings = await fund.SettingsAsync();
        (s.PfEmployeeShare, s.PfEmployerShare, s.SalaryIncomeTax) = (0, 0, 0);
        s.SalaryPaidInPayroll = paidIn is not null;
        if (paidIn is not null)
        {
            (s.SalaryDaysInPeriod, s.SalaryEmployedDays, s.AttendanceUnpaidDays, s.PayableDays) = (paidIn.DaysInPeriod, paidIn.DaysInPeriod, paidIn.DeductedDays, paidIn.PayableDays);
            if (!s.UnpaidDaysChanged) s.UnpaidDays = paidIn.DeductedDays;
            s.SalaryMessage = $"Paid in the {paidIn.PayrollRun!.PeriodStart:MMMM yyyy} payroll.";
        }
        else
        {
            var (pay, attendance, error) = await payroll.LastMonthPayAsync(e, s.UnpaidDaysChanged ? s.UnpaidDays : null, ct);
            if (attendance is not null)
            {
                (s.SalaryDaysInPeriod, s.SalaryEmployedDays, s.AttendanceUnpaidDays) = (attendance.DaysInPeriod, attendance.EmployedDays, attendance.AttendanceUnpaidDays);
                (s.UnpaidDays, s.PayableDays) = (attendance.UnpaidDays, attendance.PayableDays);
            }
            s.SalaryMessage = error;
            if (pay is not null)
            {
                salaryLines = pay.Lines.Where(l => l.Amount != 0 && l.Kind != ComponentKind.EmployerContribution).ToList();
                s.SalaryIncomeTax = pay.IncomeTax;
                // The month's contributions go into the fund here, since no payroll puts them in the ledger.
                s.PfEmployeeShare = pay.Lines.Where(l => l.ComponentId == settings.EmployeeComponentId).Sum(l => l.Amount);
                s.PfEmployerShare = settings.EmployerComponentId is { } er ? pay.Lines.Where(l => l.ComponentId == er).Sum(l => l.Amount) : s.PfEmployeeShare;
            }
        }
        foreach (var kind in new[] { SettlementItemKind.SalaryEarning, SettlementItemKind.SalaryDeduction })
            Sync(s, kind, salaryLines.Where(l => (l.Kind == ComponentKind.Earning) == (kind == SettlementItemKind.SalaryEarning))
                .Select(l => ($"{l.ComponentId}:{l.Name}", new FinalSettlementItem { SourceKey = $"{l.ComponentId}:{l.Name}", Description = l.Name, Amount = l.Amount })),
                i => i.SourceKey);

        // Notice: what a resignation fell short of, priced like a day of leave encashment.
        s.NoticeServedDays = s.ResignationDate is { } resigned && resigned <= left ? left.DayNumber - resigned.DayNumber + 1 : null;
        if (!s.NoticeShortChanged)
            s.NoticeShortDays = s.SeparationType is null or SeparationType.Resignation && s.NoticeDays is { } notice && s.NoticeServedDays is { } served ? Math.Max(0, notice - served) : 0;
        s.NoticePerDay = s.MonthlyGross is { } gross ? Round(gross / DaysInMonth, 0) : null;
        s.NoticeDeductionCalculated = s.NoticePerDay is { } perDay ? Round(perDay * s.NoticeShortDays) : 0;
        if (!s.NoticeDeductionChanged) s.NoticeDeduction = s.NoticeDeductionCalculated;

        // Gratuity: the last basic salary for each year, once the employee has served long enough.
        (s.ServiceYears, s.ServiceMonths, s.ServiceDays) = Service(s.DateOfJoining, left);
        s.GratuityEligible = s.ServiceYears >= GratuityAfterYears;
        if (!s.GratuityYearsChanged) s.GratuityYears = GratuityYearsFor(s);
        s.GratuityCalculated = s.Basic is { } basic ? Round(basic * s.GratuityYears) : 0;
        if (!s.GratuityChanged) s.Gratuity = s.GratuityCalculated;

        // Loans: whatever is still owed, oldest first. Less can be recovered by hand, never more.
        var loans = await db.Loans.Include(l => l.LoanType).Where(l => l.EmployeeId == e.Id && l.Status == LoanStatus.Active)
            .OrderBy(l => l.StartMonth).ThenBy(l => l.Id).ToListAsync(ct);
        Sync(s, SettlementItemKind.Loan, loans.Where(l => l.Balance > 0).Select(l => (l.Id.ToString(), new FinalSettlementItem
        {
            LoanId = l.Id, Amount = l.Balance,
            Description = $"{l.LoanType?.Name ?? "Loan"} recovery: {l.Balance:#,0.##} of {l.Amount:#,0.##} still owed",
        })), i => i.LoanId?.ToString());
        foreach (var i in s.Items.Where(i => i.Kind == SettlementItemKind.Loan)) i.Amount = Math.Min(i.Amount, i.CalculatedAmount);

        // Provident fund: the balance, plus the fund's loans recovered above and the last month's contributions.
        s.PfBalance = (await fund.LedgerAsync(e.Id)).Sum(r => r.Change);
        s.PfLoanRecovered = loans.Where(l => l.LoanType?.FromProvidentFund == true).Sum(l => l.Balance);
        s.PfPayoutCalculated = Math.Max(0, s.PfBalance + s.PfLoanRecovered + s.PfEmployeeShare + s.PfEmployerShare);
        // Less can be paid out by hand (the rest stays in the fund), but not more than is in it.
        s.PfPayout = s.PfPayoutChanged ? Math.Min(s.PfPayout, s.PfPayoutCalculated) : s.PfPayoutCalculated;

        // Expenses not paid yet, one line per head.
        var expenses = await UnpaidExpenses(s).Include(x => x.ExpenseHead).ToListAsync(ct);
        Sync(s, SettlementItemKind.Expense, expenses.GroupBy(x => x.ExpenseHeadId).Select(g => (g.Key.ToString(), new FinalSettlementItem
        {
            ExpenseHeadId = g.Key, Amount = g.Sum(x => x.Amount),
            Description = $"{g.First().ExpenseHead!.Name} expenses ({g.Count()} slip{(g.Count() == 1 ? "" : "s")} unpaid)",
        })), i => i.ExpenseHeadId?.ToString());

        // Assets in their hands: kept with what was decided for each.
        var assets = await db.EmployeeAssets.Where(a => a.EmployeeId == e.Id).OrderBy(a => a.Category).ThenBy(a => a.Name).ToListAsync(ct);
        Sync(s, SettlementItemKind.Asset, assets.Select(a => (a.Id.ToString(), new FinalSettlementItem
        {
            EmployeeAssetId = a.Id, Description = $"{a.Category}: {a.Name}" + (a.AssetCode is null ? "" : $" ({a.AssetCode})"),
        })), i => i.EmployeeAssetId?.ToString(), amounts: false);

        Totals(s);
        (s.CalculatedAtUtc, s.CalculatedBy) = (time.GetUtcNow().UtcDateTime, by);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Saves what payroll staff changed and works the settlement out again.</summary>
    public async Task<string?> SaveAsync(int id, SettlementEdits input, string by, CancellationToken ct = default)
    {
        var s = await db.FinalSettlements.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return "Final settlement not found.";
        if (s.IsLocked) return "This settlement is approved. Reopen it before changing it.";
        if (input.UnpaidDays is < 0 || input.UnpaidDays > s.SalaryEmployedDays) return $"Unpaid days must be between 0 and {s.SalaryEmployedDays:0.##}.";
        if (input.NoticeDays is < 0 or > 365) return "The notice period must be between 0 and 365 days.";
        if (input.NoticeShortDays is < 0 or > 365) return "Notice days short must be between 0 and 365.";
        if (input.GratuityYears is < 0 or > 60) return "Gratuity years must be between 0 and 60.";
        if (new[] { input.UnpaidDays, input.NoticeShortDays, input.GratuityYears }.Any(v => v is { } x && x != Math.Round(x, 2))) return "Use at most two decimals for days and years.";
        foreach (var (_, (_, deduction)) in input.Assets)
            if (deduction is < 0 or > 100_000_000) return "An asset's deduction must be 0 or more.";
        foreach (var amount in input.Amounts.Values.Append(input.Gratuity).Append(input.NoticeDeduction).Append(input.PfPayout))
            if (amount is < 0 or > 100_000_000) return "Amounts must be 0 or more.";
        foreach (var item in s.Items.Where(i => i.Kind == SettlementItemKind.Loan && input.Amounts.GetValueOrDefault(i.Id) > i.CalculatedAmount))
            return $"{item.Description}: no more than {item.CalculatedAmount:#,0.##} can be recovered.";
        if (input.PfPayout > s.PfPayoutCalculated) return $"The provident fund holds {s.PfPayoutCalculated:#,0.##} for {s.EmployeeName}: no more can be paid out of it. Add anything extra under Other amounts.";
        foreach (var (kind, description, amount) in input.Other)
        {
            if (kind is not (SettlementItemKind.OtherAddition or SettlementItemKind.OtherDeduction)) return "Choose whether each line is paid or deducted.";
            if (string.IsNullOrWhiteSpace(description)) return "Describe each line you add.";
            if (amount is <= 0 or > 100_000_000) return $"Enter an amount for \"{description.Trim()}\".";
        }

        // A figure equal to what is worked out isn't kept as a change, so it keeps following the data.
        if (input.UnpaidDays is { } unpaid) (s.UnpaidDays, s.UnpaidDaysChanged) = (unpaid, unpaid != s.AttendanceUnpaidDays);
        s.NoticeDays = input.NoticeDays;
        if (input.NoticeShortDays is { } shortDays)
        {
            var worked = s.SeparationType is null or SeparationType.Resignation && s.NoticeDays is { } n && s.NoticeServedDays is { } served ? Math.Max(0, n - served) : 0;
            (s.NoticeShortDays, s.NoticeShortChanged) = (shortDays, shortDays != worked);
        }
        if (input.GratuityYears is { } years) (s.GratuityYears, s.GratuityYearsChanged) = (years, years != GratuityYearsFor(s));
        // Amounts: what management decided, where it differs from what was worked out.
        static decimal Money(decimal v) => Math.Round(v, 2);
        if (input.Gratuity is { } gratuity) (s.Gratuity, s.GratuityChanged) = (Money(gratuity), Money(gratuity) != s.GratuityCalculated);
        if (input.NoticeDeduction is { } notice) (s.NoticeDeduction, s.NoticeDeductionChanged) = (Money(notice), Money(notice) != s.NoticeDeductionCalculated);
        if (input.PfPayout is { } payout) (s.PfPayout, s.PfPayoutChanged) = (Money(payout), Money(payout) != s.PfPayoutCalculated);
        foreach (var item in s.Items.Where(i => i.Kind is SettlementItemKind.SalaryEarning or SettlementItemKind.SalaryDeduction or SettlementItemKind.Loan or SettlementItemKind.Expense))
            if (input.Amounts.GetValueOrDefault(item.Id) is { } amount)
                (item.Amount, item.AmountChanged) = (Money(amount), Money(amount) != item.CalculatedAmount);
        s.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        foreach (var item in s.Items.Where(i => i.Kind == SettlementItemKind.Asset && input.Assets.ContainsKey(i.Id)))
            (item.Returned, item.Amount) = (input.Assets[item.Id].Returned, input.Assets[item.Id].Returned ? 0 : Math.Round(input.Assets[item.Id].Deduction, 2));
        foreach (var gone in s.Items.Where(i => i.Kind is SettlementItemKind.OtherAddition or SettlementItemKind.OtherDeduction).ToList())
        {
            s.Items.Remove(gone);
            db.FinalSettlementItems.Remove(gone);
        }
        var order = 0;
        foreach (var (kind, description, amount) in input.Other)
            s.Items.Add(new FinalSettlementItem { Kind = kind, Description = description.Trim(), Amount = Math.Round(amount, 2), DisplayOrder = order++ });
        await db.SaveChangesAsync(ct);
        return await CalculateAsync(id, by, ct);
    }

    /// <summary>
    /// Locks the settlement: loans still owed are recovered from it, its expenses are marked paid by
    /// it, and the provident fund pays out (the last month's contributions in, the payout out).
    /// </summary>
    public async Task<string?> ApproveAsync(int id, string by, CancellationToken ct = default)
    {
        var s = await db.FinalSettlements.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return "Final settlement not found.";
        if (s.IsLocked) return "This settlement is already approved.";
        var today = new CompanyClock(await db.Companies.SingleAsync(c => c.Id == s.CompanyId, ct), time).Today;
        var e = await db.Employees.FirstAsync(x => x.Id == s.EmployeeId, ct);
        if (e.DateOfLeaving != s.LeftOn) return $"{s.EmployeeName}'s last working day has changed. Recalculate, then approve.";
        if (s.LeftOn > today) return $"{s.EmployeeName}'s last working day is {s.LeftOn:dd MMM yyyy}. Approve the settlement on or after it.";
        if (!s.SalaryPaidInPayroll && s.SalaryMessage is { } problem) return $"The last month's salary couldn't be worked out: {problem}";
        if (s.MonthlyGross is null) return $"{s.EmployeeName} has no salary on their last day, so notice and gratuity can't be priced. Set their salary and recalculate.";
        if (s.GratuityYears > 0 && s.Basic is null) return "Gratuity needs a basic salary, but the salary has no BASIC component. Set the gratuity years to 0 or add the line by hand.";
        // The month's payroll mustn't pay the same salary: a run worked out before this settlement still has them.
        if (!s.SalaryPaidInPayroll && await db.Payslips.IgnoreQueryFilters(AllScopes).Include(p => p.PayrollRun)
                .FirstOrDefaultAsync(p => p.EmployeeId == s.EmployeeId && p.PayrollRun!.Year == s.LeftOn.Year && p.PayrollRun.Month == s.LeftOn.Month, ct) is { } slip)
            return slip.PayrollRun!.IsLocked
                ? $"The {slip.PayrollRun.PeriodStart:MMMM yyyy} payroll was approved with {s.EmployeeName}'s payslip on hold. Reopen and recalculate that payroll (it leaves them out now), then approve."
                : $"The {slip.PayrollRun.PeriodStart:MMMM yyyy} payroll still has a payslip for {s.EmployeeName}. Recalculate that payroll (it leaves them out now), then approve.";

        // Loans and expenses must still be what the settlement shows.
        var loans = await db.Loans.Where(l => l.EmployeeId == s.EmployeeId && l.Status == LoanStatus.Active).ToListAsync(ct);
        var loanItems = s.Items.Where(i => i.Kind == SettlementItemKind.Loan).ToList();
        var expenses = await UnpaidExpenses(s).ToListAsync(ct);
        if (loans.Where(l => l.Balance > 0).Sum(l => l.Balance) != loanItems.Sum(i => i.CalculatedAmount) || loans.Count(l => l.Balance > 0) != loanItems.Count
            || expenses.Sum(x => x.Amount) != s.Items.Where(i => i.Kind == SettlementItemKind.Expense).Sum(i => i.CalculatedAmount))
            return "Loans or expenses have changed since the settlement was worked out. Recalculate, then approve.";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // A loan recovered only in part (management waived the rest) stays open for what is left.
        foreach (var item in loanItems.Where(i => i.Amount > 0))
        {
            var loan = loans.Single(l => l.Id == item.LoanId);
            item.LoanRepayment = new LoanRepayment { LoanId = loan.Id, Date = s.LeftOn, Amount = item.Amount, Note = "Final settlement" };
            db.LoanRepayments.Add(item.LoanRepayment);
            loan.RecoveredAmount += item.Amount;
            if (loan.Balance <= 0) loan.Status = LoanStatus.Closed;
        }
        foreach (var x in expenses) x.FinalSettlementId = s.Id;
        if (s.PfPayout > 0 || s.PfEmployeeShare > 0 || s.PfEmployerShare > 0)
        {
            s.ProvidentFundEntry = new ProvidentFundEntry
            {
                EmployeeId = s.EmployeeId, Date = s.LeftOn, Kind = ProvidentFundEntryKind.FinalSettlement,
                EmployeeShare = s.PfEmployeeShare, EmployerShare = s.PfEmployerShare, Withdrawal = s.PfPayout, Note = "Final settlement", RecordedBy = by,
            };
            db.ProvidentFundEntries.Add(s.ProvidentFundEntry);
        }
        (s.Status, s.ApprovedAtUtc, s.ApprovedBy) = (PayoutStatus.Approved, time.GetUtcNow().UtcDateTime, by);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    /// <summary>Back to a draft: the loan recoveries, expense payments and provident fund payout are undone. Not once paid.</summary>
    public async Task<string?> ReopenAsync(int id, CancellationToken ct = default)
    {
        var s = await db.FinalSettlements.Include(x => x.Items).ThenInclude(i => i.LoanRepayment).ThenInclude(r => r!.Loan)
            .Include(x => x.ProvidentFundEntry).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return "Final settlement not found.";
        if (s.Status == PayoutStatus.Paid) return "A paid settlement cannot be reopened.";
        if (s.Status != PayoutStatus.Approved) return "Only an approved settlement can be reopened.";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var item in s.Items.Where(i => i.LoanRepayment is not null))
        {
            var loan = item.LoanRepayment!.Loan!;
            loan.RecoveredAmount -= item.LoanRepayment.Amount;
            if (loan.Status == LoanStatus.Closed && loan.Balance > 0) loan.Status = LoanStatus.Active;
            db.LoanRepayments.Remove(item.LoanRepayment);
            (item.LoanRepayment, item.LoanRepaymentId) = (null, null);
        }
        foreach (var x in await db.Expenses.Where(x => x.FinalSettlementId == s.Id).ToListAsync(ct)) x.FinalSettlementId = null;
        if (s.ProvidentFundEntry is not null)
        {
            db.ProvidentFundEntries.Remove(s.ProvidentFundEntry);
            (s.ProvidentFundEntry, s.ProvidentFundEntryId) = (null, null);
        }
        (s.Status, s.ApprovedAtUtc, s.ApprovedBy) = (PayoutStatus.Draft, null, null);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    public async Task<string?> MarkPaidAsync(int id, DateOnly paidOn, CancellationToken ct = default)
    {
        var s = await db.FinalSettlements.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return "Final settlement not found.";
        if (s.Status != PayoutStatus.Approved) return "Approve the settlement before marking it paid.";
        (s.Status, s.PaidOn) = (PayoutStatus.Paid, paidOn);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> DeleteAsync(int id, CancellationToken ct = default)
    {
        var s = await db.FinalSettlements.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return "Final settlement not found.";
        if (s.IsLocked) return "An approved settlement cannot be deleted. Reopen it first.";
        db.FinalSettlements.Remove(s);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>
    /// Completed years, months and days from joining to the last day, both counted. Someone who
    /// joined on 1 March 2020 and left on 28 February 2024 has served exactly 4 years.
    /// </summary>
    public static (int Years, int Months, int Days) Service(DateOnly joined, DateOnly left)
    {
        var end = left.AddDays(1);
        if (end <= joined) return (0, 0, 0);
        var years = 0;
        while (joined.AddYears(years + 1) <= end) years++;
        var months = 0;
        while (joined.AddYears(years).AddMonths(months + 1) <= end) months++;
        return (years, months, end.DayNumber - joined.AddYears(years).AddMonths(months).DayNumber);
    }

    /// <summary>Completed years, with six months or more of a part year counting as one; none before the qualifying service.</summary>
    public static decimal GratuityYearsFor(FinalSettlement s) =>
        s.GratuityEligible ? s.ServiceYears + (s.ServiceMonths >= 6 ? 1 : 0) : 0;

    /// <summary>The employee's expenses no payout has paid: those approving this settlement will pay.</summary>
    private IQueryable<Expense> UnpaidExpenses(FinalSettlement s) =>
        db.Expenses.Where(x => x.EmployeeId == s.EmployeeId && x.ExpensePayoutId == null && (x.FinalSettlementId == null || x.FinalSettlementId == s.Id));

    /// <summary>
    /// Brings one kind of line in step with the data: new ones are added, ones whose source has gone
    /// are removed, and the rest are updated in place, keeping what was decided on them: an amount
    /// changed by hand stays, with the newly worked-out one beside it. With <paramref name="amounts"/>
    /// off (assets), the amount is only ever set by hand.
    /// </summary>
    private void Sync(FinalSettlement s, SettlementItemKind kind, IEnumerable<(string Key, FinalSettlementItem Item)> now, Func<FinalSettlementItem, string?> keyOf,
        bool amounts = true)
    {
        var existing = s.Items.Where(i => i.Kind == kind).ToList();
        var order = 0;
        var keep = new HashSet<FinalSettlementItem>();
        foreach (var (key, item) in now)
        {
            var old = existing.FirstOrDefault(i => keyOf(i) == key);
            if (old is null) s.Items.Add(old = item);
            old.Description = item.Description;
            if (amounts)
            {
                old.CalculatedAmount = item.Amount;
                if (!old.AmountChanged) old.Amount = item.Amount;
            }
            (old.Kind, old.DisplayOrder) = (kind, order++);
            keep.Add(old);
        }
        foreach (var gone in existing.Where(i => !keep.Contains(i)))
        {
            s.Items.Remove(gone);
            db.FinalSettlementItems.Remove(gone);
        }
    }

    private static void Totals(FinalSettlement s)
    {
        s.TotalEarnings = s.Items.Where(i => i.IsEarning).Sum(i => i.Amount) + s.Gratuity + s.PfPayout;
        s.TotalDeductions = s.Items.Where(i => !i.IsEarning).Sum(i => i.Amount) + s.NoticeDeduction;
        s.NetPayable = s.TotalEarnings - s.TotalDeductions;
    }

    private static void Snapshot(FinalSettlement s, Employee e)
    {
        (s.EmployeeCode, s.EmployeeName, s.FatherName) = (e.EmployeeCode, e.FullName, e.FatherOrSpouseName);
        (s.Designation, s.Department, s.Branch) = (e.Designation?.Title, e.Department?.Name, e.Branch?.Name);
        (s.DateOfJoining, s.LeftOn, s.ResignationDate, s.SeparationType, s.SeparationReason) = (e.DateOfJoining, e.DateOfLeaving!.Value, e.ResignationDate, e.SeparationType, e.SeparationReason);
        (s.PaymentMode, s.BankName, s.BankAccountTitle, s.BankAccountNo, s.Iban) = (e.PaymentMode, e.BankName, e.BankAccountTitle, e.BankAccountNo, e.Iban);
    }
}
