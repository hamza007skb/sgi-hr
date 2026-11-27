using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Expenses;

/// <summary>
/// How much of one expense head an employee has used in its period (the month, or the calendar
/// year for yearly heads such as medical), against their limit.
/// </summary>
public sealed record HeadUsage(ExpenseHead Head, decimal? Limit, decimal Litres, decimal Amount, int Slips, string Period)
{
    public bool InLitres => Head.Unit == ExpenseUnit.Litres;
    public bool Yearly => Head.LimitPeriod == ExpenseLimitPeriod.Year;
    /// <summary>What the limit counts: litres for fuel, money for everything else.</summary>
    public decimal Used => InLitres ? Litres : Amount;
    public decimal? Left => Limit - Used;
    public bool Over => Limit is { } l && Used > l;
    public int Percent => Limit is > 0 ? (int)Math.Min(100, Used * 100 / Limit.Value) : 0;
    public string Format(decimal? v) => v is null ? "—" : InLitres ? $"{v:#,0.##} L" : v.Value.ToString("#,0.##");
}

/// <summary>One employee's expenses in a month, head by head.</summary>
public sealed record EmployeeMonth(Employee Employee, List<HeadUsage> Heads, decimal Amount, decimal Unpaid);

/// <summary>An expense as HR types it from the slip.</summary>
public sealed record ExpenseInput(int EmployeeId, int ExpenseHeadId, int Year, int Month, DateOnly Date, decimal? Quantity, decimal Amount,
    string? Reference, string? Notes, string? OverLimitReason);

/// <summary>The saved expense, or why not. <see cref="NeedsReason"/>: it goes over the limit, and needs a reason to be accepted.</summary>
public sealed record ExpenseSave(Expense? Expense, string? Error, bool NeedsReason = false, HeadUsage? Usage = null);

/// <summary>One employee's share of a payout that hasn't been made yet.</summary>
public sealed record PayoutRow(Employee Employee, int Slips, decimal Amount)
{
    public bool HasAccount => !string.IsNullOrWhiteSpace(Employee.BankAccountNo) || !string.IsNullOrWhiteSpace(Employee.Iban);
    public bool InBankFile => Employee.PaymentMode == PaymentMode.BankTransfer && HasAccount;
}

/// <summary>A payout as the list of payouts shows it. <see cref="Head"/> is null for an old payout that paid every head together.</summary>
public sealed record PayoutSummary(int Id, int Year, int Month, DateOnly PaidOn, string? Head, int People, decimal Total, string? PaidBy);

/// <summary>One head, with what is waiting to be paid.</summary>
public sealed record HeadPending(ExpenseHead Head, int Slips, decimal Amount);

/// <summary>A slip in a ledger, with what its period has used once it is counted, and what is left of the limit.</summary>
public sealed record LedgerLine(Expense Slip, decimal UsedAfter, decimal? LeftAfter)
{
    public bool Paid => Slip.ExpensePayoutId is not null || Slip.FinalSettlementId is not null;
}

/// <summary>One limit period of a ledger: a month, or the year so far for a yearly head such as medical.</summary>
public sealed record LedgerPeriod(DateOnly Month, string Name, decimal? Limit, List<LedgerLine> Lines)
{
    public decimal Litres => Lines.Sum(l => l.Slip.Quantity ?? 0);
    public decimal Amount => Lines.Sum(l => l.Slip.Amount);
    public decimal Used => Lines.Count == 0 ? 0 : Lines[^1].UsedAfter;
}

