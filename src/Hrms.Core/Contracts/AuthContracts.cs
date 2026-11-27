namespace Hrms.Core.Contracts;

// Shared with the mobile app: a contract change breaks its build instead of failing on a handset.

/// <summary>
/// <see cref="Code"/>: the authenticator or recovery code, sent on a second try when the first
/// answer said two-step sign-in is required. <see cref="StaySignedIn"/>: the app can renew its
/// sign-in (app 1.1 and later); the answer then carries a <see cref="LoginResponse.RefreshToken"/>.
/// </summary>
public record LoginRequest(string Email, string Password, string? Code = null, bool StaySignedIn = false, string? DeviceName = null);

/// <summary><see cref="RefreshToken"/>: present when the app asked to stay signed in; swap it for a new <see cref="Token"/> at /auth/refresh.</summary>
public record LoginResponse(string Token, DateTime ExpiresAtUtc, MeResponse Me, string? RefreshToken = null);

public record RefreshRequest(string RefreshToken);

/// <summary>For someone signing in with a password an administrator chose: replace it, then they are signed in.</summary>
public record ChangePasswordRequest(string Email, string CurrentPassword, string NewPassword, string? DeviceName = null);

public record ForgotPasswordRequest(string Email);

/// <summary>This phone's Firebase token, so notifications for the signed-in login reach it.</summary>
public record RegisterDeviceRequest(string Token, string Platform = "android", string? DeviceName = null);

public record UnregisterDeviceRequest(string Token);

public record MessageResponse(string Message);

/// <summary>Machine-readable reasons in <see cref="ApiError.Code"/>, so the app can react instead of only showing the text.</summary>
public static class ApiErrorCodes
{
    /// <summary>The password was chosen by an administrator and must be replaced first (/auth/change-password).</summary>
    public const string PasswordChangeRequired = "password_change_required";

    /// <summary>Payslips open with the date of birth (DDMMYY): none was sent, it was wrong, too many wrong tries, or HR hasn't recorded one.</summary>
    public const string PayslipPinRequired = "payslip_pin_required";
    public const string PayslipPinWrong = "payslip_pin_wrong";
    public const string PayslipLocked = "payslip_locked";
    public const string PayslipNoDateOfBirth = "payslip_no_dob";
}

public record MeResponse(
    string UserId,
    string Email,
    string FullName,
    int? CompanyId,
    string? CompanyName,
    int? EmployeeId,
    string? EmployeeCode,
    /// <summary>Built-in role names (CompanyAdmin, HrManager…), plus "Manager" for anyone who approves requests. What app 1.0 reads.</summary>
    string[] Roles,
    /// <summary>The permissions the login's roles grant ("*" for administrators).</summary>
    string[]? Permissions = null,
    /// <summary>Has requests to decide: an approve permission, or people reporting to them.</summary>
    bool CanApprove = false);
