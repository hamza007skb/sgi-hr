using Hrms.Core.Common;
using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Time;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Permission(Permissions.LeaveView)]
[Route("leave/{action=Index}/{id?}")]
public class LeaveController(HrmsDbContext db, LeaveService leave) : AppController
{
    public record BalanceRow(Employee Employee, List<LeaveBalanceDto> Balances);

    public async Task<IActionResult> Index(RequestStatus? status, int? leaveTypeId, int? year, string? q)
    {
        var y = year ?? DateTime.Today.Year;
        var query = db.LeaveRequests.Include(r => r.Employee).ThenInclude(e => e!.Department).Include(r => r.LeaveType)
            .Where(r => r.FromDate.Year == y);
        if (status is { } s) query = query.Where(r => r.Status == s);
        if (leaveTypeId is { } t) query = query.Where(r => r.LeaveTypeId == t);
        if (!string.IsNullOrWhiteSpace(q))
            query = query.Where(r => (r.Employee!.FirstName + " " + r.Employee.LastName).Contains(q) || r.Employee.EmployeeCode.Contains(q));

        ViewBag.Status = status;
        ViewBag.Year = y;
        ViewBag.Q = q;
        ViewBag.Types = new SelectList(await db.LeaveTypes.OrderBy(x => x.Name).ToListAsync(), "Id", "Name", leaveTypeId);
        ViewBag.Pending = await db.LeaveRequests.CountAsync(r => r.Status == RequestStatus.Pending);
        return View(await query.OrderBy(r => r.Status).ThenByDescending(r => r.FromDate).Take(500).ToListAsync());
    }

    public async Task<IActionResult> Balances(int? year, int? departmentId)
    {
        var y = year ?? DateTime.Today.Year;
        var employees = await db.Employees.Where(e => e.Status != EmployeeStatus.Separated && (departmentId == null || e.DepartmentId == departmentId))
            .Include(e => e.Department).OrderBy(e => e.FirstName).ToListAsync();
        var rows = new List<BalanceRow>();
        foreach (var e in employees) rows.Add(new BalanceRow(e, await leave.BalancesAsync(e.Id, y)));
        ViewBag.Year = y;
        ViewBag.Types = await db.LeaveTypes.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync();
        ViewBag.Departments = new SelectList(await db.Departments.OrderBy(d => d.Name).ToListAsync(), "Id", "Name", departmentId);
        ViewBag.DepartmentId = departmentId;
        return View(rows);
    }

    [HttpPost, Permission(Permissions.LeaveManage)]
    public async Task<IActionResult> Adjust(int employeeId, int leaveTypeId, int year, decimal days, string reason, string? returnUrl)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId) || !await db.LeaveTypes.AnyAsync(t => t.Id == leaveTypeId)) return NotFound();
        if (days == 0 || Math.Abs(days) > 365 || days * 2 != Math.Round(days * 2)) Error("Adjust by whole or half days, e.g. 2 or -0.5.");
        else if (string.IsNullOrWhiteSpace(reason)) Error("Give a reason for the adjustment.");
        else
        {
            db.LeaveAdjustments.Add(new LeaveAdjustment { EmployeeId = employeeId, LeaveTypeId = leaveTypeId, Year = year, Days = days, Reason = reason.Trim(), RecordedBy = CurrentUserName });
            await db.SaveChangesAsync();
            Success($"Balance adjusted by {days:+0.#;-0.#} day(s).");
        }
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Balances), new { year });
    }

    /// <summary>
    /// Year-end: credits each employee's unused balance, up to each type's carry-forward limit,
    /// into the next year. Safe to run twice; it skips anyone already carried forward.
    /// </summary>
    [HttpPost, Permission(Permissions.LeaveManage), AllEmployees]
    public async Task<IActionResult> CarryForward(int fromYear)
    {
        var types = await db.LeaveTypes.Where(t => t.IsActive && t.MaxCarryForwardDays > 0).ToListAsync();
        var done = (await db.LeaveAdjustments.Where(a => a.Year == fromYear + 1 && a.IsCarryForward).Select(a => new { a.EmployeeId, a.LeaveTypeId }).ToListAsync())
            .Select(a => (a.EmployeeId, a.LeaveTypeId)).ToHashSet();
        var employees = await db.Employees.Where(e => e.Status != EmployeeStatus.Separated).Select(e => e.Id).ToListAsync();
        var count = 0;
        foreach (var id in employees)
        {
            var balances = await leave.BalancesAsync(id, fromYear);
            foreach (var t in types)
            {
                if (done.Contains((id, t.Id))) continue;
                var available = balances.FirstOrDefault(b => b.LeaveTypeId == t.Id)?.Available ?? 0;
                var carry = Math.Min(available, t.MaxCarryForwardDays);
                if (carry <= 0) continue;
                db.LeaveAdjustments.Add(new LeaveAdjustment { EmployeeId = id, LeaveTypeId = t.Id, Year = fromYear + 1, Days = carry, IsCarryForward = true, Reason = $"Carried forward from {fromYear}", RecordedBy = CurrentUserName });
                count++;
            }
        }
        await db.SaveChangesAsync();
        Success(count == 0 ? "Nothing to carry forward." : $"{count} balance(s) carried forward into {fromYear + 1}.");
        return RedirectToAction(nameof(Balances), new { year = fromYear + 1 });
    }

    [HttpGet, Permission(Permissions.LeaveManage)]
    public async Task<IActionResult> Apply(int? employeeId)
    {
        await ApplyLookups(employeeId);
        return View();
    }

    /// <summary>HR records leave for someone, e.g. sick leave phoned in. Approved in the same step unless HR chooses otherwise.</summary>
    [HttpPost, Permission(Permissions.LeaveManage)]
    // approveNow defaults to false: an unticked checkbox posts nothing at all.
    public async Task<IActionResult> Apply(int employeeId, ApplyLeaveRequest input, bool approveNow = false)
    {
        var (created, error) = await leave.ApplyAsync(employeeId, input with { Reason = input.Reason ?? "" }, CurrentUserName, approveNow);
        if (error is not null)
        {
            Error(error);
            await ApplyLookups(employeeId);
            return View();
        }
        Success(approveNow ? $"Leave recorded and approved ({created!.Days:0.#} day(s))." : "Leave request created and awaiting approval.");
        return RedirectToAction(nameof(Index), new { year = input.FromDate.Year });
    }

    [HttpPost, Permission(Permissions.LeaveManage)]
    public async Task<IActionResult> Cancel(int id)
    {
        var error = await leave.CancelAsync(id, CurrentUserName, isHr: true, null);
        if (error is null) Success("Leave cancelled; attendance for those days has been recalculated."); else Error(error);
        return RedirectToAction(nameof(Index));
    }

    private async Task ApplyLookups(int? employeeId)
    {
        ViewBag.Employees = new SelectList(await db.Employees.Where(e => e.Status != EmployeeStatus.Separated).OrderBy(e => e.FirstName)
            .Select(e => new { e.Id, Name = e.FirstName + " " + e.LastName + " (" + e.EmployeeCode + ")" }).ToListAsync(), "Id", "Name", employeeId);
        ViewBag.Types = await db.LeaveTypes.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync();
    }
}

