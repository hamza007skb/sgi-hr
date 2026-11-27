using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Time;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Payroll;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// Payroll → Leave encashment: unused leave paid out for everyone at once, worked out like a payroll
/// run. Payroll staff change any person's days before approving; the amount follows.
/// </summary>
[Permission(Permissions.PayrollView)]
[Route("payroll/leave-encashment/{action=Index}/{id?}")]
public class LeaveEncashmentController(HrmsDbContext db, LeaveEncashmentService encashment, Services.Access.AccessService access) : AppController
{
    public async Task<IActionResult> Index()
    {
        var runs = await db.LeaveEncashmentRuns.AsNoTracking().Include(r => r.LeaveType).Include(r => r.Branch)
            .OrderByDescending(r => r.Year).ThenByDescending(r => r.Id).Take(60).ToListAsync();
        // Totals of the people this login can see (everyone, for most).
        var ids = runs.Select(r => r.Id).ToList();
        var sums = await db.LeaveEncashmentLines.Where(l => ids.Contains(l.LeaveEncashmentRunId) && l.Days > 0).GroupBy(l => l.LeaveEncashmentRunId)
            .Select(g => new { g.Key, Count = g.Count(), Days = g.Sum(l => l.Days), Amount = g.Sum(l => l.Amount), Tax = g.Sum(l => l.Tax), Net = g.Sum(l => l.NetAmount) }).ToDictionaryAsync(x => x.Key);
        foreach (var r in runs)
        {
            var x = sums.GetValueOrDefault(r.Id);
            (r.EmployeeCount, r.TotalDays, r.TotalAmount, r.TotalTax, r.TotalNet) = (x?.Count ?? 0, x?.Days ?? 0, x?.Amount ?? 0, x?.Tax ?? 0, x?.Net ?? 0);
        }
        await Lookups(null);
        return View(runs);
    }

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Create(EncashmentInput input)
    {
        var (run, error) = await encashment.CreateAsync(input, CurrentUserName);
        if (run is null) { Error(error!); return RedirectToAction(nameof(Index)); }
        if (error is null) Success("Leave encashment worked out. Change anyone's days if needed, then approve."); else Error(error);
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
    public async Task<IActionResult> Settings(int id, EncashmentInput input) =>
        Done(id, await encashment.UpdateAsync(id, input, CurrentUserName), "Settings saved and the encashment worked out again.");

    /// <param name="days">Days to encash per employee id.</param>
    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Days(int id, Dictionary<int, decimal?>? days) =>
        Done(id, await encashment.SetDaysAsync(id, days ?? []), "Days saved.");

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Recalculate(int id) =>
        Done(id, await encashment.CalculateAsync(id, CurrentUserName), "Worked out again from today's leave balances and salaries. Days changed by hand were kept.");

    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees]
    public async Task<IActionResult> Approve(int id) =>
        Done(id, await encashment.ApproveAsync(id, CurrentUserName), "Leave encashment approved. The days have been taken off leave balances.");

    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees]
    public async Task<IActionResult> Reopen(int id) =>
        Done(id, await encashment.ReopenAsync(id), "Leave encashment reopened. The days are back on leave balances.");

    [HttpPost, Permission(Permissions.PayrollPay), AllEmployees]
    public async Task<IActionResult> Paid(int id, DateOnly? paidOn) =>
        Done(id, await encashment.MarkPaidAsync(id, paidOn ?? DateOnly.FromDateTime(DateTime.Today)), "Leave encashment marked as paid.");

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Delete(int id)
    {
        if (await encashment.DeleteAsync(id) is { } error) return Done(id, error, "");
        Success("Leave encashment deleted.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The sheet to print or save as PDF: everyone by branch, with subtotals and signatures.</summary>
    public async Task<IActionResult> Sheet(int id)
    {
        var run = await Load(id);
        if (run is null) return NotFound();
        ViewBag.Lines = (await Lines(id)).Where(l => l.Days > 0).ToList();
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
        var ws = wb.Worksheets.Add("Leave encashment");
        string[] cols = ["Branch", "Code", "Employee", "Designation", "Department", "Left on", "Days worked", "Entitled", "Balance (days)", "Days encashed", "Gross salary", "Per day", "Monthly tax",
            "Amount", "Tax", "Net", "Note", "Payment", "Bank", "Account no.", "IBAN"];
        for (var c = 0; c < cols.Length; c++) ws.Cell(1, c + 1).Value = cols[c];
        var row = 2;
        foreach (var l in lines)
        {
            object?[] values = [l.Branch, l.EmployeeCode, l.EmployeeName, l.Designation, l.Department, l.LeftOn?.ToDateTime(TimeOnly.MinValue), l.DaysEmployed, l.Entitled, l.Balance, l.Days,
                l.MonthlyAmount, l.PerDay, l.MonthlyTax, l.Amount, l.Tax, l.NetAmount,
                l.Message ?? (l.DaysChanged ? "Days changed by hand" : null), l.PaymentMode.Humanize(), l.BankName, l.BankAccountNo, l.Iban];
            for (var c = 0; c < values.Length; c++)
                ws.Cell(row, c + 1).Value = values[c] switch { null => Blank.Value, decimal d => d, int i => i, DateTime d => d, var v => v.ToString() };
            row++;
        }
        ws.Cell(row, 5).Value = "Total";
        foreach (var c in new[] { 10, 14, 15, 16 }) ws.Cell(row, c).FormulaA1 = $"SUM({ws.Cell(2, c).Address}:{ws.Cell(Math.Max(2, row - 1), c).Address})";
        ws.Row(row).Style.Font.Bold = true;
        ws.Row(1).Style.Font.Bold = true;
        ws.Column(6).Style.DateFormat.Format = "dd-MMM-yyyy";
        ws.Range(2, 8, Math.Max(2, row), 16).Style.NumberFormat.Format = "#,##0.##";
        ws.SheetView.FreezeRows(1);
        ws.SheetView.FreezeColumns(3);
        ws.Columns().AdjustToContents(1, Math.Min(row, 100));
        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        db.AddAuditEvent(AuditAction.Exported, $"Leave encashment {LeaveEncashmentService.Name(run)} (Excel): {lines.Count(l => l.Days > 0)} employees, {lines.Sum(l => l.Amount):#,0.##} total",
            CompanyId, entityType: nameof(LeaveEncashmentRun), entityId: id.ToString());
        await db.SaveChangesAsync();
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"leave-encashment-{run.Year}-{id}.xlsx");
    }

    /// <summary>Bank transfer list as CSV, in the payroll bank file's layout. Approved encashments only.</summary>
    [Permission(Permissions.PayrollPay), AllEmployees]
    public async Task<IActionResult> BankFile(int id)
    {
        var run = await Load(id);
        if (run is null) return NotFound();
        if (!run.IsLocked) return Done(id, "Approve the encashment before producing the bank file.", "");
        var lines = (await Lines(id)).Where(InBankFile).OrderBy(l => l.EmployeeCode).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeCode,AccountTitle,BankName,AccountNumber,IBAN,Amount,Reference");
        foreach (var l in lines)
            sb.AppendLine(string.Join(",", PayrollController.Csv(l.EmployeeCode), PayrollController.Csv(l.BankAccountTitle ?? l.EmployeeName), PayrollController.Csv(l.BankName),
                PayrollController.Csv(l.BankAccountNo), PayrollController.Csv(l.Iban), l.NetAmount.ToString("0.##", CultureInfo.InvariantCulture), PayrollController.Csv($"Leave encashment {run.Year}")));
        db.AddAuditEvent(AuditAction.Exported, $"Leave encashment bank file, {LeaveEncashmentService.Name(run)}: {lines.Count} payments, {lines.Sum(l => l.NetAmount):#,0.##} total",
            CompanyId, entityType: nameof(LeaveEncashmentRun), entityId: id.ToString());
        await db.SaveChangesAsync();
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"leave-encashment-bank-transfer-{run.Year}-{id}.csv");
    }

    /// <summary>Paid by bank transfer to an account on file; everyone else is paid by hand.</summary>
    internal static bool InBankFile(LeaveEncashmentLine l) =>
        l.NetAmount > 0 && l.PaymentMode == PaymentMode.BankTransfer && (!string.IsNullOrEmpty(l.BankAccountNo) || !string.IsNullOrEmpty(l.Iban));

    /// <summary>"Gross salary ÷ 30".</summary>
    internal static string Basis(LeaveEncashmentRun run) => $"Gross salary ÷ {run.DaysInMonth:0.##}";

    private Task<LeaveEncashmentRun?> Load(int id) =>
        db.LeaveEncashmentRuns.AsNoTracking().Include(r => r.LeaveType).Include(r => r.Branch).FirstOrDefaultAsync(r => r.Id == id);

    private Task<List<LeaveEncashmentLine>> Lines(int id) =>
        db.LeaveEncashmentLines.AsNoTracking().Where(l => l.LeaveEncashmentRunId == id)
            .OrderBy(l => l.Branch).ThenBy(l => l.Department).ThenBy(l => l.EmployeeName).ToListAsync();

    private async Task Lookups(LeaveEncashmentRun? run)
    {
        var (typeId, branchId) = (run?.LeaveTypeId, run?.BranchId);
        ViewBag.LeaveTypes = (await db.LeaveTypes.Where(t => t.IsActive || t.Id == typeId).OrderBy(t => t.Name).ToListAsync())
            .Where(t => !LeaveCalculator.IsUnlimited(t)).ToList();
        ViewBag.Branches = await db.Branches.Where(b => b.IsActive || b.Id == branchId).OrderBy(b => b.Name).ToListAsync();
    }

    private IActionResult Done(int id, string? error, string success)
    {
        if (error is null) Success(success); else Error(error);
        return RedirectToAction(nameof(Run), new { id });
    }
}
