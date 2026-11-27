using System.Security.Claims;
using Hrms.Core.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;

namespace Hrms.Web.Tenancy;

/// <summary>The company the current request acts for. Null outside any company (platform pages, anonymous).</summary>
public interface ITenantContext
{
    int? CompanyId { get; }
}

public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public int? CompanyId
    {
        get
        {
            var value = accessor.HttpContext?.User.FindFirstValue(HrmsClaims.CompanyId);
            return int.TryParse(value, out var id) ? id : null;
        }
    }
}

/// <summary>For startup seeding, background jobs and tests, where there is no HTTP user.</summary>
public sealed class FixedTenantContext(int? companyId) : ITenantContext
{
    public int? CompanyId { get; set; } = companyId;
}

/// <summary>
/// Lets a super-admin step into one client company. The choice lives in a data-protected
/// cookie rather than in the sign-in ticket, because Identity rebuilds the ticket from the
/// database on security-stamp revalidation and would silently drop an added claim.
/// </summary>
public sealed class ActAsCompanyService(IDataProtectionProvider dataProtection)
{
    public const string CookieName = "hrms.actas";
    private readonly IDataProtector _protector = dataProtection.CreateProtector("Hrms.ActAsCompany");

    public void Start(HttpResponse response, int companyId, string companyName) =>
        response.Cookies.Append(CookieName, _protector.Protect($"{companyId}|{companyName}"),
            new CookieOptions { HttpOnly = true, Secure = response.HttpContext.Request.IsHttps, SameSite = SameSiteMode.Lax, IsEssential = true });

    public void Stop(HttpResponse response) => response.Cookies.Delete(CookieName);

    public (int CompanyId, string CompanyName)? Read(HttpRequest request)
    {
        if (!request.Cookies.TryGetValue(CookieName, out var raw)) return null;
        try
        {
            var parts = _protector.Unprotect(raw).Split('|', 2);
            return (int.Parse(parts[0]), parts[1]);
        }
        catch
        {
            return null; // tampered or from an old key ring
        }
    }
}

/// <summary>
/// A super-admin acting for a company is presented to the rest of the app as that company's
/// administrator, so no controller needs a super-admin special case.
/// </summary>
public sealed class ActAsClaimsTransformation(IHttpContextAccessor accessor, ActAsCompanyService actAs) : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        var http = accessor.HttpContext;
        if (http is null || !principal.IsInRole(Roles.SuperAdmin) || principal.HasClaim(c => c.Type == HrmsClaims.CompanyId))
            return Task.FromResult(principal);

        var acting = actAs.Read(http.Request);
        if (acting is null) return Task.FromResult(principal);

        var identity = new ClaimsIdentity(
        [
            new Claim(HrmsClaims.CompanyId, acting.Value.CompanyId.ToString()),
            new Claim(HrmsClaims.CompanyName, acting.Value.CompanyName),
            new Claim(ClaimTypes.Role, Roles.CompanyAdmin),
            new Claim("hrms:acting", "1")
        ]);
        var result = new ClaimsPrincipal(principal.Identities);
        result.AddIdentity(identity);
        return Task.FromResult(result);
    }
}

public static class PrincipalExtensions
{
    public static int? CompanyId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(HrmsClaims.CompanyId), out var id) ? id : null;

    public static int? EmployeeId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(HrmsClaims.EmployeeId), out var id) ? id : null;

    public static string DisplayName(this ClaimsPrincipal user) =>
        user.FindFirstValue(HrmsClaims.FullName) ?? user.Identity?.Name ?? "";

    public static string? CompanyName(this ClaimsPrincipal user) => user.FindFirstValue(HrmsClaims.CompanyName);

    public static bool IsActingAsCompany(this ClaimsPrincipal user) => user.HasClaim("hrms:acting", "1");

}
