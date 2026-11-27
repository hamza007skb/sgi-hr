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
/// Expenses → Branch imprest: cash handed to someone at a branch for its running costs. HR picks
/// the branch, then one of its people, and records the amount with remarks.
/// </summary>
[Permission(Permissions.ExpensesView)]
[Route("expenses/imprest/{action=Index}/{id?}")]
public class ImprestsController(HrmsDbContext db, ImprestService imprests) : AppController
{
    private static (int Year, int Month) MonthOr(int? year, int? month)
    {
        var today = DateTime.Today;
        return year is >= 2000 and <= 2100 && month is >= 1 and <= 12 ? (year.Value, month.Value) : (today.Year, today.Month);
    }

    private IQueryable<Imprest> Month(int year, int month, int? branchId)
    {
        var (from, to) = (new DateOnly(year, month, 1), new DateOnly(year, month, 1).AddMonths(1));
        var q = db.Imprests.Include(x => x.Branch).Include(x => x.Employee).ThenInclude(e => e!.Designation)
            .Include(x => x.Employee).ThenInclude(e => e!.Department).Where(x => x.Date >= from && x.Date < to);
        return branchId is null ? q : q.Where(x => x.BranchId == branchId);
    }

    public async Task<IActionResult> Index(int? year, int? month, int? branchId)
    {
        var (y, m) = MonthOr(year, month);
        ViewBag.Year = y;
        ViewBag.Month = m;
        ViewBag.BranchId = branchId;
        ViewBag.Branches = new SelectList(await db.Branches.OrderBy(b => b.Name).ToListAsync(), "Id", "Name", branchId);
        return View(await Month(y, m, branchId).OrderBy(x => x.Date).ThenBy(x => x.Id).ToListAsync());
    }

    [Permission(Permissions.ExpensesManage)]
    public async Task<IActionResult> Edit(int? id, int? branchId)
    {
        if (id is null) return await FormView(new ImprestForm { BranchId = branchId ?? 0, Date = DateOnly.FromDateTime(DateTime.Today) });
        var x = await db.Imprests.FirstOrDefaultAsync(x => x.Id == id);
        return x is null ? NotFound() : await FormView(ImprestForm.From(x));
    }

    [HttpPost, Permission(Permissions.ExpensesManage)]
    public async Task<IActionResult> Edit(int? id, ImprestForm form, string? next)
    {
        Imprest? existing = null;
        if (id is not null && (existing = await db.Imprests.FirstOrDefaultAsync(x => x.Id == id)) is null) return NotFound();
        if (!ModelState.IsValid) return await FormView(form, "Check the highlighted fields.");
        var (saved, error) = await imprests.SaveAsync(existing, new ImprestInput(form.BranchId, form.EmployeeId, form.Date, form.Amount ?? 0, form.Remarks), CurrentUserName);
        if (saved is null) return await FormView(form, error);
        var who = await db.Employees.Where(e => e.Id == saved.EmployeeId).Select(e => e.FirstName + " " + e.LastName).SingleAsync();
        Success($"Imprest of {Ui.Money(saved.Amount)} to {who.Trim()} {(existing is null ? "recorded" : "saved")}.");
        return next == "another"
            ? RedirectToAction(nameof(Edit), new { branchId = saved.BranchId })
            : RedirectToAction(nameof(Index), new { year = saved.Date.Year, month = saved.Date.Month, branchId = saved.BranchId });
    }

    private async Task<IActionResult> FormView(ImprestForm form, string? error = null)
    {
        if (error is not null) ViewBag.FormError = error;
        // Inactive branches only for an imprest already given there.
        ViewBag.Branches = new SelectList(await db.Branches.Where(b => b.IsActive || b.Id == form.BranchId).OrderBy(b => b.Name).ToListAsync(), "Id", "Name", form.BranchId);
        // Current staff, sorted into branches on the page; someone who has moved or left still shows on their own old imprest.
        var defaultShift = await db.Shifts.Where(s => s.IsDefault).Select(s => s.Name).FirstOrDefaultAsync();
        var keep = form.Id is null ? 0 : form.EmployeeId;
        var people = await db.Employees.Include(e => e.Department).Include(e => e.Designation).Include(e => e.Shift)
            .Where(e => e.Status != EmployeeStatus.Separated || e.Id == keep)
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ToListAsync();
        ViewBag.People = people.Select(e => new ImprestPerson(e.Id, e.Id == keep ? form.BranchId : e.BranchId, e.EmployeeCode, e.FullName, e.FatherOrSpouseName,
            e.Department?.Name, e.Designation?.Title, e.Shift?.Name ?? defaultShift, Ui.Date(e.DateOfJoining))).ToList();
        ViewBag.Currency = (await db.Companies.SingleAsync(c => c.Id == CompanyId)).CurrencyCode;
        return View("Edit", form);
    }

    [HttpPost, Permission(Permissions.ExpensesManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var x = await db.Imprests.Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == id);
        if (x is null) return NotFound();
        db.Imprests.Remove(x);
        await db.SaveChangesAsync();
        Success($"Imprest of {Ui.Money(x.Amount)} to {x.Employee!.FullName} on {Ui.Date(x.Date)} deleted.");
        return RedirectToAction(nameof(Index), new { year = x.Date.Year, month = x.Date.Month, branchId = x.BranchId });
    }

    /// <summary>The month's imprests in Excel, for the chosen branch or all of them.</summary>
    public async Task<IActionResult> Export(int? year, int? month, int? branchId)
    {
        var (y, m) = MonthOr(year, month);
        var rows = (await Month(y, m, branchId).ToListAsync()).OrderBy(x => x.Branch!.Name).ThenBy(x => x.Date).ThenBy(x => x.Id).ToList();
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Imprest");
        string[] cols = ["Branch", "Date", "Code", "Employee", "Father name", "Department", "Designation", "Amount", "Remarks", "Recorded by"];
        for (var c = 0; c < cols.Length; c++) ws.Cell(1, c + 1).Value = cols[c];
        var row = 2;
        foreach (var x in rows)
        {
            var e = x.Employee!;
            object?[] values = [x.Branch!.Name, x.Date.ToDateTime(TimeOnly.MinValue), e.EmployeeCode, e.FullName, e.FatherOrSpouseName, e.Department?.Name, e.Designation?.Title, x.Amount, x.Remarks, x.RecordedBy];
            for (var c = 0; c < values.Length; c++)
                ws.Cell(row, c + 1).Value = values[c] switch { null => Blank.Value, decimal d => d, DateTime d => d, var v => v.ToString() };
            row++;
        }
        ws.Cell(row, 7).Value = "Total";
        ws.Cell(row, 8).FormulaA1 = $"SUM(H2:H{Math.Max(2, row - 1)})";
        ws.Row(row).Style.Font.Bold = true;
        ws.Row(1).Style.Font.Bold = true;
        ws.Column(2).Style.DateFormat.Format = "dd-MMM-yyyy";
        ws.Column(8).Style.NumberFormat.Format = "#,##0.##";
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(row, 100));
        var stream = new MemoryStream();
        wb.SaveAs(stream);
        stream.Position = 0;
        var title = $"Branch imprest {new DateOnly(y, m, 1):MMMM yyyy}";
        db.AddAuditEvent(AuditAction.Exported, $"{title} (Excel): {rows.Count} imprests, {rows.Sum(x => x.Amount):#,0.##} total", CompanyId, entityType: nameof(Imprest));
        await db.SaveChangesAsync();
        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"branch-imprest-{y}-{m:D2}.xlsx");
    }
}
