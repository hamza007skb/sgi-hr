using Hrms.Core.Contracts;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public partial class CorrectionPage : AppPage
{
    private readonly ApiClient _api;

    public CorrectionPage(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        Date.MaximumDate = DateTime.Today;
        Date.MinimumDate = DateTime.Today.AddDays(-60);
        Date.Date = DateTime.Today.AddDays(-1);
    }

    private async void OnSubmit(object? sender, EventArgs e)
    {
        if (!HasIn.IsToggled && !HasOut.IsToggled) { await DisplayAlertAsync("Fix a day", "Turn on the check-in time, the check-out time, or both.", "OK"); return; }
        if (string.IsNullOrWhiteSpace(Reason.Text)) { await DisplayAlertAsync("Fix a day", "Give a reason.", "OK"); return; }

        var request = new RegularizationRequestDto(
            DateOnly.FromDateTime(Date.Date ?? DateTime.Today),
            HasIn.IsToggled ? TimeOnly.FromTimeSpan(InTime.Time ?? TimeSpan.Zero) : null,
            HasOut.IsToggled ? TimeOnly.FromTimeSpan(OutTime.Time ?? TimeSpan.Zero) : null,
            Reason.Text.Trim());
        if (await RunAsync(() => _api.PostAsync("attendance/regularizations", request)))
        {
            await DisplayAlertAsync("Sent", "Your correction has gone to your manager.", "OK");
            await Shell.Current.GoToAsync("..");
        }
    }
}
