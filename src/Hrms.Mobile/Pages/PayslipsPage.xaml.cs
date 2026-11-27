using Hrms.Core.Contracts;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>A month in the list. Amounts stay inside the payslip, which opens with the date of birth.</summary>
public record PayslipRow(int Id, string Key, string Month, string Paid);

public partial class PayslipsPage : AppPage
{
    private readonly ApiClient _api;
    private List<PayslipRow> _rows = [];
    public List<PayslipRow> Rows { get => _rows; private set { _rows = value; OnPropertyChanged(); } }

    public PayslipsPage(ApiClient api)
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

    private async void OnSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not PayslipRow row) return;
        ((CollectionView)sender!).SelectedItem = null;
        await Shell.Current.GoToAsync($"payslip?id={row.Id}&month={row.Key}");
    }

    private Task LoadAsync(bool force = false) => ShowAsync<List<PayslipSummaryDto>>(_api, "payslips", list =>
        Rows = list.Select(p => new PayslipRow(p.Id, $"{p.Year:0000}-{p.Month:00}", new DateTime(p.Year, p.Month, 1).ToString("MMMM yyyy"),
            p.PaidOn is { } d ? $"Paid {d:d MMM yyyy}" : "Approved, payment pending")).ToList(), force);
}
