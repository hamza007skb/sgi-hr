using Hrms.Web.Services.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Hrms.Web.Infrastructure;

/// <summary>
/// Requires a permission (<see cref="Hrms.Core.Common.Permissions"/>). With several, any one will
/// do. On a controller and an action, both must pass: the controller usually asks for View and
/// changing actions for Manage.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class PermissionAttribute(params string[] permissions) : AuthorizeAttribute(PermissionPolicyProvider.Prefix + string.Join('|', permissions))
{
    public IReadOnlyList<string> Permissions { get; } = permissions;
}

public sealed record PermissionRequirement(IReadOnlyList<string> Permissions) : IAuthorizationRequirement;

/// <summary>Builds a policy on the fly for each "perm:…" name, so permissions need no registration.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "perm:";

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(Prefix, StringComparison.Ordinal)) return await base.GetPolicyAsync(policyName);
        var keys = policyName[Prefix.Length..].Split('|', StringSplitOptions.RemoveEmptyEntries);
        return new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(keys)).Build();
    }
}

public sealed class PermissionHandler(AccessService access) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var granted = await access.GetAsync(context.User);
        if (requirement.Permissions.Any(granted.Can)) context.Succeed(requirement);
    }
}

/// <summary>
/// Works out the user's access before every action, including ones only open to any signed-in
/// user, so views, menus and the data-access filter can rely on it being there.
/// </summary>
public sealed class AccessFilter(AccessService access) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.HttpContext.User.Identity?.IsAuthenticated == true) await access.GetAsync(context.HttpContext.User);
        await next();
    }
}
