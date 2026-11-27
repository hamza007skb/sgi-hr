using Hrms.Core.Contracts;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>
/// My expenses, read-only: HR records the slips handed in (fuel, mobile, medical…). Shows what each
/// limit has left this month (medical: this calendar year), the month's slips and whether they've
/// been paid, and the months before.
/// </summary>
public class ExpensesPage : AppPage
{
    private static readonly Color Good = Color.FromArgb("#16A34A"), Warn = Color.FromArgb("#D97706"), Bad = Color.FromArgb("#DC2626");

    private readonly ApiClient _api;
    private readonly VerticalStackLayout _body = new() { Spacing = 12 };
    private readonly Label _monthLabel = new() { FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly RefreshView _refresh;
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public ExpensesPage(ApiClient api)
    {
        _api = api;
        Title = "My expenses";
        BackgroundColor = Kit.Page;
        var nav = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        nav.Add(NavButton("‹", async () => { _month = _month.AddMonths(-1); await LoadAsync(); }), 0);
        nav.Add(_monthLabel, 1);
        nav.Add(NavButton("›", async () =>
        {
            if (_month.AddMonths(1) > DateOnly.FromDateTime(DateTime.Today)) return; // nothing in the future
            _month = _month.AddMonths(1);
            await LoadAsync();
        }), 2);
        _refresh = new RefreshView { RefreshColor = Look.Brand, Content = new ScrollView { Content = Kit.Pad(Kit.Stack(12, nav, Kit.Spinner(this), _body)) } };
        _refresh.Refreshing += async (_, _) => { await LoadAsync(force: true); _refresh.IsRefreshing = false; };
        Content = _refresh;
    }

    private static Button NavButton(string text, Func<Task> onClick)
    {
        var b = new Button { Text = text, FontSize = 22, WidthRequest = 44, BackgroundColor = Colors.White, TextColor = Look.Brand };
        b.Clicked += async (_, _) => await onClick();
        return b;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private Task LoadAsync(bool force = false)
    {
        _monthLabel.Text = _month.ToString("MMMM yyyy");
        var month = _month;
        return ShowAsync<MyExpensesDto>(_api, $"expenses?year={month.Year}&month={month.Month}", e =>
        {
            if (month == _month) Render(e); // not a month already left behind
        }, force);
    }

    private void Render(MyExpensesDto e)
    {
        _body.Children.Clear();

        // Limits.
        if (e.Limits.Count == 0)
            _body.Children.Add(Kit.Card(Kit.Text("You have no expense limits. HR sets them, for example fuel or mobile.", 14, Kit.Muted)));
        foreach (var u in e.Limits) _body.Children.Add(LimitCard(u));

        // The month's slips.
        _body.Children.Add(Kit.Heading($"Slips in {_month:MMMM yyyy}"));
        if (e.Slips.Count == 0)
            _body.Children.Add(Kit.Small("No slips recorded for this month.", Kit.Faint));
        else
        {
            _body.Children.Add(Kit.Small(e.Unpaid == 0 ? $"{Look.Money(e.Amount)} {e.Currency}, all paid."
                : $"{Look.Money(e.Amount)} {e.Currency} in all, {Look.Money(e.Unpaid)} still to be paid."));
            foreach (var s in e.Slips) _body.Children.Add(SlipCard(s));
        }

        // The months before.
        var earlier = e.History.Where(h => h.Year != e.Year || h.Month != e.Month).ToList();
        if (earlier.Count > 0)
        {
            _body.Children.Add(Kit.Heading("Earlier months"));
            var list = new VerticalStackLayout { Spacing = 0 };
            foreach (var h in earlier) list.Children.Add(HistoryRow(h, e.Currency));
            _body.Children.Add(Kit.Card(list));
        }
    }

    private static View LimitCard(ExpenseUsageDto u)
    {
        string F(decimal? v) => v is not { } x ? "—" : u.Litres ? $"{x:#,0.##} L" : Look.Money(x);
        var title = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        title.Add(Kit.Bold(u.Name));
        if (u.Over) title.Add(Kit.Chip("Over limit", Color.FromArgb("#991B1B"), Color.FromArgb("#FEE2E2")), 1);
        else if (u.Yearly) title.Add(Kit.Chip("This year", Color.FromArgb("#3730A3"), Color.FromArgb("#E0E7FF")), 1);

        var used = new FormattedString();
        used.Spans.Add(new Span { Text = F(u.Used), FontSize = 24, FontAttributes = FontAttributes.Bold, TextColor = u.Over ? Bad : Kit.Ink });
        used.Spans.Add(new Span { Text = u.Limit is { } l ? $"  of {F(l)}" : "  · no limit", FontSize = 14, TextColor = Kit.Muted });

        var stack = Kit.Stack(6, title, new Label { FormattedText = used });
        if (u.Limit is { } limit && limit > 0)
        {
            var share = (double)Math.Min(1, u.Used / limit);
            stack.Children.Add(new ProgressBar { Progress = share, HeightRequest = 6, ProgressColor = u.Over ? Bad : share >= 0.8 ? Warn : Good });
            stack.Children.Add(Kit.Small($"{F(u.Left)} left in {u.Period}"));
        }
        if (u.Rule is not null) stack.Children.Add(Kit.Small(u.Rule, Kit.Faint));
        if (u.Litres && u.Slips > 0) stack.Children.Add(Kit.Small($"Paid {Look.Money(u.Amount)} · average {u.Amount / u.Used:#,0.##} a litre"));
        return Kit.Card(stack);
    }

    private static View SlipCard(ExpenseSlipDto s)
    {
        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        top.Add(Kit.Bold(s.Expense));
        top.Add(Kit.Bold(Look.Money(s.Amount)), 1);
        var detail = string.Join(" · ", new[]
        {
            s.Date.ToString("ddd d MMM"),
            s.Litres is { } l ? $"{l:#,0.##} L at {s.Rate:#,0.##}" : null,
            s.Reference is { Length: > 0 } r ? $"Slip {r}" : null,
        }.OfType<string>());
        var stack = Kit.Stack(4, top, Kit.Small(detail));
        if (s.Notes is { Length: > 0 } n) stack.Children.Add(Kit.Small(n, Kit.Faint));
        stack.Children.Add(s.PaidOn is { } paid
            ? Kit.Chip($"Paid {paid:d MMM yyyy}", Color.FromArgb("#166534"), Color.FromArgb("#DCFCE7"))
            : Kit.Chip("Not paid yet", Color.FromArgb("#475569"), Color.FromArgb("#F1F5F9")));
        return Kit.Card(stack);
    }

    private View HistoryRow(ExpenseMonthDto h, string currency)
    {
        var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(0, 10) };
        row.Add(Kit.Stack(2, Kit.Text(new DateTime(h.Year, h.Month, 1).ToString("MMMM yyyy"), 15, Kit.Ink),
            Kit.Small(h.Unpaid == 0 ? $"{h.Slips} slip(s), paid" : $"{h.Slips} slip(s), {Look.Money(h.Unpaid)} not paid yet")));
        row.Add(new Label { Text = $"{Look.Money(h.Amount)} {currency}", FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink, VerticalOptions = LayoutOptions.Center }, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => { _month = new DateOnly(h.Year, h.Month, 1); await LoadAsync(); };
        row.GestureRecognizers.Add(tap);
        return row;
    }
}
