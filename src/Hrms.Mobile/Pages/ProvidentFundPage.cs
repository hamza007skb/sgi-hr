using Hrms.Core.Contracts;
using Hrms.Mobile.Services;
using Microsoft.Maui.Controls.Shapes;

namespace Hrms.Mobile.Pages;

/// <summary>
/// My provident fund: the balance and what makes it up, then the statement one fiscal year at a
/// time: brought forward, each contribution, profit, loan and withdrawal with the balance after it,
/// and the closing balance. Read-only; the same ledger HR prints.
/// </summary>
public class ProvidentFundPage : AppPage
{
    private static readonly Color Up = Color.FromArgb("#059669"), Down = Color.FromArgb("#DC2626");

    private readonly ApiClient _api;
    private readonly VerticalStackLayout _body = new() { Spacing = 12 };
    private readonly RefreshView _refresh;
    /// <summary>The fiscal year shown, by the year it starts in; null = this one.</summary>
    private int? _year;
    private MyProvidentFundDto? _shown;

    public ProvidentFundPage(ApiClient api)
    {
        _api = api;
        Title = "Provident fund";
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

    private Task LoadAsync(bool force = false)
    {
        var year = _year;
        return ShowAsync<MyProvidentFundDto>(_api, year is { } y ? $"provident-fund?year={y}" : "provident-fund", s =>
        {
            if (year == _year) Render(s); // not a year already left behind
        }, force);
    }

    private async Task MoveAsync(int step)
    {
        if (_shown is not { } s) return;
        var target = s.Year + step;
        if (!s.Years.Contains(target)) return;
        _year = target == s.CurrentYear ? null : target;
        await LoadAsync();
    }

    private string M(decimal v) => $"{_shown?.Currency} {Look.Money(v)}";

    private void Render(MyProvidentFundDto s)
    {
        _shown = s;
        _body.Children.Clear();
        if (!s.Member)
        {
            _body.Children.Add(Kit.Card(Kit.Stack(4, Kit.Bold("You're not in the provident fund"),
                Kit.Small("When HR makes you a member, your monthly contributions and the company's appear here."))));
            return;
        }
        _body.Children.Add(FundCard(s));
        _body.Children.Add(YearNav(s));
        _body.Children.Add(YearCard(s));
        if (s.Lines.Count == 0)
            _body.Children.Add(Kit.Card(Kit.Small("Nothing went in or out of your fund in this year.", Kit.Faint)));
        else
        {
            var list = new VerticalStackLayout { Spacing = 0 };
            list.Children.Add(Row("Brought forward", null, s.From.ToString("d MMM yyyy"), null, M(s.Opening), bold: true));
            foreach (var line in s.Lines) { list.Children.Add(Divider()); list.Children.Add(LineRow(line)); }
            list.Children.Add(Divider());
            list.Children.Add(Row(s.CurrentYear == s.Year ? "Balance now" : "Closing balance", null, (s.CurrentYear == s.Year ? DateTime.Today : s.To.ToDateTime(TimeOnly.MinValue)).ToString("d MMM yyyy"), null, M(s.Closing), bold: true));
            _body.Children.Add(Kit.Heading("Statement"));
            _body.Children.Add(Kit.Card(list));
        }
        _body.Children.Add(Kit.Small("Contributions appear once a month's payroll is approved. Profit is added at the year end. Ask HR if something looks wrong.", Kit.Faint));
    }

    private Border FundCard(MyProvidentFundDto s)
    {
        var f = s.Fund;
        var hero = new Border
        {
            BackgroundColor = Color.FromArgb("#ECFDF5"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = 14,
            Content = Kit.Stack(2, new Label { Text = M(f.Balance), FontSize = 24, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#047857") },
                Kit.Small("Total provident fund balance", Kit.Body))
        };
        var stack = Kit.Stack(8, hero, Pair("Your contributions", M(f.Employee)), Pair("Company contributions", M(f.Employer)));
        if (f.Profit != 0) stack.Children.Add(Pair("Profit", M(f.Profit)));
        if (f.Withdrawal != 0) stack.Children.Add(Pair("Withdrawals", $"− {M(f.Withdrawal)}"));
        if (f.Loan != 0) stack.Children.Add(Pair("Loans taken", $"− {M(f.Loan)}"));
        if (f.LoanRepayment != 0) stack.Children.Add(Pair("Loan instalments repaid", M(f.LoanRepayment)));
        if (f.Markup != 0) stack.Children.Add(Pair("Loan markup", $"− {M(f.Markup)}"));
        return Kit.Card(stack);
    }

    private Grid YearNav(MyProvidentFundDto s)
    {
        var nav = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], Margin = new Thickness(0, 6, 0, 0) };
        nav.Add(NavButton("‹", s.Years.Contains(s.Year - 1), () => MoveAsync(-1)), 0);
        nav.Add(Kit.Stack(0,
            new Label { Text = s.YearLabel, FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink, HorizontalOptions = LayoutOptions.Center },
            new Label { Text = s.Year == s.CurrentYear ? "This fiscal year" : "Fiscal year", FontSize = 12, TextColor = Kit.Muted, HorizontalOptions = LayoutOptions.Center }), 1);
        nav.Add(NavButton("›", s.Years.Contains(s.Year + 1), () => MoveAsync(1)), 2);
        return nav;
    }

    private static Button NavButton(string text, bool enabled, Func<Task> onClick)
    {
        // Faded rather than disabled: Android paints a disabled button grey.
        var b = new Button { Text = text, FontSize = 22, WidthRequest = 44, BackgroundColor = Colors.White, TextColor = Look.Brand, Opacity = enabled ? 1 : 0.35 };
        b.Clicked += async (_, _) => { if (enabled) await onClick(); };
        return b;
    }

    /// <summary>The year in a few figures: what it started and ended on, and what moved.</summary>
    private Border YearCard(MyProvidentFundDto s)
    {
        var t = s.YearTotals;
        var ends = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 10 };
        ends.Add(Figure("Brought forward", M(s.Opening)));
        ends.Add(Figure(s.Year == s.CurrentYear ? "Balance now" : "Closing balance", M(s.Closing)), 1);
        var stack = Kit.Stack(8, ends, Divider());
        stack.Children.Add(Pair("Contributions (you + company)", M(t.Employee + t.Employer)));
        if (t.Profit != 0) stack.Children.Add(Pair("Profit", M(t.Profit)));
        if (t.Loan != 0) stack.Children.Add(Pair("Loans taken", $"− {M(t.Loan)}"));
        if (t.LoanRepayment != 0) stack.Children.Add(Pair("Loan instalments repaid", M(t.LoanRepayment)));
        if (t.Markup != 0) stack.Children.Add(Pair("Loan markup", $"− {M(t.Markup)}"));
        if (t.Withdrawal != 0) stack.Children.Add(Pair("Withdrawals", $"− {M(t.Withdrawal)}"));
        return Kit.Card(stack);
    }

