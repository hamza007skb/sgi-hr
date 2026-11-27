using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;
using Microsoft.Maui.Controls.Shapes;

namespace Hrms.Mobile.Pages;

/// <summary>
/// The Home tab: the employee's own dashboard, the same figures as the web's "My dashboard". Who
/// they are and today's attendance, tiles for leave, loans, provident fund and salary, then the
/// details: leave balances, this month's attendance, the leave calendar, recent leave requests,
/// the provident fund and this month's estimated salary.
/// </summary>
public class HomePage : AppPage
{
    private const string Path = "dashboard";
    private readonly ApiClient _api;
    private readonly VerticalStackLayout _body = new() { Spacing = 14 };
    /// <summary>The leave calendar; moving between months redraws only this.</summary>
    private readonly ContentView _calendar = new();
    private readonly RefreshView _refresh;
    private string _currency = "";

    // The web dashboard's colours.
    private static readonly Color Green = Color.FromArgb("#059669"), Blue = Color.FromArgb("#2563EB"), Purple = Color.FromArgb("#7C3AED"),
        Orange = Color.FromArgb("#EA580C"), Teal = Color.FromArgb("#0D9488"), Red = Color.FromArgb("#DC2626"), Amber = Color.FromArgb("#D97706");

    private readonly ProfilePhoto _photo;

    public HomePage(ApiClient api, ProfilePhoto photo)
    {
        (_api, _photo) = (api, photo);
        Title = "Home";
        BackgroundColor = Kit.Page;
        var outer = new VerticalStackLayout { Padding = 16, Spacing = 0 };
        outer.Children.Add(Kit.Spinner(this));
        outer.Children.Add(_body);
        _refresh = new RefreshView { RefreshColor = Look.Brand, Content = new ScrollView { Content = outer } };
        _refresh.Refreshing += async (_, _) => { await Task.WhenAll(LoadAsync(force: true), _photo.RefreshAsync(force: true)); _refresh.IsRefreshing = false; };
        Content = _refresh;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    /// <summary>Reopened on this screen, perhaps the next day: today's attendance and this month's figures move on.</summary>
    public override void Resumed() => _ = LoadAsync();

    private Task LoadAsync(bool force = false) => ShowAsync<MyDashboardDto>(_api, Path, Render, force);

    private string M(decimal v) => $"{_currency} {Look.Money(v)}";

    private static string D(decimal d) => d.ToString("0.#");

    private static Task Go(string route) => Shell.Current.GoToAsync(route);

    private void Render(MyDashboardDto d)
    {
        _currency = d.Currency;
        _body.Children.Clear();
        _body.Children.Add(Welcome(d));
        foreach (var banner in Celebrations(d)) _body.Children.Add(banner);
        _body.Children.Add(TodayCard(d));
        _body.Children.Add(Tiles(d));
        _body.Children.Add(LeaveCard(d));
        _body.Children.Add(AttendanceCard(d));
        _calendar.Content = CalendarCard(d);
        _body.Children.Add(_calendar);
        _body.Children.Add(RecentLeaveCard(d));
        if (d.ProvidentFund is { } pf) _body.Children.Add(ProvidentFundCard(pf, d.ProvidentFundLoans));
        _body.Children.Add(SalaryCard(d));
        _body.Children.Add(Kit.Card(Kit.Stack(2, Kit.Bold("Your records only", 13),
            Kit.Small("This screen shows your own leave, attendance, salary, loans and provident fund, and only you can open it.")),
            Color.FromArgb("#F8FAFC"), Kit.Line));
    }

    // ---- top -------------------------------------------------------------------------------------

    private Border Welcome(MyDashboardDto d)
    {
        var avatar = new PhotoAvatar(_photo, 54) { FullName = d.FullName };
        var facts = Kit.Stack(2, new Label { Text = $"Welcome, {d.FullName}", FontSize = 19, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink },
            Kit.Small(Join(" · ", $"ID {d.EmployeeCode}", d.Designation)));
        if (Join(" · ", d.Department, d.Branch) is { Length: > 0 } where) facts.Children.Add(Kit.Small(where));
        facts.Children.Add(Kit.Small(d.Today.ToString("dddd, d MMMM yyyy"), Kit.Faint));
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 14 };
        grid.Add(avatar);
        grid.Add(facts, 1);
        return Kit.Card(grid);
    }

