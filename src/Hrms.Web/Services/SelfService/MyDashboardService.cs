using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Payroll;
using Hrms.Web.Data;
using Hrms.Web.Services.Payroll;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.SelfService;

/// <summary>An employee's own dashboard: everything about them on one page, nobody else's.</summary>
public sealed class MyDashboard
{
    public required Employee Employee { get; init; }
    public required string Currency { get; init; }
    public DateOnly Today { get; init; }

    public List<LeaveBalanceDto> Balances { get; init; } = [];
    /// <summary>Everyday leave types with a yearly allowance (not optional or unlimited ones), for the totals tile.</summary>
    public IEnumerable<LeaveBalanceDto> Counted => Balances.Where(b => !b.Unlimited && !b.Optional);

    /// <summary>This month so far.</summary>
    public int Present { get; init; }
    public int Absent { get; init; }
    public int Late { get; init; }
    public decimal OnLeave { get; init; }
    public List<AttendanceDay> RecentDays { get; init; } = [];
    /// <summary>Today's attendance record, weekly off included; null before the day has one.</summary>
    public AttendanceDay? TodayDay { get; init; }
    public List<LeaveRequest> RecentLeave { get; init; } = [];

    public DateOnly CalendarMonth { get; init; }
    public Dictionary<DateOnly, (CalendarMarkKind Mark, string Title)> Calendar { get; init; } = [];

    /// <summary>Outstanding on active loans: ordinary (salary) loans and provident fund loans.</summary>
    public decimal SalaryLoans { get; init; }
    public decimal ProvidentFundLoans { get; init; }
    public bool HasLoans { get; init; }

    /// <summary>Null when the employee isn't in the provident fund and never was.</summary>
    public PfTotals? ProvidentFund { get; init; }

    /// <summary>A full month's pay at the current salary, with loan instalments: null without a salary.</summary>
    public PayResult? Salary { get; init; }
    public string? SalaryError { get; init; }

    /// <summary>Everyone in the company with a birthday or work anniversary today.</summary>
    public List<Celebration> Celebrations { get; init; } = [];
    public string CompanyName { get; init; } = "";
}

