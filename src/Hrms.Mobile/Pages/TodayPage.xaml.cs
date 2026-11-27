using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public partial class TodayPage : AppPage
{
    private readonly ApiClient _api;
    private readonly Session _session;
    private const string TodayPath = "attendance/today";
    private TodayAttendanceResponse? _today;
    /// <summary>The day on screen is the server's latest word, not a saved copy still being checked.</summary>
    private bool _confirmed;
    /// <summary>Moves on with each punch: an answer asked for before it describes the day before the punch.</summary>
    private int _version;

    /// <summary>The phone's date when the screen last loaded; when it moves on, a new day starts on screen.</summary>
    private DateOnly _shownOn;
    private IDispatcherTimer? _dayWatch;

    public TodayPage(ApiClient api, Session session)
    {
        InitializeComponent();
        (_api, _session) = (api, session);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        // Left open on screen past midnight (no lock, so no resume): turn to the new day by itself.
        _dayWatch ??= Dispatcher.CreateTimer();
        _dayWatch.Interval = TimeSpan.FromMinutes(1);
        _dayWatch.Tick -= OnDayWatch;
        _dayWatch.Tick += OnDayWatch;
        _dayWatch.Start();
        await ReloadAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _dayWatch?.Stop();
    }

    private void OnDayWatch(object? sender, EventArgs e)
    {
        if (DateOnly.FromDateTime(DateTime.Now) != _shownOn) _ = ReloadAsync();
    }

    /// <summary>The app reopened on this screen, possibly the next morning.</summary>
    public override void Resumed() => _ = ReloadAsync();

    private Task ReloadAsync()
    {
        _shownOn = DateOnly.FromDateTime(DateTime.Now);
        var hour = DateTime.Now.Hour;
        Greeting.Text = $"Good {(hour < 12 ? "morning" : hour < 17 ? "afternoon" : "evening")}, {_session.Me?.FullName.Split(' ')[0]}";
        return LoadAsync();
    }

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        await LoadAsync(force: true);
        Refresh.IsRefreshing = false;
    }

    /// <summary>The day and the performance banner, side by side rather than one after the other.</summary>
    private Task LoadAsync(bool force = false) => Task.WhenAll(
        LoadTodayAsync(force),
        // Never an error on the Today screen: a problem here just leaves the banner hidden.
        ShowAsync<PerformanceWaitingDto>(_api, "performance/waiting", w =>
        {
            PerformanceBanner.IsVisible = w.Count > 0;
            PerformanceText.Text = w.Message;
        }, force, optional: true));

    /// <summary>
    /// Unlike other screens, the saved copy of the day is only a placeholder: one from another day is
    /// not shown at all (it held yesterday's check-out), and while a saved copy is being checked with
    /// the server the button waits, so the screen never offers "Check in" to someone already in.
    /// </summary>
    private async Task LoadTodayAsync(bool force)
    {
        var cached = await _api.CachedAsync<TodayAttendanceResponse>(TodayPath);
        var usable = cached is { } c && c.Value.Date == DateOnly.FromDateTime(DateTime.Now) ? cached : null;
        if (usable is { } u && u.Age < FreshFor && !force)
        {
            (_today, _confirmed) = (u.Value, true);
            Render();
            return;
        }

        _confirmed = false;
        _today = usable?.Value;
        if (_today is null) ShowChecking(); else Render();
        var version = _version;
        // Pull to refresh has its own spinner.
        var ok = await RunAsync(async () =>
        {
            var (value, _) = await _api.FetchAsync<TodayAttendanceResponse>(TodayPath);
            if (version == _version) _today = value;
            else if (_today is not null) _api.Remember(TodayPath, _today); // keep the punch's answer, not this older one
        }, showBusy: !force, quiet: _today is not null && !force);
        _confirmed = true;
        if (_today is not null) Render();
        else if (!ok) StateLine.Text = "Couldn't load today. Pull down to try again.";
    }

    /// <summary>Nothing from today yet: a neutral screen rather than yesterday's.</summary>
    private void ShowChecking()
    {
        DateLine.Text = $"{DateTime.Now:dddd, d MMMM}";
        StateLine.Text = "Checking today's attendance…";
        PunchButton.Text = "Check in";
        PunchButton.IsEnabled = false;
        PunchButton.BackgroundColor = Color.FromArgb("#CBD5E1");
        PunchRing.Stroke = Color.FromArgb("#F1F5F9");
        Message.Text = FenceLine.Text = "";
        FirstIn.Text = LastOut.Text = "—";
        (DayStatus.Text, DayStatus.TextColor) = ("—", Color.FromArgb("#94A3B8"));
        PunchList.Children.Clear();
        NoPunches.IsVisible = false;
    }

    private async void OnPerformanceBanner(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("performance");

    private void Render()
    {
        if (_today is not { } t) return;
        DateLine.Text = $"{t.Date:dddd, d MMMM}" + (t.ShiftName is null ? "" : $" · {t.ShiftName}");
        var last = t.Punches.LastOrDefault();
        StateLine.Text = last is null ? "You haven't checked in" : t.NextDirection == PunchDirection.Out ? $"Checked in at {last.TimeLocal:HH:mm}" : $"Checked out at {last.TimeLocal:HH:mm}";

        var checkIn = t.NextDirection != PunchDirection.Out;
        PunchButton.Text = checkIn ? "Check in" : "Check out";
        var ready = t.CanPunch && _confirmed;
        PunchButton.BackgroundColor = !ready ? Color.FromArgb("#CBD5E1") : checkIn ? Look.Brand : Color.FromArgb("#EA580C");
        PunchRing.Stroke = !ready ? Color.FromArgb("#F1F5F9") : checkIn ? Color.FromArgb("#E0E7FF") : Color.FromArgb("#FFEDD5");
        PunchButton.IsEnabled = ready;
        if (!t.CanPunch) Message.Text = t.CannotPunchReason;
        FenceLine.Text = t.Geofence is { } g
            ? $"Allowed within {g.RadiusMeters} m of {g.BranchName}" + (t.RemoteAllowed ? ", or anywhere (field staff)" : "")
            : t.RemoteAllowed ? "You may check in from anywhere." : "";

        FirstIn.Text = t.Day?.FirstIn?.ToString("HH:mm") ?? "—";
        // The day's LastOut is simply the latest punch; here it must be an actual check-out.
        LastOut.Text = t.Punches.LastOrDefault(p => p.Direction == PunchDirection.Out)?.TimeLocal.ToString("HH:mm") ?? "—";
        if (t.Day is { } d)
        {
            var (label, fore, _) = Look.Status(d.Status, d.LateMinutes, t.Punches.Count);
            (DayStatus.Text, DayStatus.TextColor) = (label, fore);
        }
        else (DayStatus.Text, DayStatus.TextColor) = ("—", Color.FromArgb("#94A3B8"));

        PunchList.Children.Clear();
        foreach (var p in t.Punches)
            PunchList.Children.Add(new Grid
            {
                ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
                Children =
                {
                    new Label { Text = $"{(p.Direction == PunchDirection.Out ? "Out" : "In")}  ·  {Source(p.Source)}", TextColor = Color.FromArgb("#334155") },
                    new Label { Text = p.TimeLocal.ToString("HH:mm"), FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") }.Column(1)
                }
            });
        NoPunches.IsVisible = t.Punches.Count == 0;
    }

    private async void OnPunch(object? sender, EventArgs e)
    {
        PunchButton.IsEnabled = false;
        try
        {
            var location = await GetLocationAsync();
            if (location is null) return;
            await RunAsync(async () =>
            {
                var result = await _api.PunchAsync(new PunchRequest(location.Latitude, location.Longitude, location.Accuracy, IsMock(location)));
                Message.Text = result.Message;
                Message.TextColor = result.Accepted ? Color.FromArgb("#166534") : Color.FromArgb("#B91C1C");
                if (result.Accepted)
                {
                    try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { /* not all devices */ }
                    if (result.Today is { } today)
                    {
                        _version++;
                        (_today, _confirmed) = (today, true);
                        _api.Remember(TodayPath, today); // so the app reopens on it, not on the day before the punch
                        Render();
                    }
                }
            });
        }
        finally
        {
            PunchButton.IsEnabled = _confirmed && (_today?.CanPunch ?? true);
        }
    }

    /// <summary>
    /// The iPhone Simulator flags every location as simulated, so check-in could never be tested there.
    /// Debug builds on the Simulator alone skip the flag; real phones and Release builds always send it.
    /// </summary>
    private static bool IsMock(Location location) =>
#if DEBUG
        location.IsFromMockProvider && !(DeviceInfo.Platform == DevicePlatform.iOS && DeviceInfo.DeviceType == DeviceType.Virtual);
#else
        location.IsFromMockProvider;
#endif

    /// <summary>Asks for permission when needed and gets a fresh, high-accuracy fix. The server decides whether it's close enough.</summary>
    private async Task<Location?> GetLocationAsync()
    {
        var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
        if (status != PermissionStatus.Granted) status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
        if (status != PermissionStatus.Granted)
        {
            Message.Text = "Location permission is needed to check in. Allow it in the phone's settings for this app.";
            Message.TextColor = Color.FromArgb("#B91C1C");
            return null;
        }

        Message.Text = "Finding your location…";
        Message.TextColor = Color.FromArgb("#475569");
        Loading = true;
        try
        {
            var location = await Geolocation.Default.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Best, TimeSpan.FromSeconds(20)));
            if (location is null) Message.Text = "Couldn't get your location. Make sure location is switched on.";
            return location;
        }
        catch (FeatureNotEnabledException) { Message.Text = "Location is switched off. Turn it on and try again."; }
        catch (FeatureNotSupportedException) { Message.Text = "This device can't provide a location."; }
        catch (Exception) { Message.Text = "Couldn't get your location. Try again."; }
        finally { Loading = false; }
        Message.TextColor = Color.FromArgb("#B91C1C");
        return null;
    }

    private static string Source(PunchSource s) => s switch
    {
        PunchSource.Mobile => "phone",
        PunchSource.Biometric => "fingerprint device",
        PunchSource.Web => "web",
        PunchSource.Regularization => "correction",
        PunchSource.Manual => "added by HR",
        _ => "imported"
    };
}

internal static class ViewExtensions
{
    public static T Column<T>(this T view, int column) where T : View
    {
        Grid.SetColumn(view, column);
        return view;
    }
}
