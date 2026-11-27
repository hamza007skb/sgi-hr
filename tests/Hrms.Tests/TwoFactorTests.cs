using System.Security.Claims;
using System.Security.Cryptography;
using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hrms.Tests;

public class TwoFactorRuleTests
{
    // Who must use two-step sign-in now comes from roles; see AccessTests.

    [Theory]
    [InlineData(" 123 456 ", "123456")]
    [InlineData("ab12-cd34", "ab12cd34")]
    [InlineData(null, "")]
    public void Typed_codes_lose_spaces_and_dashes(string? typed, string expected) => Assert.Equal(expected, TwoFactorRules.Normalize(typed));

    [Theory]
    [InlineData("WDC7G-9DWF5", "WDC7G-9DWF5")]
    [InlineData(" wdc7g-9dwf5 ", "WDC7G-9DWF5")]
    [InlineData("wdc7g9dwf5", "WDC7G-9DWF5")]
    public void Recovery_codes_keep_the_dash_identity_stores(string typed, string expected) => Assert.Equal(expected, TwoFactorRules.NormalizeRecoveryCode(typed));

    [Fact]
    public void Setup_key_and_qr_code_are_what_authenticator_apps_expect()
    {
        Assert.Equal("abcd efgh ij", TwoFactorRules.FormatKey("ABCDEFGHIJ"));
        var uri = TwoFactorRules.AuthenticatorUri("Acme HR", "sara+hr@acme.test", "KEY123");
        Assert.Equal("otpauth://totp/Acme%20HR:sara%2Bhr%40acme.test?secret=KEY123&issuer=Acme%20HR&digits=6", uri);
        Assert.StartsWith("data:image/png;base64,iVBOR", TwoFactorRules.QrCodeDataUri(uri));
    }

    private static AuthorizationFilterContext Context(string path, IEnumerable<Claim> claims, params IFilterMetadata[] filters)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        http.Request.Path = path;
        return new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [.. filters]);
    }

    private static readonly Claim Required = new(TwoFactorClaims.Required, "1"), Enabled = new(TwoFactorClaims.Enabled, "1");

    [Fact]
    public async Task An_administrator_without_it_is_sent_to_set_it_up()
    {
        var ctx = Context("/employees", [Required]);
        await new TwoFactorEnforcementFilter().OnAuthorizationAsync(ctx);
        var redirect = Assert.IsType<RedirectToActionResult>(ctx.Result);
        Assert.Equal(("Security", "Index"), (redirect.ControllerName, redirect.ActionName));
    }

    [Fact]
    public async Task Setup_pages_the_api_and_users_who_have_it_are_left_alone()
    {
        foreach (var ctx in new[]
                 {
                     Context("/account/security", [Required], new AllowWithoutTwoFactorAttribute()),
                     Context("/api/v1/me", [Required]),
                     Context("/employees", [Required, Enabled]),
                     Context("/employees", []),
                 })
        {
            await new TwoFactorEnforcementFilter().OnAuthorizationAsync(ctx);
            Assert.Null(ctx.Result);
        }
    }

    private static readonly Claim MustChange = new(PasswordChangeClaims.Required, "1");

    [Fact]
    public async Task Someone_on_an_emailed_password_is_sent_to_change_it()
    {
        var ctx = Context("/employees", [MustChange, Required]);
        await new PasswordChangeEnforcementFilter().OnAuthorizationAsync(ctx);
        var redirect = Assert.IsType<RedirectToActionResult>(ctx.Result);
        Assert.Equal(("Account", "ChangePassword"), (redirect.ControllerName, redirect.ActionName));
    }

    [Fact]
    public async Task The_change_password_page_the_api_and_everyone_else_are_left_alone()
    {
        foreach (var ctx in new[]
                 {
                     Context("/account/changepassword", [MustChange], new AllowWithoutPasswordChangeAttribute()),
                     Context("/api/v1/me", [MustChange]),
                     Context("/employees", []),
                 })
        {
            await new PasswordChangeEnforcementFilter().OnAuthorizationAsync(ctx);
            Assert.Null(ctx.Result);
        }
    }
}

