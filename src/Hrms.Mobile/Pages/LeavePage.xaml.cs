using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

public record BalanceCard(string Name, Color Color, string Big, string Small);
public record RequestRow(int Id, string Title, string Dates, string Note, string Status, Color StatusFore, Color StatusBack, bool CanWithdraw);

public partial class LeavePage : AppPage
{
    private readonly ApiClient _api;

    // Replaced whole, so each list lays out once instead of once per item.
    private List<BalanceCard> _balances = [];
    private List<RequestRow> _requests = [];
    public List<BalanceCard> Balances { get => _balances; private set { _balances = value; OnPropertyChanged(); } }
    public List<RequestRow> Requests { get => _requests; private set { _requests = value; OnPropertyChanged(); } }

    public LeavePage(ApiClient api)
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
        await LoadAsync(force: true);
        Refresh.IsRefreshing = false;
    }

    private async void OnApply(object? sender, EventArgs e) => await Shell.Current.GoToAsync("applyleave");

    private async void OnWithdraw(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not int id) return;
        if (!await DisplayAlertAsync("Withdraw request", "Withdraw this leave request?", "Withdraw", "Keep")) return;
        if (await RunAsync(() => _api.PostAsync($"leave/requests/{id}/cancel", null))) await LoadAsync(force: true);
    }

    private Task LoadAsync(bool force = false) => Task.WhenAll(
        ShowAsync<List<LeaveBalanceDto>>(_api, "leave/balances", ShowBalances, force),
        ShowAsync<List<LeaveRequestDto>>(_api, "leave/requests", ShowRequests, force));

    private void ShowBalances(List<LeaveBalanceDto> balances) =>
        Balances = balances.Select(b => b.Unlimited
            ? new BalanceCard(b.LeaveType, Color.FromArgb(b.Color), b.Used.ToString("0.#"), $"days taken ({(b.IsPaid ? "paid" : "unpaid")})")
            : new BalanceCard(b.LeaveType, Color.FromArgb(b.Color), b.Available.ToString("0.#"),
                $"of {b.Entitled + b.Adjustments:0.#} left" + (b.Pending > 0 ? $" · {b.Pending:0.#} pending" : ""))).ToList();

    private void ShowRequests(List<LeaveRequestDto> requests)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rows = new List<RequestRow>();
        foreach (var r in requests)
        {
            var (label, fore, back) = Look.Request(r.Status);
            var dates = r.FromDate == r.ToDate ? r.FromDate.ToString("ddd d MMM") : $"{r.FromDate:d MMM} – {r.ToDate:d MMM}";
            if (r.IsHalfDay) dates += r.HalfDaySession == HalfDaySession.SecondHalf ? " (afternoon)" : " (morning)";
            var note = r.Status is RequestStatus.Rejected or RequestStatus.Approved && r.DecisionNote is { Length: > 0 } n ? $"“{n}” — {r.DecidedBy}" : r.Reason;
            var canWithdraw = r.Status == RequestStatus.Pending || (r.Status == RequestStatus.Approved && r.FromDate > today);
            rows.Add(new RequestRow(r.Id, $"{r.LeaveType} · {Look.Days(r.Days)}", dates, note, label, fore, back, canWithdraw));
        }
        Requests = rows;
    }
}
