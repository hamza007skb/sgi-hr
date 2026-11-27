using System.Text.Json.Serialization;

namespace Hrms.Core.Entities;

public enum AuditAction
{
    Created = 1,
    Updated = 2,
    Deleted = 3,

    SignedIn = 10,
    SignInFailed = 11,
    LockedOut = 12,
    SignedOut = 13,
    PasswordChanged = 14,
    PasswordResetRequested = 15,
    PasswordReset = 16,
    /// <summary>Right password, wrong or expired code from the authenticator app.</summary>
    TwoFactorFailed = 17,
    RecoveryCodeUsed = 18,
    /// <summary>An administrator cleared someone's authenticator, e.g. after a lost phone.</summary>
    TwoFactorReset = 19,

    /// <summary>A platform administrator opened the company as its administrator.</summary>
    SupportAccessStarted = 20,
    SupportAccessEnded = 21,

    /// <summary>Confidential data left the system as a file (employee list, payroll register, bank file).</summary>
    Exported = 30,
    /// <summary>A file of records came in (punches from a device export).</summary>
    Imported = 31,
}

/// <summary>
/// One line of the audit trail: a row created, changed or deleted, or a security event.
/// Append-only: the DbContext refuses to update or delete these rows.
/// Not tenant-filtered, because sign-in failures and platform actions may belong to no company;
/// every query scopes CompanyId explicitly.
/// </summary>
public class AuditEntry
{
    public long Id { get; set; }
    public int? CompanyId { get; set; }
    public DateTime AtUtc { get; set; }
    public AuditAction Action { get; set; }

    /// <summary>Who did it. Null user id means the system (a background job) or an anonymous visitor.</summary>
    public string? UserId { get; set; }
    public string ActorName { get; set; } = "";
    /// <summary>A platform administrator acting for the company, not one of its own staff.</summary>
    public bool ActorIsSupport { get; set; }
    public string? IpAddress { get; set; }
    /// <summary>Everything one request changed shares this, so a save that touched several rows reads as one action.</summary>
    public string? RequestId { get; set; }

    /// <summary>The entity's class name ("Employee", "LeaveRequest"); null for events about no record.</summary>
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    /// <summary>What the record was called at the time ("ACM-0003 Sara Khan"), or the event's description.</summary>
    public string? Label { get; set; }
    /// <summary>The employee the change is about, so an employee's full history can be listed.</summary>
    public int? EmployeeId { get; set; }

    /// <summary>JSON array of <see cref="AuditChange"/>.</summary>
    public string? Changes { get; set; }
}

/// <summary>One field's before and after, as display text. <see cref="Ref"/> names the entity an id points at.</summary>
public sealed class AuditChange
{
    [JsonPropertyName("f")] public string Field { get; set; } = "";
    [JsonPropertyName("o")] public string? Old { get; set; }
    [JsonPropertyName("n")] public string? New { get; set; }
    [JsonPropertyName("r")] public string? Ref { get; set; }
}
