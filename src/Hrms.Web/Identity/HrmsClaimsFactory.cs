using System.Security.Claims;
using Hrms.Core.Common;
using Hrms.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hrms.Web.Identity;

/// <summary>Puts the company and employee on the sign-in ticket, so the tenant is known without a database hit per request.</summary>
public class HrmsClaimsFactory(
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles,
    IOptions<IdentityOptions> options,
    HrmsDbContext db,
    IOptions<SecurityOptions> security)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(HrmsClaims.FullName, string.IsNullOrWhiteSpace(user.FullName) ? user.Email ?? "" : user.FullName));

        if (user.CompanyId is { } companyId)
        {
            var name = await db.Companies.Where(c => c.Id == companyId).Select(c => c.Name).FirstOrDefaultAsync();
            identity.AddClaim(new Claim(HrmsClaims.CompanyId, companyId.ToString()));
            identity.AddClaim(new Claim(HrmsClaims.CompanyName, name ?? ""));
        }
        if (user.EmployeeId is { } employeeId)
            identity.AddClaim(new Claim(HrmsClaims.EmployeeId, employeeId.ToString()));

        // Rebuilt on every sign-in and every security-stamp check (every few minutes), so a role
        // that starts requiring two-step sign-in reaches its holders without them signing out.
        if (await TwoFactorRules.IsRequiredAsync(UserManager, db, user, security.Value)) identity.AddClaim(new Claim(TwoFactorClaims.Required, "1"));
        if (user.TwoFactorEnabled) identity.AddClaim(new Claim(TwoFactorClaims.Enabled, "1"));
        if (user.MustChangePassword) identity.AddClaim(new Claim(PasswordChangeClaims.Required, "1"));

        return identity;
    }
}
