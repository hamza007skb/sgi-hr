using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Controllers.Api;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.SelfService;

namespace Hrms.Tests;

/// <summary>The app's Home tab gets the web dashboard's figures, shaped for the phone.</summary>
public class DashboardApiTests
{
    private static readonly DateOnly Today = new(2026, 11, 7);

    private static MyDashboard Dashboard(PayResult? salary = null, PfTotals? pf = null, string? salaryError = null, AttendanceDay? today = null) => new()
    {
        Employee = new Employee { Id = 1, FirstName = "Ayesha", LastName = "Rahman", EmployeeCode = "E-1" },
        Currency = "Rs.",
        Today = Today,
        CalendarMonth = new DateOnly(2026, 11, 1),
        Calendar = new()
        {
            [new DateOnly(2026, 11, 12)] = (CalendarMarkKind.Leave, "Casual leave (approved)"),
            [new DateOnly(2026, 11, 3)] = (CalendarMarkKind.Absent, "Absent"),
        },
        TodayDay = today,
        SalaryLoans = 40000,
        ProvidentFund = pf,
        Salary = salary,
        SalaryError = salaryError,
    };

    [Fact]
    public void The_salary_shows_earnings_and_deductions_only_in_payslip_order()
    {
        PayLine Line(string name, ComponentKind kind, decimal amount, int order) => new(null, name, name, kind, amount, amount, false, order);
        var pay = new PayResult(
            [Line("Employer PF", ComponentKind.EmployerContribution, 500, 1), Line("Loan instalment", ComponentKind.Deduction, 5000, 9),
             Line("House rent", ComponentKind.Earning, 2000, 2), Line("Basic", ComponentKind.Earning, 8000, 1), Line("Arrears", ComponentKind.Earning, 0, 3)],
            10000, 5000, 5000, 500, 10000, 0, 30, []);

        var dto = DashboardApiController.ToDto(Dashboard(pay));

        Assert.Equal(["Basic", "House rent", "Loan instalment"], dto.Salary!.Lines.Select(l => l.Name));
        Assert.Equal((10000m, 5000m, 5000m), (dto.Salary.Gross, dto.Salary.Deductions, dto.Salary.Net));
        Assert.Null(dto.SalaryNote);
        Assert.Equal("Ayesha Rahman", dto.FullName);
        Assert.Equal(40000, dto.SalaryLoans);
    }

    [Fact]
    public void Without_a_salary_the_app_is_told_why()
    {
        Assert.Equal("No salary is set for you yet.", DashboardApiController.ToDto(Dashboard()).SalaryNote);
        Assert.Equal("Your salary estimate isn't available right now.", DashboardApiController.ToDto(Dashboard(salaryError: "no grade")).SalaryNote);
    }

    [Fact]
    public void Provident_fund_loans_are_shown_net_of_repayments_and_markup()
    {
        var dto = DashboardApiController.ToDto(Dashboard(pf: new PfTotals(Employee: 1000, Employer: 1000, Profit: 100, Loan: 800, LoanRepayment: 300, Markup: 50, Withdrawal: 200)));
        Assert.Equal(550, dto.ProvidentFund!.LoansNet);
        Assert.Equal(1350, dto.ProvidentFund.Balance); // 1000 + 1000 + 100 + 300 repaid − 200 − 800 − 50
        Assert.Null(DashboardApiController.ToDto(Dashboard()).ProvidentFund);
    }

    [Fact]
    public void Calendar_marks_come_in_date_order_with_todays_record_alongside()
    {
        var dto = DashboardApiController.ToDto(Dashboard(today: new AttendanceDay { Date = Today, Status = AttendanceStatus.WeeklyOff }));
        Assert.Equal([new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 12)], dto.Calendar.Select(c => c.Date));
        Assert.Equal(CalendarMarkKind.Leave, dto.Calendar[1].Mark);
        Assert.Equal(AttendanceStatus.WeeklyOff, dto.TodayAttendance!.Status);
        Assert.Null(DashboardApiController.ToDto(Dashboard()).TodayAttendance);
    }
}
