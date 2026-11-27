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
/// Payroll → Final settlement: one statement for someone who leaves, with their last month's
/// salary, gratuity, provident fund and expenses, less notice not served, loans and assets kept.
/// </summary>
[Permission(Permissions.PayrollView)]
[Route("payroll/final-settlement/{action=Index}/{id?}")]
public class FinalSettlementController(HrmsDbContext db, FinalSettlementService settlements) : AppController
{
    /// <param name="employeeId">Chosen in the new-settlement form, when arriving from an employee's record.</param>
    public async Task<IActionResult> Index(int? employeeId)
    {
        var list = await db.FinalSettlements.AsNoTracking().OrderByDescending(s => s.LeftOn).ThenByDescending(s => s.Id).Take(200).ToListAsync();
        ViewBag.Leavers = await settlements.LeaversAsync();
        ViewBag.EmployeeId = employeeId;
        return View(list);
    }

    /// <summary>From an employee's record: their settlement, or the form to start one.</summary>
    public async Task<IActionResult> Employee(int id)
    {
        var settlement = await db.FinalSettlements.Where(s => s.EmployeeId == id).Select(s => (int?)s.Id).FirstOrDefaultAsync();
        return settlement is { } sid ? RedirectToAction(nameof(Settlement), new { id = sid }) : RedirectToAction(nameof(Index), new { employeeId = id });
    }

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Create(int employeeId)
    {
        var (settlement, error) = await settlements.CreateAsync(employeeId, CurrentUserName);
        if (settlement is null) { Error(error!); return RedirectToAction(nameof(Index)); }
        if (error is null) Success("Final settlement worked out. Check each part, change anything that needs it, then approve."); else Error(error);
        return RedirectToAction(nameof(Settlement), new { id = settlement.Id });
    }

    public async Task<IActionResult> Settlement(int id)
    {
        var s = await Load(id);
        if (s is null) return NotFound();
        await Common(s);
        return View(s);
    }

    /// <param name="assetReturned">Asset line ids ticked as handed back.</param>
    /// <param name="assetDeduction">What to deduct for each asset line not handed back.</param>
    /// <param name="otherKind">Lines added by hand: paid or deducted, with the matching description and amount.</param>
    /// <param name="amount">Salary, loan and expense line amounts by line id; <paramref name="gratuity"/>, <paramref name="noticeDeduction"/>
    /// and <paramref name="pfPayout"/> likewise. Management may decide other figures than those worked out.</param>
    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Save(int id, decimal? unpaidDays, int? noticeDays, decimal? noticeShortDays, decimal? gratuityYears, string? notes,
        int[]? assetIds, int[]? assetReturned, Dictionary<int, decimal?>? assetDeduction,
        SettlementItemKind[]? otherKind, string?[]? otherDescription, decimal?[]? otherAmount,
        Dictionary<int, decimal?>? amount, decimal? gratuity, decimal? noticeDeduction, decimal? pfPayout)
    {
        var returned = (assetReturned ?? []).ToHashSet();
        var assets = (assetIds ?? []).ToDictionary(a => a, a => (returned.Contains(a), assetDeduction?.GetValueOrDefault(a) ?? 0m));
        var other = new List<(SettlementItemKind, string, decimal)>();
        for (var i = 0; i < (otherKind?.Length ?? 0); i++)
        {
            var (description, value) = (otherDescription?.ElementAtOrDefault(i), otherAmount?.ElementAtOrDefault(i));
            if (string.IsNullOrWhiteSpace(description) && value is null) continue; // an empty row
            other.Add((otherKind![i], description ?? "", value ?? 0));
        }
        var edits = new SettlementEdits(unpaidDays, noticeDays, noticeShortDays, gratuityYears, notes, assets, other)
        {
            Amounts = amount ?? [], Gratuity = gratuity, NoticeDeduction = noticeDeduction, PfPayout = pfPayout,
        };
        return Done(id, await settlements.SaveAsync(id, edits, CurrentUserName), "Saved and worked out again.");
    }

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Recalculate(int id) =>
        Done(id, await settlements.CalculateAsync(id, CurrentUserName), "Worked out again from today's salary, attendance, fund, loans and expenses. What you changed by hand was kept.");

    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees]
    public async Task<IActionResult> Approve(int id) =>
        Done(id, await settlements.ApproveAsync(id, CurrentUserName), "Final settlement approved. Loans are recovered, the expenses are paid and the provident fund is paid out.");

    [HttpPost, Permission(Permissions.PayrollApprove), AllEmployees]
    public async Task<IActionResult> Reopen(int id) =>
        Done(id, await settlements.ReopenAsync(id), "Final settlement reopened. The loan recoveries, expense payments and provident fund payout are undone.");

    [HttpPost, Permission(Permissions.PayrollPay), AllEmployees]
    public async Task<IActionResult> Paid(int id, DateOnly? paidOn) =>
        Done(id, await settlements.MarkPaidAsync(id, paidOn ?? DateOnly.FromDateTime(DateTime.Today)), "Final settlement marked as paid.");

    [HttpPost, Permission(Permissions.PayrollManage), AllEmployees]
    public async Task<IActionResult> Delete(int id)
    {
        if (await settlements.DeleteAsync(id) is { } error) return Done(id, error, "");
        Success("Final settlement deleted.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The statement to print or save as PDF, with signatures.</summary>
    public async Task<IActionResult> Statement(int id)
    {
        var s = await Load(id);
        if (s is null) return NotFound();
        await Common(s);
        return View(s);
    }

    private Task<FinalSettlement?> Load(int id) =>
        db.FinalSettlements.AsNoTracking().Include(s => s.Items.OrderBy(i => i.Kind).ThenBy(i => i.DisplayOrder)).FirstOrDefaultAsync(s => s.Id == id);

    private async Task Common(FinalSettlement s)
    {
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        ViewBag.Company = company;
        ViewBag.Currency = company.CurrencyCode;
        // A payroll worked out before the settlement still holding the leaver's month.
        ViewBag.PayrollSlip = s.SalaryPaidInPayroll ? null : await db.Payslips.IgnoreQueryFilters([HrmsDbContext.ScopeFilter]).Include(p => p.PayrollRun)
            .Where(p => p.EmployeeId == s.EmployeeId && p.PayrollRun!.Year == s.LeftOn.Year && p.PayrollRun.Month == s.LeftOn.Month).Select(p => p.PayrollRun).FirstOrDefaultAsync();
    }

    private IActionResult Done(int id, string? error, string success)
    {
        if (error is null) Success(success); else Error(error);
        return RedirectToAction(nameof(Settlement), new { id });
    }
}
