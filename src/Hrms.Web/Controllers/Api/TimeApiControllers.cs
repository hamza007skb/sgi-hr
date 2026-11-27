using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>Base for app endpoints: bearer token, a company, and an employee record.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = Policies.CompanyMember)]
[IgnoreAntiforgeryToken]
public abstract class EmployeeApiController : ControllerBase
{
    protected int Me => User.EmployeeId() ?? throw new InvalidOperationException("Token has no employee.");
    protected string MyName => User.DisplayName();
    protected ObjectResult Fail(string message, int status = 400) => StatusCode(status, new ApiError(message));
}

[Route("api/v1/attendance")]
public class AttendanceApiController(PunchService punches, RegularizationService regularizations, HrmsDbContext db) : EmployeeApiController
{
    [HttpGet("today")]
    public Task<TodayAttendanceResponse> Today() => punches.TodayAsync(Me);

    [HttpPost("punch")]
    public async Task<ActionResult<PunchResponse>> Punch(PunchRequest request)
    {
        var result = await punches.LocationPunchAsync(Me, request, PunchSource.Mobile);
        return result.Accepted ? result : UnprocessableEntity(result);
    }

    [HttpGet("days")]
    public async Task<List<AttendanceDayDto>> Days(DateOnly from, DateOnly to)
    {
        if (to < from || to.DayNumber - from.DayNumber > 62) to = from.AddDays(31);
        var days = await db.AttendanceDays.Include(d => d.LeaveType)
            .Where(d => d.EmployeeId == Me && d.Date >= from && d.Date <= to).OrderByDescending(d => d.Date).ToListAsync();
        return days.Select(PunchService.ToDto).ToList();
    }

    [HttpPost("regularizations")]
    public async Task<IActionResult> Regularize(RegularizationRequestDto request)
    {
        var error = await regularizations.SubmitAsync(Me, request.Date, request.CheckIn, request.CheckOut, request.Reason);
        return error is null ? NoContent() : Fail(error);
    }
}

[Route("api/v1/leave")]
public class LeaveApiController(LeaveService leave, ApprovalRules approvals, HrmsDbContext db) : EmployeeApiController
{
    [HttpGet("balances")]
    public Task<List<LeaveBalanceDto>> Balances(int? year) => leave.BalancesAsync(Me, year ?? DateTime.Today.Year);

    [HttpGet("requests")]
    public async Task<List<LeaveRequestDto>> Mine() =>
        (await db.LeaveRequests.Include(r => r.LeaveType).Include(r => r.Employee)
            .Where(r => r.EmployeeId == Me).OrderByDescending(r => r.FromDate).Take(100).ToListAsync())
        .Select(LeaveService.ToDto).ToList();

    [HttpPost("requests")]
    public async Task<ActionResult<LeaveRequestDto>> Apply(ApplyLeaveRequest request)
    {
        var (created, error) = await leave.ApplyAsync(Me, request, MyName);
        if (error is not null) return Fail(error);
        await db.Entry(created!).Reference(r => r.LeaveType).LoadAsync();
        await db.Entry(created!).Reference(r => r.Employee).LoadAsync();
        return LeaveService.ToDto(created!);
    }

    [HttpPost("requests/{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id)
    {
        var error = await leave.CancelAsync(id, MyName, isHr: false, Me);
        return error is null ? NoContent() : Fail(error);
    }

    /// <summary>Pending requests this user may decide (their team, or everyone for HR).</summary>
    [HttpGet("approvals")]
    public async Task<List<LeaveRequestDto>> Approvals()
    {
        var team = approvals.Approvable(User, ApprovalKind.Leave).Select(e => e.Id);
        return (await db.LeaveRequests.Include(r => r.LeaveType).Include(r => r.Employee)
                .Where(r => r.Status == RequestStatus.Pending && team.Contains(r.EmployeeId)).OrderBy(r => r.FromDate).ToListAsync())
            .Select(LeaveService.ToDto).ToList();
    }

    [HttpPost("requests/{id:int}/decision")]
    public async Task<IActionResult> Decide(int id, DecisionRequest decision)
    {
        var request = await db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == id);
        if (request is null) return Fail("Request not found.", 404);
        if (!await approvals.CanApproveAsync(User, request.EmployeeId, ApprovalKind.Leave)) return Fail("You cannot decide this request.", 403);
        var error = await leave.DecideAsync(id, decision.Approve, decision.Note, MyName);
        return error is null ? NoContent() : Fail(error);
    }
}
