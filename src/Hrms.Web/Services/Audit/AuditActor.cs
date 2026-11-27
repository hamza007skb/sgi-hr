using System.Security.Claims;
using Hrms.Web.Data;
using Hrms.Web.Tenancy;

namespace Hrms.Web.Services.Audit;

/// <summary>Who an audit line is attributed to.</summary>
public sealed record AuditActorInfo(string? UserId, string Name, bool IsSupport = false, string? IpAddress = null, string? RequestId = null)
{
    public static readonly AuditActorInfo System = new(null, "System");

    public static AuditActorInfo For(ApplicationUser user) => new(user.Id, user.FullName is { Length: > 0 } n ? n : user.Email ?? user.Id);
}

public interface IAuditActor
{
    AuditActorInfo Current { get; }
}

/// <summary>
/// The signed-in user of the current request, or "System" for background work. Anonymous
/// requests that change data (sign-in, the careers page, devices) say who they were with
/// <see cref="AuditHttpExtensions.SetAuditActor"/>.
/// </summary>
public sealed class HttpAuditActor(IHttpContextAccessor accessor) : IAuditActor
{
    internal const string OverrideKey = "hrms.audit.actor";

    public AuditActorInfo Current
    {
        get
        {
            var http = accessor.HttpContext;
            if (http is null) return AuditActorInfo.System;
            var ip = http.Connection.RemoteIpAddress?.ToString();
            if (http.Items[OverrideKey] is AuditActorInfo chosen) return chosen with { IpAddress = ip, RequestId = http.TraceIdentifier };
            var user = http.User;
            if (user.Identity?.IsAuthenticated == true)
                return new(user.FindFirstValue(ClaimTypes.NameIdentifier), user.DisplayName(), user.IsActingAsCompany(), ip, http.TraceIdentifier);
            return new(null, "Anonymous", false, ip, http.TraceIdentifier);
        }
    }
}

public static class AuditHttpExtensions
{
    /// <summary>Attributes the rest of this request's changes to someone other than the signed-in user.</summary>
    public static void SetAuditActor(this HttpContext http, AuditActorInfo actor) => http.Items[HttpAuditActor.OverrideKey] = actor;
}
