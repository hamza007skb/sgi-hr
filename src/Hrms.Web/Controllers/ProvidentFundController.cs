using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Payroll;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// The provident fund: each member's balance, their ledger to print, history imported from the old
/// system, the yearly profit and loan markup, cash withdrawals, and how the fund is set up.
/// </summary>
[Permission(Permissions.ProvidentFundView)]
[Route("provident-fund/{action=Index}/{id?}")]
public class ProvidentFundController(HrmsDbContext db, ProvidentFundService fund, ProvidentFundImporter importer) : AppController
{
    public sealed record Member(Employee Employee, PfTotals Totals);

    /// <summary>Everyone with a provident fund, with what they've put in and their balance.</summary>
    public async Task<IActionResult> Index(int? branchId, int? departmentId, string? q)
    {
        var ledgers = await fund.LedgersAsync();
        var members = await MembersAsync(ledgers.Keys, branchId, departmentId, q);
        ViewBag.Settings = await fund.SettingsAsync();
        await FiltersAsync(branchId, departmentId, q);
        return View(members.Select(e => new Member(e, PfTotals.Of(ledgers[e.Id]))).ToList());
    }

    /// <summary>One employee's ledger to read or print, optionally for a period with the balance brought forward.</summary>
    public async Task<IActionResult> Ledger(int id, DateOnly? from, DateOnly? to)
    {
        var e = await db.Employees.Include(x => x.Branch).Include(x => x.Department).Include(x => x.Designation).FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        ViewBag.Settings = await fund.SettingsAsync();
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        (ViewBag.From, ViewBag.To) = (from, to);
        return View(new List<(Employee, List<PfRow>)> { (e, await fund.LedgerAsync(id)) });
    }

    /// <summary>Every member's ledger (in a branch or department), one to a printed page.</summary>
    public async Task<IActionResult> Print(int? branchId, int? departmentId, DateOnly? from, DateOnly? to)
    {
        var ledgers = await fund.LedgersAsync();
        var members = await MembersAsync(ledgers.Keys, branchId, departmentId, null);
        ViewBag.Settings = await fund.SettingsAsync();
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        (ViewBag.From, ViewBag.To) = (from, to);
        return View("Ledger", members.Select(e => (e, ledgers[e.Id])).ToList());
    }

    private async Task<List<Employee>> MembersAsync(IEnumerable<int> ids, int? branchId, int? departmentId, string? q)
    {
        var list = ids.ToList();
        var query = db.Employees.Include(e => e.Branch).Include(e => e.Department).Include(e => e.Designation).Where(e => list.Contains(e.Id));
        if (branchId is not null) query = query.Where(e => e.BranchId == branchId);
        if (departmentId is not null) query = query.Where(e => e.DepartmentId == departmentId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim();
            query = query.Where(e => e.FirstName.Contains(t) || (e.LastName != null && e.LastName.Contains(t)) || e.EmployeeCode.Contains(t));
        }
        return await query.OrderBy(e => e.Branch!.Name).ThenBy(e => e.Department!.Name).ThenBy(e => e.EmployeeCode).ToListAsync();
    }

    private async Task FiltersAsync(int? branchId, int? departmentId, string? q)
    {
        ViewBag.Branches = new SelectList(await db.Branches.Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync(), "Id", "Name", branchId);
        ViewBag.Departments = new SelectList(await db.Departments.Where(d => d.IsActive).OrderBy(d => d.Name).ToListAsync(), "Id", "Name", departmentId);
        (ViewBag.BranchId, ViewBag.DepartmentId, ViewBag.Q) = (branchId, departmentId, q);
    }

    // ---- entries ---------------------------------------------------------------------------------