/// <summary>The real Identity stack on SQLite: the claims the ticket carries, and a code an authenticator app would show.</summary>
public sealed class TwoFactorIdentityTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _services;

    public TwoFactorIdentityTests()
    {
        _connection.Open();
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddDataProtection();
        s.AddSingleton<ITenantContext>(new FixedTenantContext(null));
        s.AddDbContext<HrmsDbContext>(o => o.UseSqlite(_connection));
        s.Configure<SecurityOptions>(_ => { });
        s.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<HrmsDbContext>()
            .AddDefaultTokenProviders().AddClaimsPrincipalFactory<HrmsClaimsFactory>();
        _services = s.BuildServiceProvider();
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
        db.Database.EnsureCreated();
        db.Companies.Add(new Company { Name = "Acme", Code = "acme", TimeZoneId = "UTC" });
        db.SaveChanges();
        // The company's roles, as a new company gets them.
        Hrms.Web.Services.Access.AccessSeeder.EnsurePlatformAsync(db, scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>()).GetAwaiter().GetResult();
        using var acme = new HrmsDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(1));
        Hrms.Web.Services.Access.AccessSeeder.EnsureCompanyAsync(acme).GetAwaiter().GetResult();
    }

    private async Task<(UserManager<ApplicationUser> Users, IUserClaimsPrincipalFactory<ApplicationUser> Claims, ApplicationUser User)> UserAsync(string role)
    {
        var scope = _services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new IdentityRole(role));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = $"{role}@acme.test", Email = $"{role}@acme.test", FullName = role, CompanyId = 1 };
        Assert.True((await users.CreateAsync(user, "Passw0rd!x")).Succeeded);
        await using (var acme = new HrmsDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<HrmsDbContext>>(), new FixedTenantContext(1)))
            await Hrms.Web.Services.Access.AccessSeeder.GrantAsync(acme, user.Id, role);
        return (users, scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>(), user);
    }

    [Fact]
    public async Task An_admins_ticket_says_two_step_is_required_until_it_is_on()
    {
        var (users, claims, admin) = await UserAsync(Roles.CompanyAdmin);
        Assert.True((await claims.CreateAsync(admin)).MustSetUpTwoFactor());

        var key = (await users.GetAuthenticatorKeyAsync(admin)) ?? await ResetKey(users, admin);
        Assert.True(await users.VerifyTwoFactorTokenAsync(admin, users.Options.Tokens.AuthenticatorTokenProvider, Totp(key)));
        await users.SetTwoFactorEnabledAsync(admin, true);
        Assert.False((await claims.CreateAsync(admin)).MustSetUpTwoFactor());

        var (_, staffClaims, staff) = await UserAsync(Roles.HrManager);
        Assert.False((await staffClaims.CreateAsync(staff)).HasClaim(c => c.Type == TwoFactorClaims.Required));
    }

    [Fact]
    public async Task A_reset_kills_the_old_authenticator_and_recovery_codes()
    {
        var (users, _, admin) = await UserAsync(Roles.CompanyAdmin);
        var oldKey = await ResetKey(users, admin);
        await users.SetTwoFactorEnabledAsync(admin, true);
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(admin, 10))!.ToList();

        await TwoFactorReset.ClearAsync(users, admin);

        Assert.False(admin.TwoFactorEnabled);
        Assert.Equal(0, await users.CountRecoveryCodesAsync(admin));
        Assert.False((await users.RedeemTwoFactorRecoveryCodeAsync(admin, codes[0])).Succeeded);
        Assert.False(await users.VerifyTwoFactorTokenAsync(admin, users.Options.Tokens.AuthenticatorTokenProvider, Totp(oldKey)));
    }

    private static async Task<string> ResetKey(UserManager<ApplicationUser> users, ApplicationUser user)
    {
        await users.ResetAuthenticatorKeyAsync(user);
        return (await users.GetAuthenticatorKeyAsync(user))!;
    }

    /// <summary>RFC 6238, as a phone computes it: HMAC-SHA1 over the 30-second step, 6 digits.</summary>
    private static string Totp(string base32Key)
    {
        var key = Base32(base32Key);
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        var counter = BitConverter.GetBytes(step);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0F;
        var value = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6");
    }

    private static byte[] Base32(string s)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = 0; var buffer = 0; var output = new List<byte>();
        foreach (var c in s.TrimEnd('=').ToUpperInvariant())
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8) { output.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return [.. output];
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }
}
