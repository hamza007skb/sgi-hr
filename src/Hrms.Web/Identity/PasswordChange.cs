using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Hrms.Web.Identity;

/// <summary>On the sign-in ticket when someone else chose the password (see ApplicationUser.MustChangePassword).</summary>
public static class PasswordChangeClaims
{
    public const string Required = "hrms:pwd_change";

    public static bool MustChangePassword(this ClaimsPrincipal user) => user.HasClaim(Required, "1");
}

/// <summary>Pages someone who must replace their password can still reach: signing out and changing it.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowWithoutPasswordChangeAttribute : Attribute, IFilterMetadata;

/// <summary>
/// Sends someone signed in with a password an administrator chose to the change-password page,
/// whatever they asked for. The API is not covered here: its login refuses such accounts outright.
/// </summary>
public sealed class PasswordChangeEnforcementFilter : IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        if (http.Request.Path.StartsWithSegments("/api") || !http.User.MustChangePassword()) return Task.CompletedTask;
        if (context.Filters.OfType<AllowWithoutPasswordChangeAttribute>().Any()
            || context.ActionDescriptor.EndpointMetadata.OfType<AllowWithoutPasswordChangeAttribute>().Any())
            return Task.CompletedTask;
        context.Result = new RedirectToActionResult("ChangePassword", "Account", null);
        return Task.CompletedTask;
    }
}