    private View LineRow(PfLineDto l)
    {
        var detail = l.Kind switch
        {
            PfLineKind.Contribution or PfLineKind.EarlierRecords when l.Employee != 0 || l.Employer != 0 =>
                $"You {Look.Money(l.Employee)} · company {Look.Money(l.Employer)}" + (l.Salary is { } pay ? $" · salary {Look.Money(pay)}" : ""),
            _ => null
        };
        var note = string.Join(" · ", new[] { detail, l.Note }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var change = l.Change >= 0 ? $"+ {Look.Money(l.Change)}" : $"− {Look.Money(-l.Change)}";
        return Row(l.Title, note.Length > 0 ? note : null, l.Date.ToString("d MMM yyyy"), (change, l.Change >= 0 ? Up : Down), Look.Money(l.Balance));
    }

    /// <summary>A statement line: what and when on the left; the change and the balance after it on the right.</summary>
    private static Grid Row(string title, string? note, string date, (string Text, Color Color)? change, string balance, bool bold = false)
    {
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10, Padding = new Thickness(0, 10) };
        var left = Kit.Stack(1, new Label { Text = title, FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink });
        if (note is not null) left.Children.Add(Kit.Small(note));
        left.Children.Add(Kit.Small(date, Kit.Faint));
        g.Add(left);
        var right = Kit.Stack(1);
        right.HorizontalOptions = LayoutOptions.End;
        if (change is { } c) right.Children.Add(new Label { Text = c.Text, FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = c.Color, HorizontalTextAlignment = TextAlignment.End });
        right.Children.Add(new Label { Text = balance, FontSize = change is null ? 14 : 12, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None, TextColor = bold ? Kit.Ink : Kit.Muted, HorizontalTextAlignment = TextAlignment.End });
        g.Add(right, 1);
        return g;
    }

    private static VerticalStackLayout Figure(string label, string value) =>
        Kit.Stack(1, Kit.Small(label), new Label { Text = value, FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink });

    private static Grid Pair(string label, string value)
    {
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10 };
        g.Add(new Label { Text = label, FontSize = 14, TextColor = Kit.Body });
        g.Add(new Label { Text = value, FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink, HorizontalTextAlignment = TextAlignment.End }, 1);
        return g;
    }

    private static BoxView Divider() => new() { HeightRequest = 1, Color = Kit.Line };
}
