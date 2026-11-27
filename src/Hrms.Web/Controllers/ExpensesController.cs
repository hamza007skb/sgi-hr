using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Models;
using Hrms.Web.Services.Expenses;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// Expenses paid back to staff (fuel, mobile…), typed in by HR from the slips staff hand in,
/// against each person's monthly limits, and paid out together once a month.
/// </summary>
[Permission(Permissions.ExpensesView)]
[Route("expenses/{action=Index}/{id?}")]
public class ExpensesController(HrmsDbContext db, ExpenseService expenses, Services.Email.Notifier notify) : AppController
{
    private static (int Year, int Month) MonthOr(int? year, int? month)
    {
        var today = DateTime.Today;
        return year is >= 2000 and <= 2100 && month is >= 1 and <= 12 ? (year.Value, month.Value) : (today.Year, today.Month);
    }

    public async Task<IActionResult> Index(int? year, int? month, string? q)
    {
        var (y, m) = MonthOr(year, month);
        ViewBag.Q = q?.Trim();
        ViewBag.Year = y;
        ViewBag.Month = m;
        ViewBag.Unpaid = await expenses.Unpaid(y, m).CountAsync();
        return View(await expenses.MonthAsync(y, m));
    }

    /// <summary>One person's month: what each limit has left, and every slip.</summary>
    public async Task<IActionResult> Employee(int id, int? year, int? month)
    {
        var employee = await db.Employees.Include(e => e.Department).Include(e => e.Designation).FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null) return NotFound();
        var (y, m) = MonthOr(year, month);
        ViewBag.Year = y;
        ViewBag.Month = m;
        ViewBag.Usage = await expenses.UsageAsync(id, y, m);
        ViewBag.Slips = await db.Expenses.Include(x => x.ExpenseHead).Include(x => x.ExpensePayout)
            .Where(x => x.EmployeeId == id && x.Year == y && x.Month == m).OrderBy(x => x.Date).ThenBy(x => x.Id).ToListAsync();
        // The year to date, month by month.
        var from = new DateOnly(y, m, 1).AddMonths(-11);
        ViewBag.History = (await db.Expenses.Where(x => x.EmployeeId == id && (x.Year > from.Year || (x.Year == from.Year && x.Month >= from.Month)) && (x.Year < y || (x.Year == y && x.Month <= m)))
                .Select(x => new { x.Year, x.Month, x.Quantity, x.Amount, Paid = x.ExpensePayoutId != null || x.FinalSettlementId != null }).ToListAsync())
            .GroupBy(x => new DateOnly(x.Year, x.Month, 1)).OrderByDescending(g => g.Key)
            .Select(g => (Month: g.Key, Slips: g.Count(), Litres: g.Sum(x => x.Quantity ?? 0), Amount: g.Sum(x => x.Amount), Unpaid: g.Where(x => !x.Paid).Sum(x => x.Amount))).ToList();
        return View(employee);
    }

    [Permission(Permissions.ExpensesManage)]
    public async Task<IActionResult> Edit(int? id, int? employeeId, int? year, int? month)
    {
        ExpenseForm form;
        if (id is not null)
        {
            var x = await db.Expenses.FirstOrDefaultAsync(x => x.Id == id);
            if (x is null) return NotFound();
            if (x.ExpensePayoutId is not null || x.FinalSettlementId is not null) { Error("This expense has been paid, so it can't be changed."); return RedirectToAction(nameof(Employee), new { id = x.EmployeeId, year = x.Year, month = x.Month }); }
            form = ExpenseForm.From(x);
        }
        else
        {
            var (y, m) = MonthOr(year, month);
            var today = DateOnly.FromDateTime(DateTime.Today);
            var last = new DateOnly(y, m, 1).AddMonths(1).AddDays(-1);
            form = new ExpenseForm { EmployeeId = employeeId ?? 0, Period = $"{y:D4}-{m:D2}", Date = last < today ? last : today };
            // The head entered last, so a run of fuel slips doesn't need it picked every time.
            if (TempData.Peek("expense.head") is int head) form.ExpenseHeadId = head;
        }
        return await FormView(form);
    }

    [HttpPost, Permission(Permissions.ExpensesManage)]
    public async Task<IActionResult> Edit(int? id, ExpenseForm form, string? next)
    {
        Expense? existing = null;
        if (id is not null && (existing = await db.Expenses.FirstOrDefaultAsync(x => x.Id == id)) is null) return NotFound();
        if (!form.TryMonth(out var year, out var month)) ModelState.AddModelError(nameof(form.Period), "Choose the month it counts against.");
        if (!ModelState.IsValid) return await FormView(form, "Check the highlighted fields.");

        var input = new ExpenseInput(form.EmployeeId, form.ExpenseHeadId, year, month, form.Date, form.Quantity, form.Amount ?? 0, form.Reference, form.Notes, form.OverLimitReason);
        var saved = await expenses.SaveAsync(existing, input, CurrentUserName);
        if (saved.Expense is not { } x)
        {
            form.NeedsReason = saved.NeedsReason;
            return await FormView(form, saved.Error);
        }
        var u = saved.Usage!;
        Success($"{u.Head.Name} {(existing is null ? "recorded" : "saved")}. {u.Period}: {u.Format(u.Used)}"
            + (u.Limit is { } l ? $" of {u.Format(l)} used, {u.Format(Math.Max(0, l - u.Used))} left." : " so far (no limit)."));
        TempData["expense.head"] = x.ExpenseHeadId;
        return next == "another"
            ? RedirectToAction(nameof(Edit), new { employeeId = form.KeepEmployee ? x.EmployeeId : (int?)null, year, month })
            : RedirectToAction(nameof(Employee), new { id = x.EmployeeId, year, month });
    }

    private async Task<IActionResult> FormView(ExpenseForm form, string? error = null)
    {
        if (error is not null) ViewBag.FormError = error;
        // Current staff; someone who has left still shows on their own old expense.
        ViewBag.Employees = new SelectList(await db.Employees.Where(e => e.Status != EmployeeStatus.Separated || e.Id == form.EmployeeId)
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name", form.EmployeeId);
        ViewBag.Heads = await db.ExpenseHeads.Where(h => h.IsActive || h.Id == form.ExpenseHeadId).OrderBy(h => h.DisplayOrder).ThenBy(h => h.Name).ToListAsync();
        ViewBag.Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode;
        return View("Edit", form);
    }

    /// <summary>For the form: what the chosen person has used of each head in the month, so HR sees what's left while typing.</summary>
    [Permission(Permissions.ExpensesManage)]
    public async Task<IActionResult> Usage(int employeeId, string? month, int? exceptId)
    {
        if (!new ExpenseForm { Period = month ?? "" }.TryMonth(out var y, out var m) || !await db.Employees.AnyAsync(e => e.Id == employeeId)) return Json(Array.Empty<object>());
        return Json((await expenses.UsageAsync(employeeId, y, m, exceptId)).Select(u => new
        {
            headId = u.Head.Id, litres = u.InLitres, strict = u.Head.StrictLimit, limit = u.Limit, used = u.Used, amount = u.Amount, slips = u.Slips,
            text = u.Limit is { } l ? $"{u.Format(u.Used)} of {u.Format(l)} used in {u.Period}, {u.Format(Math.Max(0, l - u.Used))} left" + (u.Head.LimitIsGrossSalary ? " (one month's gross salary)" : "") : $"No limit. {u.Format(u.Used)} so far in {u.Period}",
        }));
    }

    [HttpPost, Permission(Permissions.ExpensesManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var x = await db.Expenses.Include(x => x.ExpenseHead).FirstOrDefaultAsync(x => x.Id == id);
        if (x is null) return NotFound();
        if (await expenses.DeleteAsync(x) is { } error) Error(error);
        else Success($"{x.ExpenseHead!.Name} slip of {Ui.Money(x.Amount)} deleted.");
        return RedirectToAction(nameof(Employee), new { id = x.EmployeeId, year = x.Year, month = x.Month });
    }

    // ---- payouts -------------------------------------------------------------------------------

    /// <summary>The head asked for, or the first with something waiting (else the first in use).</summary>
    private static HeadPending? Chosen(List<HeadPending> heads, int? headId) =>
        heads.FirstOrDefault(h => h.Head.Id == headId) ?? heads.FirstOrDefault(h => h.Slips > 0) ?? heads.FirstOrDefault();

    /// <summary>
    /// Past payouts, and what paying the chosen month would pay now, one head at a time: fuel,
    /// medical and the rest are each paid, printed and sent to the bank on their own.
    /// </summary>
    public async Task<IActionResult> Payouts(int? year, int? month, int? headId)
    {
        var (y, m) = MonthOr(year, month);
        var heads = await expenses.PendingByHeadAsync(y, m);
        var chosen = Chosen(heads, headId);
        ViewBag.Year = y;
        ViewBag.Month = m;
        ViewBag.Heads = heads;
        ViewBag.Head = chosen;
        ViewBag.Pending = chosen is null ? new List<PayoutRow>() : await expenses.PreviewAsync(y, m, chosen.Head.Id);
        return View(await db.ExpensePayouts.OrderByDescending(p => p.PaidOn).ThenByDescending(p => p.Id).Take(36)
            .Select(p => new PayoutSummary(p.Id, p.Year, p.Month, p.PaidOn, p.ExpenseHead == null ? null : p.ExpenseHead.Name, p.Lines.Count, p.Total, p.PaidBy)).ToListAsync());
    }

    [HttpPost, Permission(Permissions.ExpensesPay), AllEmployees]
    public async Task<IActionResult> Pay(int year, int month, int headId, DateOnly paidOn, int count, decimal total, string? notes)
    {
        var (payout, error) = await expenses.PayAsync(year, month, headId, paidOn, count, total, notes, CurrentUserName);
        if (payout is null) { Error(error!); return RedirectToAction(nameof(Payouts), new { year, month, headId }); }
        await notify.ExpensesPaidAsync(payout.Id);
        var head = await db.ExpenseHeads.Where(h => h.Id == headId).Select(h => h.Name).SingleAsync();
        Success($"{head}: {count} slip(s) for {payout.Lines.Count} employee(s), {Ui.Money(payout.Total)} in all, marked paid on {Ui.Date(paidOn)}.");
        return RedirectToAction(nameof(Payout), new { id = payout.Id });
    }

    public async Task<IActionResult> Payout(int id)
    {
        var payout = await db.ExpensePayouts.Include(p => p.ExpenseHead).FirstOrDefaultAsync(p => p.Id == id);
        if (payout is null) return NotFound();
        ViewBag.Lines = await db.ExpensePayoutLines.Include(l => l.Employee).ThenInclude(e => e!.Department)
            .Where(l => l.ExpensePayoutId == id).OrderBy(l => l.Employee!.FirstName).ThenBy(l => l.Employee!.LastName).ToListAsync();
        var slips = await db.Expenses.Where(x => x.ExpensePayoutId == id).Select(x => new { x.EmployeeId, x.ExpenseHeadId, x.ExpenseHead!.Name, x.ExpenseHead.Unit, x.Quantity, x.Amount }).ToListAsync();
        ViewBag.Heads = slips.GroupBy(x => x.EmployeeId).ToDictionary(g => g.Key, g => string.Join(" · ", g.GroupBy(x => (x.Name, x.Unit))
            .Select(h => h.Key.Unit == ExpenseUnit.Litres ? $"{h.Key.Name} {h.Sum(x => x.Quantity ?? 0):#,0.##} L" : $"{h.Key.Name} {h.Sum(x => x.Amount):#,0.##}")));
        // An old payout paid every head together: each can still be printed on its own.
        ViewBag.PrintHeads = slips.Select(x => (Id: x.ExpenseHeadId, x.Name)).Distinct().OrderBy(h => h.Name).ToList();
        return View(payout);
    }

    /// <summary>
    /// The payout sheet to print and sign: a payout made, or what paying the month would pay now
    /// (to be approved first), one head per page, so fuel and medical are never on one sheet.
    /// </summary>
    public async Task<IActionResult> PrintPayout(int? id, int? year, int? month, int? headId)
    {
        var sheets = new List<PayoutSheet>();
        if (id is not null)
        {
            var payout = await db.ExpensePayouts.FirstOrDefaultAsync(p => p.Id == id);
            if (payout is null) return NotFound();
            var slips = await db.Expenses.Include(x => x.ExpenseHead).Include(x => x.Employee).ThenInclude(e => e!.Department)
                .Include(x => x.Employee).ThenInclude(e => e!.Designation)
                .Where(x => x.ExpensePayoutId == id && (headId == null || x.ExpenseHeadId == headId)).ToListAsync();
            var lines = await db.ExpensePayoutLines.Where(l => l.ExpensePayoutId == id).ToDictionaryAsync(l => l.EmployeeId);
            foreach (var h in slips.GroupBy(x => x.ExpenseHead!).OrderBy(g => g.Key.DisplayOrder).ThenBy(g => g.Key.Name))
                sheets.Add(new PayoutSheet(h.Key, new DateOnly(payout.Year, payout.Month, 1), payout.PaidOn, payout.PaidBy, payout.Notes, payout.Id,
                    h.GroupBy(x => x.Employee!).Select(g =>
                    {
                        var l = lines.GetValueOrDefault(g.Key.Id);
                        return new PayoutSheetRow(g.Key, g.Count(), g.Sum(x => x.Quantity ?? 0), g.Sum(x => x.Amount), l?.PaymentMode ?? g.Key.PaymentMode,
                            l?.BankName, l is null ? null : string.IsNullOrWhiteSpace(l.Iban) ? l.BankAccountNo : l.Iban);
                    }).ToList()));
        }
        else
        {
            var (y, m) = MonthOr(year, month);
            var head = await db.ExpenseHeads.FirstOrDefaultAsync(h => h.Id == headId);
            if (head is null) return NotFound();
            var slips = await expenses.Unpaid(y, m, head.Id).Include(x => x.Employee).ThenInclude(e => e!.Department)
                .Include(x => x.Employee).ThenInclude(e => e!.Designation).ToListAsync();
            sheets.Add(new PayoutSheet(head, new DateOnly(y, m, 1), null, null, null, null,
                slips.GroupBy(x => x.Employee!).Select(g => new PayoutSheetRow(g.Key, g.Count(), g.Sum(x => x.Quantity ?? 0), g.Sum(x => x.Amount), g.Key.PaymentMode,
                    g.Key.BankName, string.IsNullOrWhiteSpace(g.Key.Iban) ? g.Key.BankAccountNo : g.Key.Iban)).ToList()));
        }
        foreach (var s in sheets) s.Rows.Sort((a, b) => string.CompareOrdinal(a.Employee.EmployeeCode, b.Employee.EmployeeCode));
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        return View(sheets);
    }

    /// <summary>
    /// The covering letter to the bank sent with the payout's cheque: the accounts to credit, each
    /// with its amount, the total and the total in words. Only people paid by bank transfer are in it.
    /// </summary>
    [Permission(Permissions.ExpensesPay), AllEmployees]
    public async Task<IActionResult> BankLetter(int id)
    {
        var payout = await db.ExpensePayouts.Include(p => p.ExpenseHead).FirstOrDefaultAsync(p => p.Id == id);
        if (payout is null) return NotFound();
        var lines = await db.ExpensePayoutLines.Include(l => l.Employee).Where(l => l.ExpensePayoutId == id).ToListAsync();
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        ViewBag.Company = company;
        // The address as last written, or (the first time) the bank most of these accounts are with.
        ViewBag.To = company.BankLetterTo ?? "The Manager,\n" + (lines.Where(l => !string.IsNullOrWhiteSpace(l.BankName))
            .GroupBy(l => l.BankName!.Trim()).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "") + "\n";
        ViewBag.Lines = lines;
        return View(payout);
    }

    [HttpPost, Permission(Permissions.ExpensesPay), AllEmployees]
    public async Task<IActionResult> BankLetter(int id, string? to, string? chequeNo, DateOnly? chequeDate)
    {
        var payout = await db.ExpensePayouts.FirstOrDefaultAsync(p => p.Id == id);
        if (payout is null) return NotFound();
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        to = string.Join("\n", (to ?? "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0));
        if (to.Length > 300) { Error("Keep the bank's address under 300 characters."); return RedirectToAction(nameof(BankLetter), new { id }); }
        company.BankLetterTo = to.Length == 0 ? null : to;
        payout.ChequeNo = string.IsNullOrWhiteSpace(chequeNo) ? null : chequeNo.Trim()[..Math.Min(30, chequeNo.Trim().Length)];
        payout.ChequeDate = chequeDate;
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(BankLetter), new { id });
    }

    [HttpPost, Permission(Permissions.ExpensesPay), AllEmployees]
    public async Task<IActionResult> Undo(int id)
    {
        var payout = await db.ExpensePayouts.FirstOrDefaultAsync(p => p.Id == id);
        if (payout is null) return NotFound();
        var headId = payout.ExpenseHeadId;
        await expenses.UndoAsync(payout);
        Success($"Payout of {Ui.Money(payout.Total)} undone. Its expenses are unpaid again.");
        return RedirectToAction(nameof(Payouts), new { year = payout.Year, month = payout.Month, headId });
    }

    /// <summary>
    /// Bank transfer list as CSV, in the payroll bank file's layout: a payout already made (from
    /// the accounts it was paid to), or what paying the month's head would pay now.
    /// </summary>
    [Permission(Permissions.ExpensesPay), AllEmployees]
    public async Task<IActionResult> BankFile(int? id, int? year, int? month, int? headId)
    {
        List<(string Code, string Name, string? Title, string? Bank, string? AccountNo, string? Iban, decimal Amount)> rows;
        DateOnly period;
        string what;
        if (id is not null)
        {
            var payout = await db.ExpensePayouts.Include(p => p.ExpenseHead).FirstOrDefaultAsync(p => p.Id == id);
            if (payout is null) return NotFound();
            period = new DateOnly(payout.Year, payout.Month, 1);
            what = payout.ExpenseHead?.Name ?? "Expenses";
            rows = (await db.ExpensePayoutLines.Include(l => l.Employee)
                    .Where(l => l.ExpensePayoutId == id && l.PaymentMode == PaymentMode.BankTransfer && ((l.BankAccountNo != null && l.BankAccountNo != "") || (l.Iban != null && l.Iban != "")))
                    .ToListAsync())
                .Select(l => (l.Employee!.EmployeeCode, l.Employee.FullName, l.BankAccountTitle, l.BankName, l.BankAccountNo, l.Iban, l.Amount)).ToList();
        }
        else
        {
            var (y, m) = MonthOr(year, month);
            var head = await db.ExpenseHeads.FirstOrDefaultAsync(h => h.Id == headId);
            if (head is null) return NotFound();
            period = new DateOnly(y, m, 1);
            what = head.Name;
            rows = (await expenses.PreviewAsync(y, m, head.Id)).Where(r => r.InBankFile)
                .Select(r => (r.Employee.EmployeeCode, r.Employee.FullName, r.Employee.BankAccountTitle, r.Employee.BankName, r.Employee.BankAccountNo, r.Employee.Iban, r.Amount)).ToList();
        }
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeCode,AccountTitle,BankName,AccountNumber,IBAN,Amount,Reference");
        foreach (var r in rows.OrderBy(r => r.Code))
            sb.AppendLine(string.Join(",", PayrollController.Csv(r.Code), PayrollController.Csv(r.Title ?? r.Name), PayrollController.Csv(r.Bank), PayrollController.Csv(r.AccountNo),
                PayrollController.Csv(r.Iban), r.Amount.ToString("0.##", CultureInfo.InvariantCulture), PayrollController.Csv($"{what} {period:MMM yyyy}")));
        db.AddAuditEvent(AuditAction.Exported, $"{what} bank transfer file, {period:MMMM yyyy}: {rows.Count} payments, {rows.Sum(r => r.Amount):#,0.##} total", CompanyId,
            entityType: nameof(ExpensePayout), entityId: id?.ToString());
        await db.SaveChangesAsync();
        var slug = new string(what.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"{slug}-bank-transfer-{period:yyyy-MM}.csv");
    }

    // ---- ledgers -------------------------------------------------------------------------------

    /// <summary>Whether an employee matches what was typed in a search box: every word in the name, code, old code or department.</summary>
    public static bool Matches(Employee e, string? q) =>
        string.IsNullOrWhiteSpace(q) || q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
            e.FullName.Contains(w, StringComparison.OrdinalIgnoreCase) || e.EmployeeCode.Contains(w, StringComparison.OrdinalIgnoreCase)
            || (e.LegacyCode?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false) || (e.Department?.Name.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false));

    /// <summary>Heads in use or ever claimed: the ones a ledger can be shown for.</summary>
    private async Task<List<ExpenseHead>> LedgerHeadsAsync() =>
        await db.ExpenseHeads.Where(h => h.IsActive || db.Expenses.Any(x => x.ExpenseHeadId == h.Id)).OrderBy(h => h.DisplayOrder).ThenBy(h => h.Name).ToListAsync();

    /// <summary>Everyone's ledger of one head (medical, fuel…) from January up to the month, in brief: open one for its slips.</summary>
    public async Task<IActionResult> Ledgers(int? headId, int? year, int? month, string? q)
    {
        var (y, m) = MonthOr(year, month);
        ViewBag.Q = q?.Trim();
        var heads = await LedgerHeadsAsync();
        var head = heads.FirstOrDefault(h => h.Id == headId) ?? heads.FirstOrDefault();
        (ViewBag.Heads, ViewBag.Head, ViewBag.Year, ViewBag.Month) = (heads, head, y, m);
        return View(head is null ? new List<ExpenseLedger>() : await expenses.LedgersAsync(head.Id, y, m));
    }

    /// <summary>One employee's register of one head from January up to the month, to read or print.</summary>
    public async Task<IActionResult> Ledger(int id, int? headId, int? year, int? month)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == id)) return NotFound();
        var (y, m) = MonthOr(year, month);
        var heads = await LedgerHeadsAsync();
        var claimed = await db.Expenses.Where(x => x.EmployeeId == id).Select(x => x.ExpenseHeadId).Distinct().ToListAsync();
        var head = heads.FirstOrDefault(h => h.Id == headId) ?? heads.FirstOrDefault(h => claimed.Contains(h.Id)) ?? heads.FirstOrDefault();
        if (head is null) return RedirectToAction(nameof(Employee), new { id });
        (ViewBag.Heads, ViewBag.Year, ViewBag.Month) = (heads, y, m);
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        return View(await expenses.LedgersAsync(head.Id, y, m, id));
    }

    /// <summary>Every register of one head with slips from January up to the month, one employee a page.</summary>
    public async Task<IActionResult> PrintLedgers(int headId, int? year, int? month)
    {
        var heads = await LedgerHeadsAsync();
        if (heads.FirstOrDefault(h => h.Id == headId) is not { } head) return NotFound();
        var (y, m) = MonthOr(year, month);
        (ViewBag.Heads, ViewBag.Year, ViewBag.Month) = (heads, y, m);
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        return View("Ledger", (await expenses.LedgersAsync(head.Id, y, m)).Where(l => l.Slips > 0).ToList());
    }

    /// <summary>The month's slips, or one payout's, in Excel: every slip, and a summary per employee.</summary>
    public async Task<IActionResult> Export(int? year, int? month, int? payoutId)
    {
        var (y, m) = MonthOr(year, month);
        var q = db.Expenses.Include(x => x.Employee).ThenInclude(e => e!.Department).Include(x => x.ExpenseHead).Include(x => x.ExpensePayout).AsQueryable();
        string title;
        if (payoutId is not null)
        {
            var payout = await db.ExpensePayouts.FirstOrDefaultAsync(p => p.Id == payoutId);
            if (payout is null) return NotFound();
            q = q.Where(x => x.ExpensePayoutId == payoutId);
            title = $"Expense payout {Ui.Date(payout.PaidOn)}";
        }
        else
        {
            q = q.Where(x => x.Year == y && x.Month == m);
            title = $"Expenses {new DateOnly(y, m, 1):MMMM yyyy}";
        }
        var slips = await q.ToListAsync();
        slips = slips.OrderBy(x => x.Employee!.EmployeeCode).ThenBy(x => x.Date).ThenBy(x => x.Id).ToList();
        var limits = await db.EmployeeExpenseLimits.ToListAsync();

        using var wb = new XLWorkbook();
        var heads = slips.Select(x => x.ExpenseHead!).DistinctBy(h => h.Id).OrderBy(h => h.DisplayOrder).ThenBy(h => h.Name).ToList();
        var sum = wb.Worksheets.Add("Summary");
        var col = 1;
        foreach (var h in new[] { "Code", "Employee", "Department" }) sum.Cell(1, col++).Value = h;
        foreach (var h in heads)
        {
            // The limit as set per employee; a yearly one is for the whole financial year, and a gross-salary one (medical) is blank.
            var per = h.LimitPeriod == ExpenseLimitPeriod.Year ? " a year" : "";
            if (h.Unit == ExpenseUnit.Litres) { sum.Cell(1, col++).Value = $"{h.Name} limit (L{per})"; sum.Cell(1, col++).Value = $"{h.Name} litres"; }
            else sum.Cell(1, col++).Value = $"{h.Name} limit{(per == "" ? "" : $" ({per.Trim()})")}";
            sum.Cell(1, col++).Value = $"{h.Name} amount";
        }
        sum.Cell(1, col).Value = "Total";
        var row = 2;
        foreach (var g in slips.GroupBy(x => x.EmployeeId))
        {
            var e = g.First().Employee!;
            col = 1;
            sum.Cell(row, col++).Value = e.EmployeeCode;
            sum.Cell(row, col++).Value = e.FullName;
            sum.Cell(row, col++).Value = e.Department?.Name;
            foreach (var h in heads)
            {
                var mine = g.Where(x => x.ExpenseHeadId == h.Id).ToList();
                var limit = h.LimitIsGrossSalary ? null : limits.FirstOrDefault(l => l.EmployeeId == e.Id && l.ExpenseHeadId == h.Id)?.MonthlyLimit;
                sum.Cell(row, col++).Value = limit is { } l ? l : Blank.Value;
                if (h.Unit == ExpenseUnit.Litres) sum.Cell(row, col++).Value = mine.Sum(x => x.Quantity ?? 0);
                sum.Cell(row, col++).Value = mine.Sum(x => x.Amount);
            }
            sum.Cell(row, col).Value = g.Sum(x => x.Amount);
            row++;
        }
        sum.Cell(row, 2).Value = "Total";
        for (var c = 4; c <= col; c++)
            if (!sum.Cell(1, c).GetString().Contains("limit")) sum.Cell(row, c).FormulaA1 = $"SUM({sum.Cell(2, c).Address}:{sum.Cell(Math.Max(2, row - 1), c).Address})";
        sum.Row(row).Style.Font.Bold = true;
        sum.Range(2, 4, row, col).Style.NumberFormat.Format = "#,##0.##";
        Finish(sum, row);

        var ws = wb.Worksheets.Add("Slips");
        string[] cols = ["Code", "Employee", "Department", "Expense", "Month", "Slip date", "Slip no.", "Litres", "Rate", "Amount", "Over limit because", "Notes", "Recorded by", "Paid on"];
        for (var c = 0; c < cols.Length; c++) ws.Cell(1, c + 1).Value = cols[c];
        row = 2;
        foreach (var x in slips)
        {
            object?[] values = [x.Employee!.EmployeeCode, x.Employee.FullName, x.Employee.Department?.Name, x.ExpenseHead!.Name, new DateOnly(x.Year, x.Month, 1).ToString("MMM yyyy"),
                x.Date.ToDateTime(TimeOnly.MinValue), x.Reference, x.Quantity, x.Rate, x.Amount, x.OverLimitReason, x.Notes, x.RecordedBy, x.ExpensePayout?.PaidOn.ToDateTime(TimeOnly.MinValue)];
            for (var c = 0; c < values.Length; c++)
                ws.Cell(row, c + 1).Value = values[c] switch { null => Blank.Value, decimal d => d, DateTime d => d, var v => v.ToString() };
            row++;
        }
        ws.Column(6).Style.DateFormat.Format = "dd-MMM-yyyy";
        ws.Column(14).Style.DateFormat.Format = "dd-MMM-yyyy";
        ws.Range(2, 8, Math.Max(2, row), 10).Style.NumberFormat.Format = "#,##0.##";
        Finish(ws, row);

        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        db.AddAuditEvent(AuditAction.Exported, $"{title} (Excel): {slips.Count} slips", CompanyId, entityType: nameof(Expense));
        await db.SaveChangesAsync();
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            payoutId is null ? $"expenses-{y}-{m:D2}.xlsx" : $"expense-payout-{payoutId}.xlsx");

        static void Finish(IXLWorksheet sheet, int rows)
        {
            sheet.Row(1).Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(1);
            sheet.SheetView.FreezeColumns(2);
            sheet.Columns().AdjustToContents(1, Math.Min(rows, 100));
        }
    }
}
