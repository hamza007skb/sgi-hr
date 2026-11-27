using System.Collections.ObjectModel;
using Hrms.Core.Contracts;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public record ApprovalRow(int Id, string Name, string What, string Reason);

/// <summary>Leave requests from the user's team (or everyone, for HR). Attendance corrections are decided on the web.</summary>
public partial class ApprovalsPage : AppPage
{
    private readonly ApiClient _api;
    public ObservableCollection<ApprovalRow> Rows { get; } = [];

    public ApprovalsPage(ApiClient api)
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

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        await LoadAsync(showBusy: false);
        Refresh.IsRefreshing = false;
    }

    private async void OnApprove(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is int id) await DecideAsync(id, true, null);
    }

    private async void OnReject(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not int id) return;
        var note = await DisplayPromptAsync("Reject leave", "Tell them why.", "Reject", "Cancel", maxLength: 300);
        if (string.IsNullOrWhiteSpace(note)) return;
        await DecideAsync(id, false, note);
    }

    private async Task DecideAsync(int id, bool approve, string? note)
    {
        if (await RunAsync(() => _api.PostAsync($"leave/requests/{id}/decision", new DecisionRequest(approve, note))))
            await LoadAsync();
    }

    private Task LoadAsync(bool showBusy = true) => RunAsync(async () =>
    {
        var list = await _api.GetAsync<List<LeaveRequestDto>>("leave/approvals");
        Rows.Clear();
        foreach (var r in list)
        {
            var dates = r.FromDate == r.ToDate ? r.FromDate.ToString("ddd d MMM") : $"{r.FromDate:d MMM} – {r.ToDate:d MMM}";
            Rows.Add(new ApprovalRow(r.Id, r.EmployeeName, $"{r.LeaveType} · {Look.Days(r.Days)} · {dates}", $"“{r.Reason}”"));
        }
    }, showBusy);
}
