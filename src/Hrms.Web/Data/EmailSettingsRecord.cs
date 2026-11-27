using Hrms.Core.Common;
using Hrms.Core.Entities;
using Hrms.Web.Services.Email;

namespace Hrms.Web.Data;

/// <summary>
/// A mail server, as saved under Platform → Email settings: one row per company, so each company
/// sends from its own mailbox. The row without a company sends the platform's own emails (platform
/// staff password resets); while that row is missing the configuration file's Email section stands in
/// for it. A company without a row has no email until a platform administrator sets one up.
/// </summary>
public class EmailSettingsRecord : Entity
{
    /// <summary>Null: the platform's own row.</summary>
    public int? CompanyId { get; set; }
    public Company? Company { get; set; }
    public EmailMode Mode { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public SmtpSecurity Security { get; set; } = SmtpSecurity.Auto;
    public string? Username { get; set; }
    /// <summary>Encrypted with ASP.NET Core data protection; never stored or shown in plain text.</summary>
    public string? ProtectedPassword { get; set; }
    public string? FromAddress { get; set; }
    /// <summary>The name people see the email from, used as it is (e.g. "SGICL HR").</summary>
    public string FromName { get; set; } = "HRMS";
    public string? UpdatedBy { get; set; }
}