/// <summary>
/// One employee's slips of one head from January (<see cref="From"/>) up to a month (<see cref="UpTo"/>),
/// period by period, against their limit. <see cref="Limit"/> is the limit of a period (a month, or
/// the year) as it is in that month.
/// </summary>
public sealed record ExpenseLedger(Employee Employee, ExpenseHead Head, DateOnly From, DateOnly UpTo, decimal? Limit, List<LedgerPeriod> Periods)
{
    /// <summary>"January – October 2026", or "January 2026" for the one month.</summary>
    public static string Span(DateOnly from, DateOnly upTo) => from.Month == upTo.Month ? upTo.ToString("MMMM yyyy") : $"{from:MMMM} – {upTo:MMMM yyyy}";
    public string PeriodName => Span(From, UpTo);
    public bool InLitres => Head.Unit == ExpenseUnit.Litres;
    public bool Yearly => Head.LimitPeriod == ExpenseLimitPeriod.Year;
    public IEnumerable<LedgerLine> Lines => Periods.SelectMany(p => p.Lines);
    public int Slips => Periods.Sum(p => p.Lines.Count);
    public decimal Litres => Periods.Sum(p => p.Litres);
    public decimal Amount => Periods.Sum(p => p.Amount);
    public decimal Unpaid => Lines.Where(l => !l.Paid).Sum(l => l.Slip.Amount);
    /// <summary>Of a yearly limit: what the year has left.</summary>
    public decimal? Left => Yearly && Limit is { } l ? l - (InLitres ? Litres : Amount) : null;
    public string Format(decimal? v) => v is null ? "—" : InLitres ? $"{v:#,0.##} L" : v.Value.ToString("#,0.##");
}

/// <summary>
/// Expenses staff are paid back for, recorded by HR from the slips they hand in. Each counts
/// against the employee's limit for its head: per month or per calendar year, litres for fuel or
/// money otherwise, set per employee or (medical) one month's gross salary. Going over needs a
/// reason, or isn't allowed at all for a strict head. Unpaid expenses are paid together in a
/// payout, with a bank transfer file.
/// </summary>
public class ExpenseService(HrmsDbContext db, Payroll.PayrollService payroll, TimeProvider time)
{
    private DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <summary>The month asked about, and the calendar year it falls in, as month numbers (year × 12 + month).</summary>
    private sealed record Window(int MonthKey, int YearFrom, int YearTo, string MonthName, string YearName, DateOnly MonthEnd)
    {
        public bool Covers(ExpenseHead h, Expense x) => h.LimitPeriod == ExpenseLimitPeriod.Year
            ? Key(x) >= YearFrom && Key(x) <= YearTo
            : Key(x) == MonthKey;
        public string Name(ExpenseHead h) => h.LimitPeriod == ExpenseLimitPeriod.Year ? YearName : MonthName;
    }

    private static int Key(Expense x) => x.Year * 12 + x.Month;

    /// <summary>A yearly limit (medical) runs over the calendar year, January to December, whatever the company's financial year.</summary>
    private static Window WindowOf(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        return new Window(year * 12 + month, year * 12 + 1, year * 12 + 12, first.ToString("MMMM yyyy"), year.ToString(), first.AddMonths(1).AddDays(-1));
    }

    /// <summary>Every expense in the window's year (which takes in its month).</summary>
    private IQueryable<Expense> InYear(Window w) =>
        db.Expenses.Include(x => x.ExpenseHead).Where(x => x.Year * 12 + x.Month >= w.YearFrom && x.Year * 12 + x.Month <= w.YearTo);

    /// <summary>
    /// One employee's heads: those with a limit (set for them, or their salary for a gross-salary
    /// head), and any they have claimed in the head's period.
    /// </summary>
    private static List<HeadUsage> Build(Window w, IEnumerable<ExpenseHead> heads, IEnumerable<EmployeeExpenseLimit> limits, decimal? salary, IReadOnlyCollection<Expense> spent)
    {
        var limitOf = limits.ToDictionary(l => l.ExpenseHeadId, l => l.MonthlyLimit);
        var list = new List<HeadUsage>();
        foreach (var h in heads)
        {
            var mine = spent.Where(x => x.ExpenseHeadId == h.Id && w.Covers(h, x)).ToList();
            decimal? limit = h.LimitIsGrossSalary ? salary is > 0 ? salary : null : limitOf.TryGetValue(h.Id, out var l) ? l : null;
            if (mine.Count == 0 && (!h.IsActive || limit is null)) continue;
            list.Add(new HeadUsage(h, limit, mine.Sum(x => x.Quantity ?? 0), mine.Sum(x => x.Amount), mine.Count, w.Name(h)));
        }
        return list.OrderBy(u => u.Head.DisplayOrder).ThenBy(u => u.Head.Name).ToList();
    }

