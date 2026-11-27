using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Time;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>Shared by the money screens: the company, its "today" and how it writes its currency.</summary>
internal static class MyCompany
{
    public static async Task<(Company Company, DateOnly Today, string Currency)> LoadAsync(HrmsDbContext db, TimeProvider time)
    {
        var company = await db.Companies.SingleAsync(c => c.Id == db.CurrentCompanyId);
        return (company, new CompanyClock(company, time).Today, Currency(company.CurrencyCode));
    }

    /// <summary>Same as the dashboard: rupees as "Rs.", anything else by its code.</summary>
    public static string Currency(string code) => code == "PKR" ? "Rs." : code;
}

/// <summary>
/// The signed-in employee's provident fund statement, one fiscal year at a time: the same ledger HR
/// prints (<see cref="ProvidentFundService"/>), read-only. <c>year</c> is the year the fiscal year starts in.
/// </summary>
[Route("api/v1/provident-fund")]
public class ProvidentFundApiController(HrmsDbContext db, ProvidentFundService fund, TimeProvider time) : EmployeeApiController
{
    [HttpGet]
    public async Task<MyProvidentFundDto> Mine(int? year)
    {
        var (company, today, currency) = await MyCompany.LoadAsync(db, time);
        var member = await db.Employees.Where(e => e.Id == Me).Select(e => e.AllowProvidentFund).SingleAsync();
        return Statement(await fund.LedgerAsync(Me), year, company.FiscalYearStartMonth, today, currency, member);
    }

    /// <summary>The fiscal year a date falls in, as the year it starts in.</summary>
    public static int FiscalYear(DateOnly date, int startMonth) => date.Month >= startMonth ? date.Year : date.Year - 1;

    public static MyProvidentFundDto Statement(List<PfRow> ledger, int? year, int startMonth, DateOnly today, string currency, bool member)
    {
        startMonth = Math.Clamp(startMonth, 1, 12);
        var current = FiscalYear(today, startMonth);
        var first = ledger.Count > 0 ? Math.Min(FiscalYear(ledger.Min(r => r.Date), startMonth), current) : current;
        var shown = year is { } y && y >= first && y <= current ? y : current;
        var from = new DateOnly(shown, startMonth, 1);
        var to = from.AddYears(1).AddDays(-1);

        var rows = ledger.Where(r => r.Date >= from && r.Date <= to).ToList();
        var opening = ledger.Where(r => r.Date < from).Sum(r => r.Change);
        var yearTotals = Totals(PfTotals.Of(rows));
        return new MyProvidentFundDto(currency, member || ledger.Count > 0, Totals(PfTotals.Of(ledger)),
            shown, startMonth == 1 ? shown.ToString() : $"{from:MMM yyyy} – {to:MMM yyyy}", from, to,
            opening, yearTotals, opening + yearTotals.Balance,
            rows.Select(Line).ToList(),
            Enumerable.Range(first, current - first + 1).Reverse().ToList(), current);
    }

    private static PfTotalsDto Totals(PfTotals t) => new(t.Employee, t.Employer, t.Profit, t.Loan, t.LoanRepayment, t.Markup, t.Withdrawal, t.Balance);

    private static PfLineDto Line(PfRow r)
    {
        var (kind, title, note) = r.Source switch
        {
            PfSource.Payroll => (PfLineKind.Contribution, $"{r.Date:MMMM yyyy} contribution", null),
            PfSource.Profit => (PfLineKind.Profit, "Yearly profit", r.Note),
            PfSource.Loan => (PfLineKind.LoanTaken, $"{r.Note ?? "Loan"} taken", null), // a loan line's note is its loan type
            PfSource.LoanRepayment => (PfLineKind.LoanRepaid, "Loan instalment repaid", r.Note),
            PfSource.Markup => (PfLineKind.Markup, "Loan markup", r.Note),
            PfSource.Withdrawal => (PfLineKind.Withdrawal, "Withdrawal", r.Note),
            _ => (PfLineKind.EarlierRecords, "From earlier records", r.Note),
        };
        return new PfLineDto(r.Date, kind, title, string.IsNullOrWhiteSpace(note) ? null : note, r.Salary,
            r.Employee, r.Employer, r.Profit, r.Loan, r.LoanRepayment, r.Markup, r.Withdrawal, r.Change, r.Balance);
    }
}

/// <summary>
/// The signed-in employee's loans, read-only: what was lent, what has come back and how, and how many
/// instalments are left. HR gives loans on the web (Payroll → Loans).
/// </summary>
[Route("api/v1/loans")]
public class LoansApiController(HrmsDbContext db, TimeProvider time) : EmployeeApiController
{
    [HttpGet]
    public async Task<MyLoansDto> Mine()
    {
        var (_, today, currency) = await MyCompany.LoadAsync(db, time);
        var loans = await db.Loans.Include(l => l.LoanType).Include(l => l.Repayments)
            .Where(l => l.EmployeeId == Me && l.Status != LoanStatus.Cancelled).ToListAsync();
        return Build(loans, today, currency);
    }

    public static MyLoansDto Build(IEnumerable<Loan> loans, DateOnly today, string currency)
    {
        var list = loans.Where(l => l.Status != LoanStatus.Cancelled)
            .OrderBy(l => l.Status == LoanStatus.Active ? 0 : 1).ThenByDescending(l => l.DisbursedOn ?? l.StartMonth).ThenByDescending(l => l.Id)
            .Select(l => ToDto(l, today)).ToList();
        var active = list.Where(l => l.Status == LoanStatus.Active).ToList();
        return new MyLoansDto(currency, active.Where(l => !l.FromProvidentFund).Sum(l => l.Balance), active.Where(l => l.FromProvidentFund).Sum(l => l.Balance), list);
    }

    public static LoanDto ToDto(Loan l, DateOnly today)
    {
        var balance = Math.Max(0, l.Balance);
        var left = l.Status == LoanStatus.Active && balance > 0 && l.InstallmentAmount > 0 ? (int)Math.Ceiling(balance / l.InstallmentAmount) : 0;
        DateOnly? last = null;
        if (left > 0)
        {
            // The next deduction: not before the loan starts, this month, or the month after the last one taken.
            var next = new DateOnly(today.Year, today.Month, 1);
            if (l.StartMonth > next) next = new DateOnly(l.StartMonth.Year, l.StartMonth.Month, 1);
            if (l.Repayments.Where(r => r.PayrollRunId != null).Select(r => (DateOnly?)r.Date).Max() is { } taken)
            {
                var after = new DateOnly(taken.Year, taken.Month, 1).AddMonths(1);
                if (after > next) next = after;
            }
            last = next.AddMonths(left - 1);
        }
        var repayments = l.Repayments.OrderByDescending(r => r.Date).ThenByDescending(r => r.Id)
            .Select(r => new LoanRepaymentDto(r.Date, r.Amount, r.PayrollRunId != null, string.IsNullOrWhiteSpace(r.Note) ? null : r.Note)).ToList();
        return new LoanDto(l.Id, l.LoanType?.Name ?? "Loan", l.LoanType?.FromProvidentFund == true, l.Status, l.Amount, l.InstallmentAmount,
            l.StartMonth, l.DisbursedOn, l.RecoveredAmount, balance, left, last, string.IsNullOrWhiteSpace(l.Reason) ? null : l.Reason, repayments);
    }
}
