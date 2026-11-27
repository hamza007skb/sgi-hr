using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>
/// One payslip. It opens with the employee's date of birth (DDMMYY), checked by the server, like a
/// bank statement's PDF; the server locks the payslips for a while after five wrong tries. Once
/// typed, the date is remembered in memory for a few minutes so looking through several months
/// doesn't ask each time; it's never saved. The PDF is encrypted with the same date.
/// </summary>
[QueryProperty(nameof(PayslipId), "id")]
[QueryProperty(nameof(MonthText), "month")]
public partial class PayslipPage : AppPage
{
    private static readonly TimeSpan RememberFor = TimeSpan.FromMinutes(5);
    // Who typed it and until when: another sign-in on this phone starts again.
    private static (string? Owner, string Pin, DateTime Until)? _remembered;

    private readonly ApiClient _api;
    private readonly Session _session;
    private bool _opened;
    public string? PayslipId { get; set; }
    public string? MonthText { get; set; }

    public PayslipPage(ApiClient api, Session session)
    {
        InitializeComponent();
        (_api, _session) = (api, session);
    }

    private int? Id => int.TryParse(PayslipId, out var id) ? id : null;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_opened || Id is null) return; // back from the PDF viewer: still open
        var month = DateTime.TryParseExact(MonthText, "yyyy-MM", null, System.Globalization.DateTimeStyles.None, out var m) ? m.ToString("MMMM yyyy") : null;
        Title = month ?? "Payslip";
        LockTitle.Text = month is null ? "Payslip" : $"Payslip for {month}";
        if (_remembered is { } r && r.Owner == _session.Me?.Email && r.Until > DateTime.UtcNow && await OpenAsync(r.Pin, quiet: true)) return;
        ShowLock(null);
    }

    private void ShowLock(string? error)
    {
        Slip.IsVisible = false;
        LockPanel.IsVisible = true;
        LockErrorBox.IsVisible = error is not null;
        LockError.Text = error;
        Pin.Text = "";
        if (Pin.IsVisible) Pin.Focus();
        else Pin.Unfocus();
    }

    private async void OnUnlock(object? sender, EventArgs e)
    {
        var pin = new string((Pin.Text ?? "").Where(char.IsAsciiDigit).ToArray());
        if (pin.Length != 6) { ShowLock("Enter six digits: DDMMYY."); return; }
        Pin.Unfocus();
        await OpenAsync(pin, quiet: false);
    }

    /// <summary>Asks the server to open the payslip with this date; on a refusal, says why (unless <paramref name="quiet"/>).</summary>
    private async Task<bool> OpenAsync(string pin, bool quiet)
    {
        if (Id is not { } id) return false;
        UnlockButton.IsEnabled = false;
        Loading = true;
        try
        {
            var p = await _api.PostAsync<PayslipDto>($"payslips/{id}/open", new OpenPayslipRequest(pin));
            _remembered = (_session.Me?.Email, pin, DateTime.UtcNow + RememberFor);
            // Android leaves the keyboard up for the field that's about to disappear.
            try { if (Pin.IsSoftInputShowing()) await Pin.HideSoftInputAsync(CancellationToken.None); } catch (Exception) { }
            Pin.Unfocus();
            Pin.Text = "";
            Render(p);
            return true;
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized) { return false; } // sent to sign in
        catch (ApiException ex)
        {
            _remembered = null;
            // Locked out, or no date of birth on record: nothing to try now, so the field is switched off.
            var stuck = ex.Code is ApiErrorCodes.PayslipLocked or ApiErrorCodes.PayslipNoDateOfBirth;
            Pin.IsVisible = UnlockButton.IsVisible = !stuck;
            if (!quiet || stuck) ShowLock(ex.Message);
            return false;
        }
        finally
        {
            Loading = false;
            UnlockButton.IsEnabled = true;
        }
    }

    private void Render(PayslipDto p)
    {
        _opened = true;
        LockPanel.IsVisible = false;
        Slip.IsVisible = true;
        Title = new DateTime(p.Year, p.Month, 1).ToString("MMMM yyyy");
        Month.Text = $"{Title} · {p.EmployeeName}";
        Net.Text = $"{p.Currency} {Look.Money(p.NetPay)}";
        Days.Text = $"Paid for {p.PayableDays:0.#} of {p.DaysInPeriod:0} days" + (p.UnpaidDays > 0 ? $" · {p.UnpaidDays:0.#} unpaid" : "") +
                    (p.PaidOn is { } d ? $" · paid {d:d MMM}" : "");
        Fill(Earnings, p.Lines.Where(l => l.Kind == ComponentKind.Earning));
        Fill(Deductions, p.Lines.Where(l => l.Kind == ComponentKind.Deduction));
        TotalEarnings.Text = Look.Money(p.TotalEarnings);
        TotalDeductions.Text = Look.Money(p.TotalDeductions);
        var employer = p.Lines.Where(l => l.Kind == ComponentKind.EmployerContribution).ToList();
        Employer.Text = employer.Count == 0 ? "" : "Paid by your employer on top: " + string.Join(" · ", employer.Select(l => $"{l.Name} {Look.Money(l.Amount)}"));
    }

    /// <summary>
    /// Downloads the encrypted PDF and hands it to the phone's PDF viewer, which asks for the date of
    /// birth. Without a viewer, the share sheet lets it be saved or sent.
    /// </summary>
    private async void OnPdf(object? sender, EventArgs e)
    {
        if (Id is not { } id) return;
        await RunAsync(async () =>
        {
            var (bytes, name) = await _api.DownloadAsync($"payslips/{id}/pdf");
            var file = Path.Combine(FileSystem.CacheDirectory, string.IsNullOrWhiteSpace(name) ? $"Payslip-{id}.pdf" : Path.GetFileName(name));
            await File.WriteAllBytesAsync(file, bytes);
            var opened = false;
            try { opened = await Launcher.Default.OpenAsync(new OpenFileRequest(Title, new ReadOnlyFile(file, "application/pdf"))); }
            catch (Exception) { /* no app for PDFs */ }
            if (!opened) await Share.Default.RequestAsync(new ShareFileRequest(Title, new ShareFile(file, "application/pdf")));
        });
    }

    private static void Fill(VerticalStackLayout target, IEnumerable<PayslipLineDto> lines)
    {
        target.Children.Clear();
        foreach (var l in lines)
            target.Children.Add(new Grid
            {
                ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
                Children =
                {
                    new Label { Text = l.Name, TextColor = Color.FromArgb("#334155") },
                    new Label { Text = Look.Money(l.Amount), TextColor = Color.FromArgb("#0F172A") }.Column(1)
                }
            });
        if (target.Children.Count == 0) target.Children.Add(new Label { Text = "None", TextColor = Color.FromArgb("#94A3B8") });
    }
}
