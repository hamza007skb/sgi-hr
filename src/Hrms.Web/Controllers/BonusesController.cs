using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Payroll;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// Payroll → Bonuses: a bonus for everyone at once, worked out like a payroll run. Payroll staff
/// change any person's number of bonuses before approving; the amount and tax follow.
/// </summary>
[Permission(Permissions.PayrollView)]
[Route("payroll/bonuses/{action=Index}/{id?}")]
public class BonusesController(HrmsDbContext db, BonusService bonuses, Services.Access.AccessService access) : AppController
{
    public async Task<IActionResult> Index()
    {
        var runs = await db.BonusRuns.AsNoTracking().Include(r => r.Branch).OrderByDescending(r => r.Year).ThenByDescending(r => r.Id).Take(60).ToListAsync();
        // Totals of the people this login can see (everyone, for most).
        var ids = runs.Select(r => r.Id).ToList();
        var sums = await db.BonusLines.Where(l => ids.Contains(l.BonusRunId) && l.Bonuses > 0).GroupBy(l => l.BonusRunId)
            .Select(g => new { g.Key, Count = g.Count(), Bonuses = g.Sum(l => l.Bonuses), Amount = g.Sum(l => l.Amount), Tax = g.Sum(l => l.Tax), Net = g.Sum(l => l.NetAmount) })
            .ToDictionaryAsync(x => x.Key);
        foreach (var r in runs)
        {
            var x = sums.GetValueOrDefault(r.Id);
            (r.EmployeeCount, r.TotalBonuses, r.TotalAmount, r.TotalTax, r.TotalNet) = (x?.Count ?? 0, x?.Bonuses ?? 0, x?.Amount ?? 0, x?.Tax ?? 0, x?.Net ?? 0);
        }
        await Lookups(null);
        return View(runs);
    }

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Create(BonusInput input)
    {
        var (run, error) = await bonuses.CreateAsync(input, CurrentUserName);
        if (run is null) { Error(error!); return RedirectToAction(nameof(Index)); }
        if (error is null) Success("Bonus worked out. Change anyone's number of bonuses if needed, then approve."); else Error(error);
        return RedirectToAction(nameof(Run), new { id = run.Id });
    }

    public async Task<IActionResult> Run(int id)
    {
        var run = await Load(id);
        if (run is null) return NotFound();
        ViewBag.Lines = await Lines(id);
        ViewBag.Partial = access.Current.IsDataLimited;
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        ViewBag.Currency = company.CurrencyCode;
        ViewBag.Decimals = company.PayrollDecimals;
        await Lookups(run);
        return View(run);
    }

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Settings(int id, BonusInput input) =>
        Done(id, await bonuses.UpdateAsync(id, input, CurrentUserName), "Settings saved and the bonus worked out again.");

