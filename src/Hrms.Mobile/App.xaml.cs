using Hrms.Mobile.Services;

namespace Hrms.Mobile;

public partial class App : Application
{
    private readonly ApiClient _api;
    private readonly Session _session;
    private readonly PushService _push;

    public App(ApiClient api, Session session, PushService push)
    {
        InitializeComponent();
        (_api, _session, _push) = (api, session, push);
        // Any request answered 401 (token expired, account disabled) lands the user back on sign-in.
        _api.SessionExpired += (_, _) => MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (Shell.Current is not null) await Shell.Current.GoToAsync("//login");
        });
    }

    /// <summary>Back from the background (raised only after the app was stopped, not on the first start).</summary>
    protected override void OnResume()
    {
        base.OnResume();
        if (_session.IsSignedIn) (Shell.Current?.CurrentPage as Pages.AppPage)?.Resumed();
    }

    protected override Window CreateWindow(IActivationState? activationState) => new(new AppShell());

    /// <summary>
    /// Most starts restore a saved sign-in and never sign in again, so registering only after signing
    /// in would leave established users without notifications; this covers them.
    /// </summary>
    protected override async void OnStart()
    {
        base.OnStart();
        await _session.LoadAsync();
        if (_session.IsSignedIn) await _push.RegisterAsync();
    }
}
