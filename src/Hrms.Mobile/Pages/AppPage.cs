using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>
/// Base for screens that load from the API: one place for the busy flag and for turning a failed
/// request into a readable alert instead of a crash.
/// </summary>
public abstract class AppPage : ContentPage
{
    private bool _loading;
    /// <summary>Drives each page's spinner. (Page.IsBusy is deprecated in .NET 10.)</summary>
    public bool Loading
    {
        get => _loading;
        set { _loading = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// The app came back to the foreground on this screen. Android keeps a page as it was, often
    /// since the day before, and doesn't raise <see cref="Page.OnAppearing"/> again, so screens whose
    /// data goes out of date by the hour (Today, Attendance) reload here.
    /// </summary>
    public virtual void Resumed() { }

    /// <summary>How long a screen's data counts as fresh: opening it again within this shows it without asking the server.</summary>
    protected static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Shows a screen's data without making people wait for the network on every visit: the last
    /// answer (kept by <see cref="ApiClient"/>, on disk too) is drawn at once, and a new one is
    /// fetched behind it when the last is older than <see cref="FreshFor"/>, or always when
    /// <paramref name="force"/> (pull to refresh). The spinner shows only while there is nothing to
    /// draw yet, an answer identical to the one on screen isn't drawn again, and a failed refresh
    /// behind data already shown stays quiet unless it was asked for. <paramref name="optional"/>: a
    /// side panel (a badge, a banner) that never shows a spinner or an error.
    /// </summary>
    protected async Task ShowAsync<T>(ApiClient api, string path, Action<T> render, bool force = false, bool optional = false)
    {
        var cached = await api.CachedAsync<T>(path);
        if (cached is { } c) render(c.Value);
        if (cached is { Age: var age } && age < FreshFor && !force) return;
        await RunAsync(async () =>
        {
            var (value, json) = await api.FetchAsync<T>(path);
            if (json != cached?.Json) render(value);
        }, showBusy: cached is null && !force && !optional, quiet: optional || (cached is not null && !force));
    }

    protected async Task<bool> RunAsync(Func<Task> work, bool showBusy = true, bool quiet = false)
    {
        if (showBusy) Loading = true;
        try
        {
            await work();
            return true;
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized)
        {
            return false; // App has already sent the user to the sign-in page.
        }
        catch (ApiException ex)
        {
            if (!quiet) await DisplayAlertAsync("Couldn't complete that", ex.Message, "OK");
            return false;
        }
        finally
        {
            if (showBusy) Loading = false;
        }
    }
}

/// <summary>Shared labels and colours, so a status looks the same on every screen and on the web.</summary>
public static class Look
{
    public static readonly Color Brand = Color.FromArgb("#4F46E5");

    public static (string Label, Color Fore, Color Back) Status(AttendanceStatus s, int late = 0, int punches = 0) => s switch
    {
        AttendanceStatus.Present when late > 0 => ($"Late {late} min", C("#854D0E"), C("#FEF9C3")),
        AttendanceStatus.Present => ("Present", C("#166534"), C("#DCFCE7")),
        AttendanceStatus.HalfDay => ("Half day", C("#9A3412"), C("#FFEDD5")),
        AttendanceStatus.Absent => ("Absent", C("#991B1B"), C("#FEE2E2")),
        AttendanceStatus.OnLeave => ("On leave", C("#3730A3"), C("#E0E7FF")),
        AttendanceStatus.Holiday => ("Holiday", C("#6B21A8"), C("#F3E8FF")),
        AttendanceStatus.WeeklyOff => ("Weekly off", C("#64748B"), C("#F1F5F9")),
        AttendanceStatus.MissingPunch => ("Missing punch", C("#92400E"), C("#FDE68A")),
        // An even number of punches means the last one was a check-out.
        AttendanceStatus.InProgress when punches > 0 && punches % 2 == 0 => ("Checked out", C("#475569"), C("#F1F5F9")),
        AttendanceStatus.InProgress when punches > 0 => ("At work", C("#075985"), C("#E0F2FE")),
        AttendanceStatus.InProgress => ("Not in yet", C("#64748B"), C("#F1F5F9")),
        _ => (s.ToString(), C("#334155"), C("#F1F5F9"))
    };

    public static (string Label, Color Fore, Color Back) Request(RequestStatus s) => s switch
    {
        RequestStatus.Pending => ("Pending", C("#92400E"), C("#FEF3C7")),
        RequestStatus.Approved => ("Approved", C("#166534"), C("#DCFCE7")),
        RequestStatus.Rejected => ("Rejected", C("#991B1B"), C("#FEE2E2")),
        _ => ("Cancelled", C("#64748B"), C("#F1F5F9"))
    };

    public static string Hours(int minutes) => minutes <= 0 ? "—" : $"{minutes / 60}h {minutes % 60:D2}m";
    public static string Money(decimal v) => v.ToString("#,##0.##");
    public static string Days(decimal d) => d == 1 ? "1 day" : $"{d:0.#} days";

    // Each colour parsed once, not again for every row of every list.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Color> Colors = new();
    private static Color C(string hex) => Colors.GetOrAdd(hex, Color.FromArgb);
}
