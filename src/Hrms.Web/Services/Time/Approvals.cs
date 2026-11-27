using System.Security.Claims;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services.Time;

/// <summary>What is being decided: each has its own approve permission.</summary>
public enum ApprovalKind { Leave, Correction }

/// <summary>
/// Who may decide an employee's leave and attendance corrections: anyone whose role has the
/// approve permission (within their data access), or the employee's line manager. Never the
/// employee themselves.
/// </summary>
public class ApprovalRules(HrmsDbContext db, Access.AccessService access)
{
    private static string Permission(ApprovalKind kind) => kind == ApprovalKind.Leave ? Permissions.LeaveApprove : Permissions.AttendanceApprove;

    public async Task<bool> CanApproveAsync(ClaimsPrincipal user, int employeeId, ApprovalKind kind, CancellationToken ct = default)
    {
        var me = user.EmployeeId();
        if (me == employeeId) return false;
        // The employee query honours data access, so an approver limited to some branches can't decide for others.
        if ((await access.GetAsync(user, ct)).Can(Permission(kind))) return await db.Employees.AnyAsync(e => e.Id == employeeId, ct);
        return me is not null && await db.Employees.AnyAsync(e => e.Id == employeeId && e.ReportsToId == me, ct);
    }

    /// <summary>Employees whose requests this user decides: everyone they can see with the approve permission, otherwise direct reports.</summary>
    public IQueryable<Employee> Approvable(ClaimsPrincipal user, ApprovalKind kind)
    {
        var me = user.EmployeeId();
        var all = db.Employees.Where(e => e.Id != me);
        return access.Current.Can(Permission(kind)) ? all : all.Where(e => me != null && e.ReportsToId == me);
    }

    public async Task<bool> IsApproverAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
        user.CompanyId() is not null &&
        ((await access.GetAsync(user, ct)).CanAny(Permissions.LeaveApprove, Permissions.AttendanceApprove)
         || (user.EmployeeId() is { } me && await db.Employees.AnyAsync(e => e.ReportsToId == me && e.Status != EmployeeStatus.Separated, ct)));

    public async Task<int> PendingCountAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        await access.GetAsync(user, ct);
        var leaveTeam = Approvable(user, ApprovalKind.Leave).Select(e => e.Id);
        var correctionTeam = Approvable(user, ApprovalKind.Correction).Select(e => e.Id);
        return await db.LeaveRequests.CountAsync(r => r.Status == RequestStatus.Pending && leaveTeam.Contains(r.EmployeeId), ct)
             + await db.AttendanceRegularizations.CountAsync(r => r.Status == RequestStatus.Pending && correctionTeam.Contains(r.EmployeeId), ct);
    }
}

public class RegularizationService(HrmsDbContext db, PunchService punches, TimeProvider time, Email.Notifier? notify = null)
{
    public async Task<string?> SubmitAsync(int employeeId, DateOnly date, TimeOnly? checkIn, TimeOnly? checkOut, string reason, CancellationToken ct = default)
    {
        var companyId = db.CurrentCompanyId!.Value;
        var clock = new CompanyClock(await db.Companies.SingleAsync(c => c.Id == companyId, ct), time);
        if (checkIn is null && checkOut is null) return "Enter the check-in time, the check-out time, or both.";
        if (checkIn is { } i && checkOut is { } o && o <= i) return "Check-out must be after check-in (for a night shift, request each day separately).";
        if (date > clock.Today) return "You cannot correct a future date.";
        if (date < clock.Today.AddDays(-60)) return "Corrections older than 60 days need HR.";
        if (string.IsNullOrWhiteSpace(reason)) return "Give a reason.";
        if (await db.AttendanceRegularizations.AnyAsync(r => r.EmployeeId == employeeId && r.Date == date && r.Status == RequestStatus.Pending, ct))
            return "You already have a pending correction for this date.";

        var request = new AttendanceRegularization { EmployeeId = employeeId, Date = date, CheckIn = checkIn, CheckOut = checkOut, Reason = reason.Trim() };
        db.AttendanceRegularizations.Add(request);
        await db.SaveChangesAsync(ct);
        if (notify is not null) await notify.CorrectionRequestedAsync(request);
        return null;
    }

    /// <summary>Approval adds the requested times as punches; the original punches stay, so the record shows what actually happened.</summary>
    public async Task<string?> DecideAsync(int id, bool approve, string? note, string decidedBy, CancellationToken ct = default)
    {
        var r = await db.AttendanceRegularizations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return "Request not found.";
        if (r.Status != RequestStatus.Pending) return "This request has already been decided.";
        if (!approve && string.IsNullOrWhiteSpace(note)) return "Give a reason for rejecting.";

        r.Status = approve ? RequestStatus.Approved : RequestStatus.Rejected;
        (r.DecidedBy, r.DecidedAtUtc, r.DecisionNote) = (decidedBy, time.GetUtcNow().UtcDateTime, note?.Trim());
        await db.SaveChangesAsync(ct);

        if (approve)
        {
            var clock = new CompanyClock(await db.Companies.SingleAsync(c => c.Id == r.CompanyId, ct), time);
            var list = new List<NewPunch>();
            if (r.CheckIn is { } i) list.Add(new NewPunch(r.EmployeeId, clock.ToUtc(r.Date.ToDateTime(i)), PunchSource.Regularization, PunchDirection.In, Note: r.Reason, RecordedBy: decidedBy));
            if (r.CheckOut is { } o) list.Add(new NewPunch(r.EmployeeId, clock.ToUtc(r.Date.ToDateTime(o)), PunchSource.Regularization, PunchDirection.Out, Note: r.Reason, RecordedBy: decidedBy));
            await punches.AddAsync(list, ct);
        }
        if (notify is not null) await notify.CorrectionDecidedAsync(r);
        return null;
    }
}
