using System.Diagnostics;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Infrastructure;
using Hrms.Web.Models;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Authorize]
public class HomeController(HrmsDbContext db, TimeProvider time, ApprovalRules approvals, Services.Access.AccessService access,
    Services.SelfService.MyDashboardService dashboards, Services.SelfService.CelebrationService celebrations) : AppController
{
    /// <param name="month">The month on the self-service leave calendar, as yyyy-MM.</param>
    public async Task<IActionResult> Index(string? month)
    {
        if (User.CompanyId() is null)
            return User.IsInRole(Roles.SuperAdmin) ? RedirectToAction("Index", "Platform") : RedirectToAction("Denied", "Account");

        // The HR dashboard is about the workforce, so it needs Employees: View; everyone else gets their own page.
        if (!access.Current.Can(Permissions.EmployeesView))
            return await SelfService(month);

        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        var today = new CompanyClock(company, time).Today;
        var todayDays = db.AttendanceDays.Where(d => d.Date == today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var in30 = today.AddDays(30);
        var current = db.Employees.Where(e => e.Status != EmployeeStatus.Separated);
        // Grouped in SQL, shaped in memory: EF cannot translate a record constructor followed by OrderBy.
        var byDepartment = await current.GroupBy(e => e.Department!.Name).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var byBranch = await current.GroupBy(e => e.Branch!.Name).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();

        var model = new DashboardViewModel
        {
            Headcount = await current.CountAsync(),
            OnProbation = await current.CountAsync(e => e.EmploymentType == EmploymentType.Probation),
            JoinedThisMonth = await db.Employees.CountAsync(e => e.DateOfJoining >= monthStart),
            LeftThisMonth = await db.Employees.CountAsync(e => e.DateOfLeaving >= monthStart),
            Female = await current.CountAsync(e => e.Gender == Gender.Female),
            ByDepartment = byDepartment.Select(x => new DashboardViewModel.Slice(x.Key ?? "Unassigned", x.Count)).OrderByDescending(s => s.Count).ToList(),
            ByBranch = byBranch.Select(x => new DashboardViewModel.Slice(x.Key ?? "Unassigned", x.Count)).OrderByDescending(s => s.Count).ToList(),
            RecentJoiners = await current.Include(e => e.Designation).Include(e => e.Department)
                .OrderByDescending(e => e.DateOfJoining).Take(6).ToListAsync(),
            ProbationEnding = await current
                .Where(e => e.EmploymentType == EmploymentType.Probation && e.ProbationEndDate != null && e.ProbationEndDate <= in30)
                .Include(e => e.Designation).OrderBy(e => e.ProbationEndDate).Take(8).ToListAsync(),
            ContractsEnding = await current
                .Where(e => e.ContractEndDate != null && e.ContractEndDate >= today && e.ContractEndDate <= in30)
                .OrderBy(e => e.ContractEndDate).Take(8).ToListAsync(),
            Birthdays = await current.Where(e => e.DateOfBirth != null && e.DateOfBirth.Value.Month == today.Month)
                .OrderBy(e => e.DateOfBirth!.Value.Day).Take(8).ToListAsync(),
            ExpiringDocuments = await db.EmployeeDocuments.Include(d => d.Employee)
                .Where(d => d.ExpiryDate != null && d.ExpiryDate <= in30 && d.Employee!.Status != EmployeeStatus.Separated)
                .OrderBy(d => d.ExpiryDate).Take(8).ToListAsync(),
            CheckedInToday = await todayDays.CountAsync(d => d.PunchCount > 0),
            LateToday = await todayDays.CountAsync(d => d.LateMinutes > 0),
            OnLeaveToday = await todayDays.CountAsync(d => d.LeaveDays > 0),
            AbsentYesterday = await db.AttendanceDays.CountAsync(d => d.Date == today.AddDays(-1) && d.Status == AttendanceStatus.Absent),
            PendingApprovals = await approvals.PendingCountAsync(User),
            Celebrations = await celebrations.TodayAsync(today),
            CompanyName = company.Name,
            Today = today,
        };
        return View(model);
    }

    private async Task<IActionResult> SelfService(string? month) =>
        View("SelfService", User.EmployeeId() is { } id ? await dashboards.BuildAsync(id, CalendarMonth(month)) : null);

    /// <summary>"2026-11" as the 1st of that month; anything else: none (this month).</summary>
    public static DateOnly? CalendarMonth(string? month) =>
        DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", out var d) ? d : null;

    /// <summary>Friendly page for 404s and the like; also what a cross-company id lands on.</summary>
    [AllowAnonymous, AllowWithoutTwoFactor, AllowWithoutPasswordChange, Route("home/status/{code:int}")]
    public IActionResult Status(int code) => View(code);

    [AllowAnonymous, AllowWithoutTwoFactor, AllowWithoutPasswordChange]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() =>
        View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}
