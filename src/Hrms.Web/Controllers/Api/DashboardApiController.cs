using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Web.Services.SelfService;
using Hrms.Web.Services.Time;
using Microsoft.AspNetCore.Mvc;

namespace Hrms.Web.Controllers.Api;

/// <summary>
/// The signed-in employee's dashboard for the app's Home tab: the same figures as the web's "My
/// dashboard", from <see cref="MyDashboardService"/>. <c>month</c> (yyyy-MM) moves the leave calendar.
/// </summary>
[Route("api/v1/dashboard")]
public class DashboardApiController(MyDashboardService dashboards) : EmployeeApiController
{
    [HttpGet]
    public async Task<ActionResult<MyDashboardDto>> Mine(string? month) =>
        await dashboards.BuildAsync(Me, HomeController.CalendarMonth(month)) is { } d ? ToDto(d) : Fail("Your employee record wasn't found.", 404);

    public static MyDashboardDto ToDto(MyDashboard d)
    {
        var e = d.Employee;
        var pf = d.ProvidentFund is { } p
            ? new ProvidentFundSummaryDto(p.Balance, p.Employee, p.Employer, p.Profit, p.Withdrawal, p.Loan - p.LoanRepayment + p.Markup)
            : null;
        var pay = d.Salary is { } s
            ? new SalaryEstimateDto(s.TotalEarnings, s.TotalDeductions, s.NetPay, e.StopSalary,
                s.Lines.Where(l => l.Kind is ComponentKind.Earning or ComponentKind.Deduction && l.Amount != 0)
                    .OrderBy(l => l.Kind).ThenBy(l => l.DisplayOrder).Select(l => new PayLineDto(l.Name, l.Kind, l.Amount)).ToList())
            : null;
        return new MyDashboardDto(
            e.FullName, e.EmployeeCode, e.Department?.Name, e.Designation?.Title, e.Branch?.Name,
            d.Currency, d.Today,
            d.Balances,
            d.Present, d.Absent, d.Late, d.OnLeave,
            d.TodayDay is { } t ? PunchService.ToDto(t) : null,
            d.RecentDays.Select(PunchService.ToDto).ToList(),
            d.RecentLeave.Select(LeaveService.ToDto).ToList(),
            d.CalendarMonth, d.Calendar.OrderBy(c => c.Key).Select(c => new CalendarMarkDto(c.Key, c.Value.Mark, c.Value.Title)).ToList(),
            d.SalaryLoans, d.ProvidentFundLoans,
            pf,
            pay, pay is null ? (d.SalaryError is null ? "No salary is set for you yet." : "Your salary estimate isn't available right now.") : null,
            d.CompanyName, d.Celebrations.Select(c => CelebrationService.ToDto(c, e.Id)).ToList());
    }
}
