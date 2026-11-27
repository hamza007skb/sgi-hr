using Hrms.Core.Contracts;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public partial class MorePage : AppPage
{
    private readonly Session _session;
    private readonly ApiClient _api;
    private readonly PushService _push;
    private readonly ProfilePhoto _photo;
    private readonly PhotoAvatar _avatar;

    public MorePage(Session session, ApiClient api, PushService push, ProfilePhoto photo)
    {
        InitializeComponent();
        (_session, _api, _push, _photo) = (session, api, push, photo);
        AvatarHolder.Content = _avatar = new PhotoAvatar(photo, 56);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        var me = _session.Me;
        Name.Text = me?.FullName;
        _avatar.FullName = me?.FullName;
        _ = _photo.RefreshAsync();
        Code.Text = me?.EmployeeCode;
        Company.Text = me?.CompanyName;
        Email.Text = me?.Email;
        Server.Text = _session.ServerUrl;
        Version.Text = $"Version {AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})";

        // Managers have no special role, only direct reports; asking the server is the reliable test.
        ApprovalsCard.IsVisible = _session.IsApprover;
        await Task.WhenAll(
            ShowAsync<List<LeaveRequestDto>>(_api, "leave/approvals", pending =>
            {
                ApprovalsCard.IsVisible = _session.IsApprover || pending.Count > 0;
                ApprovalsBadge.IsVisible = pending.Count > 0;
                ApprovalsCount.Text = pending.Count.ToString();
            }, optional: true),
            ShowAsync<PerformanceWaitingDto>(_api, "performance/waiting", waiting =>
            {
                PerformanceBadge.IsVisible = waiting.Count > 0;
                PerformanceCount.Text = waiting.Count.ToString();
            }, optional: true));
    }

    private async void OnChangePhoto(object? sender, TappedEventArgs e) => await _photo.ChangeAsync(this);

    private async void OnPayslips(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("payslips");

    private async void OnProvidentFund(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("providentfund");

    private async void OnLoans(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("loans");

    private async void OnPerformance(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("performance");

    private async void OnExpenses(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("expenses");

    private async void OnApprovals(object? sender, TappedEventArgs e) => await Shell.Current.GoToAsync("approvals");

    private async void OnSignOut(object? sender, EventArgs e)
    {
        if (!await DisplayAlertAsync("Sign out", "Sign out of this phone?", "Sign out", "Cancel")) return;
        await _push.UnregisterAsync(); // while still signed in: the server needs to know whose phone it was
        await _api.SignOutAsync();
        await Shell.Current.GoToAsync("//login");
    }
}
