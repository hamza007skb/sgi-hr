using System.Text.Json;
using Hrms.Core.Contracts;

namespace Hrms.Mobile.Services;

/// <summary>
/// Who is signed in, and where the server is. The tokens live in the platform keystore
/// (SecureStorage); the profile and server address are ordinary preferences. The access token is
/// short-lived; the refresh token renews it, so people stay signed in until they sign out.
/// </summary>
public class Session
{
    private const string TokenKey = "hrms.token";
    private const string ExpiryKey = "hrms.token.expires";
    private const string RefreshKey = "hrms.refresh";
    private const string MeKey = "hrms.me";
    private const string ServerKey = "hrms.server";

    public string? Token { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    /// <summary>Swapped for a new access token when it runs out; null with servers that don't offer it.</summary>
    public string? RefreshToken { get; private set; }
    public MeResponse? Me { get; private set; }

    public bool HasValidToken => Token is not null && ExpiresAtUtc > DateTime.UtcNow.AddMinutes(1);
    /// <summary>Signed in: a usable token, or a refresh token to get one with.</summary>
    public bool IsSignedIn => HasValidToken || RefreshToken is not null;
    // CanApprove comes from servers with configurable roles; the role names are what older servers send.
    public bool IsApprover => Me is { } me && (me.CanApprove || me.Roles.Any(r => r is "CompanyAdmin" or "HrManager" or "Manager"));

    /// <summary>Release builds default to the live server; Debug builds to the developer's PC as seen from the Android emulator.</summary>
    public static string DefaultServer =>
#if DEBUG
        DeviceInfo.Platform == DevicePlatform.Android ? "http://10.0.2.2:5217" : "http://localhost:5217";
#else
        "https://hrms.sgicl.com";
#endif

    public string ServerUrl
    {
        get => Preferences.Default.Get(ServerKey, DefaultServer);
        set => Preferences.Default.Set(ServerKey, value.Trim().TrimEnd('/'));
    }

    private Task? _loaded;

    /// <summary>Reads the saved sign-in once; the app and the sign-in screen both ask for it at start-up.</summary>
    public Task LoadAsync() => _loaded ??= LoadCoreAsync();

    private async Task LoadCoreAsync()
    {
        try
        {
            Token = await SecureStorage.Default.GetAsync(TokenKey);
            ExpiresAtUtc = DateTime.TryParse(await SecureStorage.Default.GetAsync(ExpiryKey), null, System.Globalization.DateTimeStyles.RoundtripKind, out var e) ? e : DateTime.MinValue;
            RefreshToken = await SecureStorage.Default.GetAsync(RefreshKey);
            var me = Preferences.Default.Get(MeKey, "");
            Me = me.Length == 0 ? null : JsonSerializer.Deserialize<MeResponse>(me, ApiClient.Json);
        }
        catch
        {
            // The keystore can become unreadable (e.g. after restoring a backup); start signed out.
            SignOut();
        }
    }

    public async Task SignInAsync(LoginResponse login)
    {
        (Token, ExpiresAtUtc, Me) = (login.Token, login.ExpiresAtUtc, login.Me);
        await SecureStorage.Default.SetAsync(TokenKey, login.Token);
        await SecureStorage.Default.SetAsync(ExpiryKey, login.ExpiresAtUtc.ToString("O"));
        RefreshToken = login.RefreshToken;
        if (login.RefreshToken is { } refresh) await SecureStorage.Default.SetAsync(RefreshKey, refresh);
        else SecureStorage.Default.Remove(RefreshKey);
        Preferences.Default.Set(MeKey, JsonSerializer.Serialize(login.Me, ApiClient.Json));
    }

    public void SignOut()
    {
        (Token, ExpiresAtUtc, Me, RefreshToken) = (null, DateTime.MinValue, null, null);
        SecureStorage.Default.Remove(TokenKey);
        SecureStorage.Default.Remove(RefreshKey);
        SecureStorage.Default.Remove(ExpiryKey);
        Preferences.Default.Remove(MeKey);
    }
}
