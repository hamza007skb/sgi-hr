#if ANDROID
using Plugin.Firebase.CloudMessaging;
using Plugin.Firebase.CloudMessaging.EventArgs;
#endif

namespace Hrms.Mobile.Services;

/// <summary>
/// Registers this phone with Firebase and hands its token to the server, so notifications for the
/// signed-in person reach it; a tapped notification opens the screen it is about. Every method is
/// safe without Firebase (no google-services.json in the build, or no Play services): push then
/// simply does nothing, and nothing else in the app is affected.
/// Same approach as the SGI Helpdesk app, where it is proven in production.
/// </summary>
public sealed class PushService
{
    private readonly ApiClient _api;
    /// <summary>Kept so signing out removes exactly the registration signing in made.</summary>
    private string? _registeredToken;
    /// <summary>
    /// A screen tapped while the app was still starting (the tap launched it): opened once the
    /// sign-in screen has restored the session and moved on, or it would undo the navigation.
    /// </summary>
    private string? _pendingRoute;

    public PushService(ApiClient api)
    {
        _api = api;
#if ANDROID
        // In the constructor, not in RegisterAsync: a tap that launches the app arrives during startup.
        try { CrossFirebaseCloudMessaging.Current.NotificationTapped += OnNotificationTapped; }
        catch (Exception) { /* Firebase isn't set up in this build */ }
#endif
    }

    /// <summary>
    /// Asks for permission to show notifications, gets the Firebase token and registers it. Called
    /// after signing in and at start-up when already signed in. Never throws: a phone without push
    /// still does everything else.
    /// </summary>
    public async Task RegisterAsync()
    {
#if ANDROID
        try
        {
            if (!CrossFirebaseCloudMessaging.IsSupported) return;
            // Android 13+ needs this asked for explicitly; without it Firebase delivers and Android drops the message.
            var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            if (status != PermissionStatus.Granted) status = await Permissions.RequestAsync<Permissions.PostNotifications>();
            if (status != PermissionStatus.Granted) return;

            await CrossFirebaseCloudMessaging.Current.CheckIfValidAsync();
            var token = await CrossFirebaseCloudMessaging.Current.GetTokenAsync();
            if (string.IsNullOrWhiteSpace(token)) return;
            await _api.RegisterDeviceAsync(token);
            _registeredToken = token;

            // Firebase replaces tokens now and then; without re-registering, notifications silently stop.
            CrossFirebaseCloudMessaging.Current.TokenChanged -= OnTokenChanged;
            CrossFirebaseCloudMessaging.Current.TokenChanged += OnTokenChanged;
        }
        catch (Exception)
        {
            // No Firebase in this build, no Play services, or offline: the next start tries again.
        }
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>Signing out: the next person to use this phone mustn't get the last one's notifications.</summary>
    public async Task UnregisterAsync()
    {
#if ANDROID
        try { CrossFirebaseCloudMessaging.Current.TokenChanged -= OnTokenChanged; } catch (Exception) { }
#endif
        if (_registeredToken is { } token)
        {
            await _api.TryUnregisterDeviceAsync(token);
            _registeredToken = null;
        }
    }

    /// <summary>Opens the screen of a notification tapped while the app wasn't running. False when there was none.</summary>
    public async Task<bool> TryOpenPendingAsync()
    {
        if (_pendingRoute is not { } route || Shell.Current is null) return false;
        _pendingRoute = null;
        await OpenAsync(route);
        return true;
    }

    private static bool AtSignIn =>
        Shell.Current?.CurrentState?.Location?.OriginalString is not { } location || location.Contains("login", StringComparison.OrdinalIgnoreCase);

    /// <summary>The server's route names (PushRoutes) to the app's screens.</summary>
    private static async Task OpenAsync(string route)
    {
        switch (route)
        {
            case "approvals":
                await Shell.Current.GoToAsync("//main/home");
                await Shell.Current.GoToAsync("approvals");
                break;
            case "leave": await Shell.Current.GoToAsync("//main/leave"); break;
            case "attendance": await Shell.Current.GoToAsync("//main/attendance"); break;
            case "payslips":
                await Shell.Current.GoToAsync("//main/home");
                await Shell.Current.GoToAsync("payslips");
                break;
            case "performance" or "team" or "expenses":
                await Shell.Current.GoToAsync("//main/home");
                await Shell.Current.GoToAsync(route);
                break;
            // One appraisal or one peer request: "appraisal/12", "peer/7".
            case var r when r.Split('/') is [("appraisal" or "peer") and var screen, var id] && int.TryParse(id, out _):
                await Shell.Current.GoToAsync("//main/home");
                await Shell.Current.GoToAsync($"{screen}?id={id}");
                break;
        }
    }

#if ANDROID
    private void OnNotificationTapped(object? sender, FCMNotificationTappedEventArgs e)
    {
        if (e.Notification?.Data is not { } data || !data.TryGetValue("route", out var route) || string.IsNullOrEmpty(route)) return;
        // Still starting up, or on the sign-in screen: the sign-in screen opens it once it has moved on.
        if (AtSignIn) { _pendingRoute = route; return; }
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try { await OpenAsync(route); }
            catch (Exception) { _pendingRoute = route; }
        });
    }

    private async void OnTokenChanged(object? sender, FCMTokenChangedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(e.Token)) return;
            await _api.RegisterDeviceAsync(e.Token);
            _registeredToken = e.Token;
        }
        catch (Exception) { /* registered again at the next start */ }
    }
#endif
}
