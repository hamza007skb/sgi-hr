using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Payroll;

/// <summary>One line of a provident fund ledger, with the balance after it.</summary>
public sealed record PfRow(DateOnly Date, PfSource Source, decimal? Salary, decimal Employee, decimal Employer, decimal Profit, decimal Loan,
    decimal LoanRepayment, decimal Markup, decimal Withdrawal, string? Note, int? EntryId)
{
    public decimal Change => Employee + Employer + Profit + LoanRepayment - Withdrawal - Loan - Markup;
    public decimal Balance { get; init; }
}

/// <summary>
/// A provident fund loan from imported history still to be recovered: <see cref="Entry"/> is its
/// latest loan line; <see cref="Lent"/> and <see cref="Repaid"/> add up all the history's loans and repayments.
/// </summary>
public sealed record HistoryLoan(Employee Employee, ProvidentFundEntry Entry, decimal Lent, decimal Repaid, Loan? Unlinked)
{
    public decimal Outstanding => Lent - Repaid;
}

/// <summary>Where a ledger line comes from. The order is also the order of lines on the same date.</summary>
public enum PfSource { History = 1, Payroll = 2, Profit = 3, Loan = 4, LoanRepayment = 5, Markup = 6, Withdrawal = 7 }

/// <summary>What a ledger (or part of one) adds up to.</summary>
public sealed record PfTotals(decimal Employee, decimal Employer, decimal Profit, decimal Loan, decimal LoanRepayment, decimal Markup, decimal Withdrawal)
{
    public decimal Balance => Employee + Employer + Profit + LoanRepayment - Withdrawal - Loan - Markup;
    public static PfTotals Of(IEnumerable<PfRow> rows)
    {
        var list = rows.ToList();
        return new(list.Sum(r => r.Employee), list.Sum(r => r.Employer), list.Sum(r => r.Profit), list.Sum(r => r.Loan),
            list.Sum(r => r.LoanRepayment), list.Sum(r => r.Markup), list.Sum(r => r.Withdrawal));
    }
}

/// <summary>
/// Each employee's provident fund: what they and the company put in (from approved payroll, or
/// imported history before HRMS), the yearly profit, provident fund loans out and back (from the
/// loans module), loan markup, and cash withdrawals, as a running balance.
/// </summary>
public class ProvidentFundService(HrmsDbContext db)
{
    /// <summary>The company's settings, made with sensible defaults the first time: the "PF" deduction, matched by the company.</summary>
    public async Task<ProvidentFundSettings> SettingsAsync()
    {
        var settings = await db.ProvidentFundSettings.Include(s => s.EmployeeComponent).Include(s => s.EmployerComponent).FirstOrDefaultAsync();
        if (settings is not null) return settings;
        var components = await db.PayComponents.Where(c => c.IsActive).ToListAsync();
        settings = new ProvidentFundSettings
        {
            EmployeeComponent = components.FirstOrDefault(c => c.Kind == ComponentKind.Deduction && c.Code == "PF")
                ?? components.FirstOrDefault(c => c.Kind == ComponentKind.Deduction && c.Name.Contains("provident", StringComparison.OrdinalIgnoreCase)),
            EmployerComponent = components.FirstOrDefault(c => c.Kind == ComponentKind.EmployerContribution && c.Code == "PF_EMPLOYER"),
        };
        db.ProvidentFundSettings.Add(settings);
        await db.SaveChangesAsync();
        return settings;
    }

    /// <summary>One employee's whole ledger, oldest first, with the running balance.</summary>
    public async Task<List<PfRow>> LedgerAsync(int employeeId) =>
        (await LedgersAsync([employeeId])).GetValueOrDefault(employeeId) ?? [];