/// <summary>Gathers <see cref="MyDashboard"/> from the same services HR's screens use.</summary>
public class MyDashboardService(HrmsDbContext db, LeaveService leave, ProvidentFundService providentFund, SalaryService salaries,
    PayrollService payroll, TimeProvider time, CelebrationService celebrations)
{
    public async Task<MyDashboard?> BuildAsync(int employeeId, DateOnly? calendarMonth, CancellationToken ct = default)
    {
        var e = await db.Employees.Include(x => x.Department).Include(x => x.Designation).Include(x => x.Branch)
            .FirstOrDefaultAsync(x => x.Id == employeeId, ct);
        if (e is null) return null;
        var company = await db.Companies.SingleAsync(c => c.Id == e.CompanyId, ct);
        var today = new CompanyClock(company, time).Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var shown = calendarMonth is { } m ? new DateOnly(m.Year, m.Month, 1) : monthStart;

        // Attendance this month so far.
        var month = await db.AttendanceDays.Include(d => d.LeaveType).Where(d => d.EmployeeId == employeeId && d.Date >= monthStart && d.Date <= today).ToListAsync(ct);
        var recent = await db.AttendanceDays.Include(d => d.LeaveType)
            .Where(d => d.EmployeeId == employeeId && d.Date <= today && d.Status != AttendanceStatus.WeeklyOff)
            .OrderByDescending(d => d.Date).Take(5).ToListAsync(ct);
        var recentLeave = await db.LeaveRequests.Include(r => r.LeaveType).Where(r => r.EmployeeId == employeeId)
            .OrderByDescending(r => r.FromDate).ThenByDescending(r => r.Id).Take(5).ToListAsync(ct);

        // Loans and the provident fund.
        var loans = await db.Loans.Include(l => l.LoanType).Where(l => l.EmployeeId == employeeId && l.Status == LoanStatus.Active).ToListAsync(ct);
        var ledger = await providentFund.LedgerAsync(employeeId);
        var pf = e.AllowProvidentFund || ledger.Count > 0 ? PfTotals.Of(ledger) : null;

        // This month's pay at the current salary, with the loan instalments payroll would take.
        PayResult? pay = null;
        string? payError = null;
        if (await salaries.CurrentAsync(employeeId, today) is { } salary)
        {
            var instalments = loans.Where(l => l.StartMonth <= monthStart)
                .Select(l => new PayLoanDeduction(l.Id, string.IsNullOrWhiteSpace(l.LoanType?.PayslipText) ? "Loan instalment" : l.LoanType.PayslipText,
                    Math.Min(l.InstallmentAmount, l.Balance)))
                .Where(l => l.Amount > 0).ToList();
            (pay, payError) = await payroll.PreviewAsync(salary, e.GradeId, e.AllowEobi, e.AllowProvidentFund, instalments, ct);
        }

        return new MyDashboard
        {
            Employee = e,
            Currency = company.CurrencyCode == "PKR" ? "Rs." : company.CurrencyCode,
            Today = today,
            Balances = await leave.BalancesAsync(employeeId, today.Year, ct),
            Present = month.Count(d => d.Status is AttendanceStatus.Present or AttendanceStatus.HalfDay or AttendanceStatus.MissingPunch
                || (d.Status == AttendanceStatus.InProgress && d.PunchCount > 0)),
            Absent = month.Count(d => d.Status == AttendanceStatus.Absent),
            Late = month.Count(d => d.LateMinutes > 0),
            OnLeave = month.Sum(d => d.LeaveDays),
            RecentDays = recent,
            TodayDay = month.FirstOrDefault(d => d.Date == today),
            RecentLeave = recentLeave,
            CalendarMonth = shown,
            Calendar = await CalendarAsync(e, shown, ct),
            SalaryLoans = loans.Where(l => l.LoanType?.FromProvidentFund != true).Sum(l => l.Balance),
            ProvidentFundLoans = loans.Where(l => l.LoanType?.FromProvidentFund == true).Sum(l => l.Balance),
            HasLoans = loans.Count > 0,
            ProvidentFund = pf,
            Salary = pay,
            SalaryError = payError,
            Celebrations = await celebrations.TodayAsync(today, ct),
            CompanyName = company.Name,
        };
    }

    /// <summary>
    /// The month's marked days: what attendance recorded (leave, absent, holiday, weekly off), and
    /// for days not processed yet, leave asked for or approved and the company's holidays.
    /// </summary>
    private async Task<Dictionary<DateOnly, (CalendarMarkKind, string)>> CalendarAsync(Employee e, DateOnly start, CancellationToken ct)
    {
        var end = start.AddMonths(1).AddDays(-1);
        var marks = new Dictionary<DateOnly, (CalendarMarkKind, string)>();
        var holidays = await db.Holidays.Where(h => h.Date >= start && h.Date <= end && (h.BranchId == null || h.BranchId == e.BranchId)).ToListAsync(ct);
        foreach (var h in holidays) marks[h.Date] = (CalendarMarkKind.Holiday, h.Name);

        var requests = await db.LeaveRequests.Include(r => r.LeaveType)
            .Where(r => r.EmployeeId == e.Id && r.FromDate <= end && r.ToDate >= start && (r.Status == RequestStatus.Approved || r.Status == RequestStatus.Pending))
            .ToListAsync(ct);
        foreach (var r in requests)
            for (var d = r.FromDate < start ? start : r.FromDate; d <= r.ToDate && d <= end; d = d.AddDays(1))
                if (!marks.TryGetValue(d, out var already) || already.Item1 != CalendarMarkKind.Holiday)
                    marks[d] = r.Status == RequestStatus.Approved
                        ? (CalendarMarkKind.Leave, $"{r.LeaveType?.Name ?? "Leave"} (approved)")
                        : (CalendarMarkKind.PendingLeave, $"{r.LeaveType?.Name ?? "Leave"} (waiting for approval)");

        // What attendance recorded wins: it has the final word on days already processed.
        var days = await db.AttendanceDays.Include(d => d.LeaveType).Where(d => d.EmployeeId == e.Id && d.Date >= start && d.Date <= end).ToListAsync(ct);
        foreach (var d in days)
        {
            switch (d.Status)
            {
                case AttendanceStatus.Absent: marks[d.Date] = (CalendarMarkKind.Absent, "Absent"); break;
                case AttendanceStatus.OnLeave: marks[d.Date] = (CalendarMarkKind.Leave, d.LeaveType?.Name ?? "On leave"); break;
                case AttendanceStatus.Holiday: marks[d.Date] = (CalendarMarkKind.Holiday, d.HolidayName ?? "Holiday"); break;
                case AttendanceStatus.WeeklyOff when !marks.ContainsKey(d.Date): marks[d.Date] = (CalendarMarkKind.WeeklyOff, "Weekly off"); break;
            }
        }
        return marks;
    }
}
