using System.Security.Cryptography;
using System.Text;
using Hrms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Services;

/// <summary>Issues and checks the refresh tokens that keep the mobile app signed in.</summary>
public class AppSessions(HrmsDbContext db, TimeProvider time)
{
    /// <summary>A phone not used for this long has to sign in again.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    public async Task<string> IssueAsync(ApplicationUser user, string? deviceName)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = time.GetUtcNow().UtcDateTime;
        var device = deviceName?.Trim();
        db.AppSessions.Add(new AppSession
        {
            UserId = user.Id, TokenHash = Hash(token), SecurityStamp = user.SecurityStamp ?? "",
            DeviceName = string.IsNullOrEmpty(device) ? null : device[..Math.Min(device.Length, 100)],
            CreatedAtUtc = now, LastUsedAtUtc = now, ExpiresAtUtc = now + Lifetime
        });
        await db.SaveChangesAsync();
        return token;
    }

    /// <summary>The session's user, or null when the token is unknown, expired, revoked, or the password or login changed since.</summary>
    public async Task<ApplicationUser?> UseAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var hash = Hash(token);
        var session = await db.AppSessions.Include(s => s.User).FirstOrDefaultAsync(s => s.TokenHash == hash);
        var now = time.GetUtcNow().UtcDateTime;
        if (session?.User is not { } user || session.RevokedAtUtc is not null || session.ExpiresAtUtc <= now) return null;
        if (!user.IsActive || session.SecurityStamp != (user.SecurityStamp ?? ""))
        {
            session.RevokedAtUtc = now;
            await db.SaveChangesAsync();
            return null;
        }
        // Sliding: each use keeps the phone signed in for another full lifetime. Written at most hourly.
        if (now - session.LastUsedAtUtc > TimeSpan.FromHours(1))
        {
            (session.LastUsedAtUtc, session.ExpiresAtUtc) = (now, now + Lifetime);
            await db.SaveChangesAsync();
        }
        return user;
    }

    public async Task RevokeAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        var hash = Hash(token);
        await db.AppSessions.Where(s => s.TokenHash == hash && s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAtUtc, time.GetUtcNow().UtcDateTime));
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
