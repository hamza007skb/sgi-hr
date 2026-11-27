using System.Security.Claims;
using Hrms.Core.Common;
using Hrms.Core.Contracts;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Services;
using Hrms.Web.Services.Audit;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Hrms.Web.Controllers.Api;

/// <summary>Sign-in for the mobile app. Everything under /api uses bearer tokens, never the web cookie.</summary>
[ApiController]
[Route("api/v1")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[IgnoreAntiforgeryToken]
public class AuthApiController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    HrmsDbContext db,
    JwtTokenService tokens,
    Microsoft.Extensions.Options.IOptions<SecurityOptions> security,
    Services.Access.AccessService accessService,
    Services.Time.ApprovalRules approvals,
    AppSessions sessions,
    Services.Email.Notifier notifier) : ControllerBase
{
    private const string App = "mobile app";

    [HttpPost("auth/login"), AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request)
    {
        var (user, failure) = await CheckPasswordAsync(request.Email, request.Password);
        if (user is null) return failure!;
        return await SignInAsync(user, request.Code, request.StaySignedIn, request.DeviceName);
    }

    /// <summary>
    /// For someone whose password an administrator chose (and emailed): they replace it here, in the
    /// app, instead of on the website, and are then signed in.
    /// </summary>
    [HttpPost("auth/change-password"), AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> ChangePassword(ChangePasswordRequest request)
    {
        var (user, failure) = await CheckPasswordAsync(request.Email, request.CurrentPassword);
        if (user is null) return failure!;
        if (string.IsNullOrEmpty(request.NewPassword) || request.NewPassword == request.CurrentPassword)
            return BadRequest(new ApiError("Choose a new password, different from the one you were given."));
        var changed = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!changed.Succeeded) return BadRequest(new ApiError(string.Join(" ", changed.Errors.Select(e => e.Description))));
        user.MustChangePassword = false;
        await users.UpdateAsync(user);
        db.AddAuditEvent(AuditAction.PasswordChanged, "Changed own password (mobile app)", user.CompanyId, AuditActorInfo.For(user),
            nameof(ApplicationUser), user.Id, user.EmployeeId);
        await db.SaveChangesAsync();
        return await SignInAsync(user, code: null, staySignedIn: true, request.DeviceName);
    }

    /// <summary>Swaps the app's refresh token for a new access token, so it stays signed in.</summary>
    [HttpPost("auth/refresh"), AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Refresh(RefreshRequest request)
    {
        var user = await sessions.UseAsync(request.RefreshToken);
        // The same checks as signing in: a switched-off company or a login moved off its employee ends the session.
        var (current, _) = user is null ? (null, null) : await AccountController.FindSignInUserAsync(users, db, user.Email ?? "");
        if (current is null || current.Id != user!.Id || current.EmployeeId is null || current.MustChangePassword)
        {
            await sessions.RevokeAsync(request.RefreshToken);
            return Unauthorized(new ApiError("Your session has ended. Please sign in again."));
        }
        var principal = await signIn.CreateUserPrincipalAsync(current);
        var (token, expires) = tokens.CreateForApp(principal);
        return new LoginResponse(token, expires, await BuildMe(principal), request.RefreshToken);
    }

    /// <summary>Signing out on the phone ends its session for good.</summary>
    [HttpPost("auth/logout"), AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshRequest request)
    {
        await sessions.RevokeAsync(request.RefreshToken);
        return NoContent();
    }

    /// <summary>
    /// Emails a link to choose a new password, as the website's "Forgot your password?" does. The
    /// answer is the same whether or not the address has an account. Rate-limited.
    /// </summary>
    [HttpPost("auth/forgot-password"), AllowAnonymous, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("password-reset")]
    public async Task<ActionResult<MessageResponse>> ForgotPassword(ForgotPasswordRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Email) && (await AccountController.FindSignInUserAsync(users, db, request.Email)).User is { } user)
        {
            await notifier.PasswordResetAsync(user, await Services.Email.AccountLinks.SetPasswordUrlAsync(users, notifier, user));
            db.AddAuditEvent(AuditAction.PasswordResetRequested, "Password reset link requested (mobile app)", user.CompanyId, AuditActorInfo.For(user),
                nameof(ApplicationUser), user.Id, user.EmployeeId);
            await db.SaveChangesAsync();
        }
        return new MessageResponse("If that email has an account, a link to choose a new password is on its way. Check your inbox, and the junk folder.");
    }

    /// <summary>Email and password, with lockout. The failure is the response to return.</summary>
    private async Task<(ApplicationUser? User, ActionResult? Failure)> CheckPasswordAsync(string? email, string? password)
    {
        var (user, failure) = await AccountController.FindSignInUserAsync(users, db, email ?? "");
        if (user is null)
        {
            await SignInAudit.FailedAsync(db, users, email ?? "", App, reason: failure);
            return (null, Unauthorized(new ApiError(failure!)));
        }
        var check = await signIn.CheckPasswordSignInAsync(user, password ?? "", lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            await SignInAudit.FailedAsync(db, users, user.Email ?? "", App, user, lockedOut: true);
            return (null, Unauthorized(new ApiError("Too many failed attempts. Try again in 15 minutes.")));
        }
        if (!check.Succeeded)
        {
            await SignInAudit.FailedAsync(db, users, user.Email ?? "", App, user);
            return (null, Unauthorized(new ApiError("Email or password is incorrect.")));
        }
        return (user, null);
    }

    /// <summary>The rest of signing in, once the password is right: employee link, own password, two-step, then the tokens.</summary>
    private async Task<ActionResult<LoginResponse>> SignInAsync(ApplicationUser user, string? code, bool staySignedIn, string? deviceName)
    {
        // The app is for people with an employee record (attendance, leave, payslips).
        if (user.EmployeeId is null) return StatusCode(403, new ApiError("This login is not linked to an employee record, so it cannot use the mobile app."));

        // A password someone else chose (and emailed) is replaced first. App 1.1 asks for it on the
        // spot (the code); older apps only show the text.
        if (user.MustChangePassword)
            return StatusCode(403, new ApiError("Choose your own password first: sign in on the HRMS website (the link is in the email with your sign-in details), or update the app to do it here.",
                Code: ApiErrorCodes.PasswordChangeRequired));

        // A token carries the same roles as the web session, so the app must ask for the same second step.
        if (user.TwoFactorEnabled)
        {
            var normalized = TwoFactorRules.Normalize(code);
            if (normalized.Length == 0)
                return Unauthorized(new ApiError("Enter the 6-digit code from your authenticator app.", TwoFactorRequired: true));
            var isAuthenticatorCode = normalized.Length == 6 && normalized.All(char.IsAsciiDigit);
            var valid = isAuthenticatorCode
                ? await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, normalized)
                : (await users.RedeemTwoFactorRecoveryCodeAsync(user, TwoFactorRules.NormalizeRecoveryCode(normalized))).Succeeded;
            if (!valid)
            {
                await users.AccessFailedAsync(user); // wrong codes count towards the same lockout as wrong passwords
                if (await users.IsLockedOutAsync(user))
                {
                    await SignInAudit.FailedAsync(db, users, user.Email ?? "", App, user, lockedOut: true);
                    return Unauthorized(new ApiError("Too many wrong codes. Try again in 15 minutes."));
                }
                db.AddAuditEvent(AuditAction.TwoFactorFailed, isAuthenticatorCode ? "Wrong authenticator code (mobile app)" : "Wrong recovery code (mobile app)",
                    user.CompanyId, AuditActorInfo.For(user), nameof(ApplicationUser), user.Id, user.EmployeeId);
                await db.SaveChangesAsync();
                return Unauthorized(new ApiError("That code isn't right. Use the one showing in your authenticator app now.", TwoFactorRequired: true));
            }
            await users.ResetAccessFailedCountAsync(user);
            if (!isAuthenticatorCode)
            {
                db.AddAuditEvent(AuditAction.RecoveryCodeUsed, $"Signed in to the mobile app with a recovery code ({await users.CountRecoveryCodesAsync(user)} left)",
                    user.CompanyId, AuditActorInfo.For(user), nameof(ApplicationUser), user.Id, user.EmployeeId);
                await db.SaveChangesAsync();
            }
        }
        else if (await TwoFactorRules.IsRequiredAsync(users, db, user, security.Value))
            return StatusCode(403, new ApiError("Your role requires two-step sign-in. Set it up by signing in on the website first, then use the app."));

        user.LastLoginUtc = DateTime.UtcNow;
        await users.UpdateAsync(user);
        await SignInAudit.SucceededAsync(db, user, App);

        var principal = await signIn.CreateUserPrincipalAsync(user);
        // An app that can renew its sign-in gets a short access token plus a refresh token; older apps one long token.
        var (token, expires) = staySignedIn ? tokens.CreateForApp(principal) : tokens.Create(principal);
        var refresh = staySignedIn ? await sessions.IssueAsync(user, deviceName) : null;
        return new LoginResponse(token, expires, await BuildMe(principal), refresh);
    }

    [HttpGet("me")]
    public async Task<ActionResult<MeResponse>> Me() => await BuildMe(User);

    private async Task<MeResponse> BuildMe(ClaimsPrincipal p)
    {
        var employeeId = p.EmployeeId();
        var code = employeeId is null ? null
            : await db.Employees.IgnoreQueryFilters().Where(e => e.Id == employeeId && e.CompanyId == p.CompanyId()).Select(e => e.EmployeeCode).FirstOrDefaultAsync();
        var access = await accessService.GetAsync(p);
        var canApprove = await approvals.IsApproverAsync(p);
        // App 1.0 shows Approvals for these role names, so approvers are reported as "Manager" too.
        var roles = access.SystemKeys.Concat(canApprove ? [Roles.Manager] : []).Distinct().ToArray();
        return new MeResponse(
            p.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
            p.FindFirstValue(ClaimTypes.Email) ?? p.FindFirstValue(ClaimTypes.Name) ?? "",
            p.DisplayName(),
            p.CompanyId(),
            p.CompanyName(),
            employeeId,
            code,
            roles,
            [.. access.CompanyPermissions],
            canApprove);
    }
}
