using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Hrms.Web.Services;

public class JwtOptions
{
    public string Issuer { get; set; } = "hrms";
    public string Audience { get; set; } = "hrms-mobile";
    /// <summary>At least 32 characters. Supplied by environment variable in production, never committed.</summary>
    public string Key { get; set; } = "";
    public int ExpiryHours { get; set; } = 12;
    /// <summary>Access tokens for apps that renew their sign-in with a refresh token (app 1.1+): short, so a switched-off login stops working soon.</summary>
    public int AppTokenMinutes { get; set; } = 60;

    public SymmetricSecurityKey SigningKey()
    {
        if (Key.Length < 32)
            throw new InvalidOperationException("Jwt:Key is missing or shorter than 32 characters.");
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key));
    }
}

/// <summary>Issues bearer tokens for the mobile app from the same claims the web cookie carries.</summary>
public class JwtTokenService(IOptions<JwtOptions> options)
{
    /// <param name="lifetime">Shorter for apps that renew their sign-in; otherwise Jwt:ExpiryHours.</param>
    /// <summary>A short token for an app that renews it with its refresh token.</summary>
    public (string Token, DateTime ExpiresAtUtc) CreateForApp(ClaimsPrincipal principal) => Create(principal, TimeSpan.FromMinutes(options.Value.AppTokenMinutes));

    public (string Token, DateTime ExpiresAtUtc) Create(ClaimsPrincipal principal, TimeSpan? lifetime = null)
    {
        var o = options.Value;
        var expires = DateTime.UtcNow.Add(lifetime ?? TimeSpan.FromHours(o.ExpiryHours));
        var token = new JwtSecurityToken(
            issuer: o.Issuer,
            audience: o.Audience,
            claims: principal.Claims,
            notBefore: DateTime.UtcNow,
            expires: expires,
            signingCredentials: new SigningCredentials(o.SigningKey(), SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
