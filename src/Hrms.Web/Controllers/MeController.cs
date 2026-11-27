using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>Employee self-service on the web: the same services the mobile app uses, behind the cookie login.</summary>
[Authorize(Policy = Policies.CompanyMember)]
[Route("me/{action=Attendance}/{id?}")]
public class MeController(HrmsDbContext db, PunchService punches, LeaveService leave, RegularizationService regularizations, TimeProvider time) : AppController
{
    private int? Me => User.EmployeeId();

    /// <summary>
    /// The employee's own dashboard, for people whose Dashboard is the HR one (it's what everyone
    /// else sees on Home). <paramref name="month"/> is the leave calendar's month, as yyyy-MM.
    /// </summary>
    public async Task<IActionResult> Dashboard(string? month, [FromServices] Services.SelfService.MyDashboardService dashboards)
    {
        if (Me is not { } id) return View("NoEmployee");
        return View("~/Views/Home/SelfService.cshtml", await dashboards.BuildAsync(id, HomeController.CalendarMonth(month)));
    }

    public async Task<IActionResult> Attendance(int? year, int? month)
    {
        if (Me is not { } id) return View("NoEmployee");
        var e = await db.Employees.Include(x => x.Shift).Include(x => x.Branch).SingleAsync(x => x.Id == id);
        var clock = new CompanyClock(await db.Companies.SingleAsync(c => c.Id == CompanyId), time);
        ViewBag.Today = await punches.TodayAsync(id);
        ViewBag.Corrections = await db.AttendanceRegularizations.Where(r => r.EmployeeId == id).OrderByDescending(r => r.CreatedAtUtc).Take(10).ToListAsync();
        return View("~/Views/Attendance/EmployeeMonth.cshtml", await AttendanceController.BuildEmployeeMonth(db, clock, e, year, month, selfService: true));
    }

    /// <summary>Web check-in. The browser supplies its location; the server applies exactly the mobile app's rules.</summary>
    [HttpPost]
    public async Task<IActionResult> Punch([FromBody] PunchRequest request)
    {
        if (Me is not { } id) return BadRequest(new ApiError("Your login is not linked to an employee."));
        var result = await punches.LocationPunchAsync(id, request, PunchSource.Web);
        return result.Accepted ? Ok(result) : UnprocessableEntity(result);
    }

    [HttpPost]
    public async Task<IActionResult> Regularize(DateOnly date, TimeOnly? checkIn, TimeOnly? checkOut, string? reason)
    {
        if (Me is not { } id) return View("NoEmployee");
        var error = await regularizations.SubmitAsync(id, date, checkIn, checkOut, reason ?? "");
        if (error is null) Success("Correction sent for approval."); else Error(error);
        return RedirectToAction(nameof(Attendance), new { year = date.Year, month = date.Month });
    }

