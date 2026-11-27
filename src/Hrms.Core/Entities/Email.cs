using Hrms.Core.Common;

namespace Hrms.Core.Entities;

/// <summary>Groups of notifications a company can switch off. Account emails (password reset) can't be.</summary>
[Flags]
public enum EmailCategory
{
    None = 0,
    LeaveRequests = 1 << 0,
    LeaveDecisions = 1 << 1,
    AttendanceCorrections = 1 << 2,
    Payslips = 1 << 3,
    Interviews = 1 << 4,
    CandidateEmails = 1 << 5,
    JobApprovals = 1 << 6,
    Accounts = 1 << 7,
    Performance = 1 << 8,
}

public enum EmailStatus { Pending = 1, Sending = 2, Sent = 3, Failed = 4 }

/// <summary>
/// The outbox. Notifications are written here straight after the change that caused them, and a
/// background worker sends them, so a slow or unavailable mail server never fails a
/// leave request or a payroll approval. The rows double as the email log.
/// Not tenant-filtered: the worker sends for every company, and account emails can belong to none.
/// </summary>
public class EmailMessage : Entity
{
    public int? CompanyId { get; set; }
    public EmailCategory Category { get; set; }
    public string ToAddress { get; set; } = "";
    public string? ToName { get; set; }
    public string FromName { get; set; } = "";
    public string? ReplyTo { get; set; }
    public string Subject { get; set; } = "";
    public string HtmlBody { get; set; } = "";
    public string TextBody { get; set; } = "";

    /// <summary>One optional text attachment: in practice a calendar invite (.ics).</summary>
    public string? AttachmentName { get; set; }
    public string? AttachmentContentType { get; set; }
    public string? AttachmentContent { get; set; }

    public EmailStatus Status { get; set; } = EmailStatus.Pending;
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public string? LastError { get; set; }
    /// <summary>The address it actually went to, when development redirection was on.</summary>
    public string? RedirectedTo { get; set; }
}
