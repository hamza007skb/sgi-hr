using Hrms.Core.Entities;
using Hrms.Web.Infrastructure;

namespace Hrms.Web.Services.Audit;

/// <summary>Words for the audit log screen: what a class, field or action is called to a person.</summary>
public static class AuditDisplay
{
    private static readonly Dictionary<string, string> Types = new()
    {
        ["ApplicationUser"] = "Login",
        ["Company"] = "Company",
        ["EmployeeSalary"] = "Salary",
        ["EmployeeSalaryLine"] = "Salary line",
        ["EmployeeDocument"] = "Employee document",
        ["AttendanceRegularization"] = "Attendance correction",
        ["AttendancePunch"] = "Manual punch",
        ["BiometricDevice"] = "Biometric device",
        ["LeaveAdjustment"] = "Leave balance adjustment",
        ["JobApplication"] = "Job application",
        ["InterviewPanelist"] = "Interview panel",
        ["PayComponent"] = "Pay component",
        ["PayrollRun"] = "Payroll",
    };

    private static readonly Dictionary<string, string> Fields = new()
    {
        ["PasswordHash"] = "Password",
        ["Iban"] = "IBAN",
        ["UserName"] = "User name",
        ["PhoneNumber"] = "Phone",
        ["ReportsToId"] = "Reports to",
        ["HeadEmployeeId"] = "Head",
        ["FormulaText"] = "Formula",
        ["DisabledEmails"] = "Emails switched off",
        ["TwoFactorEnabled"] = "Two-step sign-in",
    };

    public static string TypeName(string? type) => type is null ? "" : Types.TryGetValue(type, out var n) ? n : Ui.Humanize(type);

    public static string FieldName(AuditChange c)
    {
        if (Fields.TryGetValue(c.Field, out var n)) return n;
        var f = c.Ref is not null && c.Field.Length > 2 && c.Field.EndsWith("Id") ? c.Field[..^2] : c.Field;
        return Ui.Humanize(f);
    }

    public static string Verb(AuditAction a) => a switch
    {
        AuditAction.Created => "Created",
        AuditAction.Updated => "Changed",
        AuditAction.Deleted => "Deleted",
        _ => Ui.Humanize(a)
    };

    public static (string Icon, string Tone) Look(AuditAction a) => a switch
    {
        AuditAction.Created => ("bi-plus-circle", "success"),
        AuditAction.Updated => ("bi-pencil", "primary"),
        AuditAction.Deleted => ("bi-trash", "danger"),
        AuditAction.SignedIn => ("bi-box-arrow-in-right", "secondary"),
        AuditAction.SignedOut => ("bi-box-arrow-right", "secondary"),
        AuditAction.SignInFailed => ("bi-x-octagon", "warning"),
        AuditAction.LockedOut => ("bi-lock", "danger"),
        AuditAction.PasswordChanged or AuditAction.PasswordReset or AuditAction.PasswordResetRequested => ("bi-key", "warning"),
        AuditAction.TwoFactorFailed => ("bi-shield-x", "warning"),
        AuditAction.RecoveryCodeUsed or AuditAction.TwoFactorReset => ("bi-shield-exclamation", "warning"),
        AuditAction.SupportAccessStarted or AuditAction.SupportAccessEnded => ("bi-incognito", "info"),
        AuditAction.Exported => ("bi-download", "info"),
        AuditAction.Imported => ("bi-upload", "info"),
        _ => ("bi-dot", "secondary")
    };

    /// <summary>The filter's "what happened" choices.</summary>
    public static readonly (string Key, string Label, AuditAction[] Actions)[] Kinds =
    [
        ("changes", "All changes", [AuditAction.Created, AuditAction.Updated, AuditAction.Deleted]),
        ("created", "Created", [AuditAction.Created]),
        ("updated", "Changed", [AuditAction.Updated]),
        ("deleted", "Deleted", [AuditAction.Deleted]),
        ("signins", "Sign-ins and sign-outs", [AuditAction.SignedIn, AuditAction.SignedOut, AuditAction.SignInFailed, AuditAction.LockedOut, AuditAction.TwoFactorFailed, AuditAction.RecoveryCodeUsed]),
        ("security", "Security events", [AuditAction.SignInFailed, AuditAction.LockedOut, AuditAction.TwoFactorFailed, AuditAction.RecoveryCodeUsed, AuditAction.TwoFactorReset,
            AuditAction.PasswordChanged, AuditAction.PasswordResetRequested,
            AuditAction.PasswordReset, AuditAction.SupportAccessStarted, AuditAction.SupportAccessEnded]),
        ("files", "Exports and imports", [AuditAction.Exported, AuditAction.Imported]),
    ];
}
