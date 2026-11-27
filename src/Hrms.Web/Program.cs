using Hrms.Core.Common;
using Hrms.Web.Data;
using Hrms.Web.Identity;
using Hrms.Web.Services;
using Hrms.Web.Services.Time;
using Hrms.Web.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // Pinned so appsettings is found however the app is launched (IIS, a service, another folder).
    ContentRootPath = AppContext.BaseDirectory
});

var services = builder.Services;
var config = builder.Configuration;

services.AddHttpContextAccessor();
services.AddScoped<ITenantContext, HttpTenantContext>();
services.AddSingleton<ActAsCompanyService>();
services.AddScoped<IClaimsTransformation, ActAsClaimsTransformation>();
// Every SaveChanges writes an audit line attributed to this (Services/Audit).
services.AddSingleton<Hrms.Web.Services.Audit.IAuditActor, Hrms.Web.Services.Audit.HttpAuditActor>();

services.AddDbContext<HrmsDbContext>(o => o.UseSqlServer(
    config.GetConnectionString("Hrms") is { Length: > 0 } cs ? cs : throw new InvalidOperationException("ConnectionStrings:Hrms is missing.")));

services.AddIdentity<ApplicationUser, IdentityRole>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.Password.RequiredLength = 8;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<HrmsDbContext>()
    .AddClaimsPrincipalFactory<HrmsClaimsFactory>()
    .AddDefaultTokenProviders();

// Two-step sign-in: required for administrators (Identity/TwoFactor.cs). "Remember this device" lasts 30 days.
services.Configure<SecurityOptions>(config.GetSection("Security"));
services.Configure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme, o =>
{
    o.Cookie.Name = "hrms.2fa.device";
    o.ExpireTimeSpan = TimeSpan.FromDays(30);
});

// Deactivating a user rotates their security stamp; this bounds how long an open session survives it.
services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));

services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/account/login";
    o.LogoutPath = "/account/logout";
    o.AccessDeniedPath = "/account/denied";
    o.Cookie.Name = "hrms.auth";
    o.SlidingExpiration = true;
    o.ExpireTimeSpan = TimeSpan.FromHours(10);
});

services.Configure<JwtOptions>(config.GetSection("Jwt"));
var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
services.AddAuthentication()
    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, o =>
    {
        o.MapInboundClaims = false; // keep claim types exactly as issued
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.SigningKey(),
            RoleClaimType = System.Security.Claims.ClaimTypes.Role,
            NameClaimType = System.Security.Claims.ClaimTypes.Name,
            ClockSkew = TimeSpan.FromMinutes(2)
        };
    });

// Access: the platform and company-member gates stay as policies; everything else is a permission
// checked with [Permission(...)] (Infrastructure/PermissionAuthorization.cs), resolved per request.
services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Platform, p => p.RequireRole(Roles.SuperAdmin))
    .AddPolicy(Policies.CompanyMember, p => p.RequireClaim(HrmsClaims.CompanyId));
services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider, Hrms.Web.Infrastructure.PermissionPolicyProvider>();
services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, Hrms.Web.Infrastructure.PermissionHandler>();
services.AddScoped<Hrms.Web.Services.Access.AccessService>();
// What the current user may do, for views (@inject … Access); worked out by AccessFilter before the action runs.
services.AddScoped(sp => sp.GetRequiredService<Hrms.Web.Services.Access.AccessService>().Current);

// The public careers form is the only anonymous write in the app: a few submissions per address per window.
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("careers-apply", ctx => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10) }));
    // Forgot/reset password: enough for a person who mistypes, too few to spray addresses or guess links.
    o.AddPolicy("password-reset", ctx => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(15) }));
});

services.AddSingleton<JwtTokenService>();
services.AddScoped<AppSessions>();
// Push notifications to the mobile app: queued by Notifier, sent in the background through Firebase.
services.AddHttpClient();
services.AddSingleton<Hrms.Web.Services.Push.PushQueue>();
services.AddSingleton<Hrms.Web.Services.Push.PushSender>();
services.AddHostedService<Hrms.Web.Services.Push.PushDispatcher>();
services.AddSingleton<FileStorage>();
services.AddScoped<EmployeePhotos>();
services.AddScoped<EmployeeNumberService>();
services.AddScoped<Hrms.Web.Services.Employees.EmployeeImporter>();

