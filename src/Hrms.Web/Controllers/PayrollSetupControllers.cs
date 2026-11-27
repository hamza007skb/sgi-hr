using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.PaySetupView)]
[Route("setup/pay-components/{action=Index}/{id?}")]
public class PayComponentsController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index()
    {
        var components = await db.PayComponents.OrderBy(c => c.Kind).ThenBy(c => c.DisplayOrder).ToListAsync();
        ViewBag.PlanErrors = PayrollEngine.Plan(components).Errors;
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        return View(components);
    }

    [HttpGet, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int? id)
    {
        await Lookups(id);
        if (id is null) return View(new PayComponent { Kind = ComponentKind.Earning, Calculation = ComponentCalculation.Fixed, DisplayOrder = 50 });
        return await db.PayComponents.FindAsync(id) is { } c ? View(c) : NotFound();
    }

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int id, [Bind("Name,Code,Kind,Calculation,DefaultAmount,Percentage,BaseCode,FormulaText,IsTaxable,ProrateByAttendance,DisplayOrder,AppliesTo,IsActive")] PayComponent input)
    {
        input.Code = (input.Code ?? "").Trim().ToUpperInvariant().Replace(' ', '_');
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(input.Code, "^[A-Z][A-Z0-9_]{1,29}$"))
            ModelState.AddModelError(nameof(input.Code), "2–30 characters: letters, digits and _, starting with a letter.");
        else if (PayrollEngine.SystemVariables.ContainsKey(input.Code) || input.Code.EndsWith("_EARNED") || input.Code is "ADJ" or "LOAN" or "AND" or "OR" or "NOT" or "IF" or "MIN" or "MAX" or "ROUND")
            ModelState.AddModelError(nameof(input.Code), "That name is reserved.");
        else if (await db.PayComponents.AnyAsync(c => c.Code == input.Code && c.Id != id))
            ModelState.AddModelError(nameof(input.Code), "Another component uses this code.");
        if (input.Calculation == ComponentCalculation.IncomeTax && input.Kind != ComponentKind.Deduction)
            ModelState.AddModelError(nameof(input.Calculation), "Income tax must be a deduction.");
        if (input.Percentage < 0 || input.Percentage > 1000) ModelState.AddModelError(nameof(input.Percentage), "Enter a percentage from 0 to 1,000.");
        else if (decimal.Round(input.Percentage, 3) != input.Percentage) ModelState.AddModelError(nameof(input.Percentage), "Use up to 3 decimal places, e.g. 8.333.");
        if (input.Kind != ComponentKind.Earning) input.IsTaxable = false;

        PayComponent? original = id == 0 ? null : await db.PayComponents.FindAsync(id);
        if (id != 0 && original is null) return NotFound();
        if (original is not null && original.Code != input.Code && await IsReferencedAsync(original.Code, id))
            ModelState.AddModelError(nameof(input.Code), $"Other formulas use {original.Code}; update them before renaming it.");

        if (ModelState.IsValid)
        {
            // Validate the whole set as it would be after this change: catches cycles and broken references.
            var all = await db.PayComponents.AsNoTracking().Where(c => c.Id != id).ToListAsync();
            var candidate = new PayComponent();
            Copy(input, candidate);
            candidate.Id = id == 0 ? -1 : id;
            all.Add(candidate);
            foreach (var e in PayrollEngine.Plan(all).Errors) ModelState.AddModelError("", e);
        }
        if (!ModelState.IsValid) { input.Id = id; await Lookups(id); return View(input); }

        var c = original ?? db.PayComponents.Add(new PayComponent()).Entity;
        Copy(input, c);
        await db.SaveChangesAsync();
        Success($"{c.Name} saved. It applies from the next payroll calculation.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await db.PayComponents.FindAsync(id);
        if (c is null) return NotFound();
        if (await db.PayslipLines.AnyAsync(l => l.PayComponentId == id) || await db.EmployeeSalaryLines.AnyAsync(l => l.PayComponentId == id))
            Error($"{c.Name} has been used on payslips or salaries. Deactivate it instead.");
        else if (await IsReferencedAsync(c.Code, id)) Error($"Other formulas use {c.Code}.");
        else { db.PayComponents.Remove(c); await db.SaveChangesAsync(); Success($"{c.Name} deleted."); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Policy(PayrollDaysBasis payrollDaysBasis, int latesPerDayDeducted, bool missingPunchIsUnpaid, int payrollDecimals, SalarySystem salarySystem = SalarySystem.Individual)
    {
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        company.PayrollDaysBasis = payrollDaysBasis;
        company.LatesPerDayDeducted = Math.Clamp(latesPerDayDeducted, 0, 31);
        company.MissingPunchIsUnpaid = missingPunchIsUnpaid;
        company.PayrollDecimals = payrollDecimals == 2 ? 2 : 0;
        // Only changes how new salaries are offered; everyone keeps the basis their current salary is on.
        company.SalarySystem = Enum.IsDefined(salarySystem) ? salarySystem : SalarySystem.Individual;
        await db.SaveChangesAsync();
        Success("Payroll policy saved. It applies from the next calculation.");
        return RedirectToAction(nameof(Index));
    }

    private static void Copy(PayComponent from, PayComponent to)
    {
        (to.Name, to.Code, to.Kind, to.Calculation) = (from.Name.Trim(), from.Code, from.Kind, from.Calculation);
        (to.DefaultAmount, to.Percentage) = (from.DefaultAmount, from.Percentage);
        to.BaseCode = string.IsNullOrWhiteSpace(from.BaseCode) ? null : from.BaseCode.Trim().ToUpperInvariant();
        to.FormulaText = string.IsNullOrWhiteSpace(from.FormulaText) ? null : from.FormulaText.Trim();
        (to.IsTaxable, to.ProrateByAttendance, to.DisplayOrder, to.IsActive) = (from.IsTaxable, from.ProrateByAttendance, from.DisplayOrder, from.IsActive);
        to.AppliesTo = Enum.IsDefined(from.AppliesTo) ? from.AppliesTo : ComponentAppliesTo.Everyone;
    }

    private async Task<bool> IsReferencedAsync(string code, int exceptId)
    {
        var others = await db.PayComponents.Where(c => c.Id != exceptId && c.IsActive).ToListAsync();
        return others.Any(o => (o.Calculation == ComponentCalculation.PercentOf && string.Equals(o.BaseCode, code, StringComparison.OrdinalIgnoreCase))
            || (o.Calculation == ComponentCalculation.Formula && Formula.TryParse(o.FormulaText ?? "", out var f, out _)
                && (f!.Variables.Contains(code) || f.Variables.Contains(code + "_EARNED"))));
    }

    private async Task Lookups(int? id) =>
        ViewBag.Codes = await db.PayComponents.Where(c => c.Id != id && c.IsActive).OrderBy(c => c.Kind).ThenBy(c => c.DisplayOrder).Select(c => new { c.Code, c.Name, c.Kind }).ToListAsync();
}

[Permission(Permissions.PaySetupView)]
[Route("setup/tax/{action=Index}/{id?}")]
public class TaxTablesController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index() => View(await db.TaxTables.Include(t => t.Brackets).OrderByDescending(t => t.EffectiveFrom).ToListAsync());

    [HttpGet, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int? id, int? copyFrom, int? incomeMonths, int? deductionMonths)
    {
        if (id is null && copyFrom is not null)
        {
            // A new table starting after the last approved month, with the old one's brackets: how a
            // table that approved payroll used is changed.
            var source = await db.TaxTables.Include(x => x.Brackets).FirstOrDefaultAsync(x => x.Id == copyFrom);
            if (source is null) return NotFound();
            return View(new TaxTable
            {
                Name = source.Name, Notes = source.Notes, EffectiveFrom = await FirstOpenDayAsync(),
                IncomeMonths = incomeMonths ?? source.IncomeMonths, DeductionMonths = deductionMonths ?? source.DeductionMonths,
                Brackets = source.Brackets.OrderBy(b => b.From).Select(b => new TaxBracket { From = b.From, To = b.To, FixedAmount = b.FixedAmount, RatePercent = b.RatePercent }).ToList()
            });
        }
        if (id is null) return View(new TaxTable { EffectiveFrom = new DateOnly(DateTime.Today.Year, 1, 1), Brackets = [new() { From = 0 }] });
        var t = await db.TaxTables.Include(x => x.Brackets).FirstOrDefaultAsync(x => x.Id == id);
        return t is null ? NotFound() : View(t);
    }

    /// <summary>The day after the last approved or paid payroll month: the earliest a changed table can start.</summary>
    private async Task<DateOnly> FirstOpenDayAsync() =>
        await db.PayrollRuns.Where(r => r.Status == PayrollRunStatus.Approved || r.Status == PayrollRunStatus.Paid)
            .MaxAsync(r => (DateOnly?)r.PeriodEnd) is { } last ? last.AddDays(1) : new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int id, string name, DateOnly effectiveFrom, string? notes, int? incomeMonths, int? deductionMonths,
        List<decimal?> from, List<decimal?> to, List<decimal?> fixedAmount, List<decimal?> rate)
    {
        var brackets = new List<TaxBracket>();
        for (var i = 0; i < from.Count; i++)
        {
            if (from[i] is null && rate.ElementAtOrDefault(i) is null) continue; // blank row
            brackets.Add(new TaxBracket { From = from[i] ?? 0, To = to.ElementAtOrDefault(i), FixedAmount = fixedAmount.ElementAtOrDefault(i) ?? 0, RatePercent = rate.ElementAtOrDefault(i) ?? 0 });
        }
        var errors = TaxCalculator.Validate(brackets);
        if (string.IsNullOrWhiteSpace(name)) errors.Insert(0, "Give the table a name.");
        var (months, over) = (incomeMonths ?? 12, deductionMonths ?? 12);
        if (months is < 1 or > 24) errors.Add("Months of pay in the year must be from 1 to 24 (12, or 16 with four bonuses).");
        if (over is < 1 or > 24) errors.Add("Enter the months the tax is deducted over, from 1 to 24 (usually 12).");
        if (await db.TaxTables.AnyAsync(t => t.EffectiveFrom == effectiveFrom && t.Id != id)) errors.Insert(0, $"Another table already starts on {Ui.Date(effectiveFrom)}.");
        var original = id == 0 ? null : await db.TaxTables.Where(t => t.Id == id).Select(t => (DateOnly?)t.EffectiveFrom).FirstOrDefaultAsync();
        var since = original is { } o && o < effectiveFrom ? o : effectiveFrom;
        if (original is not null && await db.PayrollRuns.AnyAsync(r => (r.Status == PayrollRunStatus.Approved || r.Status == PayrollRunStatus.Paid) && r.PeriodEnd >= since))
        {
            // Approved payslips were worked out with this table; changing it would leave them unexplained.
            var start = await FirstOpenDayAsync();
            errors.Add($"Payroll up to {Ui.Date(start.AddDays(-1))} is approved under this table, so it can't be changed. " +
                $"Save the change as a new table starting {Ui.Date(start)} instead; the old one stays for the months already paid.");
            ViewBag.CopyUrl = Url.Action(nameof(Edit), new { id = (int?)null, copyFrom = id, incomeMonths, deductionMonths });
            ViewBag.CopyStart = start;
        }
        var table = id == 0 ? new TaxTable() : await db.TaxTables.Include(t => t.Brackets).FirstOrDefaultAsync(t => t.Id == id);
        if (table is null) return NotFound();
        if (errors.Count > 0)
        {
            foreach (var e in errors) ModelState.AddModelError("", e);
            return View(new TaxTable { Id = id, Name = name, EffectiveFrom = effectiveFrom, Notes = notes, IncomeMonths = months, DeductionMonths = over, Brackets = brackets });
        }

        (table.Name, table.EffectiveFrom, table.Notes, table.IncomeMonths, table.DeductionMonths) = (name.Trim(), effectiveFrom, notes, months, over);
        db.TaxBrackets.RemoveRange(table.Brackets);
        table.Brackets = brackets.OrderBy(b => b.From).ToList();
        if (id == 0) db.TaxTables.Add(table);
        await db.SaveChangesAsync();
        Success($"Tax table '{table.Name}' saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var t = await db.TaxTables.FirstOrDefaultAsync(x => x.Id == id);
        if (t is null) return NotFound();
        if (await db.PayrollRuns.AnyAsync(r => (r.Status == PayrollRunStatus.Approved || r.Status == PayrollRunStatus.Paid) && r.PeriodEnd >= t.EffectiveFrom))
            Error("Approved payroll has used this table, so it is kept for the record.");
        else { db.TaxTables.Remove(t); await db.SaveChangesAsync(); Success("Tax table deleted."); }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Quick check of a table: what tax does a given monthly taxable income attract?</summary>
    [HttpGet]
    public async Task<IActionResult> Try(int id, decimal monthly)
    {
        var t = await db.TaxTables.Include(x => x.Brackets).FirstOrDefaultAsync(x => x.Id == id);
        if (t is null) return NotFound();
        return Json(new
        {
            annualIncome = TaxCalculator.AnnualIncome(t, monthly), annualTax = TaxCalculator.AnnualLiability(t, monthly),
            monthlyTax = Math.Round(TaxCalculator.MonthlyTax(t, monthly), 2), t.IncomeMonths, t.DeductionMonths
        });
    }
}

/// <summary>The expenses staff may claim: a limit per month or per financial year, set per employee on their Benefits tab or one month's gross salary for everyone.</summary>
[Permission(Permissions.PaySetupView)]
[Route("setup/expense-heads/{action=Index}/{id?}")]
public class ExpenseHeadsController(HrmsDbContext db) : AppController
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await db.EmployeeExpenseLimits.Where(l => l.MonthlyLimit > 0 && l.Employee!.Status != EmployeeStatus.Separated)
            .GroupBy(l => l.ExpenseHeadId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(await db.ExpenseHeads.OrderBy(h => h.DisplayOrder).ThenBy(h => h.Name).ToListAsync());
    }

    [HttpGet, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int? id) =>
        id is null ? View(new ExpenseHead { DisplayOrder = (await db.ExpenseHeads.MaxAsync(h => (int?)h.DisplayOrder) ?? 0) + 10 })
            : await db.ExpenseHeads.FindAsync(id) is { } h ? View(h) : NotFound();

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Edit(int id, [Bind("Name,Unit,LimitPeriod,LimitIsGrossSalary,StrictLimit,DisplayOrder,IsActive")] ExpenseHead input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) ModelState.AddModelError(nameof(input.Name), "Name is required.");
        else if (await db.ExpenseHeads.AnyAsync(h => h.Name == input.Name.Trim() && h.Id != id)) ModelState.AddModelError(nameof(input.Name), "This expense head already exists.");
        if (!Enum.IsDefined(input.Unit)) ModelState.AddModelError(nameof(input.Unit), "Choose how the limit is counted.");
        if (!Enum.IsDefined(input.LimitPeriod)) ModelState.AddModelError(nameof(input.LimitPeriod), "Choose what the limit covers.");
        if (input.LimitIsGrossSalary && input.Unit != ExpenseUnit.Amount) ModelState.AddModelError(nameof(input.LimitIsGrossSalary), "A limit of one month's gross salary is counted in money, not litres.");
        if (!ModelState.IsValid) { input.Id = id; return View(input); }

        var h = id == 0 ? db.ExpenseHeads.Add(new ExpenseHead()).Entity : await db.ExpenseHeads.FindAsync(id);
        if (h is null) return NotFound();
        (h.Name, h.Unit, h.DisplayOrder, h.IsActive) = (input.Name.Trim(), input.Unit, input.DisplayOrder, input.IsActive);
        (h.LimitPeriod, h.LimitIsGrossSalary, h.StrictLimit) = (input.LimitPeriod, input.LimitIsGrossSalary, input.StrictLimit);
        await db.SaveChangesAsync();
        Success($"Expense head '{h.Name}' saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, Permission(Permissions.PaySetupManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var h = await db.ExpenseHeads.FindAsync(id);
        if (h is null) return NotFound();
        if (await db.EmployeeExpenseLimits.AnyAsync(l => l.ExpenseHeadId == id)) Error($"Employees have limits for '{h.Name}'. Deactivate it instead.");
        else if (await db.Expenses.AnyAsync(x => x.ExpenseHeadId == id)) Error($"Expenses have been recorded for '{h.Name}'. Deactivate it instead.");
        else { db.ExpenseHeads.Remove(h); await db.SaveChangesAsync(); Success($"Expense head '{h.Name}' deleted."); }
        return RedirectToAction(nameof(Index));
    }
}
