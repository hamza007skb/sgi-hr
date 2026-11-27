using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;
using Microsoft.Maui.Controls.Shapes;

namespace Hrms.Mobile.Pages;

/// <summary>
/// My loans, read-only: what is outstanding, and for each loan what was lent, how much has come back,
/// the monthly instalment, how many are left and when the last should be, and every repayment.
/// HR gives loans on the web.
/// </summary>
public class LoansPage : AppPage
{
    private static readonly Color Blue = Color.FromArgb("#2563EB"), Purple = Color.FromArgb("#7C3AED"), Green = Color.FromArgb("#16A34A");

    private readonly ApiClient _api;
    private readonly VerticalStackLayout _body = new() { Spacing = 12 };
    private readonly RefreshView _refresh;
    private string _currency = "";

    public LoansPage(ApiClient api)
    {
        _api = api;
        Title = "My loans";
        BackgroundColor = Kit.Page;
        _refresh = new RefreshView { RefreshColor = Look.Brand, Content = new ScrollView { Content = Kit.Pad(Kit.Stack(12, Kit.Spinner(this), _body)) } };
        _refresh.Refreshing += async (_, _) => { await LoadAsync(force: true); _refresh.IsRefreshing = false; };
        Content = _refresh;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private Task LoadAsync(bool force = false) => ShowAsync<MyLoansDto>(_api, "loans", Render, force);

    private string M(decimal v) => $"{_currency} {Look.Money(v)}";

    private void Render(MyLoansDto l)
    {
        _currency = l.Currency;
        _body.Children.Clear();

        var totals = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 12 };
        totals.Add(Total("Salary loans", l.SalaryOutstanding, Blue));
        totals.Add(Total("Provident fund loans", l.ProvidentFundOutstanding, Purple), 1);
        _body.Children.Add(totals);

        if (l.Loans.Count == 0)
        {
            _body.Children.Add(Kit.Card(Kit.Stack(4, Kit.Bold("You have no loans"), Kit.Small("Loans HR gives you, and their repayments, appear here."))));
            return;
        }
        var active = l.Loans.Where(x => x.Status == LoanStatus.Active).ToList();
        var closed = l.Loans.Where(x => x.Status != LoanStatus.Active).ToList();
        if (active.Count > 0)
        {
            _body.Children.Add(Kit.Heading("Being repaid"));
            foreach (var loan in active) _body.Children.Add(LoanCard(loan));
        }
        if (closed.Count > 0)
        {
            _body.Children.Add(Kit.Heading("Repaid"));
            foreach (var loan in closed) _body.Children.Add(LoanCard(loan));
        }
        _body.Children.Add(Kit.Small("Instalments are taken from your salary each month once payroll is approved. Ask HR about a new loan or paying one off early.", Kit.Faint));
    }

    private Border Total(string label, decimal amount, Color color) => new()
    {
        BackgroundColor = Colors.White, Stroke = color.WithAlpha(0.18f), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = 14,
        Content = Kit.Stack(2, new Label { Text = label, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Kit.Body },
            new Label { Text = M(amount), FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = color, LineBreakMode = LineBreakMode.TailTruncation },
            Kit.Small(amount > 0 ? "Outstanding" : "Nothing outstanding"))
    };

    private Border LoanCard(LoanDto l)
    {
        var color = l.FromProvidentFund ? Purple : Blue;
        var head = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        head.Add(Kit.Stack(1, Kit.Bold(l.Type), Kit.Small(l.FromProvidentFund ? "From your provident fund" : "Salary loan")));
        head.Add(l.Status == LoanStatus.Active
            ? Kit.Chip("Active", Color.FromArgb("#1E40AF"), Color.FromArgb("#DBEAFE"))
            : Kit.Chip("Repaid", Color.FromArgb("#166534"), Color.FromArgb("#DCFCE7")), 1);

        var amounts = new FormattedString();
        amounts.Spans.Add(new Span { Text = M(l.Balance), FontSize = 22, FontAttributes = FontAttributes.Bold, TextColor = l.Balance > 0 ? color : Green });
        amounts.Spans.Add(new Span { Text = $"  left of {M(l.Amount)}", FontSize = 14, TextColor = Kit.Muted });

        var share = l.Amount > 0 ? (double)Math.Clamp(l.Recovered / l.Amount, 0, 1) : 1;
        var stack = Kit.Stack(6, head, new Label { FormattedText = amounts },
            new ProgressBar { Progress = share, HeightRequest = 6, ProgressColor = l.Status == LoanStatus.Active ? color : Green },
            Kit.Small($"{M(l.Recovered)} repaid · {share:P0}"));

        var facts = new List<string> { $"Instalment {M(l.Installment)} a month" };
        if (l.InstallmentsLeft > 0)
            facts.Add($"{l.InstallmentsLeft} instalment{(l.InstallmentsLeft == 1 ? "" : "s")} left" + (l.LastInstallmentMonth is { } last ? $", the last in {last:MMMM yyyy}" : ""));
        stack.Children.Add(Kit.Text(string.Join(" · ", facts), 13));
        stack.Children.Add(Kit.Small((l.DisbursedOn is { } paid ? $"Paid to you {paid:d MMM yyyy} · " : "") + $"deductions from {l.StartMonth:MMMM yyyy}", Kit.Faint));
        if (l.Reason is not null) stack.Children.Add(Kit.Small($"Reason: {l.Reason}", Kit.Faint));

        if (l.Repayments.Count > 0)
        {
            // The repayments fold away: a long loan has many.
            var list = new VerticalStackLayout { Spacing = 0, IsVisible = false };
            foreach (var r in l.Repayments) list.Children.Add(RepaymentRow(r));
            var toggle = new Label { Text = $"Show repayments ({l.Repayments.Count}) ›", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Look.Brand, Padding = new Thickness(0, 6, 0, 2) };
            toggle.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() =>
                {
                    list.IsVisible = !list.IsVisible;
                    toggle.Text = list.IsVisible ? "Hide repayments ˄" : $"Show repayments ({l.Repayments.Count}) ›";
                })
            });
            stack.Children.Add(toggle);
            stack.Children.Add(list);
        }
        else stack.Children.Add(Kit.Small("No instalments taken yet.", Kit.Faint));
        return Kit.Card(stack);
    }

    private Grid RepaymentRow(LoanRepaymentDto r)
    {
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10, Padding = new Thickness(0, 8) };
        g.Add(Kit.Stack(1, Kit.Text(r.Date.ToString("d MMM yyyy"), 14, Kit.Ink),
            Kit.Small(r.Note ?? (r.FromPayroll ? "From your salary" : "Paid outside payroll"))));
        g.Add(new Label { Text = M(r.Amount), FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink, VerticalOptions = LayoutOptions.Center }, 1);
        return g;
    }
}