/// <summary>The approvals inbox: a manager sees their direct reports; HR sees everyone.</summary>
[Authorize(Policy = Policies.CompanyMember)]
[Route("approvals/{action=Index}/{id?}")]
public class ApprovalsController(HrmsDbContext db, LeaveService leave, RegularizationService regularizations, ApprovalRules rules) : AppController
{
    public async Task<IActionResult> Index()
    {
        if (!await rules.IsApproverAsync(User)) return RedirectToAction("Denied", "Account");
        var team = rules.Approvable(User, ApprovalKind.Leave).Select(e => e.Id);
        var correctionTeam = rules.Approvable(User, ApprovalKind.Correction).Select(e => e.Id);
        ViewBag.Corrections = await db.AttendanceRegularizations.Include(r => r.Employee)
            .Where(r => r.Status == RequestStatus.Pending && correctionTeam.Contains(r.EmployeeId)).OrderBy(r => r.Date).ToListAsync();
        var requests = await db.LeaveRequests.Include(r => r.Employee).Include(r => r.LeaveType)
            .Where(r => r.Status == RequestStatus.Pending && team.Contains(r.EmployeeId)).OrderBy(r => r.FromDate).ToListAsync();

        // Show each requester's remaining balance next to the request, so the decision is informed.
        var balances = new Dictionary<int, LeaveBalanceDto?>();
        foreach (var r in requests)
            balances[r.Id] = (await leave.BalancesAsync(r.EmployeeId, r.FromDate.Year)).FirstOrDefault(b => b.LeaveTypeId == r.LeaveTypeId);
        ViewBag.Balances = balances;
        return View(requests);
    }

    [HttpPost]
    public async Task<IActionResult> Leave(int id, bool approve, string? note)
    {
        var r = await db.LeaveRequests.FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (!await rules.CanApproveAsync(User, r.EmployeeId, ApprovalKind.Leave)) return Forbid();
        var error = await leave.DecideAsync(id, approve, note, CurrentUserName);
        if (error is null) Success(approve ? "Leave approved." : "Leave rejected."); else Error(error);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Correction(int id, bool approve, string? note)
    {
        var r = await db.AttendanceRegularizations.FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (!await rules.CanApproveAsync(User, r.EmployeeId, ApprovalKind.Correction)) return Forbid();
        var error = await regularizations.DecideAsync(id, approve, note, CurrentUserName);
        if (error is null) Success(approve ? "Correction approved; the day has been recalculated." : "Correction rejected."); else Error(error);
        return RedirectToAction(nameof(Index));
    }
}