services.AddSingleton(TimeProvider.System);
services.AddScoped<AttendanceProcessor>();
services.AddScoped<PunchService>();
services.AddScoped<LeaveService>();
services.AddScoped<ApprovalRules>();
services.AddScoped<RegularizationService>();
services.AddScoped<Hrms.Web.Services.Payroll.PayrollService>();
services.AddScoped<Hrms.Web.Services.Payroll.ProvidentFundService>();
// Payslips open with the employee's date of birth; counts wrong tries across web and app.
services.AddSingleton<Hrms.Web.Services.Payroll.PayslipLock>();
services.AddScoped<Hrms.Web.Services.Payroll.ProvidentFundImporter>();
services.AddScoped<Hrms.Web.Services.Payroll.SalaryService>();
services.AddScoped<Hrms.Web.Services.SelfService.MyDashboardService>();
services.AddScoped<Hrms.Web.Services.SelfService.CelebrationService>();
services.AddScoped<Hrms.Web.Services.Payroll.EmployeeChangeService>();
services.AddScoped<Hrms.Web.Services.Payroll.LeaveEncashmentService>();
services.AddScoped<Hrms.Web.Services.Payroll.FinalSettlementService>();
services.AddScoped<Hrms.Web.Services.Payroll.BonusService>();
// Future-dated promotions and transfers take effect on their day.
services.AddHostedService<Hrms.Web.Services.Payroll.EmployeeChangeJob>();
services.AddScoped<Hrms.Web.Services.Hiring.HiringService>();
services.AddScoped<Hrms.Web.Services.Performance.PerformanceService>();
services.AddScoped<Hrms.Web.Services.Expenses.ExpenseService>();
services.AddScoped<Hrms.Web.Services.Expenses.ImprestService>();

// Email: an outbox in the database, sent by a background worker (see Services/Email).
services.Configure<Hrms.Web.Services.Email.EmailOptions>(config.GetSection("Email"));
// Each company's mail server (and the platform's), saved under Platform → Email settings, overrides the file; takes effect on save.
services.AddSingleton<Hrms.Web.Services.Email.EmailSettingsStore>();
services.AddSingleton<Hrms.Web.Services.Email.IEmailSettings>(sp => sp.GetRequiredService<Hrms.Web.Services.Email.EmailSettingsStore>());
services.Configure<Hrms.Web.Services.Email.AppOptions>(config.GetSection("App"));
services.AddSingleton<Hrms.Web.Services.Email.EmailSignal>();
services.AddSingleton<Hrms.Web.Services.Email.EmailSender>();
services.AddScoped<Hrms.Web.Services.Email.Notifier>();
if (config.GetValue("Email:BackgroundSending", true))
    services.AddHostedService<Hrms.Web.Services.Email.EmailDispatcher>();
// Set-password links (welcome and forgot-password) last a day.
services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = Hrms.Web.Services.Email.AccountLinks.Lifetime);
if (config.GetValue("Attendance:BackgroundProcessing", true))
    services.AddHostedService<AttendanceJob>();
// Attendance devices that can't push are read every few minutes.
services.AddScoped<Hrms.Web.Services.Time.Zk.DevicePuller>();
if (config.GetValue("Attendance:DevicePolling", true))
    services.AddHostedService<Hrms.Web.Services.Time.Zk.DevicePullJob>();

services.AddControllersWithViews(o =>
{
    o.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
    o.Filters.Add(new PasswordChangeEnforcementFilter());
    o.Filters.Add(new TwoFactorEnforcementFilter());
    o.Filters.Add<Hrms.Web.Infrastructure.AccessFilter>();
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/home/error");
    // Attendance devices (ZKTeco ADMS) mostly speak plain HTTP and don't follow redirects, so their
    // endpoint is the one address left on HTTP. Everything else is moved to HTTPS.
    app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/iclock"), https =>
    {
        https.UseHsts();
        https.UseHttpsRedirection();
    });
}

// Browser pages only; API callers get the bare status code they expect.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/home/status/{0}"));
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapStaticAssets();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();

await DbInitializer.InitializeAsync(app.Services);

app.Run();

public static class Policies
{
    /// <summary>Platform staff. What each may do there is a platform permission.</summary>
    public const string Platform = "Platform";
    /// <summary>Anyone signed in to a company: self-service pages. Back-office pages use permissions.</summary>
    public const string CompanyMember = "CompanyMember";
}

public partial class Program;
