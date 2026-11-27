using Hrms.Core.Entities;
using Hrms.Web.Data;
using Microsoft.AspNetCore.Identity;

namespace Hrms.Web.Services.Audit;

/// <summary>
/// Sign-in outcomes, recorded against the account's company so its administrators see attempts
/// on their own users. Attempts on addresses with no account belong to no company.
/// </summary>
public static class SignInAudit
{
    public static Task SucceededAsync(HrmsDbContext db, ApplicationUser user, string channel) =>
        RecordAsync(db, user, user.Email ?? "", AuditAction.SignedIn, $"Signed in ({channel})");

    public static async Task FailedAsync(HrmsDbContext db, UserManager<ApplicationUser> users, string email, string channel,
        ApplicationUser? user = null, string? reason = null, bool lockedOut = false)
    {
        user ??= await users.FindByEmailAsync(email.Trim());
        var label = user is null ? $"Sign-in failed ({channel}): no account with this email"
            : lockedOut ? $"Sign-in refused ({channel}): locked after repeated wrong passwords"
            : reason is null ? $"Sign-in failed ({channel}): wrong password"
            : $"Sign-in refused ({channel}): {reason}";
        await RecordAsync(db, user, email, lockedOut ? AuditAction.LockedOut : AuditAction.SignInFailed, label);
    }

    private static async Task RecordAsync(HrmsDbContext db, ApplicationUser? user, string email, AuditAction action, string label)
    {
        var actor = user is not null ? AuditActorInfo.For(user)
            : new AuditActorInfo(null, AuditTrail.Truncate(email.Trim(), 200) is { Length: > 0 } typed ? typed : "Unknown");
        db.AddAuditEvent(action, label, user?.CompanyId, actor, nameof(ApplicationUser), user?.Id, user?.EmployeeId);
        await db.SaveChangesAsync();
    }
}
