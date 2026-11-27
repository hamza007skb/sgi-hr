using System.Security.Claims;
using System.Text;
using Hrms.Core.Common;
using Hrms.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using QRCoder;

namespace Hrms.Web.Identity;

public class SecurityOptions
{
    /// <summary>Platform and company administrators must use an authenticator app. On unless switched off.</summary>
    public bool RequireTwoFactorForAdmins { get; set; } = true;
    /// <summary>The name the authenticator app shows next to the code.</summary>
    public string AuthenticatorIssuer { get; set; } = "HRMS";
}

/// <summary>Claims the sign-in ticket carries so enforcement needs no database call per request.</summary>
public static class TwoFactorClaims
{
    public const string Required = "hrms:2fa_required";
    public const string Enabled = "hrms:2fa";

    public static bool MustSetUpTwoFactor(this ClaimsPrincipal user) =>
        user.HasClaim(Required, "1") && !user.HasClaim(Enabled, "1");
}

public static class TwoFactorRules
{
    /// <summary>
    /// Platform staff, and anyone holding a company role that asks for it (the company administrator
    /// role always does): people who can change a lot, including who else can, so a stolen password
    /// alone must not be enough. Security:RequireTwoFactorForAdmins switches the rule off entirely.
    /// </summary>
    public static async Task<bool> IsRequiredAsync(UserManager<ApplicationUser> users, HrmsDbContext db, ApplicationUser user, SecurityOptions options) =>
        options.RequireTwoFactorForAdmins
        && await Services.Access.AccessService.RequiresTwoFactorAsync(db, user, await users.IsInRoleAsync(user, Roles.SuperAdmin));

    /// <summary>People type codes with spaces or dashes ("123 456"); the token providers want bare digits.</summary>
    public static string Normalize(string? code) => new((code ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());

    /// <summary>
    /// Recovery codes are stored as "ABCDE-12345" and compared exactly, so keep the dash, upper-case
    /// what was typed, and put the dash back if it was left out.
    /// </summary>
    public static string NormalizeRecoveryCode(string? code)
    {
        var bare = Normalize(code).ToUpperInvariant();
        return bare.Length == 10 ? $"{bare[..5]}-{bare[5..]}" : bare;
    }

    /// <summary>The shared key in groups of four, which is how people copy it by hand.</summary>
    public static string FormatKey(string key)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4) sb.Append(key.AsSpan(i, Math.Min(4, key.Length - i))).Append(' ');
        return sb.ToString().TrimEnd().ToLowerInvariant();
    }

    /// <summary>The otpauth:// address every authenticator app understands (Microsoft, Google, Authy, 1Password…).</summary>
    public static string AuthenticatorUri(string issuer, string account, string key) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={key}&issuer={Uri.EscapeDataString(issuer)}&digits=6";

    public static string QrCodeDataUri(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(6);
        return "data:image/png;base64," + Convert.ToBase64String(png);
    }
}

/// <summary>Pages an administrator without two-step sign-in can still reach: signing in and out, and setting it up.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowWithoutTwoFactorAttribute : Attribute, IFilterMetadata;

/// <summary>
/// Sends an administrator who hasn't set up two-step sign-in to the setup page, whatever they
/// asked for. The API is not covered here: its login refuses such accounts outright.
/// </summary>
public sealed class TwoFactorEnforcementFilter : IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        if (http.Request.Path.StartsWithSegments("/api") || !http.User.MustSetUpTwoFactor()) return Task.CompletedTask;
        if (context.Filters.OfType<AllowWithoutTwoFactorAttribute>().Any()
            || context.ActionDescriptor.EndpointMetadata.OfType<AllowWithoutTwoFactorAttribute>().Any())
            return Task.CompletedTask;
        context.Result = new RedirectToActionResult("Index", "Security", new { required = true });
        return Task.CompletedTask;
    }
}

public static class TwoFactorReset
{
    /// <summary>
    /// Turns two-step sign-in off and throws away the authenticator key and recovery codes, so the
    /// old phone and any written-down codes stop working. Rotates the security stamp, which also
    /// forgets every "remembered" device and ends other sessions within minutes.
    /// </summary>
    public static async Task ClearAsync(UserManager<ApplicationUser> users, ApplicationUser user)
    {
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0);
    }
}