    /// <summary>The heads an employee has a limit for, or has claimed, with what's used in each head's period.</summary>
    public async Task<List<HeadUsage>> UsageAsync(int employeeId, int year, int month, int? exceptExpenseId = null)
    {
        var w = WindowOf(year, month);
        var heads = await db.ExpenseHeads.ToListAsync();
        var limits = await db.EmployeeExpenseLimits.Where(l => l.EmployeeId == employeeId).ToListAsync();
        var spent = await InYear(w).Where(x => x.EmployeeId == employeeId && x.Id != (exceptExpenseId ?? 0)).ToListAsync();
        decimal? salary = heads.Any(h => h.IsActive && h.LimitIsGrossSalary)
            && (await payroll.TotalSalariesAsync([employeeId], w.MonthEnd)).TryGetValue(employeeId, out var s) ? s : null;
        return Build(w, heads, limits.Where(l => !heads.First(h => h.Id == l.ExpenseHeadId).LimitIsGrossSalary), salary, spent);
    }

    /// <summary>
    /// The month for everyone: current staff with a limit (with a gross-salary head such as medical,
    /// everyone with a salary), and anyone with expenses in the month (even if they have since left).
    /// </summary>
    public async Task<List<EmployeeMonth>> MonthAsync(int year, int month)
    {
        var w = WindowOf(year, month);
        var heads = await db.ExpenseHeads.ToListAsync();
        var perEmployee = heads.Where(h => h.IsActive && !h.LimitIsGrossSalary).Select(h => h.Id).ToHashSet();
        var limits = (await db.EmployeeExpenseLimits.ToListAsync()).Where(l => perEmployee.Contains(l.ExpenseHeadId)).ToList();
        var spent = await InYear(w).ToListAsync();
        var claimed = spent.Where(x => Key(x) == w.MonthKey).Select(x => x.EmployeeId).ToHashSet();
        var everyone = heads.Any(h => h.IsActive && h.LimitIsGrossSalary);
        var ids = claimed.Concat(limits.Select(l => l.EmployeeId)).ToHashSet();
        var employees = await db.Employees.Include(e => e.Department).Include(e => e.Designation)
            .Where(e => ids.Contains(e.Id) || (everyone && e.Status != EmployeeStatus.Separated)).ToListAsync();
        employees = employees.Where(e => e.Status != EmployeeStatus.Separated || claimed.Contains(e.Id)).ToList();
        var salaries = everyone ? await payroll.TotalSalariesAsync(employees.Select(e => e.Id).ToList(), w.MonthEnd) : [];
        return employees
            .Select(e =>
            {
                var mine = spent.Where(x => x.EmployeeId == e.Id).ToList();
                var thisMonth = mine.Where(x => Key(x) == w.MonthKey).ToList();
                return new EmployeeMonth(e, Build(w, heads, limits.Where(l => l.EmployeeId == e.Id), salaries.TryGetValue(e.Id, out var s) ? s : null, mine),
                    thisMonth.Sum(x => x.Amount), thisMonth.Where(x => x.ExpensePayoutId == null && x.FinalSettlementId == null).Sum(x => x.Amount));
            })
            .Where(r => r.Heads.Count > 0 || r.Amount > 0)
            .OrderBy(r => r.Employee.FirstName).ThenBy(r => r.Employee.LastName).ToList();
    }