    /// <summary>
    /// Ledgers for the given employees, or for everyone with any provident fund activity. Loaded in
    /// one go and added up here: a ledger is a few hundred lines at most.
    /// </summary>
    public async Task<Dictionary<int, List<PfRow>>> LedgersAsync(IReadOnlyCollection<int>? employeeIds = null)
    {
        var settings = await SettingsAsync();
        var rows = new List<(int Employee, PfRow Row)>();

        var entries = db.ProvidentFundEntries.AsQueryable();
        if (employeeIds is not null) entries = entries.Where(x => employeeIds.Contains(x.EmployeeId));
        foreach (var x in await entries.ToListAsync())
            rows.Add((x.EmployeeId, new PfRow(x.Date, x.Kind switch
            {
                ProvidentFundEntryKind.Profit => PfSource.Profit,
                // A final settlement's payout: last on its day, after the loans it recovered. Not removable here.
                ProvidentFundEntryKind.Withdrawal or ProvidentFundEntryKind.FinalSettlement => PfSource.Withdrawal,
                ProvidentFundEntryKind.Markup => PfSource.Markup,
                _ => PfSource.History
            }, x.Salary, x.EmployeeShare, x.EmployerShare, x.Profit, x.Loan, x.LoanRepayment, x.Markup, x.Withdrawal, x.Note, x.Kind == ProvidentFundEntryKind.FinalSettlement ? null : x.Id)));

        // Contributions from approved payroll, from the month the ledger takes them from payroll.
        if (settings.EmployeeComponentId is { } own)
        {
            var from = settings.PayrollFrom ?? DateOnly.MinValue;
            var slips = db.Payslips.Where(p => p.Status == PayslipStatus.Ok
                && (p.PayrollRun!.Status == PayrollRunStatus.Approved || p.PayrollRun.Status == PayrollRunStatus.Paid) && p.PayrollRun.PeriodStart >= from);
            if (employeeIds is not null) slips = slips.Where(p => employeeIds.Contains(p.EmployeeId));
            var employer = settings.EmployerComponentId;
            var lines = await slips.Select(p => new
            {
                p.EmployeeId, p.PayrollRun!.PeriodStart, p.GrossSalary,
                Employee = p.Lines.Where(l => l.PayComponentId == own).Select(l => l.Amount).ToList(),
                Employer = p.Lines.Where(l => employer != null && l.PayComponentId == employer).Select(l => l.Amount).ToList(),
            }).ToListAsync();
            foreach (var p in lines)
            {
                var mine = p.Employee.Sum();
                var company = employer is null ? mine : p.Employer.Sum();
                if (mine == 0 && company == 0) continue; // not a member that month
                rows.Add((p.EmployeeId, new PfRow(p.PeriodStart, PfSource.Payroll, p.GrossSalary, mine, company, 0, 0, 0, 0, 0, null, null)));
            }
        }

        // Provident fund loans: out of the balance when paid, back in with each instalment.
        var loans = db.Loans.Include(l => l.Repayments).Include(l => l.LoanType).Where(l => l.LoanType!.FromProvidentFund && l.Status != LoanStatus.Cancelled);
        if (employeeIds is not null) loans = loans.Where(l => employeeIds.Contains(l.EmployeeId));
        foreach (var loan in await loans.ToListAsync())
        {
            var paid = loan.DisbursedOn ?? DateOnly.FromDateTime(loan.CreatedAtUtc);
            // A loan from imported history: its line there already took the money out.
            if (loan.ProvidentFundEntryId is null)
                rows.Add((loan.EmployeeId, new PfRow(paid, PfSource.Loan, null, 0, 0, 0, loan.Amount, 0, 0, 0, loan.LoanType!.Name, null)));
            foreach (var r in loan.Repayments)
                rows.Add((loan.EmployeeId, new PfRow(r.Date, PfSource.LoanRepayment, null, 0, 0, 0, 0, r.Amount, 0, 0, r.Note, null)));
        }

        return rows.GroupBy(x => x.Employee).ToDictionary(g => g.Key, g =>
        {
            var balance = 0m;
            return g.Select(x => x.Row).OrderBy(r => r.Date).ThenBy(r => r.Source).ThenBy(r => r.EntryId)
                .Select(r => r with { Balance = balance += r.Change }).ToList();
        });
    }