    /// <summary>A profit, loan markup or cash withdrawal for one employee.</summary>
    [HttpPost, Permission(Permissions.ProvidentFundManage)]
    public async Task<IActionResult> AddEntry(int employeeId, ProvidentFundEntryKind kind, DateOnly date, decimal amount, string? note)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId)) return NotFound();
        await AddAsync(employeeId, kind, date, amount, note);
        return RedirectToAction(nameof(Ledger), new { id = employeeId });
    }

    /// <summary>Adds the entry, or says why not in the page's message.</summary>
    private async Task AddAsync(int employeeId, ProvidentFundEntryKind kind, DateOnly date, decimal amount, string? note)
    {
        if (kind is not (ProvidentFundEntryKind.Profit or ProvidentFundEntryKind.Markup or ProvidentFundEntryKind.Withdrawal)) { Error("Choose what the entry is."); return; }
        if (amount <= 0 || amount > 1_000_000_000) { Error("Enter an amount above zero."); return; }
        if (kind == ProvidentFundEntryKind.Withdrawal && await fund.WithdrawableAsync(employeeId, date) is var most && amount > most)
        {
            Error($"That's more than can be withdrawn on {Ui.Date(date)}: {Ui.Money(most)} at most.");
            return;
        }
        var entry = new ProvidentFundEntry { EmployeeId = employeeId, Kind = kind, Date = date, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), RecordedBy = CurrentUserName };
        switch (kind)
        {
            case ProvidentFundEntryKind.Profit: entry.Profit = amount; break;
            case ProvidentFundEntryKind.Markup: entry.Markup = amount; break;
            default: entry.Withdrawal = amount; break;
        }
        db.ProvidentFundEntries.Add(entry);
        await db.SaveChangesAsync();
        Success($"{Kind(kind)} of {Ui.Money(amount)} on {Ui.Date(date)} added.");
    }

    [HttpPost, Permission(Permissions.ProvidentFundManage)]
    public async Task<IActionResult> DeleteEntry(int id, int employeeId, bool toWithdrawals = false)
    {
        if (await fund.DeleteEntryAsync(id) is { } error) Error(error); else Success("Entry removed.");
        return toWithdrawals ? RedirectToAction(nameof(Withdrawals)) : RedirectToAction(nameof(Ledger), new { id = employeeId });
    }

    // ---- cash withdrawals --------------------------------------------------------------------

    public sealed record WithdrawalLine(ProvidentFundEntry Entry, Employee Employee);

    /// <summary>
    /// Cash withdrawals: the form to enter one for a member, and every withdrawal so far (entered here
    /// or in the imported history), newest first. Each one is the Cash Withdrawal column of the ledger.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Withdrawals(int? employeeId, DateOnly? from, DateOnly? to)
    {
        var ledgers = await fund.LedgersAsync();
        var members = await MembersAsync(ledgers.Keys, null, null, null);
        ViewBag.Members = members.Select(e => (Employee: e, Balance: ledgers[e.Id].Sum(r => r.Change))).ToList();
        (ViewBag.EmployeeId, ViewBag.From, ViewBag.To) = (employeeId, from, to);

        var visible = members.Select(e => e.Id).ToList();
        var query = db.ProvidentFundEntries.Include(x => x.Employee).Where(x => x.Withdrawal > 0 && visible.Contains(x.EmployeeId));
        if (employeeId is not null) query = query.Where(x => x.EmployeeId == employeeId);
        if (from is not null) query = query.Where(x => x.Date >= from);
        if (to is not null) query = query.Where(x => x.Date <= to);
        var lines = await query.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(1000).ToListAsync();
        return View(lines.Select(x => new WithdrawalLine(x, x.Employee!)).ToList());
    }

    [HttpPost, Permission(Permissions.ProvidentFundManage)]
    public async Task<IActionResult> Withdrawals(int employeeId, DateOnly date, decimal amount, string? note)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId)) Error("Choose the employee.");
        else await AddAsync(employeeId, ProvidentFundEntryKind.Withdrawal, date, amount, note);
        return RedirectToAction(nameof(Withdrawals), new { employeeId = employeeId > 0 ? employeeId : (int?)null });
    }

    internal static string Kind(ProvidentFundEntryKind kind) => kind switch
    {
        ProvidentFundEntryKind.Profit => "Profit", ProvidentFundEntryKind.Markup => "Loan markup",
        ProvidentFundEntryKind.Withdrawal => "Cash withdrawal", _ => "History"
    };

    // ---- year end ----------------------------------------------------------------------------

    /// <summary>The year's profit and loan markup, for every member at once, dated the financial year's last day.</summary>
    [HttpGet, Permission(Permissions.ProvidentFundManage), AllEmployees]
    public async Task<IActionResult> YearEnd(DateOnly? date)
    {
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        var today = DateOnly.FromDateTime(DateTime.Today);
        // The last financial year end that has passed: 30 June for a July–June year.
        var end = new DateOnly(today.Year, company.FiscalYearStartMonth, 1).AddDays(-1);
        if (end > today) end = end.AddYears(-1);
        var on = date ?? end;
        var ledgers = await fund.LedgersAsync();
        var members = await MembersAsync(ledgers.Keys, null, null, null);
        ViewBag.Date = on;
        return View(members.Select(e => (e, Balance: ledgers[e.Id].Where(r => r.Date <= on).Sum(r => r.Change),
            Already: ledgers[e.Id].Where(r => r.Date == on).Sum(r => r.Profit))).ToList());
    }

    [HttpPost, Permission(Permissions.ProvidentFundManage), AllEmployees]
    public async Task<IActionResult> YearEnd(DateOnly date, Dictionary<int, decimal?>? profit, Dictionary<int, decimal?>? markup)
    {
        var ids = (await db.Employees.Select(e => e.Id).ToListAsync()).ToHashSet();
        var added = 0;
        foreach (var (employeeId, amount) in profit ?? [])
            if (amount is > 0 && ids.Contains(employeeId))
            {
                db.ProvidentFundEntries.Add(new ProvidentFundEntry { EmployeeId = employeeId, Kind = ProvidentFundEntryKind.Profit, Date = date, Profit = amount.Value, Note = "Year-end profit", RecordedBy = CurrentUserName });
                added++;
            }
        foreach (var (employeeId, amount) in markup ?? [])
            if (amount is > 0 && ids.Contains(employeeId))
            {
                db.ProvidentFundEntries.Add(new ProvidentFundEntry { EmployeeId = employeeId, Kind = ProvidentFundEntryKind.Markup, Date = date, Markup = amount.Value, Note = "Loan markup", RecordedBy = CurrentUserName });
                added++;
            }
        if (added == 0) { Error("Enter at least one profit or markup."); return RedirectToAction(nameof(YearEnd), new { date }); }
        await db.SaveChangesAsync();
        Success($"{added} year-end entr{(added == 1 ? "y" : "ies")} added on {Ui.Date(date)}.");
        return RedirectToAction(nameof(Index));
    }

    // ---- import and settings -----------------------------------------------------------------

    [HttpGet, Permission(Permissions.ProvidentFundManage), AllEmployees]
    public async Task<IActionResult> Import()
    {
        ViewBag.Settings = await fund.SettingsAsync();
        return View();
    }

    [HttpPost, Permission(Permissions.ProvidentFundManage), AllEmployees, RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> Import(IFormFile? file, bool replace)
    {
        ViewBag.Settings = await fund.SettingsAsync();
        if (file is null || file.Length == 0) { Error("Choose the Excel file."); return View(); }
        await using var stream = file.OpenReadStream();
        var result = await importer.ImportAsync(stream, replace, CurrentUserName);
        if (result.Errors.Count > 0) { ViewBag.Errors = result.Errors; return View(); }
        db.AddAuditEvent(AuditAction.Imported, $"Provident fund history {file.FileName}: {result.Rows} rows for {result.Employees} employees", CompanyId);
        await db.SaveChangesAsync();
        Success($"{result.Rows} history rows imported for {result.Employees} employee(s).");
        // PF loans the history shows still owed: ask for their instalment plans here, before anything else.
        var historyLoans = await fund.HistoryLoansWithoutPlanAsync(result.EmployeeIds);
        if (historyLoans.Count == 0 && result.Warnings is not { Count: > 0 }) return RedirectToAction(nameof(Index));
        ViewBag.HistoryLoans = historyLoans;
        ViewBag.Warnings = result.Warnings;
        return View();
    }

    [Permission(Permissions.ProvidentFundManage)]
    public IActionResult Template() =>
        File(ProvidentFundImporter.Template(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "provident-fund-history.xlsx");

    [HttpGet, Permission(Permissions.ProvidentFundManage)]
    public async Task<IActionResult> Settings()
    {
        ViewBag.Deductions = await db.PayComponents.Where(c => c.IsActive && c.Kind == ComponentKind.Deduction).OrderBy(c => c.DisplayOrder).ToListAsync();
        ViewBag.Employer = await db.PayComponents.Where(c => c.Kind == ComponentKind.EmployerContribution).OrderBy(c => c.DisplayOrder).ToListAsync();
        ViewBag.FirstRun = await db.PayrollRuns.Where(r => r.Status == PayrollRunStatus.Approved || r.Status == PayrollRunStatus.Paid).MinAsync(r => (DateOnly?)r.PeriodStart);
        return View(await fund.SettingsAsync());
    }

    [HttpPost, Permission(Permissions.ProvidentFundManage)]
    public async Task<IActionResult> Settings(int? employeeComponentId, int? employerComponentId, string? payrollFrom, string? signatures)
    {
        var s = await fund.SettingsAsync();
        if (employeeComponentId is not null && !await db.PayComponents.AnyAsync(c => c.Id == employeeComponentId && c.Kind == ComponentKind.Deduction)) { Error("Choose the deduction."); return RedirectToAction(nameof(Settings)); }
        if (employerComponentId is not null && !await db.PayComponents.AnyAsync(c => c.Id == employerComponentId && c.Kind == ComponentKind.EmployerContribution)) { Error("Choose the employer contribution."); return RedirectToAction(nameof(Settings)); }
        s.EmployeeComponentId = employeeComponentId;
        s.EmployerComponentId = employerComponentId;
        // A month input: "2026-09".
        s.PayrollFrom = DateOnly.TryParseExact((payrollFrom ?? "") + "-01", "yyyy-MM-dd", out var from) ? from : null;
        s.Signatures = string.Join("\n", (signatures ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5));
        await db.SaveChangesAsync();
        Success("Provident fund settings saved.");
        return RedirectToAction(nameof(Index));
    }
}