    // ---- birthdays and work anniversaries ----------------------------------------------------------

    /// <summary>Banners hidden today, as "yyyy-MM-dd|Birthday,WorkAnniversary": they come back tomorrow.</summary>
    private const string HiddenKey = "celebrations-hidden";

    /// <summary>
    /// Today's birthdays and work anniversaries in the company, a banner each, worded as on the web
    /// (<see cref="CelebrationText"/>). The employee's own day is addressed to them.
    /// </summary>
    private static IEnumerable<View> Celebrations(MyDashboardDto d)
    {
        if (d.Celebrations is not { Count: > 0 } all) yield break;
        var day = d.Today.ToString("yyyy-MM-dd");
        var saved = Preferences.Default.Get(HiddenKey, "").Split('|');
        var hidden = saved.Length == 2 && saved[0] == day ? saved[1].Split(',').ToHashSet() : [];
        var company = string.IsNullOrWhiteSpace(d.CompanyName) ? "the company" : d.CompanyName;
        foreach (var (kind, emoji, colors) in new[]
                 {
                     (CelebrationKind.Birthday, "🎂", new[] { "#DB2777", "#F43F5E", "#F97316", "#F59E0B" }),
                     (CelebrationKind.WorkAnniversary, "🏆", new[] { "#312E81", "#4F46E5", "#7C3AED", "#0EA5E9" }),
                 })
        {
            var people = all.Where(c => c.Kind == kind).OrderByDescending(c => c.IsMe).ToList();
            if (people.Count == 0 || hidden.Contains(kind.ToString())) continue;
            var persons = people.Select(CelebrationPerson.From).ToList();
            var words = kind == CelebrationKind.Birthday ? CelebrationText.Birthday(persons, company) : CelebrationText.Anniversary(persons, company);
            yield return Banner(kind, emoji, colors, words, people, () =>
            {
                hidden.Add(kind.ToString());
                Preferences.Default.Set(HiddenKey, $"{day}|{string.Join(',', hidden)}");
            });
        }
    }

