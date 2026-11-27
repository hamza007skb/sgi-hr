using System.Text;
using System.Threading.Channels;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Hrms.Web.Services.Email;

/// <summary>Delivers one message through its company's mail server (or the platform's): over SMTP, or as a file in the pickup folder.</summary>
public class EmailSender(IEmailSettings settings)
{
    public Task<string?> SendAsync(EmailMessage m, CancellationToken ct = default) => SendAsync(m, settings.For(m.CompanyId), ct);

    /// <summary>Through the given settings: a test of settings just saved.</summary>
    public async Task<string?> SendAsync(EmailMessage m, EmailOptions o, CancellationToken ct = default)
    {
        if (o.NotSetUp) throw new InvalidOperationException("This company's mail server isn't set up yet (Platform → Email settings).");
        if (o.Mode == EmailMode.Disabled) throw new InvalidOperationException("Email sending is switched off (Platform → Email settings).");
        if (string.IsNullOrWhiteSpace(o.FromAddress)) throw new InvalidOperationException("No sender address is set (Platform → Email settings).");

        var redirect = string.IsNullOrWhiteSpace(o.RedirectAllTo) ? null : o.RedirectAllTo.Trim();
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(m.FromName, o.FromAddress));
        mime.To.Add(new MailboxAddress(m.ToName ?? "", redirect ?? m.ToAddress));
        if (!string.IsNullOrWhiteSpace(m.ReplyTo)) mime.ReplyTo.Add(MailboxAddress.Parse(m.ReplyTo));
        mime.Subject = redirect is null ? m.Subject : $"[to {m.ToAddress}] {m.Subject}";
        mime.Headers.Add("X-HRMS-Message-Id", m.Id.ToString());

        var body = new BodyBuilder { HtmlBody = m.HtmlBody, TextBody = m.TextBody };
        if (m.AttachmentContent is not null)
        {
            var type = ContentType.Parse(m.AttachmentContentType ?? "text/plain");
            body.Attachments.Add(m.AttachmentName ?? "attachment.txt", Encoding.UTF8.GetBytes(m.AttachmentContent), type);
        }
        mime.Body = body.ToMessageBody();

        if (o.Mode == EmailMode.Pickup)
        {
            var dir = PickupDirectory(o);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{m.Id}.eml");
            await mime.WriteToAsync(path, ct);
            return redirect;
        }

        using var smtp = new SmtpClient { Timeout = 30_000 };
        var security = o.Security switch
        {
            SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
            SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
            SmtpSecurity.None => SecureSocketOptions.None,
            _ => SecureSocketOptions.Auto
        };
        await smtp.ConnectAsync(o.Host, o.Port, security, ct);
        if (!string.IsNullOrEmpty(o.Username)) await smtp.AuthenticateAsync(o.Username, o.Password, ct);
        await smtp.SendAsync(mime, ct);
        await smtp.DisconnectAsync(true, ct);
        return redirect;
    }

    public static string PickupDirectory(EmailOptions o) => string.IsNullOrWhiteSpace(o.PickupDirectory)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hrms", "mail")
        : o.PickupDirectory;
}

/// <summary>A nudge from whoever just queued mail, so the dispatcher sends now instead of at its next poll.</summary>
public sealed class EmailSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    public void Wake() => _channel.Writer.TryWrite(true);
    public async Task WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await _channel.Reader.ReadAsync(cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }
}

/// <summary>
/// Sends the outbox. Claims each message with a conditional update (Pending → Sending) so two
/// servers never send the same email; failures retry with growing gaps, then stop as Failed.
/// </summary>
public class EmailDispatcher(IServiceScopeFactory scopes, EmailSignal signal, IOptionsMonitor<EmailOptions> options, IEmailSettings settings, ILogger<EmailDispatcher> log, TimeProvider time)
    : BackgroundService
{
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromHours(3)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        await RecoverStuckAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            // A full batch means there is probably more waiting (e.g. a payroll's worth of payslip emails): go again straight away.
            try { while (await RunOnceAsync(stoppingToken) == BatchSize) { } }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Email dispatch failed."); }
            await signal.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    public const int BatchSize = 25;

    /// <summary>Sends one batch. Returns how many messages were due, sent or not.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var dbOptions = scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>();
        var sender = scope.ServiceProvider.GetRequiredService<EmailSender>();
        await using var db = new HrmsDbContext(dbOptions, new FixedTenantContext(null));
        var now = time.GetUtcNow().UtcDateTime;
        var due = await db.EmailMessages.Where(m => m.Status == EmailStatus.Pending && m.NextAttemptAtUtc <= now)
            .OrderBy(m => m.NextAttemptAtUtc).Take(BatchSize).Select(m => m.Id).ToListAsync(ct);

        var sent = 0;
        foreach (var id in due)
        {
            var claimed = await db.EmailMessages.Where(m => m.Id == id && m.Status == EmailStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Sending).SetProperty(m => m.Attempts, m => m.Attempts + 1), ct);
            if (claimed == 0) continue; // another server took it

            var message = await db.EmailMessages.AsNoTracking().SingleAsync(m => m.Id == id, ct);
            try
            {
                var redirected = await sender.SendAsync(message, ct);
                await db.EmailMessages.Where(m => m.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Status, EmailStatus.Sent).SetProperty(m => m.SentAtUtc, time.GetUtcNow().UtcDateTime)
                    .SetProperty(m => m.LastError, (string?)null).SetProperty(m => m.RedirectedTo, redirected), ct);
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var max = options.CurrentValue.MaxAttempts;
                // Switched off or not set up: retrying won't help; Retry on the company's Email page sends it once it works.
                var giveUp = message.Attempts >= max || settings.For(message.CompanyId).Mode == EmailMode.Disabled;
                var next = time.GetUtcNow().UtcDateTime + Backoff[Math.Min(message.Attempts - 1, Backoff.Length - 1)];
                await db.EmailMessages.Where(m => m.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Status, giveUp ? EmailStatus.Failed : EmailStatus.Pending)
                    .SetProperty(m => m.NextAttemptAtUtc, next)
                    .SetProperty(m => m.LastError, Trim($"{ex.GetType().Name}: {ex.Message}")), ct);
                log.LogWarning("Email {Id} to {To} failed (attempt {Attempt}): {Error}", id, message.ToAddress, message.Attempts, ex.Message);
            }
        }
        if (sent < due.Count) log.LogInformation("Email batch: {Sent} of {Due} sent.", sent, due.Count);
        return due.Count;
    }

    /// <summary>A message left "Sending" by a crash would otherwise never go; put it back in the queue.</summary>
    private async Task RecoverStuckAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        await using var db = new HrmsDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null));
        await db.EmailMessages.Where(m => m.Status == EmailStatus.Sending).ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Pending), ct);
    }

    private static string Trim(string s) => s.Length <= 2000 ? s : s[..2000];
}
