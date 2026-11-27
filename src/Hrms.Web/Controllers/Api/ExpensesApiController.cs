using Hrms.Core.Contracts;
using Hrms.Web.Data;
using Hrms.Web.Services.Expenses;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>
/// The signed-in employee's own expenses, read-only: HR records the slips, the app shows what each
/// limit has left, what was claimed and when it was paid.
/// </summary>
[Route("api/v1/expenses")]
public class ExpensesApiController(HrmsDbContext db, ExpenseService expenses) : EmployeeApiController
{
    [HttpGet]
    public async Task<MyExpensesDto> Mine(int? year, int? month)
    {
        var today = DateTime.Today;
        var (y, m) = year is >= 2000 and <= 2100 && month is >= 1 and <= 12 ? (year.Value, month.Value) : (today.Year, today.Month);
        var limits = (await expenses.UsageAsync(Me, y, m)).Select(u => new ExpenseUsageDto(u.Head.Name, u.InLitres, u.Yearly, u.Period, u.Limit, u.Used, u.Amount,
            u.Limit is null ? null : Math.Max(0, u.Left!.Value), u.Over, u.Slips, u.Head.LimitIsGrossSalary ? "One month's gross salary a year" : null)).ToList();
        var slips = await db.Expenses.Where(x => x.EmployeeId == Me && x.Year == y && x.Month == m).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id)
            .Select(x => new ExpenseSlipDto(x.Id, x.Date, x.ExpenseHead!.Name, x.Quantity, x.Quantity > 0 ? Math.Round(x.Amount / x.Quantity.Value, 2) : null,
                x.Amount, x.Reference, x.Notes, x.ExpensePayout == null ? null : x.ExpensePayout.PaidOn))
            .ToListAsync();
        // The twelve months up to this one.
        var from = new DateOnly(y, m, 1).AddMonths(-11);
        var (fromKey, toKey) = (from.Year * 12 + from.Month, y * 12 + m);
        var history = (await db.Expenses.Where(x => x.EmployeeId == Me && x.Year * 12 + x.Month >= fromKey && x.Year * 12 + x.Month <= toKey)
                .Select(x => new { x.Year, x.Month, x.Amount, Paid = x.ExpensePayoutId != null || x.FinalSettlementId != null }).ToListAsync())
            .GroupBy(x => (x.Year, x.Month)).OrderByDescending(g => g.Key.Year).ThenByDescending(g => g.Key.Month)
            .Select(g => new ExpenseMonthDto(g.Key.Year, g.Key.Month, g.Count(), g.Sum(x => x.Amount), g.Where(x => !x.Paid).Sum(x => x.Amount))).ToList();
        var currency = await db.Companies.Where(c => c.Id == db.CurrentCompanyId).Select(c => c.CurrencyCode).SingleAsync();
        return new MyExpensesDto(y, m, currency, limits, slips, slips.Sum(s => s.Amount), slips.Where(s => s.PaidOn is null).Sum(s => s.Amount), history);
    }
}
