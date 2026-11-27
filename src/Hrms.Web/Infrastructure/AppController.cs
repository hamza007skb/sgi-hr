using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Mvc;

namespace Hrms.Web.Infrastructure;

public abstract class AppController : Controller
{
    /// <summary>The company of the signed-in user. Only call from actions behind a company policy.</summary>
    protected int CompanyId => User.CompanyId() ?? throw new InvalidOperationException("No company context for this request.");

    protected string CurrentUserName => User.DisplayName();

    protected void Success(string message) => TempData["flash.success"] = message;
    protected void Error(string message) => TempData["flash.error"] = message;
}