    /// <summary>Records a new expense (<paramref name="expense"/> null) or changes an unpaid one.</summary>
    public async Task<ExpenseSave> SaveAsync(Expense? expense, ExpenseInput input, string by)
    {
        if (expense?.ExpensePayoutId is not null) return new(null, "This expense has been paid, so it can't be changed. Undo the payout first if it's wrong.");
        if (expense?.FinalSettlementId is not null) return new(null, "This expense was paid in a final settlement, so it can't be changed. Reopen the settlement first if it's wrong.");
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == input.EmployeeId);
        if (employee is null) return new(null, "Choose the employee.");
        var head = await db.ExpenseHeads.FirstOrDefaultAsync(h => h.Id == input.ExpenseHeadId);
        // A head switched off since keeps its old expenses, but takes no new ones.
        if (head is null || (!head.IsActive && head.Id != expense?.ExpenseHeadId)) return new(null, "Choose what the expense is for.");
        if (input.Year is < 2000 or > 2100 || input.Month is < 1 or > 12) return new(null, "Choose the month it counts against.");
        var month = new DateOnly(input.Year, input.Month, 1);
        var litres = head.Unit == ExpenseUnit.Litres;
        if (input.Date > Today) return new(null, "The slip date can't be in the future.");
        if (input.Date > month.AddMonths(1).AddDays(-1)) return new(null, $"A slip dated {input.Date:dd MMM yyyy} can't count against {month:MMMM yyyy}. Choose its own month or a later one.");
        if (input.Date < employee.DateOfJoining) return new(null, $"The slip is dated before {employee.FullName} joined.");
        if (litres && input.Quantity is not (> 0 and <= 100_000)) return new(null, "Enter the litres on the slip.");
        if (input.Amount is <= 0 or > 100_000_000) return new(null, "Enter the amount paid, as on the slip.");

        var usage = (await UsageAsync(employee.Id, input.Year, input.Month, expense?.Id)).FirstOrDefault(u => u.Head.Id == head.Id)
            ?? new HeadUsage(head, null, 0, 0, 0, WindowOf(input.Year, input.Month).Name(head));
        if (head.LimitIsGrossSalary && usage.Limit is null)
            return new(null, $"{employee.FullName} has no salary for {month:MMMM yyyy}, so their {head.Name} limit (one month's gross salary) can't be worked out. Set their salary first.");
        var after = usage.Used + (litres ? input.Quantity!.Value : input.Amount);
        var over = usage.Limit is { } limit && after > limit;
        var reason = string.IsNullOrWhiteSpace(input.OverLimitReason) ? null : input.OverLimitReason.Trim();
        var overText = $"This takes {employee.FullName} to {usage.Format(after)} of {head.Name}, over the {usage.Format(usage.Limit)} limit for {usage.Period}";
        if (over && head.StrictLimit)
            return new(null, $"{overText}. {head.Name} can't go over its limit: {usage.Format(Math.Max(0, usage.Left ?? 0))} is left.", Usage: usage);
        if (over && reason is null)
            return new(null, $"{overText}. Give a reason to accept it anyway.", NeedsReason: true, Usage: usage);