    /// <summary>
    /// The most an employee can withdraw on a date: the balance that day, and no more than the balance
    /// now, so a withdrawal dated back can't take a later balance below zero.
    /// </summary>
    public async Task<decimal> WithdrawableAsync(int employeeId, DateOnly date)
    {
        var rows = await LedgerAsync(employeeId);
        return Math.Max(0, Math.Min(rows.Where(r => r.Date <= date).Sum(r => r.Change), rows.Sum(r => r.Change)));
    }

    /// <summary>
    /// Provident fund loans in imported history that are still owed (lent less repaid there) and
    /// have no instalment plan in HRMS yet, so payroll isn't recovering them. One per employee: the
    /// latest loan line, with what is left of all of them. <see cref="HistoryLoan.Unlinked"/> is an
    /// active provident fund loan already recorded by hand for them, which can be tied to the line instead.
    /// </summary>
    public async Task<List<HistoryLoan>> HistoryLoansWithoutPlanAsync(IReadOnlyCollection<int>? employeeIds = null)
    {
        var lines = db.ProvidentFundEntries.Where(x => x.Kind == ProvidentFundEntryKind.History && (x.Loan > 0 || x.LoanRepayment > 0));
        if (employeeIds is not null) lines = lines.Where(x => employeeIds.Contains(x.EmployeeId));
        var history = await lines.ToListAsync();
        if (history.Count == 0) return [];
        var ids = history.Select(x => x.EmployeeId).Distinct().ToList();
        var loans = await db.Loans.Include(l => l.LoanType)
            .Where(l => ids.Contains(l.EmployeeId) && l.LoanType!.FromProvidentFund && l.Status != LoanStatus.Cancelled).ToListAsync();
        var employees = await db.Employees.Where(e => ids.Contains(e.Id) && e.Status != EmployeeStatus.Separated).ToDictionaryAsync(e => e.Id);

        var result = new List<HistoryLoan>();
        foreach (var g in history.GroupBy(x => x.EmployeeId))
        {
            if (!employees.TryGetValue(g.Key, out var employee)) continue;
            var lent = g.Sum(x => x.Loan);
            var repaid = g.Sum(x => x.LoanRepayment);
            var latest = g.Where(x => x.Loan > 0).OrderBy(x => x.Date).ThenBy(x => x.Id).LastOrDefault();
            if (latest is null || lent - repaid <= 0 || loans.Any(l => l.ProvidentFundEntryId == latest.Id)) continue;
            var unlinked = loans.Where(l => l.ProvidentFundEntryId == null && l.Status == LoanStatus.Active).OrderByDescending(l => l.Id).FirstOrDefault();
            result.Add(new HistoryLoan(employee, latest, lent, repaid, unlinked));
        }
        return result.OrderBy(x => x.Employee.FirstName).ThenBy(x => x.Employee.LastName).ToList();
    }

    /// <summary>The lines that are an employee's own entries (history, profit, withdrawals, markup) can be removed; payroll and loans can't.</summary>
    public async Task<string?> DeleteEntryAsync(int id)
    {
        var entry = await db.ProvidentFundEntries.FirstOrDefaultAsync(x => x.Id == id);
        if (entry is null) return "Entry not found.";
        if (entry.Kind == ProvidentFundEntryKind.FinalSettlement) return "This line is a final settlement's payout. Reopen the settlement to take it out.";
        if (await db.Loans.AnyAsync(l => l.ProvidentFundEntryId == id))
            return "A loan's instalment plan comes from this line. Cancel that loan under Loans & advances first.";
        db.ProvidentFundEntries.Remove(entry);
        await db.SaveChangesAsync();
        return null;
    }
}
