using System.Security.Cryptography;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hrms.Web.Services.Email;

/// <summary>The mail server an email is sent through: each company's own, or the platform's.</summary>
public interface IEmailSettings
{
    /// <summary>
    /// The settings for <paramref name="companyId"/>'s emails (null: the platform's own). A company
    /// nobody has set up comes back switched off with <see cref="EmailOptions.NotSetUp"/>: it never
    /// borrows another company's or the platform's mail server.
    /// </summary>
    EmailOptions For(int? companyId);
}

/// <summary>
/// Reads the mail servers saved under Platform → Email settings, one per company, and lays each over
/// the configuration file, which keeps the development safety net (RedirectAllTo), the pickup folder
/// and the retry limit. The table is small and read on every email, so it is held in memory: saving
/// calls <see cref="Changed"/>, and other servers pick changes up within a minute. No restart.
/// </summary>
public sealed class EmailSettingsStore(IServiceScopeFactory scopes, IDataProtectionProvider protection, IOptionsMonitor<EmailOptions> file,
    TimeProvider time, ILogger<EmailSettingsStore> log) : IEmailSettings
{
    private static readonly TimeSpan HoldFor = TimeSpan.FromMinutes(1);
    private sealed record Snapshot(EmailSettingsRecord? Platform, IReadOnlyDictionary<int, EmailSettingsRecord> Companies, DateTimeOffset ReadAt);
    private Snapshot? _snapshot;

    /// <summary>Makes the next email read the saved settings again.</summary>
    public void Changed() => _snapshot = null;

    public IDataProtector Protector => protection.CreateProtector("Hrms.EmailSettings.Password");

    /// <summary>The saved password, or null when there is none or it can no longer be decrypted (keys lost).</summary>
    public string? Unprotect(string? protectedPassword)
    {
        if (string.IsNullOrEmpty(protectedPassword)) return null;
        try { return Protector.Unprotect(protectedPassword); }
        catch (CryptographicException ex)
        {
            log.LogError(ex, "A saved mail server password can't be decrypted; enter it again under Platform → Email settings.");
            return null;
        }
    }

    public EmailOptions For(int? companyId)
    {
        var o = file.CurrentValue.Copy();
        var snapshot = Read();
        var saved = companyId is { } id ? snapshot?.Companies.GetValueOrDefault(id) : snapshot?.Platform;
        if (saved is not null)
        {
            o.Mode = saved.Mode;
            o.Host = saved.Host ?? "";
            o.Port = saved.Port;
            o.Security = saved.Security;
            o.Username = saved.Username ?? "";
            o.Password = Unprotect(saved.ProtectedPassword) ?? "";
            o.FromAddress = saved.FromAddress ?? "";
            o.FromName = string.IsNullOrWhiteSpace(saved.FromName) ? "HRMS" : saved.FromName;
        }
        // No mail server of its own: nothing is sent. A development server writing every email to a
        // folder (Pickup in its configuration file) is the one exception, so local testing needs no setup.
        else if (companyId is not null)
        {
            o.FromName = ""; // nothing chosen: emails go out under the company's name
            if (o.Mode != EmailMode.Pickup) (o.Mode, o.NotSetUp) = (EmailMode.Disabled, true);
        }
        return o;
    }

    private Snapshot? Read()
    {
        var now = time.GetUtcNow();
        if (_snapshot is { } s && now - s.ReadAt < HoldFor) return s;
        try
        {
            using var scope = scopes.CreateScope();
            using var db = new HrmsDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(null));
            var rows = db.EmailSettings.AsNoTracking().OrderBy(x => x.Id).ToList();
            return _snapshot = new Snapshot(rows.FirstOrDefault(r => r.CompanyId is null),
                rows.Where(r => r.CompanyId is not null).GroupBy(r => r.CompanyId!.Value).ToDictionary(g => g.Key, g => g.First()), now);
        }
        catch (Exception ex)
        {
            // Before the first migration the table doesn't exist yet: the configuration file applies.
            log.LogDebug(ex, "Saved email settings couldn't be read; using the configuration file.");
            return null;
        }
    }
}
