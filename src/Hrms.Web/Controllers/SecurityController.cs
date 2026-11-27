using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Hrms.Web.Controllers;

/// <summary>
/// The signed-in person's own two-step sign-in: set up an authenticator app, make new recovery
/// codes, move to a new phone, or turn it off when their role allows.
/// </summary>
[Authorize, AllowWithoutTwoFactor]
[Route("account/security/{action=Index}")]
public class SecurityController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    IOptions<SecurityOptions> options,
    HrmsDbContext db) : AppController
{
    public class PageModel
    {
        public bool Enabled { get; init; }
        public bool Required { get; init; }
        /// <summary>Sent here because the role needs it; nothing else opens until it's on.</summary>
        public bool Forced { get; init; }
        public int RecoveryCodesLeft { get; init; }
        public bool DeviceRemembered { get; init; }
        public string? SharedKey { get; init; }
        public string? QrCode { get; init; }
        public string Email { get; init; } = "";
    }

    public async Task<IActionResult> Index(bool required = false)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        // Turned on elsewhere (another tab, or a request cut short), so this session predates it.
        // Sign in again with the code rather than quietly upgrading an old session.
        if (user.TwoFactorEnabled && !User.HasClaim(TwoFactorClaims.Enabled, "1"))
        {
            await signIn.SignOutAsync();
            TempData["login.info"] = "Two-step sign-in is on for your account. Sign in again with your password and a code.";
            return RedirectToAction("Login", "Account");
        }
        var mustHave = await TwoFactorRules.IsRequiredAsync(users, db, user, options.Value);
        if (user.TwoFactorEnabled)
            return View(new PageModel
            {
                Enabled = true, Required = mustHave, Email = user.Email ?? "",
                RecoveryCodesLeft = await users.CountRecoveryCodesAsync(user),
                DeviceRemembered = await signIn.IsTwoFactorClientRememberedAsync(user)
            });

        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            await signIn.RefreshSignInAsync(user); // the reset rotated the security stamp; keep this session valid
            key = await users.GetAuthenticatorKeyAsync(user);
        }
        return View(new PageModel
        {
            Required = mustHave, Forced = required && mustHave, Email = user.Email ?? "",
            SharedKey = TwoFactorRules.FormatKey(key!),
            QrCode = TwoFactorRules.QrCodeDataUri(TwoFactorRules.AuthenticatorUri(options.Value.AuthenticatorIssuer, user.Email ?? user.UserName ?? "", key!))
        });
    }

    [HttpPost]
    public async Task<IActionResult> Enable(string? code)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        if (user.TwoFactorEnabled) return RedirectToAction(nameof(Index));
        var valid = await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, TwoFactorRules.Normalize(code));
        if (!valid)
        {
            Error("That code isn't right. Check the app shows HRMS with your email, and enter the code showing now.");
            return RedirectToAction(nameof(Index));
        }
        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        await signIn.RefreshSignInAsync(user);
        return View("RecoveryCodes", codes!.ToList());
    }

    [HttpPost]
    public async Task<IActionResult> NewRecoveryCodes()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!user.TwoFactorEnabled) return RedirectToAction(nameof(Index));
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        return View("RecoveryCodes", codes!.ToList());
    }

    /// <summary>New phone: the old authenticator and codes stop working, and setup starts again.</summary>
    [HttpPost]
    public async Task<IActionResult> Reset(string? password) => await ClearAsync(password, turnOff: false);

    [HttpPost]
    public async Task<IActionResult> Disable(string? password) => await ClearAsync(password, turnOff: true);

    [HttpPost]
    public async Task<IActionResult> ForgetDevice()
    {
        await signIn.ForgetTwoFactorClientAsync();
        Success("This device will ask for a code next time you sign in.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> ClearAsync(string? password, bool turnOff)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        // Someone at an unlocked screen shouldn't be able to strip the second step: ask for the password again.
        if (string.IsNullOrEmpty(password) || !await users.CheckPasswordAsync(user, password))
        {
            Error("Your password wasn't right, so nothing was changed.");
            return RedirectToAction(nameof(Index));
        }
        if (turnOff && await TwoFactorRules.IsRequiredAsync(users, db, user, options.Value))
        {
            Error("Your role requires two-step sign-in, so it can't be turned off. Use \"Set up a new phone\" instead.");
            return RedirectToAction(nameof(Index));
        }
        await TwoFactorReset.ClearAsync(users, user);
        await signIn.ForgetTwoFactorClientAsync();
        await signIn.RefreshSignInAsync(user);
        if (turnOff) Success("Two-step sign-in is off.");
        else Success("Your old authenticator no longer works. Scan the new code below with your new phone.");
        return RedirectToAction(nameof(Index));
    }
}
