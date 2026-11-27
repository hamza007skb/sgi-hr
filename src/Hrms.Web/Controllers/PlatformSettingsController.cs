using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hrms.Web.Controllers;

/// <summary>
/// Settings kept in the database so a new client's server is set up from the browser instead of by
/// editing files: each company's own mail server (and the platform's, for platform staff emails) and
/// each company's own Firebase key for push notifications. Platform staff with the settings permission only.
/// </summary>
[Authorize(Policy = Policies.Platform)]
[Permission(Permissions.PlatformSettings)]
[Route("platform/settings/{action=Email}")]
public class PlatformSettingsController(
    HrmsDbContext db,
    EmailSettingsStore store,
    IEmailSettings settings,
    IOptionsMonitor<EmailOptions> file,
    EmailSender sender,
    UserManager<ApplicationUser> users,
    Services.Push.PushSender push) : AppController
{
    public class EmailForm
    {
        /// <summary>Whose mail server: a company, or null for the platform's own emails.</summary>
        public int? CompanyId { get; set; }
        public EmailMode Mode { get; set; }
        [Display(Name = "Mail server")] public string? Host { get; set; }
        public int Port { get; set; } = 587;
        public SmtpSecurity Security { get; set; } = SmtpSecurity.Auto;
        [Display(Name = "User name")] public string? Username { get; set; }
        /// <summary>Blank keeps the saved password.</summary>
        public string? Password { get; set; }
        public bool ClearPassword { get; set; }
        [Display(Name = "Sender address")] public string? FromAddress { get; set; }
        [Display(Name = "Sender name")] public string? FromName { get; set; }
        [Display(Name = "Send the test to")] public string? TestTo { get; set; }
    }

    /// <summary>One line of the list of mail servers: whose, and what is saved for it.</summary>
    public record EmailRow(int? CompanyId, string Name, bool IsActive, EmailSettingsRecord? Saved);

    /// <param name="companyId">The company whose mail server to show; none: the first company.</param>
    /// <param name="platform">The platform's own mail server instead (platform staff emails).</param>
    [HttpGet]
    public async Task<IActionResult> Email(int? companyId, bool platform)
    {
        var rows = await RowsAsync();
        var row = platform ? rows[^1]
            : rows.FirstOrDefault(r => r.CompanyId is not null && (companyId is null || r.CompanyId == companyId)) ?? rows[^1];
        var o = settings.For(row.CompanyId);
        var form = new EmailForm
        {
            CompanyId = row.CompanyId,
            // A company nobody has set up yet starts from "send through a mail server", with its own name as sender.
            Mode = o.NotSetUp ? EmailMode.Smtp : o.Mode, Host = o.Host, Port = o.Port, Security = o.Security, Username = o.Username,
            FromAddress = o.FromAddress, FromName = string.IsNullOrWhiteSpace(o.FromName) ? row.Name : o.FromName,
            TestTo = (await users.GetUserAsync(User))?.Email
        };
        await LookupsAsync(rows, row);
        return View(form);
    }

    [HttpPost]
    public async Task<IActionResult> Email(EmailForm f, bool test)
    {
        var rows = await RowsAsync();
        var row = rows.FirstOrDefault(r => r.CompanyId == f.CompanyId);
        if (row is null) return NotFound();
        f.Host = f.Host?.Trim();
        f.Username = f.Username?.Trim();
        f.FromAddress = f.FromAddress?.Trim();
        f.FromName = string.IsNullOrWhiteSpace(f.FromName) ? row.Name : f.FromName.Trim();
        if (f.Mode == EmailMode.Smtp)
        {
            if (string.IsNullOrWhiteSpace(f.Host)) ModelState.AddModelError(nameof(f.Host), "Enter the mail server, e.g. smtp.office365.com.");
            if (f.Port is < 1 or > 65535) ModelState.AddModelError(nameof(f.Port), "Between 1 and 65535; usually 587 or 465.");
        }
        if (f.Mode != EmailMode.Disabled && !IsEmail(f.FromAddress))
            ModelState.AddModelError(nameof(f.FromAddress), "Enter the address emails are sent from, e.g. hr@company.com.");
        if (test && f.Mode != EmailMode.Disabled && !IsEmail(f.TestTo)) ModelState.AddModelError(nameof(f.TestTo), "Enter an address to send the test to.");
        if (!ModelState.IsValid) { await LookupsAsync(rows, row); return View(f); }

        var saved = await db.EmailSettings.Where(x => x.CompanyId == f.CompanyId).OrderBy(x => x.Id).FirstOrDefaultAsync();
        // The platform's first save also keeps a password that so far came from the configuration file.
        var fromFile = f.CompanyId is null ? NullIfEmpty(file.CurrentValue.Password) : null;
        var keptPassword = saved is not null ? saved.ProtectedPassword : fromFile is null ? null : store.Protector.Protect(fromFile);
        saved ??= db.EmailSettings.Add(new EmailSettingsRecord { CompanyId = f.CompanyId }).Entity;
        (saved.Mode, saved.Host, saved.Port, saved.Security) = (f.Mode, NullIfEmpty(f.Host), f.Port, f.Security);
        (saved.Username, saved.FromAddress, saved.FromName, saved.UpdatedBy) = (NullIfEmpty(f.Username), NullIfEmpty(f.FromAddress), f.FromName, CurrentUserName);
        saved.ProtectedPassword = !string.IsNullOrEmpty(f.Password) ? store.Protector.Protect(f.Password) : f.ClearPassword ? null : keptPassword;
        await db.SaveChangesAsync();
        store.Changed(); // takes effect now, for this company only

        IActionResult Back() => f.CompanyId is { } id ? RedirectToAction(nameof(Email), new { companyId = id }) : RedirectToAction(nameof(Email), new { platform = true });
        var summary = f.Mode switch
        {
            EmailMode.Disabled => $"{row.Name}: email settings saved. Sending is switched off: emails are recorded but not delivered.",
            EmailMode.Pickup => $"{row.Name}: email settings saved. Emails are written to a folder on the server instead of being sent.",
            _ => $"{row.Name}: email settings saved. Emails now go through {f.Host}."
        };
        if (!test || f.Mode == EmailMode.Disabled) { Success(summary); return Back(); }

        var o = settings.For(f.CompanyId);
        var (error, redirected) = await SendTestAsync(row, o, f.TestTo!.Trim());
        if (error is not null) Error($"Settings saved, but the test email failed: {error}");
        else if (f.Mode == EmailMode.Pickup) Success($"{summary} The test email was written to {EmailSender.PickupDirectory(o)}.");
        else Success($"{summary} A test email was sent to {redirected ?? f.TestTo!.Trim()}"
            + (redirected is null ? "" : " (this server's configuration redirects all email there)") + "; check that it arrived, and the junk folder.");
        return Back();
    }

    /// <summary>Sends straight away rather than through the outbox, so the mail server's own answer can be shown.</summary>
    private async Task<(string? Error, string? RedirectedTo)> SendTestAsync(EmailRow row, EmailOptions o, string to)
    {
        var (html, text) = new EmailContent().Greeting(null)
            .Para($"This is a test of {row.Name}'s mail server from Platform → Email settings in HRMS. If you can read it, {row.Name}'s emails will reach people.")
            .Details(("Mail server", o.Mode == EmailMode.Smtp ? $"{o.Host}:{o.Port}" : "Pickup folder"), ("Sender", $"{o.FromName} <{o.FromAddress}>"),
                ("Sent", DateTime.UtcNow.ToString("dd MMM yyyy HH:mm 'UTC'")))
            .Render(row.Name, "Email is working", "Sent by HRMS.");
        try
        {
            var message = new EmailMessage { CompanyId = row.CompanyId, ToAddress = to, FromName = o.FromName, Subject = $"{row.Name}: HRMS test email", HtmlBody = html, TextBody = text };
            return (null, await sender.SendAsync(message, o));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (ex.InnerException is { } inner && inner.Message != ex.Message ? $"{ex.Message} ({inner.Message})" : ex.Message, null);
        }
    }

    /// <summary>Every company's mail server, then the platform's own (always last).</summary>
    private async Task<List<EmailRow>> RowsAsync()
    {
        var saved = await db.EmailSettings.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        var companies = await db.Companies.AsNoTracking().OrderByDescending(c => c.IsActive).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.IsActive }).ToListAsync();
        return [.. companies.Select(c => new EmailRow(c.Id, c.Name, c.IsActive, saved.FirstOrDefault(s => s.CompanyId == c.Id))),
            new EmailRow(null, "Platform staff", true, saved.FirstOrDefault(s => s.CompanyId is null))];
    }

    private async Task LookupsAsync(List<EmailRow> rows, EmailRow row)
    {
        var o = settings.For(row.CompanyId);
        ViewBag.Rows = rows;
        ViewBag.Row = row;
        ViewBag.Saved = row.Saved;
        ViewBag.FromFile = row.CompanyId is null && row.Saved is null;
        ViewBag.HasPassword = row.Saved is null ? row.CompanyId is null && !string.IsNullOrEmpty(o.Password) : row.Saved.ProtectedPassword is not null;
        ViewBag.PasswordUnreadable = row.Saved?.ProtectedPassword is { } p && store.Unprotect(p) is null;
        ViewBag.RedirectAllTo = NullIfEmpty(file.CurrentValue.RedirectAllTo);
        var since = DateTime.UtcNow.AddDays(-7);
        ViewBag.Recent = await db.EmailMessages.IgnoreQueryFilters().Where(m => m.CreatedAtUtc >= since && m.CompanyId == row.CompanyId)
            .GroupBy(m => m.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
    }

    // ---- push notifications ------------------------------------------------------------------

    /// <summary>One line of the list of Firebase keys: whose, and what is saved for it.</summary>
    public record PushRow(int CompanyId, string Name, bool IsActive, PushSettingsRecord? Saved);

    /// <param name="companyId">The company whose push settings to show; none: the first company.</param>
    [HttpGet]
    public async Task<IActionResult> Push(int? companyId)
    {
        var rows = await PushRowsAsync();
        if (rows.Count == 0) { Error("Add a company first: push notifications are set per company."); return RedirectToAction(nameof(Email), new { platform = true }); }
        var row = rows.FirstOrDefault(r => r.CompanyId == companyId) ?? rows[0];
        await PushLookupsAsync(rows, row);
        ViewBag.TestTo = (await users.GetUserAsync(User))?.Email;
        return View();
    }

    /// <param name="keyFile">The service-account JSON from Firebase; <paramref name="keyJson"/> is the same, pasted.</param>
    /// <param name="test">Also send a test notification to the phones of the login <paramref name="testTo"/>, who must belong to the company.</param>
    [HttpPost, RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Push(int companyId, bool enabled, IFormFile? keyFile, string? keyJson, bool test, string? testTo)
    {
        var row = (await PushRowsAsync()).FirstOrDefault(r => r.CompanyId == companyId);
        if (row is null) return NotFound();
        IActionResult Back() => RedirectToAction(nameof(Push), new { companyId });
        var saved = await db.PushSettings.FirstOrDefaultAsync(x => x.CompanyId == companyId);
        string? json = null;
        if (keyFile is { Length: > 0 })
        {
            using var reader = new StreamReader(keyFile.OpenReadStream());
            json = await reader.ReadToEndAsync();
        }
        else if (!string.IsNullOrWhiteSpace(keyJson)) json = keyJson.Trim();

        if (json is not null && Services.Push.PushSender.Describe(json).Error is { } bad) { Error(bad); return Back(); }
        if (enabled && json is null && saved?.ProtectedSecret is null) { Error($"Upload {row.Name}'s Firebase key before switching push notifications on."); return Back(); }
        saved ??= db.PushSettings.Add(new PushSettingsRecord { CompanyId = companyId }).Entity;
        if (json is not null)
        {
            var (projectId, clientEmail, _) = Services.Push.PushSender.Describe(json);
            (saved.ProjectId, saved.ClientEmail, saved.ProtectedSecret) = (projectId, clientEmail, push.Protector.Protect(json));
        }
        (saved.Enabled, saved.UpdatedBy) = (enabled, CurrentUserName);
        await db.SaveChangesAsync();
        push.Changed(); // takes effect now, for this company only

        var check = enabled ? await push.CheckAsync(companyId) : null;
        if (check is { Ok: false }) { Error($"{row.Name}: saved, but Firebase refused the key: {check.Message}"); return Back(); }
        var summary = enabled ? $"{row.Name}: push notifications are on. {check!.Message}" : $"{row.Name}: push notifications are off; its staff get no notifications.";
        if (!test || !enabled) { Success(summary); return Back(); }

        var login = string.IsNullOrWhiteSpace(testTo) ? null : await users.FindByEmailAsync(testTo.Trim());
        if (login is not null && login.CompanyId != companyId)
        {
            Error($"{summary} No test was sent: {login.FullName} isn't in {row.Name}. Use the email of someone in {row.Name} who has the app.");
            return Back();
        }
        var tokens = login is null ? [] : await db.PushDevices.Where(d => d.UserId == login.Id).Select(d => d.Token).ToListAsync();
        if (tokens.Count == 0)
        {
            Error($"{summary} No test was sent: {(login is null ? "there is no login with that email" : $"{login.FullName} hasn't signed in to the app 1.1 or later on any phone yet")}.");
            return Back();
        }
        var dead = await push.SendAsync(companyId, tokens, "HRMS test notification", "If you can read this, notifications reach this phone.", Services.Push.PushRoutes.Leave);
        if (dead.Count > 0) await db.PushDevices.Where(d => dead.Contains(d.Token)).ExecuteDeleteAsync();
        var sent = tokens.Count - dead.Count;
        if (sent > 0) Success($"{summary} A test notification was sent to {sent} phone{(sent == 1 ? "" : "s")} of {login!.FullName}.");
        else Error($"{summary} Firebase no longer knows {login!.FullName}'s phone (app removed or reinstalled); it has been forgotten. Sign in to the app again.");
        return Back();
    }

    /// <summary>Every company, with its Firebase settings if it has any.</summary>
    private async Task<List<PushRow>> PushRowsAsync()
    {
        var saved = await db.PushSettings.AsNoTracking().ToListAsync();
        var companies = await db.Companies.AsNoTracking().OrderByDescending(c => c.IsActive).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.IsActive }).ToListAsync();
        return companies.Select(c => new PushRow(c.Id, c.Name, c.IsActive, saved.FirstOrDefault(s => s.CompanyId == c.Id))).ToList();
    }

    private async Task PushLookupsAsync(List<PushRow> rows, PushRow row)
    {
        ViewBag.Rows = rows;
        ViewBag.Row = row;
        ViewBag.Saved = row.Saved;
        var devices = db.PushDevices.Where(d => d.User!.CompanyId == row.CompanyId);
        ViewBag.Phones = await devices.CountAsync();
        ViewBag.People = await devices.Select(d => d.UserId).Distinct().CountAsync();
    }

    private static bool IsEmail(string? s) => !string.IsNullOrWhiteSpace(s) && MailAddress.TryCreate(s.Trim(), out _);
    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
