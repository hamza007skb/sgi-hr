using Hrms.Web.Services.Access;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Hrms.Web.Infrastructure;

/// <summary>
/// For actions that act on every employee at once (a payroll run, everyone's annual increment,
/// carrying leave forward): a login limited to some branches or departments can't use them,
/// because the result would cover people it can't see.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllEmployeesAttribute : ActionFilterAttribute
{
    public const string Message = "This affects every employee in the company, so it needs a login that can see all employees.";

    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var access = context.HttpContext.RequestServices.GetRequiredService<AccessService>();
        if (!(await access.GetAsync(context.HttpContext.User)).IsDataLimited) { await next(); return; }
        if (context.Controller is Controller c) c.TempData["flash.error"] = Message;
        // Back where they came from (only ever within this site).
        var referer = context.HttpContext.Request.Headers.Referer.ToString();
        var back = Uri.TryCreate(referer, UriKind.Absolute, out var u) && u.Host == context.HttpContext.Request.Host.Host ? u.PathAndQuery : "/";
        context.Result = new RedirectResult(back);
    }
}
