using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Core.Time;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Time;

/// <summary>
/// Leave balances, applications and decisions. Shared by the HR screens, self-service and the
/// mobile API so every route enforces the same rules.
/// </summary>
public class LeaveService(HrmsDbContext db, AttendanceProcessor processor, TimeProvider time, Email.Notifier? notify = null)
{
    public async Task<List<LeaveBalanceDto>> BalancesAsync(int employeeId, int year, CancellationToken ct = default)
    {
        var employee = await db.Employees.SingleAsync(e => e.Id == employeeId, ct);
        var today = await TodayAsync(ct);
        var types = await db.LeaveTypes.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync(ct);
        var adjustments = await db.LeaveAdjustments.Where(a => a.EmployeeId == employeeId && a.Year == year)
            .GroupBy(a => a.LeaveTypeId).Select(g => new { g.Key, Days = g.Sum(a => a.Days) }).ToDictionaryAsync(x => x.Key, x => x.Days, ct);
        var requests = await db.LeaveRequests
            .Where(r => r.EmployeeId == employeeId && r.FromDate.Year == year && (r.Status == RequestStatus.Approved || r.Status == RequestStatus.Pending))
            .GroupBy(r => new { r.LeaveTypeId, r.Status }).Select(g => new { g.Key.LeaveTypeId, g.Key.Status, Days = g.Sum(r => r.Days) })
            .ToListAsync(ct);

        return types.Where(t => t.OnlyForGender is null || t.OnlyForGender == employee.Gender).Select(t =>
        {
            var entitled = LeaveCalculator.Entitlement(t, employee.DateOfJoining, year, today);
            var adj = adjustments.GetValueOrDefault(t.Id);
            var used = requests.Where(r => r.LeaveTypeId == t.Id && r.Status == RequestStatus.Approved).Sum(r => r.Days);
            var pending = requests.Where(r => r.LeaveTypeId == t.Id && r.Status == RequestStatus.Pending).Sum(r => r.Days);
            return new LeaveBalanceDto(t.Id, t.Name, t.Code, t.Color, t.IsPaid, t.AllowHalfDay, entitled, adj, used, pending,
                entitled + adj - used - pending, LeaveCalculator.IsUnlimited(t), t.IsOptional);
        }).OrderBy(b => b.Optional).ToList(); // everyday types first, each group by name
    }

    /// <summary>Validates and records a request. HR can apply on someone's behalf and approve in the same step.</summary>
    public async Task<(LeaveRequest? Request, string? Error)> ApplyAsync(int employeeId, ApplyLeaveRequest input, string appliedBy,
        bool approveImmediately = false, CancellationToken ct = default)
    {
        var employee = await db.Employees.Include(e => e.Shift).FirstOrDefaultAsync(e => e.Id == employeeId, ct);
        if (employee is null) return (null, "Employee not found.");
        if (!employee.IsCurrent) return (null, "Leave cannot be applied for a former employee.");
        var type = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == input.LeaveTypeId && t.IsActive, ct);
        if (type is null) return (null, "Choose a leave type.");
        if (type.OnlyForGender is { } g && employee.Gender != g) return (null, $"{type.Name} is only available to {g.ToString().ToLowerInvariant()} employees.");
        if (string.IsNullOrWhiteSpace(input.Reason)) return (null, "Give a reason.");
        if (input.ToDate < input.FromDate) return (null, "The end date is before the start date.");
        if (input.FromDate.Year != input.ToDate.Year) return (null, "A request cannot span two leave years. Split it at 31 December.");
        if ((input.ToDate.DayNumber - input.FromDate.DayNumber) > 180) return (null, "A single request can cover at most 180 days.");
        if (input.IsHalfDay && input.FromDate != input.ToDate) return (null, "A half day must start and end on the same date.");
        if (input.IsHalfDay && !type.AllowHalfDay) return (null, $"{type.Name} cannot be taken as a half day.");
        if (input.FromDate < employee.DateOfJoining) return (null, "Leave cannot start before the joining date.");
        var eligibleFrom = employee.DateOfJoining.AddMonths(type.MinServiceMonths);
        if (input.FromDate < eligibleFrom) return (null, $"{type.Name} is available after {type.MinServiceMonths} months of service (from {eligibleFrom:dd MMM yyyy}).");

        var overlap = await db.LeaveRequests.AnyAsync(r => r.EmployeeId == employeeId
            && (r.Status == RequestStatus.Pending || r.Status == RequestStatus.Approved)
            && r.FromDate <= input.ToDate && r.ToDate >= input.FromDate, ct);
        if (overlap) return (null, "These dates overlap another pending or approved leave request.");

        var isNonWorking = await NonWorkingDaysAsync(employee, input.FromDate, input.ToDate, ct);
        var days = LeaveCalculator.ChargeableDays(input.FromDate, input.ToDate, input.IsHalfDay, type.CountsNonWorkingDays, isNonWorking);
        if (days == 0) return (null, "Those dates are all weekly offs or holidays, so no leave is needed.");

        if (!type.AllowNegativeBalance)
        {
            var balance = (await BalancesAsync(employeeId, input.FromDate.Year, ct)).FirstOrDefault(b => b.LeaveTypeId == type.Id);
            var available = balance?.Available ?? 0;
            if (days > available) return (null, $"Not enough {type.Name} balance: {days:0.#} day(s) requested, {available:0.#} available.");
        }

