using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>The kinds of loan the company gives, each with its payslip text and optional limits.</summary>
[Permission(Permissions.PaySetupView)]
[Route("setup/loan-types/{action=Index}/{id?}")]
public class LoanTypesController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await db.Loans.Where(l => l.Status == LoanStatus.Active)
            .GroupBy(l => l.LoanTypeId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        ViewBag.Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode;
        return View(await db.LoanTypes.OrderBy(t => t.DisplayOrder).ThenBy(t => t.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int? id) =>
        id is null ? View(new LoanType { DisplayOrder = (await db.LoanTypes.MaxAsync(t => (int?)t.DisplayOrder) ?? 0) + 10 })
            : await db.LoanTypes.FindAsync(id) is { } t ? View(t) : NotFound();

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int id, [Bind("Name,PayslipText,MaxAmount,MaxInstallments,MinServiceMonths,FromProvidentFund,DisplayOrder,IsActive")] LoanType input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        else if (await db.LoanTypes.AnyAsync(t => t.Name == input.Name.Trim() && t.Id != id)) ModelState.AddModelError(nameof(input.Name), "This loan type already exists.");
        if (input.MaxAmount is <= 0) ModelState.AddModelError(nameof(input.MaxAmount), "Leave blank for no limit, or enter an amount above 0.");
        if (input.MaxInstallments is < 1 or > 600) ModelState.AddModelError(nameof(input.MaxInstallments), "Leave blank for no limit, or enter 1 to 600.");
        if (input.MinServiceMonths is < 0 or > 600) ModelState.AddModelError(nameof(input.MinServiceMonths), "Leave blank for none, or enter 0 to 600.");
        if (!ModelState.IsValid) { input.Id = id; return View(input); }

        var t = id == 0 ? db.LoanTypes.Add(new LoanType()).Entity : await db.LoanTypes.FindAsync(id);
        if (t is null) return NotFound();
        var name = input.Name.Trim();
        (t.Name, t.MaxAmount, t.MaxInstallments, t.DisplayOrder, t.IsActive) = (name, input.MaxAmount, input.MaxInstallments, input.DisplayOrder, input.IsActive);
        t.FromProvidentFund = input.FromProvidentFund;
        t.PayslipText = string.IsNullOrWhiteSpace(input.PayslipText) ? $"{name} instalment" : input.PayslipText.Trim();
        t.MinServiceMonths = input.MinServiceMonths is 0 ? null : input.MinServiceMonths;
        await db.SaveChangesAsync();
        Success($"Loan type '{t.Name}' saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var t = await db.LoanTypes.FindAsync(id);
        if (t is null) return NotFound();
        if (await db.Loans.AnyAsync(l => l.LoanTypeId == id)) Error($"Loans have been recorded as '{t.Name}'. Deactivate it instead.");
        else { db.LoanTypes.Remove(t); await db.SaveChangesAsync(); Success($"Loan type '{t.Name}' deleted."); }
        return RedirectToAction(nameof(Index));
    }
}