        if (expense is null) db.Expenses.Add(expense = new Expense { RecordedBy = by });
        expense.EmployeeId = employee.Id;
        expense.ExpenseHeadId = head.Id;
        (expense.Year, expense.Month, expense.Date) = (input.Year, input.Month, input.Date);
        expense.Quantity = litres ? input.Quantity : null;
        expense.Amount = Math.Round(input.Amount, 2);
        expense.Reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim();
        expense.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        expense.OverLimitReason = over ? reason : null;
        await db.SaveChangesAsync();
        return new(expense, null, Usage: (await UsageAsync(employee.Id, input.Year, input.Month)).First(u => u.Head.Id == head.Id));
    }

    public async Task<string?> DeleteAsync(Expense expense)
    {
        if (expense.ExpensePayoutId is not null) return "This expense has been paid, so it can't be deleted. Undo the payout first if it's wrong.";
        if (expense.FinalSettlementId is not null) return "This expense was paid in a final settlement, so it can't be deleted. Reopen the settlement first if it's wrong.";
        db.Expenses.Remove(expense);
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>
    /// What a payout for the month would pay: its expenses and any earlier ones still unpaid (not
    /// those a final settlement paid), of one head, or of every head when <paramref name="headId"/> is null.
    /// </summary>
    public IQueryable<Expense> Unpaid(int year, int month, int? headId = null) =>
        db.Expenses.Where(x => x.ExpensePayoutId == null && x.FinalSettlementId == null && (x.Year < year || (x.Year == year && x.Month <= month))
            && (headId == null || x.ExpenseHeadId == headId));

    /// <summary>Each head in use, with what is waiting to be paid up to the month.</summary>
    public async Task<List<HeadPending>> PendingByHeadAsync(int year, int month)
    {
        var waiting = await Unpaid(year, month).GroupBy(x => x.ExpenseHeadId).Select(g => new { HeadId = g.Key, Slips = g.Count(), Amount = g.Sum(x => x.Amount) }).ToListAsync();
        var heads = await db.ExpenseHeads.ToListAsync();
        return heads
            .Select(h => (Head: h, Waiting: waiting.FirstOrDefault(w => w.HeadId == h.Id)))
            .Where(x => x.Waiting is not null || x.Head.IsActive)
            .Select(x => new HeadPending(x.Head, x.Waiting?.Slips ?? 0, x.Waiting?.Amount ?? 0))
            .OrderBy(p => p.Head.DisplayOrder).ThenBy(p => p.Head.Name).ToList();
    }

    public async Task<List<PayoutRow>> PreviewAsync(int year, int month, int? headId = null)
    {
        var unpaid = await Unpaid(year, month, headId).Include(x => x.Employee).ThenInclude(e => e!.Department).ToListAsync();
        return unpaid.GroupBy(x => x.EmployeeId).Select(g => new PayoutRow(g.First().Employee!, g.Count(), g.Sum(x => x.Amount)))
            .OrderBy(r => r.Employee.FirstName).ThenBy(r => r.Employee.LastName).ToList();
    }

    /// <summary>
    /// Marks the month's unpaid expenses of one head paid (each head is paid on its own: fuel apart
    /// from medical), keeping each person's total and account as they are now. The count and total
    /// are the ones HR saw, so anything recorded meanwhile isn't paid unseen.
    /// </summary>
    public async Task<(ExpensePayout? Payout, string? Error)> PayAsync(int year, int month, int headId, DateOnly paidOn, int expectedCount, decimal expectedTotal, string? notes, string by)
    {
        if (!await db.ExpenseHeads.AnyAsync(h => h.Id == headId)) return (null, "Choose which expense to pay.");
        var expenses = await Unpaid(year, month, headId).Include(x => x.Employee).ToListAsync();
        if (expenses.Count == 0) return (null, "Nothing is waiting to be paid.");
        var total = expenses.Sum(x => x.Amount);
        if (expenses.Count != expectedCount || total != expectedTotal)
            return (null, "Expenses were recorded or changed since this page was opened. Check the list again, then mark it paid.");
        if (paidOn > Today.AddDays(31)) return (null, "Enter the date it was paid.");

        var payout = new ExpensePayout
        {
            Year = year, Month = month, ExpenseHeadId = headId, PaidOn = paidOn, Total = total, PaidBy = by, Expenses = expenses,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
        foreach (var g in expenses.GroupBy(x => x.EmployeeId))
        {
            var e = g.First().Employee!;
            payout.Lines.Add(new ExpensePayoutLine
            {
                EmployeeId = e.Id, Amount = g.Sum(x => x.Amount), PaymentMode = e.PaymentMode,
                BankName = e.BankName, BankAccountTitle = e.BankAccountTitle, BankAccountNo = e.BankAccountNo, Iban = e.Iban,
            });
        }
        db.ExpensePayouts.Add(payout);
        await db.SaveChangesAsync();
        return (payout, null);
    }

    // ---- ledgers -------------------------------------------------------------------------------

    /// <summary>
    /// Ledgers of one head from January up to the month asked for: one employee's, or (no
    /// <paramref name="employeeId"/>) everyone who claimed it in that time or has a limit for it (for
    /// a gross-salary head such as medical, every current employee with a salary). A monthly head
    /// lists the months claimed, each against the monthly limit; a yearly head the year so far as one
    /// period, against the limit as it is in that month.
    /// </summary>
    public async Task<List<ExpenseLedger>> LedgersAsync(int headId, int year, int month, int? employeeId = null)
    {
        var head = await db.ExpenseHeads.SingleAsync(h => h.Id == headId);
        var (from, upTo) = (new DateOnly(year, 1, 1), new DateOnly(year, month, 1));
        var upToEnd = upTo.AddMonths(1).AddDays(-1);
        var (fromKey, toKey) = (year * 12 + 1, year * 12 + month);
        var slips = await db.Expenses.Include(x => x.ExpensePayout)
            .Where(x => x.ExpenseHeadId == headId && x.Year * 12 + x.Month >= fromKey && x.Year * 12 + x.Month <= toKey && (employeeId == null || x.EmployeeId == employeeId))
            .ToListAsync();
        var limits = head.LimitIsGrossSalary ? [] : await db.EmployeeExpenseLimits.Where(l => l.ExpenseHeadId == headId && (employeeId == null || l.EmployeeId == employeeId))
            .ToDictionaryAsync(l => l.EmployeeId, l => l.MonthlyLimit);

        var claimed = slips.Select(x => x.EmployeeId).Distinct().ToList();
        var limited = limits.Keys.ToList();
        var employees = await db.Employees.Include(e => e.Department).Include(e => e.Designation).Include(e => e.Branch)
            .Where(e => employeeId != null ? e.Id == employeeId
                : claimed.Contains(e.Id) || (e.Status != EmployeeStatus.Separated && (head.LimitIsGrossSalary || limited.Contains(e.Id))))
            .ToListAsync();

        // A gross-salary limit follows the salary: the month's for a monthly head, the month asked for for a yearly one.
        var salaryOn = new Dictionary<DateOnly, Dictionary<int, decimal>>();
        async Task<decimal?> SalaryAsync(int id, DateOnly on)
        {
            if (!salaryOn.TryGetValue(on, out var s)) salaryOn[on] = s = await payroll.TotalSalariesAsync(employees.Select(e => e.Id).ToList(), on);
            return s.TryGetValue(id, out var v) && v > 0 ? v : null;
        }
        async Task<decimal?> LimitAsync(int id, DateOnly monthEnd) =>
            head.LimitIsGrossSalary ? await SalaryAsync(id, monthEnd) : limits.TryGetValue(id, out var l) ? l : null;

        var ledgers = new List<ExpenseLedger>();
        foreach (var e in employees.OrderBy(e => e.FirstName).ThenBy(e => e.LastName))
        {
            var mine = slips.Where(x => x.EmployeeId == e.Id).OrderBy(x => x.Year).ThenBy(x => x.Month).ThenBy(x => x.Date).ThenBy(x => x.Id).ToList();
            var periods = new List<LedgerPeriod>();
            var groups = head.LimitPeriod == ExpenseLimitPeriod.Year
                ? [(Month: from, End: upToEnd, Name: ExpenseLedger.Span(from, upTo), Slips: mine)]
                : mine.GroupBy(x => new DateOnly(x.Year, x.Month, 1))
                    .Select(g => (Month: g.Key, End: g.Key.AddMonths(1).AddDays(-1), Name: g.Key.ToString("MMMM yyyy"), Slips: g.ToList())).ToList();
            foreach (var g in groups)
            {
                var limit = await LimitAsync(e.Id, g.End);
                var used = 0m;
                var lines = new List<LedgerLine>();
                foreach (var x in g.Slips)
                {
                    used += head.Unit == ExpenseUnit.Litres ? x.Quantity ?? 0 : x.Amount;
                    lines.Add(new LedgerLine(x, used, limit - used));
                }
                if (lines.Count > 0 || head.LimitPeriod == ExpenseLimitPeriod.Year) periods.Add(new LedgerPeriod(g.Month, g.Name, limit, lines));
            }
            var current = head.LimitPeriod == ExpenseLimitPeriod.Year ? periods.FirstOrDefault()?.Limit : await LimitAsync(e.Id, upToEnd);
            ledgers.Add(new ExpenseLedger(e, head, from, upTo, current, periods));
        }
        return ledgers;
    }

    /// <summary>Puts a payout's expenses back to unpaid, for a payout marked by mistake.</summary>
    public async Task UndoAsync(ExpensePayout payout)
    {
        foreach (var x in await db.Expenses.Where(x => x.ExpensePayoutId == payout.Id).ToListAsync()) x.ExpensePayoutId = null;
        db.ExpensePayouts.Remove(payout);
        await db.SaveChangesAsync();
    }
}