        var request = new LeaveRequest
        {
            EmployeeId = employeeId, LeaveTypeId = type.Id, FromDate = input.FromDate, ToDate = input.ToDate,
            IsHalfDay = input.IsHalfDay, HalfDaySession = input.IsHalfDay ? input.HalfDaySession ?? HalfDaySession.FirstHalf : null,
            Days = days, Reason = input.Reason.Trim(), AppliedBy = appliedBy
        };
        if (approveImmediately)
            (request.Status, request.DecidedBy, request.DecidedAtUtc, request.DecisionNote) = (RequestStatus.Approved, appliedBy, time.GetUtcNow().UtcDateTime, "Applied and approved by HR");
        db.LeaveRequests.Add(request);
        await db.SaveChangesAsync(ct);
        if (approveImmediately)
        {
            await processor.ProcessAsync(request.FromDate, request.ToDate, [employeeId], ct);
            if (notify is not null) await notify.LeaveDecidedAsync(request);
        }
        else if (notify is not null) await notify.LeaveRequestedAsync(request);
        return (request, null);
    }

    public async Task<string?> DecideAsync(int requestId, bool approve, string? note, string decidedBy, CancellationToken ct = default)
    {
        var r = await db.LeaveRequests.Include(x => x.LeaveType).FirstOrDefaultAsync(x => x.Id == requestId, ct);
        if (r is null) return "Request not found.";
        if (r.Status != RequestStatus.Pending) return $"This request is already {r.Status.ToString().ToLowerInvariant()}.";
        if (!approve && string.IsNullOrWhiteSpace(note)) return "Give a reason for rejecting.";

        if (approve && r.LeaveType is { AllowNegativeBalance: false })
        {
            // Balance can have moved since the application (another approval, an adjustment).
            var balance = (await BalancesAsync(r.EmployeeId, r.FromDate.Year, ct)).FirstOrDefault(b => b.LeaveTypeId == r.LeaveTypeId);
            if (balance is not null && balance.Available < 0)
                return $"Approving would overdraw {r.LeaveType.Name}: only {balance.Available + r.Days:0.#} day(s) remain.";
        }
        r.Status = approve ? RequestStatus.Approved : RequestStatus.Rejected;
        (r.DecidedBy, r.DecidedAtUtc, r.DecisionNote) = (decidedBy, time.GetUtcNow().UtcDateTime, note?.Trim());
        await db.SaveChangesAsync(ct);
        if (approve) await processor.ProcessAsync(r.FromDate, r.ToDate, [r.EmployeeId], ct);
        if (notify is not null) await notify.LeaveDecidedAsync(r);
        return null;
    }

    /// <summary>Employees may withdraw pending requests, or approved ones that haven't started. HR may cancel any.</summary>
    public async Task<string?> CancelAsync(int requestId, string cancelledBy, bool isHr, int? requesterEmployeeId, CancellationToken ct = default)
    {
        var r = await db.LeaveRequests.FirstOrDefaultAsync(x => x.Id == requestId, ct);
        if (r is null) return "Request not found.";
        if (!isHr && r.EmployeeId != requesterEmployeeId) return "You can only cancel your own requests.";
        if (r.Status is RequestStatus.Rejected or RequestStatus.Cancelled) return "This request is already closed.";
        if (!isHr && r.Status == RequestStatus.Approved && r.FromDate <= await TodayAsync(ct))
            return "This leave has already started. Ask HR to cancel it.";

        var wasApproved = r.Status == RequestStatus.Approved;
        r.Status = RequestStatus.Cancelled;
        (r.DecidedBy, r.DecidedAtUtc, r.DecisionNote) = (cancelledBy, time.GetUtcNow().UtcDateTime, "Cancelled");
        await db.SaveChangesAsync(ct);
        if (wasApproved) await processor.ProcessAsync(r.FromDate, r.ToDate, [r.EmployeeId], ct);
        // Withdrawing your own request needs no email; HR cancelling it does.
        if (r.EmployeeId != requesterEmployeeId && notify is not null) await notify.LeaveDecidedAsync(r);
        return null;
    }

    public static LeaveRequestDto ToDto(LeaveRequest r) => new(r.Id, r.EmployeeId, r.Employee?.FullName ?? "", r.LeaveType?.Name ?? "",
        r.LeaveType?.Color ?? "#4f46e5", r.FromDate, r.ToDate, r.IsHalfDay, r.HalfDaySession, r.Days, r.Reason, r.Status,
        r.DecidedBy, r.DecisionNote, r.CreatedAtUtc);

    private async Task<Func<DateOnly, bool>> NonWorkingDaysAsync(Employee employee, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var shift = employee.Shift ?? await db.Shifts.FirstOrDefaultAsync(s => s.IsDefault && s.IsActive, ct);
        var holidays = (await db.Holidays.Where(h => h.Date >= from && h.Date <= to && (h.BranchId == null || h.BranchId == employee.BranchId))
            .Select(h => h.Date).ToListAsync(ct)).ToHashSet();
        return d => holidays.Contains(d) || AttendanceCalculator.IsWeeklyOff(d, shift);
    }

    private async Task<DateOnly> TodayAsync(CancellationToken ct)
    {
        var companyId = db.CurrentCompanyId ?? throw new InvalidOperationException("Leave is managed within a company.");
        return new CompanyClock(await db.Companies.SingleAsync(c => c.Id == companyId, ct), time).Today;
    }
}
