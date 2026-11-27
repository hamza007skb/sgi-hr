using Hrms.Core.Common;

namespace Hrms.Web.Data;

/// <summary>
/// A phone that receives notifications for a login: its Firebase token. One token belongs to one
/// login at a time; signing in as someone else on the same phone moves it. Not an Entity: tokens
/// come and go with every reinstall and aren't audit-worthy.
/// </summary>
public class PushDevice
{
    public long Id { get; set; }
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }
    public string Token { get; set; } = "";
    public string Platform { get; set; } = "android";
    public string? DeviceName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }
}

/// <summary>
/// Firebase Cloud Messaging for one company, as set under Platform → Push notifications: each
/// company sends its notifications with its own key, and a company without a row sends none. The
/// service-account key is encrypted, and hidden in the audit log by its name.
/// </summary>
public class PushSettingsRecord : Entity
{
    public int CompanyId { get; set; }
    public Hrms.Core.Entities.Company? Company { get; set; }
    public bool Enabled { get; set; }
    public string? ProjectId { get; set; }
    /// <summary>The account the key belongs to, shown so an administrator can tell which key is loaded.</summary>
    public string? ClientEmail { get; set; }
    /// <summary>The service-account JSON, encrypted with ASP.NET Core data protection.</summary>
    public string? ProtectedSecret { get; set; }
    public string? UpdatedBy { get; set; }
}