    public async Task<IActionResult> Leave(int? year)
    {
        if (Me is not { } id) return View("NoEmployee");
        var y = year ?? DateTime.Today.Year;
        ViewBag.Year = y;
        ViewBag.Balances = await leave.BalancesAsync(id, y);
        return View(await db.LeaveRequests.Include(r => r.LeaveType).Where(r => r.EmployeeId == id).OrderByDescending(r => r.FromDate).Take(50).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> ApplyLeave(ApplyLeaveRequest input)
    {
        if (Me is not { } id) return View("NoEmployee");
        var (_, error) = await leave.ApplyAsync(id, input with { Reason = input.Reason ?? "" }, CurrentUserName);
        if (error is null) Success("Leave request sent to your manager."); else Error(error);
        return RedirectToAction(nameof(Leave), new { year = input.FromDate.Year });
    }

    /// <summary>Only payslips from approved or paid runs, and never one that is on hold.</summary>
    public async Task<IActionResult> Payslips()
    {
        if (Me is not { } id) return View("NoEmployee");
        return View(await VisiblePayslips(db, id).Include(p => p.PayrollRun).OrderByDescending(p => p.PayrollRun!.Year).ThenByDescending(p => p.PayrollRun!.Month).ToListAsync());
    }

    /// <summary>A payslip opens with the employee's date of birth (DDMMYY): first the form asking for it.</summary>
    [HttpGet]
    public async Task<IActionResult> Payslip(int id)
    {
        if (Me is not { } me) return View("NoEmployee");
        if (await VisiblePayslips(db, me).Where(p => p.Id == id).Select(p => (DateOnly?)p.PayrollRun!.PeriodStart).FirstOrDefaultAsync() is not { } month) return NotFound();
        var dob = await db.Employees.Where(e => e.Id == me).Select(e => e.DateOfBirth).SingleAsync();
        return View("PayslipUnlock", new PayslipUnlockModel(id, month, dob is null ? "Your date of birth isn't on record, so your payslip can't be unlocked. Ask HR to add it." : null, dob is not null));
    }

    [HttpPost]
    public async Task<IActionResult> Payslip(int id, string? pin, [FromServices] Services.Payroll.PayslipLock locks)
    {
        if (Me is not { } me) return View("NoEmployee");
        if (await VisiblePayslips(db, me).Where(p => p.Id == id).Select(p => (DateOnly?)p.PayrollRun!.PeriodStart).FirstOrDefaultAsync() is not { } month) return NotFound();
        var dob = await db.Employees.Where(e => e.Id == me).Select(e => e.DateOfBirth).SingleAsync();
        var check = locks.Check(me, dob, pin);
        if (!check.Ok) return View("PayslipUnlock", new PayslipUnlockModel(id, month, check.Message, check.Result is not (Services.Payroll.PayslipPinResult.NoDateOfBirth or Services.Payroll.PayslipPinResult.LockedOut)));
        Response.Headers.CacheControl = "no-store"; // not kept for the Back button
        return View("~/Views/Payroll/Payslip.cshtml", await PayrollController.LoadPayslip(db, id));
    }

    /// <summary>The payslip as a PDF that opens only with the date of birth: the file is the lock, so no form first.</summary>
    public async Task<IActionResult> PayslipPdf(int id, [FromServices] Services.FileStorage storage)
    {
        if (Me is not { } me) return View("NoEmployee");
        if (!await VisiblePayslips(db, me).AnyAsync(p => p.Id == id)) return NotFound();
        var dob = await db.Employees.Where(e => e.Id == me).Select(e => e.DateOfBirth).SingleAsync();
        if (Services.Payroll.PayslipLock.PinFor(dob) is not { } pin)
        {
            Error("Your date of birth isn't on record, so your payslip can't be locked. Ask HR to add it.");
            return RedirectToAction(nameof(Payslips));
        }
        var slip = (await PayrollController.LoadPayslip(db, id))!;
        return File(await Services.Payroll.PayslipPdf.RenderAsync(db, storage, slip, pin), "application/pdf", Services.Payroll.PayslipPdf.FileName(slip));
    }

    /// <summary>My provident fund statement, one fiscal year at a time: the same figures as the app (and HR's ledger).</summary>
    public async Task<IActionResult> ProvidentFund(int? year, [FromServices] Services.Payroll.ProvidentFundService fund)
    {
        if (Me is not { } me) return View("NoEmployee");
        var (company, today, currency) = await Api.MyCompany.LoadAsync(db, time);
        var member = await db.Employees.Where(e => e.Id == me).Select(e => e.AllowProvidentFund).SingleAsync();
        return View(Api.ProvidentFundApiController.Statement(await fund.LedgerAsync(me), year, company.FiscalYearStartMonth, today, currency, member));
    }

    /// <summary>My loans: what's outstanding, instalments left and every repayment. Read-only; HR gives loans.</summary>
    public async Task<IActionResult> Loans()
    {
        if (Me is not { } me) return View("NoEmployee");
        var (_, today, currency) = await Api.MyCompany.LoadAsync(db, time);
        var loans = await db.Loans.Include(l => l.LoanType).Include(l => l.Repayments)
            .Where(l => l.EmployeeId == me && l.Status != LoanStatus.Cancelled).ToListAsync();
        return View(Api.LoansApiController.Build(loans, today, currency));
    }

    internal static IQueryable<Hrms.Core.Entities.Payslip> VisiblePayslips(HrmsDbContext db, int employeeId) =>
        db.Payslips.Where(p => p.EmployeeId == employeeId && p.Status == PayslipStatus.Ok
            && (p.PayrollRun!.Status == PayrollRunStatus.Approved || p.PayrollRun.Status == PayrollRunStatus.Paid));

    [HttpPost]
    public async Task<IActionResult> CancelLeave(int id)
    {
        var error = await leave.CancelAsync(id, CurrentUserName, isHr: false, Me);
        if (error is null) Success("Request cancelled."); else Error(error);
        return RedirectToAction(nameof(Leave));
    }

    /// <summary>The employee changes (or removes) their own profile photo, from their dashboard.</summary>
    [HttpPost]
    public async Task<IActionResult> Photo(IFormFile? photo, bool remove, string? returnUrl, [FromServices] Services.EmployeePhotos photos)
    {
        if (Me is not { } id) return View("NoEmployee");
        var e = await db.AllEmployees.SingleAsync(x => x.Id == id);
        if (remove) { await photos.RemoveAsync(e); Success("Your photo was removed."); }
        else if (await photos.SetAsync(e, photo) is { } problem) Error(problem);
        else Success("Your photo was updated.");
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Dashboard));
    }
}

/// <summary>The date-of-birth form in front of a payslip. <see cref="CanTry"/> is false when there's nothing to type (no date of birth on record).</summary>
public record PayslipUnlockModel(int Id, DateOnly Month, string? Message, bool CanTry);