    /// <param name="numbers">Number of bonuses per employee id.</param>
    /// <param name="days">Days paid for per employee id.</param>
    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Numbers(int id, [FromForm(Name = "bonuses")] Dictionary<int, decimal?>? numbers, Dictionary<int, decimal?>? days) =>
        Done(id, await bonuses.SetBonusesAsync(id, numbers ?? [], days ?? []), "Bonuses saved.");

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Recalculate(int id) =>
        Done(id, await bonuses.CalculateAsync(id, CurrentUserName), "Worked out again from today's salaries. Numbers changed by hand were kept.");

    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees]
    public async Task<IActionResult> Approve(int id) =>
        Done(id, await bonuses.ApproveAsync(id, CurrentUserName), "Bonus approved.");

    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees]
    public async Task<IActionResult> Reopen(int id) =>
        Done(id, await bonuses.ReopenAsync(id), "Bonus reopened.");

    [HttpPost, Permission(Permissions.PayrollPay), AllEmployees]
    public async Task<IActionResult> Paid(int id, DateOnly? paidOn) =>
        Done(id, await bonuses.MarkPaidAsync(id, paidOn ?? DateOnly.FromDateTime(DateTime.Today)), "Bonus marked as paid.");

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Delete(int id)
    {
        if (await bonuses.DeleteAsync(id) is { } error) return Done(id, error, "");
        Success("Bonus deleted.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The sheet to print or save as PDF: everyone by branch, with subtotals and signatures.</summary>
    public async Task<IActionResult> Sheet(int id)
    {
        var run = await Load(id);
        if (run is null) return NotFound();
        ViewBag.Lines = (await Lines(id)).Where(l => l.Bonuses > 0).ToList();
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        ViewBag.Partial = access.Current.IsDataLimited;
        return View(run);
    }

    public async Task<IActionResult> Export(int id)
    {
        var run = await Load(id);
        if (run is null) return NotFound();
        var lines = await Lines(id);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Bonus");
        string[] cols = ["Branch", "Code", "Employee", "Designation", "Department", "Left on", "Days employed", "Days paid", "Bonuses", "Gross salary", "Monthly tax",
            "Amount", "Tax", "Net", "Note", "Payment", "Bank", "Account no.", "IBAN"];
        for (var c = 0; c < cols.Length; c++) ws.Cell(1, c + 1).Value = cols[c];
        var row = 2;
        foreach (var l in lines)
        {
            object?[] values = [l.Branch, l.EmployeeCode, l.EmployeeName, l.Designation, l.Department, l.LeftOn?.ToDateTime(TimeOnly.MinValue), l.DaysEmployed, l.Days, l.Bonuses,
                l.MonthlyAmount, l.MonthlyTax, l.Amount, l.Tax, l.NetAmount,
                l.Message ?? (l.BonusesChanged ? "Changed by hand" : null), l.PaymentMode.Humanize(), l.BankName, l.BankAccountNo, l.Iban];
            for (var c = 0; c < values.Length; c++)
                ws.Cell(row, c + 1).Value = values[c] switch { null => Blank.Value, decimal d => d, int i => i, DateTime d => d, var v => v.ToString() };
            row++;
        }
        ws.Cell(row, 5).Value = "Total";
        foreach (var c in new[] { 12, 13, 14 }) ws.Cell(row, c).FormulaA1 = $"SUM({ws.Cell(2, c).Address}:{ws.Cell(Math.Max(2, row - 1), c).Address})";
        ws.Row(row).Style.Font.Bold = true;
        ws.Row(1).Style.Font.Bold = true;
        ws.Column(6).Style.DateFormat.Format = "dd-MMM-yyyy";
        ws.Range(2, 9, Math.Max(2, row), 14).Style.NumberFormat.Format = "#,##0.##";
        ws.SheetView.FreezeRows(1);
        ws.SheetView.FreezeColumns(3);
        ws.Columns().AdjustToContents(1, Math.Min(row, 100));
        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        db.AddAuditEvent(AuditAction.Exported, $"Bonus {BonusService.Name(run)} (Excel): {lines.Count(l => l.Bonuses > 0)} employees, {lines.Sum(l => l.NetAmount):#,0.##} net",
            CompanyId, entityType: nameof(BonusRun), entityId: id.ToString());
        await db.SaveChangesAsync();
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"bonus-{run.Year}-{id}.xlsx");
    }

    /// <summary>Bank transfer list as CSV, in the payroll bank file's layout: the net. Approved bonuses only.</summary>
    [Permission(Permissions.PayrollPay), AllEmployees]
    public async Task<IActionResult> BankFile(int id)
    {
        var run = await Load(id);
        if (run is null) return NotFound();
        if (!run.IsLocked) return Done(id, "Approve the bonus before producing the bank file.", "");
        var lines = (await Lines(id)).Where(InBankFile).OrderBy(l => l.EmployeeCode).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeCode,AccountTitle,BankName,AccountNumber,IBAN,Amount,Reference");
        foreach (var l in lines)
            sb.AppendLine(string.Join(",", PayrollController.Csv(l.EmployeeCode), PayrollController.Csv(l.BankAccountTitle ?? l.EmployeeName), PayrollController.Csv(l.BankName),
                PayrollController.Csv(l.BankAccountNo), PayrollController.Csv(l.Iban), l.NetAmount.ToString("0.##", CultureInfo.InvariantCulture), PayrollController.Csv($"{run.Title} {run.Year}")));
        db.AddAuditEvent(AuditAction.Exported, $"Bonus bank file, {BonusService.Name(run)}: {lines.Count} payments, {lines.Sum(l => l.NetAmount):#,0.##} total",
            CompanyId, entityType: nameof(BonusRun), entityId: id.ToString());
        await db.SaveChangesAsync();
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"bonus-bank-transfer-{run.Year}-{id}.csv");
    }

    /// <summary>Paid by bank transfer to an account on file; everyone else is paid by hand.</summary>
    internal static bool InBankFile(BonusLine l) =>
        l.NetAmount > 0 && l.PaymentMode == PaymentMode.BankTransfer && (!string.IsNullOrEmpty(l.BankAccountNo) || !string.IsNullOrEmpty(l.Iban));

    private Task<BonusRun?> Load(int id) => db.BonusRuns.AsNoTracking().Include(r => r.Branch).FirstOrDefaultAsync(r => r.Id == id);

    private Task<List<BonusLine>> Lines(int id) =>
        db.BonusLines.AsNoTracking().Where(l => l.BonusRunId == id).OrderBy(l => l.Branch).ThenBy(l => l.Department).ThenBy(l => l.EmployeeName).ToListAsync();

    private async Task Lookups(BonusRun? run)
    {
        var branchId = run?.BranchId;
        ViewBag.Branches = await db.Branches.Where(b => b.IsActive || b.Id == branchId).OrderBy(b => b.Name).ToListAsync();
    }

    private IActionResult Done(int id, string? error, string success)
    {
        if (error is null) Success(success); else Error(error);
        return RedirectToAction(nameof(Run), new { id });
    }
}
