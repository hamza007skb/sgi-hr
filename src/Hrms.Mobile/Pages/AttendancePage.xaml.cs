using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public record DayRow(string Day, string Weekday, string Times, string Detail, string Status, Color StatusFore, Color StatusBack);

public partial class AttendancePage : AppPage
{
    private readonly ApiClient _api;
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    private List<DayRow> _rows = [];
    /// <summary>Replaced whole, so the list lays out once instead of once per day.</summary>
    public List<DayRow> Rows { get => _rows; private set { _rows = value; OnPropertyChanged(); } }

    public AttendancePage(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        BindingContext = this;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    public override void Resumed() => _ = LoadAsync();

    private async void OnPrevious(object? sender, EventArgs e) { _month = _month.AddMonths(-1); await LoadAsync(); }

    private async void OnNext(object? sender, EventArgs e)
    {
        if (_month.AddMonths(1) > DateOnly.FromDateTime(DateTime.Today)) return; // nothing to show in the future
        _month = _month.AddMonths(1);
        await LoadAsync();
    }

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        await LoadAsync(force: true);
        Refresh.IsRefreshing = false;
    }

    private async void OnCorrection(object? sender, EventArgs e) => await Shell.Current.GoToAsync("correction");

    private Task LoadAsync(bool force = false)
    {
        MonthLabel.Text = _month.ToString("MMMM yyyy");
        var month = _month;
        var to = _month.AddMonths(1).AddDays(-1);
        return ShowAsync<List<AttendanceDayDto>>(_api, $"attendance/days?from={_month:yyyy-MM-dd}&to={to:yyyy-MM-dd}", days =>
        {
            if (month == _month) Render(days); // not a month already left behind
        }, force);
    }

    private void Render(List<AttendanceDayDto> days)
    {
        PresentCount.Text = days.Count(d => d.Status == AttendanceStatus.Present).ToString();
        AbsentCount.Text = days.Where(d => d.Status is AttendanceStatus.Absent or AttendanceStatus.HalfDay).Sum(d => d.Status == AttendanceStatus.HalfDay ? 0.5m : 1).ToString("0.#");
        LateCount.Text = days.Count(d => d.LateMinutes > 0).ToString();
        LeaveCount.Text = days.Sum(d => d.LeaveDays).ToString("0.#");

        Rows = days.Select(d =>
        {
            var (label, fore, back) = Look.Status(d.Status, d.LateMinutes, d.PunchCount);
            var times = d.FirstIn is null ? (d.HolidayName ?? d.LeaveType ?? "No punches") : $"{d.FirstIn:HH:mm} – {d.LastOut?.ToString("HH:mm") ?? "…"}";
            var detail = d.WorkedMinutes > 0 ? $"Worked {Look.Hours(d.WorkedMinutes)}" + (d.OvertimeMinutes > 0 ? $" · overtime {Look.Hours(d.OvertimeMinutes)}" : "") : "";
            return new DayRow(d.Date.Day.ToString(), d.Date.ToString("ddd"), times, detail, label, fore, back);
        }).ToList();
    }
}
