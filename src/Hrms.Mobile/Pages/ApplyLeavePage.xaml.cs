using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public partial class ApplyLeavePage : AppPage
{
    private readonly ApiClient _api;
    private List<LeaveBalanceDto> _types = [];

    public ApplyLeavePage(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        From.Date = To.Date = DateTime.Today;
        Session.SelectedIndex = 0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_types.Count > 0) return;
        await RunAsync(async () =>
        {
            _types = await _api.GetAsync<List<LeaveBalanceDto>>("leave/balances");
            Type.ItemsSource = _types.Select(t => t.LeaveType).ToList();
            if (_types.Count > 0) Type.SelectedIndex = 0;
        });
    }

    private LeaveBalanceDto? Selected => Type.SelectedIndex >= 0 && Type.SelectedIndex < _types.Count ? _types[Type.SelectedIndex] : null;

    private void OnTypeChanged(object? sender, EventArgs e)
    {
        if (Selected is not { } t) return;
        TypeBalance.Text = t.Unlimited ? "No fixed limit." : $"{t.Available:0.#} day(s) available.";
        HalfRow.IsVisible = t.AllowHalfDay;
        if (!t.AllowHalfDay) Half.IsToggled = false;
    }

    private void OnFromChanged(object? sender, DateChangedEventArgs e)
    {
        if (Half.IsToggled || To.Date < From.Date) To.Date = From.Date;
    }

    private void OnHalfToggled(object? sender, ToggledEventArgs e)
    {
        Session.IsVisible = e.Value;
        To.IsEnabled = !e.Value;
        if (e.Value) To.Date = From.Date;
    }

    private async void OnSubmit(object? sender, EventArgs e)
    {
        if (Selected is not { } type) { await DisplayAlertAsync("Apply for leave", "Choose a leave type.", "OK"); return; }
        if (string.IsNullOrWhiteSpace(Reason.Text)) { await DisplayAlertAsync("Apply for leave", "Give a reason.", "OK"); return; }

        var from = DateOnly.FromDateTime(From.Date ?? DateTime.Today);
        var to = Half.IsToggled ? from : DateOnly.FromDateTime(To.Date ?? DateTime.Today);
        var request = new ApplyLeaveRequest(type.LeaveTypeId, from, to, Half.IsToggled,
            Half.IsToggled ? (Session.SelectedIndex == 1 ? HalfDaySession.SecondHalf : HalfDaySession.FirstHalf) : null, Reason.Text.Trim());

        LeaveRequestDto? created = null;
        if (await RunAsync(async () => created = await _api.PostAsync<LeaveRequestDto>("leave/requests", request)))
        {
            await DisplayAlertAsync("Request sent", $"{Look.Days(created!.Days)} of {created.LeaveType} sent to your manager.", "OK");
            await Shell.Current.GoToAsync("..");
        }
    }
}
