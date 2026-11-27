using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

/// <summary>
/// The company's email settings and log. EmailMessage isn't tenant-filtered (the dispatcher needs
/// every company's), so every query here scopes by CompanyId explicitly.
/// </summary>
[Permission(Permissions.EmailManage)]
[Route("setup/email/{action=Index}/{id?}")]
public class EmailController(HrmsDbContext db, Notifier notifier, UserManager<ApplicationUser> users, IEmailSettings settings, EmailSignal signal) : AppController
{
    public static readonly (EmailCategory Category, string Label, string Detail)[] Choices =
    [
        (EmailCategory.LeaveRequests, "Leave requests", "Managers (or HR) hear when someone applies for leave"),
        (EmailCategory.LeaveDecisions, "Leave decisions", "Employees hear when their leave is approved, rejected or cancelled"),
        (EmailCategory.AttendanceCorrections, "Attendance corrections", "Requests to managers and decisions back to employees"),
        (EmailCategory.Payslips, "Payslip ready", "Employees get a link when payroll is approved (no amounts in the email)"),
        (EmailCategory.Interviews, "Interview invitations", "Panel members get calendar invitations and cancellations"),
        (EmailCategory.CandidateEmails, "Candidate emails", "Application received, interview invitations and decline emails"),
        (EmailCategory.JobApprovals, "Job approvals", "HR and admins hear when a job is submitted for approval"),
        (EmailCategory.Performance, "Performance", "Appraisal steps, goals to agree, feedback requests and improvement plans"),
    ];

    public async Task<IActionResult> Index(EmailStatus? status)
    {
        var q = db.EmailMessages.Where(m => m.CompanyId == CompanyId);
        if (status is { } s) q = q.Where(m => m.Status == s);
        ViewBag.Status = status;
        ViewBag.Company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        ViewBag.Options = settings.For(CompanyId);
        ViewBag.Counts = await db.EmailMessages.Where(m => m.CompanyId == CompanyId).GroupBy(m => m.Status).ToDictionaryAsync(g => g.Key, g => g.Count());
        return View(await q.OrderByDescending(m => m.CreatedAtUtc).Take(200)
            .Select(m => new EmailMessage { Id = m.Id, ToAddress = m.ToAddress, ToName = m.ToName, Subject = m.Subject, Category = m.Category, Status = m.Status,
                Attempts = m.Attempts, LastError = m.LastError, CreatedAtUtc = m.CreatedAtUtc, SentAtUtc = m.SentAtUtc, RedirectedTo = m.RedirectedTo, AttachmentName = m.AttachmentName })
            .ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Settings(List<EmailCategory>? enabled)
    {
        var company = await db.Companies.SingleAsync(c => c.Id == CompanyId);
        // Anything not ticked is off. Account emails are not on the list and can't be turned off.
        var on = (enabled ?? []).Aggregate(EmailCategory.None, (acc, c) => acc | c);
        company.DisabledEmails = Choices.Select(c => c.Category).Where(c => !on.HasFlag(c)).Aggregate(EmailCategory.None, (acc, c) => acc | c);
        await db.SaveChangesAsync();
        Success("Notification settings saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Test()
    {
        var me = await users.GetUserAsync(User);
        if (me?.Email is null) { Error("Your login has no email address."); return RedirectToAction(nameof(Index)); }
        await notifier.QueueTestAsync(CompanyId, me.Email, me.FullName);
        signal.Wake();
        Success($"Test email queued to {me.Email}. Its status appears below within a few seconds; refresh to see it.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The email as the recipient saw it, for an iframe. Sandboxed: no scripts, no requests out.</summary>
    public async Task<IActionResult> Preview(int id)
    {
        var html = await db.EmailMessages.Where(m => m.Id == id && m.CompanyId == CompanyId).Select(m => m.HtmlBody).FirstOrDefaultAsync();
        if (html is null) return NotFound();
        Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src https: data:";
        return Content(html, "text/html");
    }

    [HttpPost]
    public async Task<IActionResult> Retry(int id)
    {
        var n = await db.EmailMessages.Where(m => m.Id == id && m.CompanyId == CompanyId && m.Status == EmailStatus.Failed)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Pending).SetProperty(m => m.Attempts, 0).SetProperty(m => m.NextAttemptAtUtc, DateTime.UtcNow));
        signal.Wake();
        if (n == 1) Success("Queued to send again."); else Error("Only failed emails can be retried.");
        return RedirectToAction(nameof(Index));
    }
}