    private static Border Banner(CelebrationKind kind, string emoji, string[] colors, CelebrationWording words, List<CelebrationDto> people, Action hide)
    {
        var white = Colors.White;
        var glass = white.WithAlpha(0.2f);
        var icon = new Border
        {
            WidthRequest = 52, HeightRequest = 52, StrokeThickness = 1, Stroke = white.WithAlpha(0.35f), StrokeShape = new RoundRectangle { CornerRadius = 16 },
            BackgroundColor = glass, Rotation = -6, VerticalOptions = LayoutOptions.Start,
            Content = new Label { Text = emoji, FontSize = 26, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        var kicker = new Border
        {
            BackgroundColor = glass, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Padding = new Thickness(9, 3), HorizontalOptions = LayoutOptions.Start,
            Content = new Label { Text = words.Kicker.ToUpperInvariant(), FontSize = 10, FontAttributes = FontAttributes.Bold, CharacterSpacing = 0.8, TextColor = white },
        };
        var chips = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, Direction = Microsoft.Maui.Layouts.FlexDirection.Row, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var p in people) chips.Children.Add(Chip(p, kind, Color.FromArgb(colors[1])));
        var title = new Label { Text = words.Title, FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = white, Margin = new Thickness(0, 0, 22, 0) };
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
        var text = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                kicker,
                title,
                new Label { Text = words.Message, FontSize = 13, TextColor = white.WithAlpha(0.95f), LineHeight = 1.15 },
                chips,
            },
        };
        var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 14 };
        row.Add(icon);
        row.Add(text, 1);

        // Soft glows behind, and a close button on top.
        var layers = new Grid();
        // Soft glows in two corners (gradients, so nothing is cut off at the edges).
        static BoxView Glow(Point centre, float alpha) => new()
        {
            InputTransparent = true, Color = Colors.Transparent,
            Background = new RadialGradientBrush([new GradientStop(Colors.White.WithAlpha(alpha), 0f), new GradientStop(Colors.White.WithAlpha(0f), 1f)], centre, 0.45),
        };
        layers.Add(Glow(new Point(0.96, 0.02), 0.3f));
        layers.Add(Glow(new Point(0.02, 1.0), 0.16f));
        // Confetti along the right-hand edge, clear of the words.
        var confetti = new AbsoluteLayout { InputTransparent = true };
        foreach (var (x, y, c) in new[] { (0.94, 0.3, "#FDE68A"), (0.985, 0.46, "#FFFFFF"), (0.955, 0.64, "#A7F3D0"), (0.99, 0.8, "#FDE68A"), (0.95, 0.95, "#FFFFFF") })
        {
            var dot = new Ellipse { Fill = Color.FromArgb(c).WithAlpha(0.85f) };
            AbsoluteLayout.SetLayoutBounds(dot, new Rect(x, y, 6, 6));
            AbsoluteLayout.SetLayoutFlags(dot, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.PositionProportional);
            confetti.Children.Add(dot);
        }
        layers.Add(confetti);
        row.Margin = new Thickness(16, 18, 16, 16); // the glows reach the edges; the words keep clear of them
        layers.Add(row);
        var banner = new Border
        {
            StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = 0,
            Background = new LinearGradientBrush(
                [new GradientStop(Color.FromArgb(colors[0]), 0f), new GradientStop(Color.FromArgb(colors[1]), 0.38f), new GradientStop(Color.FromArgb(colors[2]), 0.72f), new GradientStop(Color.FromArgb(colors[3]), 1f)],
                new Point(0, 0), new Point(1, 1)),
            Shadow = new Shadow { Brush = Color.FromArgb(colors[1]), Opacity = 0.35f, Radius = 14, Offset = new Point(0, 6) },
            Content = layers,
        };
        var close = new Label { Text = "✕", FontSize = 13, TextColor = white, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start, Padding = new Thickness(12, 12, 16, 12) };
        SemanticProperties.SetDescription(close, "Hide for today");
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { hide(); banner.IsVisible = false; };
        close.GestureRecognizers.Add(tap);
        layers.Add(close);
        return banner;
    }

    /// <summary>One person: initials, name (and "you"), and the years for an anniversary.</summary>
    private static Border Chip(CelebrationDto p, CelebrationKind kind, Color tint)
    {
        var initials = string.Concat(p.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        var row = new HorizontalStackLayout { Spacing = 6 };
        row.Children.Add(new Border
        {
            WidthRequest = 24, HeightRequest = 24, StrokeThickness = 0, StrokeShape = new Ellipse(), BackgroundColor = Colors.White,
            Content = new Label { Text = initials, FontSize = 10, FontAttributes = FontAttributes.Bold, TextColor = tint, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        });
        row.Children.Add(new Label { Text = p.Name + (p.IsMe ? " (you)" : ""), FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center });
        if (kind == CelebrationKind.WorkAnniversary)
            row.Children.Add(new Border
            {
                BackgroundColor = Color.FromArgb("#FDE68A"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 9 }, Padding = new Thickness(7, 1), VerticalOptions = LayoutOptions.Center,
                Content = new Label { Text = CelebrationText.Years(p.Years), FontSize = 10, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#312E81") },
            });
        return new Border
        {
            BackgroundColor = Colors.White.WithAlpha(0.18f), Stroke = Colors.White.WithAlpha(0.3f), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(3, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6), Content = row,
        };
    }

    private static string Join(string separator, params string?[] parts) => string.Join(separator, parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>Today's attendance in a line, and the way to the check-in button.</summary>
    private static Border TodayCard(MyDashboardDto d)
    {
        var day = d.TodayAttendance;
        var left = Kit.Stack(4, Kit.Small("Today's attendance"));
        if (day is null || (day.PunchCount == 0 && day.Status == AttendanceStatus.InProgress))
            left.Children.Add(Kit.Bold("You haven't checked in yet today.", 14));
        else if (day.PunchCount == 0 && day.Status is AttendanceStatus.WeeklyOff or AttendanceStatus.Holiday or AttendanceStatus.OnLeave)
        {
            left.Children.Add(Kit.Bold(day.Status switch
            {
                AttendanceStatus.WeeklyOff => "Today is your weekly off.",
                AttendanceStatus.Holiday => $"Today is a holiday{(day.HolidayName is { Length: > 0 } h ? $": {h}" : "")}.",
                _ => $"You're on leave today{(day.LeaveType is { Length: > 0 } t ? $" ({t})" : "")}."
            }, 14));
        }
        else
        {
            // An even number of punches: the last one was a check-out.
            if (day.FirstIn is { } fi)
                left.Children.Add(Kit.Bold($"In at {fi:HH:mm}" + (day.LastOut is { } lo && day.PunchCount % 2 == 0 ? $", out at {lo:HH:mm}" : ""), 14));
            left.Children.Add(Pill(day));
        }
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10 };
        grid.Add(left);
        var button = Kit.SmallButton("Check in / out ›", async (_, _) => await Go("//main/today"));
        button.VerticalOptions = LayoutOptions.Center;
        grid.Add(button, 1);
        return Kit.Card(grid, Color.FromArgb("#EEF2FF"), Color.FromArgb("#C7D2FE"));
    }

    // ---- tiles -----------------------------------------------------------------------------------

    private Grid Tiles(MyDashboardDto d)
    {
        // Everyday leave only: optional types (annual, Hajj, maternity…) are listed apart below.
        var counted = d.Balances.Where(b => !b.Unlimited && !b.Optional).ToList();
        var leave = TileFrame("dash_leave.png", Green, "Leave balance",
            counted.Count switch { 0 => "No leave types", <= 2 => string.Join(" + ", counted.Select(b => b.LeaveType)), _ => $"All {counted.Count} leave types" });
        var split = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star), new(GridLength.Star)], Margin = new Thickness(0, 6, 0, 0) };
        split.Add(Figure(D(counted.Sum(b => b.Available)), "Available", Green));
        split.Add(Figure(D(counted.Sum(b => b.Used)), "Used", Kit.Ink), 1);
        split.Add(Figure(D(counted.Sum(b => b.Entitled + b.Adjustments)), "Total", Kit.Ink), 2);
        ((VerticalStackLayout)leave.Content!).Children.Add(split);
        Tap(leave, () => Go("//main/leave"));

        var small = new List<Border> { AmountTile("dash_loan.png", Blue, "Salary loan", M(d.SalaryLoans), d.SalaryLoans > 0 ? "Outstanding" : "Nothing outstanding") };
        if (d.ProvidentFund is not null || d.ProvidentFundLoans > 0)
            small.Add(AmountTile("dash_bank.png", Purple, "PF loan", M(d.ProvidentFundLoans), d.ProvidentFundLoans > 0 ? "Outstanding" : "Nothing outstanding"));
        foreach (var loan in small) Tap(loan, () => Go("loans"));
        if (d.ProvidentFund is { } pf)
        {
            var fund = AmountTile("dash_safe.png", Orange, "Provident fund", M(pf.Balance), "Accumulated");
            Tap(fund, () => Go("providentfund"));
            small.Add(fund);
        }
        if (d.Salary is { } pay)
        {
            var salary = AmountTile("dash_salary.png", Teal, $"{d.Today:MMMM} salary", M(pay.Net), "Estimated net");
            Tap(salary, () => Go("payslips"));
            small.Add(salary);
        }

        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 12, RowSpacing = 12 };
        grid.AddRowDefinition(new RowDefinition(GridLength.Auto));
        grid.Add(leave);
        Grid.SetColumnSpan(leave, 2);
        for (var i = 0; i < small.Count; i++)
        {
            if (i % 2 == 0) grid.AddRowDefinition(new RowDefinition(GridLength.Auto));
            grid.Add(small[i], i % 2, 1 + i / 2);
            if (i == small.Count - 1 && i % 2 == 0) Grid.SetColumnSpan(small[i], 2); // an odd one out takes the whole row
        }
        return grid;
    }

    private static Border TileFrame(string icon, Color color, string title, string? subtitle = null)
    {
        var badge = new Border
        {
            BackgroundColor = color, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, WidthRequest = 34, HeightRequest = 34, VerticalOptions = LayoutOptions.Start,
            Content = new Image { Source = icon, WidthRequest = 19, HeightRequest = 19, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
        };
        var head = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 10 };
        head.Add(badge);
        var words = Kit.Stack(0, new Label { Text = title, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Kit.Body, LineBreakMode = LineBreakMode.TailTruncation });
        if (subtitle is not null) words.Children.Add(new Label { Text = subtitle, FontSize = 11.5, TextColor = Kit.Muted, LineBreakMode = LineBreakMode.TailTruncation });
        words.VerticalOptions = LayoutOptions.Center;
        head.Add(words, 1);
        return new Border
        {
            BackgroundColor = Colors.White, Stroke = color.WithAlpha(0.18f), StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = 14,
            Content = Kit.Stack(8, head)
        };
    }

    private static Border AmountTile(string icon, Color color, string title, string amount, string foot)
    {
        var tile = TileFrame(icon, color, title);
        var stack = (VerticalStackLayout)tile.Content!;
        stack.Children.Add(new Label { Text = amount, FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = color, LineBreakMode = LineBreakMode.TailTruncation });
        stack.Children.Add(Kit.Small(foot));
        return tile;
    }

    private static VerticalStackLayout Figure(string value, string label, Color color) =>
        Kit.Stack(0, new Label { Text = value, FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = color, HorizontalOptions = LayoutOptions.Center },
            new Label { Text = label, FontSize = 12, TextColor = Kit.Muted, HorizontalOptions = LayoutOptions.Center });

    private static void Tap(View view, Func<Task> onTap) =>
        view.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await onTap()) });

    // ---- details ---------------------------------------------------------------------------------

    /// <summary>A card with a heading and, on the right, a link.</summary>
    private static Border Section(string title, View body, string? link = null, Func<Task>? onLink = null, View? right = null)
    {
        var head = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        head.Add(new Label { Text = title, FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink, VerticalOptions = LayoutOptions.Center });
        if (right is not null) head.Add(right, 1);
        else if (link is not null && onLink is not null)
        {
            var l = new Label { Text = link, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Look.Brand, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(6, 4, 0, 4) };
            Tap(l, onLink);
            head.Add(l, 1);
        }
        return Kit.Card(Kit.Stack(12, head, body));
    }

    private static Color Hex(string? hex, Color fallback) => hex is not null && Color.TryParse(hex, out var c) ? c : fallback;

    private static Border LeaveCard(MyDashboardDto d)
    {
        var list = Kit.Stack(14);
        var firstOptional = d.Balances.FirstOrDefault(x => x.Optional);
        foreach (var b in d.Balances)
        {
            if (ReferenceEquals(b, firstOptional))
                list.Children.Add(new Label
                {
                    FormattedText = new FormattedString { Spans = {
                        new Span { Text = "OPTIONAL LEAVE", FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = Kit.Muted },
                        new Span { Text = "   not in the leave balance total", FontSize = 11, TextColor = Kit.Muted } } },
                    Margin = new Thickness(0, list.Children.Count > 0 ? 6 : 0, 0, -4)
                });
            var color = Hex(b.Color, Look.Brand);
            var code = new Border
            {
                BackgroundColor = color.WithAlpha(0.14f), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, WidthRequest = 38, HeightRequest = 38, VerticalOptions = LayoutOptions.Start,
                Content = new Label { Text = b.Code, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = color, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
            };
            var total = b.Entitled + b.Adjustments;
            var text = Kit.Stack(3, Kit.Bold(b.LeaveType, 14));
            if (b.Unlimited) text.Children.Add(Kit.Small($"No yearly limit · used {D(b.Used)}"));
            else
            {
                text.Children.Add(Kit.Small($"Available {D(b.Available)} · Used {D(b.Used)}" + (b.Pending > 0 ? $" · Waiting {D(b.Pending)}" : "") + $" · Total {D(total)}"));
                var pct = total <= 0 ? 0 : (int)Math.Clamp(Math.Round(100 * b.Available / total), 0, 100);
                var bar = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
                bar.Add(new ProgressBar { Progress = pct / 100.0, ProgressColor = color, VerticalOptions = LayoutOptions.Center });
                bar.Add(new Label { Text = $"{pct}%", FontSize = 12, TextColor = Kit.Muted, VerticalOptions = LayoutOptions.Center }, 1);
                text.Children.Add(bar);
            }
            var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 12 };
            row.Add(code);
            row.Add(text, 1);
            list.Children.Add(row);
        }
        if (d.Balances.Count == 0) list.Children.Add(Kit.Small("No leave types are set up yet."));
        return Section("Leave", list, "Apply ›", () => Go("//main/leave"));
    }

    private static Border AttendanceCard(MyDashboardDto d)
    {
        var mini = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star), new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 8 };
        mini.Add(Mini(d.Present.ToString(), "Present", Green, "#ECFDF5"));
        mini.Add(Mini(d.Absent.ToString(), "Absent", Red, "#FEF2F2"), 1);
        mini.Add(Mini(d.Late.ToString(), "Late", Amber, "#FFFBEB"), 2);
        mini.Add(Mini(D(d.OnLeave), "On leave", Purple, "#F5F3FF"), 3);

        var body = Kit.Stack(10, mini, Kit.Bold("Recent days", 14));
        foreach (var day in d.RecentDays)
        {
            var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
            row.Add(Kit.Stack(0, Kit.Text(day.Date.ToString("ddd d MMM"), 14),
                Kit.Small(day.FirstIn is { } fi ? $"{fi:HH:mm} – {(day.LastOut is { } lo ? lo.ToString("HH:mm") : "—")}" : "—")));
            var pill = Pill(day);
            row.Add(pill, 1);
            body.Children.Add(row);
            body.Children.Add(new BoxView { HeightRequest = 1, Color = Kit.Line });
        }
        if (d.RecentDays.Count == 0) body.Children.Add(Kit.Small("No attendance recorded yet."));
        var all = new Label { Text = "View full attendance ›", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Look.Brand, HorizontalOptions = LayoutOptions.End, Padding = new Thickness(0, 4) };
        Tap(all, () => Go("//main/attendance"));
        body.Children.Add(all);
        return Section("Attendance this month", body, right: Kit.Small(d.Today.ToString("MMMM yyyy")));
    }

    private static Border Mini(string value, string label, Color color, string back) => new()
    {
        BackgroundColor = Color.FromArgb(back), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = new Thickness(4, 10),
        Content = Kit.Stack(0, new Label { Text = value, FontSize = 19, FontAttributes = FontAttributes.Bold, TextColor = color, HorizontalOptions = LayoutOptions.Center },
            new Label { Text = label, FontSize = 11.5, TextColor = color, HorizontalOptions = LayoutOptions.Center })
    };

    /// <summary>A day's status as on the web: late in amber, leave with its type, a holiday with its name.</summary>
    private static Border Pill(AttendanceDayDto day)
    {
        var (label, fore, back) = Look.Status(day.Status, day.LateMinutes, day.PunchCount);
        label = day.Status switch
        {
            AttendanceStatus.OnLeave when day.LeaveType is { Length: > 0 } t => t,
            AttendanceStatus.Holiday when day.HolidayName is { Length: > 0 } h => h,
            _ => label
        };
        return Kit.Chip(label, fore, back);
    }

    // ---- leave calendar --------------------------------------------------------------------------

    private static readonly Dictionary<CalendarMarkKind, (Color Fore, Color Back, string Name)> Marks = new()
    {
        [CalendarMarkKind.Leave] = (Color.FromArgb("#166534"), Color.FromArgb("#DCFCE7"), "Leave"),
        [CalendarMarkKind.PendingLeave] = (Color.FromArgb("#854D0E"), Color.FromArgb("#FEF9C3"), "Waiting for approval"),
        [CalendarMarkKind.Absent] = (Color.FromArgb("#B91C1C"), Color.FromArgb("#FEE2E2"), "Absent"),
        [CalendarMarkKind.Holiday] = (Color.FromArgb("#7E22CE"), Color.FromArgb("#F3E8FF"), "Holiday"),
        [CalendarMarkKind.WeeklyOff] = (Kit.Faint, Colors.Transparent, "Weekly off"),
    };

    private Border CalendarCard(MyDashboardDto d)
    {
        var first = d.CalendarMonth;
        var marks = d.Calendar.ToDictionary(c => c.Date);
        var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        for (var c = 0; c < 7; c++) grid.AddColumnDefinition(new ColumnDefinition(GridLength.Star));
        grid.AddRowDefinition(new RowDefinition(GridLength.Auto));
        string[] names = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        for (var c = 0; c < 7; c++)
            grid.Add(new Label { Text = names[c], FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = Kit.Faint, HorizontalOptions = LayoutOptions.Center }, c, 0);

        var lead = ((int)first.DayOfWeek + 6) % 7; // Monday first, like the web
        var days = DateTime.DaysInMonth(first.Year, first.Month);
        for (var day = 1; day <= days; day++)
        {
            var cell = lead + day - 1;
            var (col, row) = (cell % 7, 1 + cell / 7);
            if (row >= grid.RowDefinitions.Count) grid.AddRowDefinition(new RowDefinition(GridLength.Auto));
            var date = new DateOnly(first.Year, first.Month, day);
            var marked = marks.TryGetValue(date, out var mark);
            var (fore, back, _) = marked ? Marks[mark!.Mark] : (Kit.Body, Colors.Transparent, "");
            var isToday = date == d.Today;
            var box = new Border
            {
                BackgroundColor = back, StrokeShape = new RoundRectangle { CornerRadius = 8 }, HeightRequest = 36,
                Stroke = isToday ? Look.Brand : Colors.Transparent, StrokeThickness = isToday ? 1.5 : 0,
                Content = new Label { Text = day.ToString(), FontSize = 13, TextColor = fore, FontAttributes = isToday || (marked && mark!.Mark != CalendarMarkKind.WeeklyOff) ? FontAttributes.Bold : FontAttributes.None,
                    HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
            };
            if (marked && mark!.Mark != CalendarMarkKind.WeeklyOff)
            {
                var title = mark.Title;
                Tap(box, () => DisplayAlertAsync(date.ToString("dddd, d MMMM"), title, "OK"));
            }
            grid.Add(box, col, row);
        }

        var legend = Kit.Chips(
            Kit.Chip("Leave", Marks[CalendarMarkKind.Leave].Fore, Marks[CalendarMarkKind.Leave].Back),
            Kit.Chip("Waiting for approval", Marks[CalendarMarkKind.PendingLeave].Fore, Marks[CalendarMarkKind.PendingLeave].Back),
            Kit.Chip("Absent", Marks[CalendarMarkKind.Absent].Fore, Marks[CalendarMarkKind.Absent].Back),
            Kit.Chip("Holiday", Marks[CalendarMarkKind.Holiday].Fore, Marks[CalendarMarkKind.Holiday].Back));

        var nav = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        nav.Children.Add(MonthButton("‹", first.AddMonths(-1), d.Today));
        nav.Children.Add(new Label { Text = first.ToString("MMM yyyy"), FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Kit.Ink, VerticalOptions = LayoutOptions.Center, WidthRequest = 72, HorizontalTextAlignment = TextAlignment.Center });
        nav.Children.Add(MonthButton("›", first.AddMonths(1), d.Today));
        return Section("Leave calendar", Kit.Stack(12, grid, legend, Kit.Small("Tap a coloured day to see what it is.", Kit.Faint)), right: nav);
    }

    private Button MonthButton(string text, DateOnly month, DateOnly today)
    {
        var b = new Button
        {
            Text = text, FontSize = 18, FontAttributes = FontAttributes.Bold, Padding = 0, WidthRequest = 34, HeightRequest = 34, CornerRadius = 10,
            BackgroundColor = Color.FromArgb("#EEF2FF"), TextColor = Look.Brand
        };
        b.Clicked += async (_, _) =>
        {
            var path = month.Year == today.Year && month.Month == today.Month ? Path : $"{Path}?month={month:yyyy-MM}";
            await ShowAsync<MyDashboardDto>(_api, path, d => _calendar.Content = CalendarCard(d));
        };
        return b;
    }

    // ---- leave requests, provident fund, salary --------------------------------------------------

    private static Border RecentLeaveCard(MyDashboardDto d)
    {
        var body = Kit.Stack(10);
        foreach (var r in d.RecentLeave)
        {
            var (label, fore, back) = Look.Request(r.Status);
            var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
            var dates = r.FromDate == r.ToDate ? r.FromDate.ToString("d MMM yyyy") : $"{r.FromDate:d MMM} – {r.ToDate:d MMM yyyy}";
            row.Add(Kit.Stack(0, Kit.Bold(r.LeaveType, 14), Kit.Small($"{dates} · {Look.Days(r.Days)}")));
            row.Add(Kit.Chip(label, fore, back), 1);
            body.Children.Add(row);
        }
        if (d.RecentLeave.Count == 0) body.Children.Add(Kit.Small("No leave requests yet."));
        return Section("Recent leave requests", body, "View all ›", () => Go("//main/leave"));
    }

    private Border ProvidentFundCard(ProvidentFundSummaryDto pf, decimal loans)
    {
        var rows = Kit.Stack(8, Hero(M(pf.Balance), "Total provident fund balance", Color.FromArgb("#047857"), Color.FromArgb("#ECFDF5")),
            Row("Your contributions", M(pf.Employee)),
            Row("Company contributions", M(pf.Employer)));
        if (pf.Profit != 0) rows.Children.Add(Row("Profit", M(pf.Profit)));
        if (pf.Withdrawals != 0) rows.Children.Add(Row("Withdrawals", $"− {M(pf.Withdrawals)}"));
        if (pf.LoansNet != 0) rows.Children.Add(Row("Loans taken (less repaid)", $"− {M(pf.LoansNet)}"));
        rows.Children.Add(Row("PF loan outstanding", M(loans)));
        return Section("Provident fund", rows, "Statement ›", () => Go("providentfund"));
    }

    private Border SalaryCard(MyDashboardDto d)
    {
        var body = Kit.Stack(8);
        if (d.Salary is { } pay)
        {
            var hero = Hero(M(pay.Net), "Estimated take-home", Color.FromArgb("#3730A3"), Color.FromArgb("#EEF2FF"));
            ((VerticalStackLayout)hero.Content!).Children.Add(Kit.Chip(pay.OnHold ? "Salary on hold" : "Upcoming payroll", Color.FromArgb("#4338CA"), Colors.White));
            body.Children.Add(hero);
            foreach (var l in pay.Lines.Where(l => l.Kind == ComponentKind.Earning)) body.Children.Add(Row(l.Name, M(l.Amount)));
            body.Children.Add(new BoxView { HeightRequest = 1, Color = Kit.Line });
            body.Children.Add(Row("Gross salary", M(pay.Gross), bold: true));
            foreach (var l in pay.Lines.Where(l => l.Kind == ComponentKind.Deduction)) body.Children.Add(Row(l.Name, $"− {M(l.Amount)}"));
            var net = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(12, 10) };
            net.Add(new Label { Text = "Estimated net payable", FontAttributes = FontAttributes.Bold, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center });
            net.Add(new Label { Text = M(pay.Net), FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Colors.White }, 1);
            body.Children.Add(new Border { BackgroundColor = Look.Brand, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Content = net, Margin = new Thickness(0, 4, 0, 0) });
            body.Children.Add(Kit.Small("A full month at your current salary, with your loan instalments. Leave without pay, absences, late penalties and one-off amounts can change the final figure on your payslip.", Kit.Faint));
        }
        else body.Children.Add(Kit.Small($"{d.SalaryNote} Your payslips are under My payslips."));
        return Section($"{d.Today:MMMM} salary", body, "My payslips ›", () => Go("payslips"));
    }

    private static Border Hero(string amount, string caption, Color fore, Color back) => new()
    {
        BackgroundColor = back, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = 14, Margin = new Thickness(0, 0, 0, 4),
        Content = Kit.Stack(2, new Label { Text = amount, FontSize = 22, FontAttributes = FontAttributes.Bold, TextColor = fore }, Kit.Small(caption, Kit.Body))
    };

    private static Grid Row(string label, string value, bool bold = false)
    {
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10 };
        g.Add(new Label { Text = label, FontSize = 14, TextColor = bold ? Kit.Ink : Kit.Body, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None });
        g.Add(new Label { Text = value, FontSize = 14, TextColor = Kit.Ink, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.End }, 1);
        return g;
    }
}
