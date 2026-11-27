using System.ComponentModel.DataAnnotations;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Infrastructure;
using Hrms.Web.Services.Audit;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers;

[Route("account/{action}")]
[AllowWithoutTwoFactor, AllowWithoutPasswordChange]
public class AccountController(
    SignInManager<ApplicationUser> signIn,
    UserManager<ApplicationUser> users,
    HrmsDbContext db,
    ActAsCompanyService actAs,
    Services.Email.Notifier notifier) : AppController
{
    public class LoginModel
    {
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
        public bool RememberMe { get; set; }
        public string? ReturnUrl { get; set; }
    }

    public class ChangePasswordModel
    {
        [Required, DataType(DataType.Password), Display(Name = "Current password")] public string CurrentPassword { get; set; } = "";
        [Required, DataType(DataType.Password), MinLength(8), Display(Name = "New password")] public string NewPassword { get; set; } = "";
        [Required, DataType(DataType.Password), Compare(nameof(NewPassword)), Display(Name = "Confirm new password")] public string ConfirmPassword { get; set; } = "";
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new LoginModel { ReturnUrl = returnUrl });
    }

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Login(LoginModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var (user, failure) = await FindSignInUserAsync(users, db, model.Email);
        if (user is null)
        {
            await SignInAudit.FailedAsync(db, users, model.Email, "web", reason: failure);
            ModelState.AddModelError("", failure!);
            return View(model);
        }

        var result = await signIn.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            await SignInAudit.FailedAsync(db, users, model.Email, "web", user, lockedOut: true);
            ModelState.AddModelError("", "Too many failed attempts. The account is locked for 15 minutes.");
            return View(model);
        }
        // Password right; the authenticator code comes next. Identity holds the half-signed-in user in its own cookie.
        if (result.RequiresTwoFactor)
            return RedirectToAction(nameof(TwoStep), new { returnUrl = model.ReturnUrl, rememberMe = model.RememberMe });
        if (!result.Succeeded)
        {
            await SignInAudit.FailedAsync(db, users, model.Email, "web", user);
            ModelState.AddModelError("", "Email or password is incorrect.");
            return View(model);
        }

        return await CompleteSignInAsync(user, model.ReturnUrl, "web");
    }

    private async Task<IActionResult> CompleteSignInAsync(ApplicationUser user, string? returnUrl, string channel)
    {
        actAs.Stop(Response);
        user.LastLoginUtc = DateTime.UtcNow;
        await users.UpdateAsync(user);
        await SignInAudit.SucceededAsync(db, user, channel);

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction("Index", "Home");
    }

    public class TwoStepModel
    {
        [Required(ErrorMessage = "Enter the code."), Display(Name = "Code")] public string Code { get; set; } = "";
        [Display(Name = "Don't ask again on this device for 30 days")] public bool RememberDevice { get; set; }
        public bool RememberMe { get; set; }
        public bool UseRecoveryCode { get; set; }
        public string? ReturnUrl { get; set; }
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> TwoStep(string? returnUrl, bool rememberMe, bool recovery = false)
    {
        if (await signIn.GetTwoFactorAuthenticationUserAsync() is null) return RedirectToAction(nameof(Login), new { returnUrl });
        return View(new TwoStepModel { ReturnUrl = returnUrl, RememberMe = rememberMe, UseRecoveryCode = recovery });
    }

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> TwoStep(TwoStepModel model)
    {
        // The half-signed-in cookie lasts five minutes; after that, start again with the password.
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            TempData["login.info"] = "That took too long. Sign in again.";
            return RedirectToAction(nameof(Login), new { returnUrl = model.ReturnUrl });
        }
        if (!ModelState.IsValid) return View(model);

        var result = model.UseRecoveryCode
            ? await signIn.TwoFactorRecoveryCodeSignInAsync(TwoFactorRules.NormalizeRecoveryCode(model.Code))
            : await signIn.TwoFactorAuthenticatorSignInAsync(TwoFactorRules.Normalize(model.Code), model.RememberMe, model.RememberDevice);

        if (result.IsLockedOut)
        {
            await SignInAudit.FailedAsync(db, users, user.Email ?? "", "web", user, lockedOut: true);
            ModelState.AddModelError("", "Too many wrong codes. The account is locked for 15 minutes.");
            return View(model);
        }
        if (!result.Succeeded)
        {
            db.AddAuditEvent(AuditAction.TwoFactorFailed, model.UseRecoveryCode ? "Wrong recovery code (web)" : "Wrong authenticator code (web)",
                user.CompanyId, AuditActorInfo.For(user), nameof(ApplicationUser), user.Id, user.EmployeeId);
            await db.SaveChangesAsync();
            ModelState.AddModelError("", model.UseRecoveryCode ? "That recovery code isn't valid or has already been used." : "That code isn't right. Codes change every 30 seconds; use the one showing now.");
            return View(model);
        }

        if (model.UseRecoveryCode)
        {
            var left = await users.CountRecoveryCodesAsync(user);
            db.AddAuditEvent(AuditAction.RecoveryCodeUsed, $"Signed in with a recovery code ({left} left)", user.CompanyId,
                AuditActorInfo.For(user), nameof(ApplicationUser), user.Id, user.EmployeeId);
            await db.SaveChangesAsync();
            TempData["flash.error"] = left <= 3
                ? $"You signed in with a recovery code and have {left} left. Set up your authenticator again or make new codes under Security."
                : "You signed in with a recovery code. Each one works once.";
        }
        return await CompleteSignInAsync(user, model.ReturnUrl, model.UseRecoveryCode ? "web, recovery code" : "web, two-step");
    }

    /// <summary>Shared with the API login so the web and the app refuse exactly the same accounts.</summary>
    public static async Task<(ApplicationUser? User, string? Failure)> FindSignInUserAsync(
        UserManager<ApplicationUser> users, HrmsDbContext db, string email)
    {
        const string generic = "Email or password is incorrect.";
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null) return (null, generic);
        if (!user.IsActive) return (null, "This account has been deactivated. Contact your administrator.");
        if (user.CompanyId is { } companyId &&
            !await db.Companies.AnyAsync(c => c.Id == companyId && c.IsActive))
            return (null, "Your company's subscription is not active. Contact your administrator.");
        return (user, null);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        if (await users.GetUserAsync(User) is { } me)
        {
            if (User.IsActingAsCompany() && User.CompanyId() is { } acting)
                db.AddAuditEvent(AuditAction.SupportAccessEnded, "Support session ended by signing out", acting);
            db.AddAuditEvent(AuditAction.SignedOut, "Signed out", me.CompanyId, entityType: nameof(ApplicationUser), entityId: me.Id, employeeId: me.EmployeeId);
            await db.SaveChangesAsync();
        }
        actAs.Stop(Response);
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Denied() => View();

    public class ResetModel
    {
        public string Uid { get; set; } = "";
        public string Token { get; set; } = "";
        [Required, DataType(DataType.Password), MinLength(8), Display(Name = "New password")] public string NewPassword { get; set; } = "";
        [Required, DataType(DataType.Password), Compare(nameof(NewPassword)), Display(Name = "Confirm new password")] public string ConfirmPassword { get; set; } = "";
    }

    [HttpGet, AllowAnonymous]
    public IActionResult ForgotPassword() => View();

    /// <summary>
    /// Always answers the same way, whether or not the address has an account, so the form can't be
    /// used to find out who works where. Rate-limited per address.
    /// </summary>
    [HttpPost, AllowAnonymous, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("password-reset")]
    public async Task<IActionResult> ForgotPassword(string? email)
    {
        if (!string.IsNullOrWhiteSpace(email))
        {
            var (user, _) = await FindSignInUserAsync(users, db, email);
            if (user is not null)
            {
                await notifier.PasswordResetAsync(user, await Services.Email.AccountLinks.SetPasswordUrlAsync(users, notifier, user));
                db.AddAuditEvent(AuditAction.PasswordResetRequested, "Password reset link requested", user.CompanyId,
                    entityType: nameof(ApplicationUser), entityId: user.Id, employeeId: user.EmployeeId);
                await db.SaveChangesAsync();
            }
        }
        return View("ForgotPasswordSent");
    }

    [HttpGet, AllowAnonymous]
    public IActionResult ResetPassword(string? uid, string? token) =>
        string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(token) ? RedirectToAction(nameof(ForgotPassword)) : View(new ResetModel { Uid = uid, Token = token });

    [HttpPost, AllowAnonymous, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("password-reset")]
    public async Task<IActionResult> ResetPassword(ResetModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await users.FindByIdAsync(model.Uid);
        var token = Services.Email.AccountLinks.DecodeToken(model.Token);
        // One message for every failure: an unknown user and a used link look the same from outside.
        const string invalid = "This link has expired or has already been used. Ask for a new one.";
        if (user is null || token is null || !user.IsActive) { ModelState.AddModelError("", invalid); return View(model); }
        HttpContext.SetAuditActor(AuditActorInfo.For(user)); // whoever holds the emailed link acts as the account owner
        var result = await users.ResetPasswordAsync(user, token, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Code == "InvalidToken" ? invalid : e.Description);
            return View(model);
        }
        user.MustChangePassword = false;                   // they chose this one themselves
        await users.SetLockoutEndDateAsync(user, null);   // a forgotten password often follows a lockout
        await users.ResetAccessFailedCountAsync(user);
        db.AddAuditEvent(AuditAction.PasswordReset, "Password set from an emailed link", user.CompanyId,
            entityType: nameof(ApplicationUser), entityId: user.Id, employeeId: user.EmployeeId);
        await db.SaveChangesAsync();
        TempData["login.info"] = "Your password has been set. Sign in with it now.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, Authorize]
    public IActionResult ChangePassword()
    {
        ViewBag.Required = User.MustChangePassword();
        return View(new ChangePasswordModel());
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordModel model)
    {
        ViewBag.Required = User.MustChangePassword();
        if (model.NewPassword == model.CurrentPassword) ModelState.AddModelError(nameof(model.NewPassword), "Choose a password different from the current one.");
        if (!ModelState.IsValid) return View(model);
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var result = await users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
            return View(model);
        }
        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await users.UpdateAsync(user);
        }
        await signIn.RefreshSignInAsync(user); // drops the change-password claim
        db.AddAuditEvent(AuditAction.PasswordChanged, "Changed own password", user.CompanyId,
            entityType: nameof(ApplicationUser), entityId: user.Id, employeeId: user.EmployeeId);
        await db.SaveChangesAsync();
        Success("Your password has been changed.");
        return RedirectToAction("Index", "Home");
    }
}
