using System.Security.Cryptography;
using System.Text;
using Hrms.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace Hrms.Web.Services.Email;

/// <summary>
/// "Forgot password" links (Identity's reset token, which works once and expires), and the
/// sign-in details emailed when someone else chooses a login's password.
/// </summary>
public static class AccountLinks
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public static async Task<string> SetPasswordUrlAsync(UserManager<ApplicationUser> users, Notifier notifier, ApplicationUser user)
    {
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        return notifier.Url($"/account/resetpassword?uid={Uri.EscapeDataString(user.Id)}&token={encoded}");
    }

    public static string? DecodeToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token)); }
        catch (FormatException) { return null; }
    }

    /// <summary>A password to email, easy to type: three groups of four, e.g. "Kp7m-Xq3r-Tz9w".</summary>
    public static string TemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnpqrstuvwxyz", digits = "23456789";
        var chars = new List<char> { Pick(upper), Pick(lower), Pick(digits) };
        while (chars.Count < 12) chars.Add(Pick(upper + lower + digits));
        var mixed = chars.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray();
        return $"{new string(mixed, 0, 4)}-{new string(mixed, 4, 4)}-{new string(mixed, 8, 4)}";

        static char Pick(string set) => set[RandomNumberGenerator.GetInt32(set.Length)];
    }

    /// <summary>
    /// For a password someone else chose: makes the owner replace it at their next sign-in, emails
    /// it with the portal link, and returns how the details reach them, for the confirmation message.
    /// </summary>
    public static async Task<string> SendSignInDetailsAsync(UserManager<ApplicationUser> users, Notifier notifier, ApplicationUser user, string password, bool isNew)
    {
        user.MustChangePassword = true;
        await users.UpdateAsync(user);
        if (!user.IsActive) return "The login is switched off, so no sign-in details were sent.";
        await notifier.SignInDetailsAsync(user, password, isNew);
        return notifier.IsSending(user.CompanyId)
            ? $"The sign-in details have been emailed to {user.Email}."
            : $"Email isn't set up yet, so give {user.FullName} these details yourself: sign in as {user.Email} with the temporary password {password}";
    }
}
