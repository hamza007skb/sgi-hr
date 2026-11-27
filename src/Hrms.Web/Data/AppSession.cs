namespace Hrms.Web.Data;

/// <summary>
/// A phone that stays signed in: the app swaps its refresh token for a short-lived access token
/// whenever it needs one. Only a hash of the token is stored. A session ends when it hasn't been
/// used for <see cref="Services.AppSessions.Lifetime"/>, when the app signs out, or as soon as the
/// password changes or the login is switched off (the user's security stamp no longer matches).
/// Deliberately not an Entity: renewals happen all the time and are not audit-worthy.
/// </summary>
public class AppSession
{
    public long Id { get; set; }
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }
    /// <summary>SHA-256 of the token, hex.</summary>
    public string TokenHash { get; set; } = "";
    public string SecurityStamp { get; set; } = "";
    public string? DeviceName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastUsedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}
