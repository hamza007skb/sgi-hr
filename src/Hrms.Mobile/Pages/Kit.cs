using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Microsoft.Maui.Controls.Shapes;

namespace Hrms.Mobile.Pages;

/// <summary>
/// Building blocks for the performance screens, which are laid out in code because what they show
/// depends on the appraisal: how many lines, which parts the viewer may edit. Same look as the
/// XAML screens (white cards on #F5F7FB, slate text).
/// </summary>
public static class Kit
{
    public static readonly Color Ink = Color.FromArgb("#0F172A"), Body = Color.FromArgb("#334155"), Muted = Color.FromArgb("#64748B"),
        Faint = Color.FromArgb("#94A3B8"), Page = Color.FromArgb("#F5F7FB"), Line = Color.FromArgb("#E2E8F0");

    public static Border Card(View content, Color? background = null, Color? stroke = null) => new()
    {
        BackgroundColor = background ?? Colors.White, Stroke = stroke ?? Colors.Transparent, StrokeThickness = stroke is null ? 0 : 1,
        StrokeShape = new RoundRectangle { CornerRadius = 14 }, Padding = 16, Content = content
    };

    public static VerticalStackLayout Stack(double spacing = 8, params View[] children)
    {
        var s = new VerticalStackLayout { Spacing = spacing };
        foreach (var c in children) s.Children.Add(c);
        return s;
    }

    /// <summary>The page's outer margin.</summary>
    public static T Pad<T>(T layout, double padding = 16) where T : Layout
    {
        layout.Padding = padding;
        return layout;
    }

    public static Label Heading(string text) => new() { Text = text, FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Ink, Margin = new Thickness(0, 6, 0, 0) };
    public static Label Bold(string text, double size = 15) => new() { Text = text, FontSize = size, FontAttributes = FontAttributes.Bold, TextColor = Ink };
    public static Label Text(string? text, double size = 14, Color? color = null) => new() { Text = text, FontSize = size, TextColor = color ?? Body };
    public static Label Small(string? text, Color? color = null) => new() { Text = text, FontSize = 12, TextColor = color ?? Muted };
    public static Label FieldLabel(string text) => new() { Text = text, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Body, Margin = new Thickness(0, 4, 0, 0) };

    public static Border Chip(string text, Color fore, Color back) => new()
    {
        BackgroundColor = back, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Padding = new Thickness(9, 3),
        HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center,
        Content = new Label { Text = text, FontSize = 11.5, FontAttributes = FontAttributes.Bold, TextColor = fore }
    };

    public static FlexLayout Chips(params View[] chips)
    {
        var f = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var c in chips) { c.Margin = new Thickness(0, 0, 6, 6); f.Children.Add(c); }
        return f;
    }

    /// <summary>A spinner that runs while the page is loading or saving.</summary>
    public static ActivityIndicator Spinner(AppPage page)
    {
        var spin = new ActivityIndicator { Color = Look.Brand, HeightRequest = 32 };
        spin.SetBinding(ActivityIndicator.IsRunningProperty, new Binding(nameof(AppPage.Loading), source: page));
        spin.SetBinding(VisualElement.IsVisibleProperty, new Binding(nameof(AppPage.Loading), source: page));
        return spin;
    }

    public static ProgressBar Progress(int percent) => new() { Progress = Math.Clamp(percent, 0, 100) / 100.0, ProgressColor = Look.Brand, HeightRequest = 6 };

    public static Button Primary(string text, EventHandler onClick) => Make(text, onClick, Look.Brand, Colors.White);
    public static Button Secondary(string text, EventHandler onClick) => Make(text, onClick, Colors.White, Look.Brand, Color.FromArgb("#C7D2FE"));
    public static Button Danger(string text, EventHandler onClick) => Make(text, onClick, Color.FromArgb("#FEE2E2"), Color.FromArgb("#991B1B"));
    public static Button Positive(string text, EventHandler onClick) => Make(text, onClick, Color.FromArgb("#16A34A"), Colors.White);

    private static Button Make(string text, EventHandler onClick, Color back, Color fore, Color? border = null)
    {
        var b = new Button { Text = text, BackgroundColor = back, TextColor = fore, CornerRadius = 12, HeightRequest = 46, FontAttributes = FontAttributes.Bold };
        if (border is not null) (b.BorderColor, b.BorderWidth) = (border, 1);
        b.Clicked += onClick;
        return b;
    }

    public static Button SmallButton(string text, EventHandler onClick, bool danger = false)
    {
        var b = new Button
        {
            Text = text, FontSize = 12, Padding = new Thickness(12, 0), HeightRequest = 34, CornerRadius = 10,
            BackgroundColor = danger ? Color.FromArgb("#FEE2E2") : Color.FromArgb("#EEF2FF"), TextColor = danger ? Color.FromArgb("#991B1B") : Look.Brand
        };
        b.Clicked += onClick;
        return b;
    }

    public static Editor Editor(string placeholder, string? text, int max = 2000) =>
        new() { Placeholder = placeholder, Text = text, MaxLength = max, AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = 60, BackgroundColor = Colors.White };

    public static Entry Number(string placeholder, decimal? value) =>
        new() { Placeholder = placeholder, Keyboard = Keyboard.Numeric, Text = value?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) };

    /// <summary>Reads a number typed with either decimal separator; blank is null.</summary>
    public static decimal? ParseNumber(string? text) =>
        decimal.TryParse((text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    public static string Value(decimal? v, KpiUnit? unit) => v is not { } x ? "—" : unit switch
    {
        KpiUnit.Percent => $"{x:#,##0.##}%",
        KpiUnit.Days => $"{x:#,##0.##} day{(x == 1 ? "" : "s")}",
        KpiUnit.Hours => $"{x:#,##0.##} h",
        KpiUnit.Score => $"{x:0.##} / 5",
        _ => x.ToString("#,##0.##")
    };

    public static (Color Fore, Color Back) GoalStatusColors(GoalStatus s) => s switch
    {
        GoalStatus.Proposed => (Color.FromArgb("#92400E"), Color.FromArgb("#FEF3C7")),
        GoalStatus.Active => (Color.FromArgb("#3730A3"), Color.FromArgb("#E0E7FF")),
        GoalStatus.Completed => (Color.FromArgb("#166534"), Color.FromArgb("#DCFCE7")),
        _ => (Color.FromArgb("#64748B"), Color.FromArgb("#F1F5F9"))
    };

    public static (Color Fore, Color Back) HealthColors(GoalHealth h) => h switch
    {
        GoalHealth.OnTrack => (Color.FromArgb("#166534"), Color.FromArgb("#DCFCE7")),
        GoalHealth.AtRisk => (Color.FromArgb("#92400E"), Color.FromArgb("#FEF3C7")),
        _ => (Color.FromArgb("#991B1B"), Color.FromArgb("#FEE2E2"))
    };

    public static (Color Fore, Color Back) StageColors(AppraisalStage s) => s switch
    {
        AppraisalStage.GoalSetting => (Color.FromArgb("#475569"), Color.FromArgb("#F1F5F9")),
        AppraisalStage.SelfReview => (Color.FromArgb("#075985"), Color.FromArgb("#E0F2FE")),
        AppraisalStage.ManagerReview or AppraisalStage.SecondReview => (Color.FromArgb("#92400E"), Color.FromArgb("#FEF3C7")),
        AppraisalStage.HrReview => (Color.FromArgb("#3730A3"), Color.FromArgb("#E0E7FF")),
        _ => (Color.FromArgb("#166534"), Color.FromArgb("#DCFCE7"))
    };

    public static string Health(GoalHealth h) => h switch { GoalHealth.OnTrack => "On track", GoalHealth.AtRisk => "At risk", _ => "Behind" };

    /// <summary>A rating shown as a coloured pill: "4 · Exceeds expectations".</summary>
    public static View Rating(int? value, IReadOnlyList<RatingLevelDto> scale)
    {
        if (value is not { } v) return Small("Not rated", Faint);
        var level = scale.FirstOrDefault(l => l.Value == v);
        var color = Color.FromArgb(level?.Color ?? "#64748B");
        return Chip($"{v} · {level?.Name ?? v.ToString()}", color, color.WithAlpha(0.12f));
    }

    public static string RatingName(int? value, IReadOnlyList<RatingLevelDto> scale) =>
        value is { } v ? $"{v} · {scale.FirstOrDefault(l => l.Value == v)?.Name ?? ""}" : "";

    /// <summary>
    /// A goal: title, status, weight, target against actual, a progress bar and the due date, with
    /// the actions the viewer may take.
    /// </summary>
    public static Border GoalCard(GoalDto g, Func<GoalDto, Task>? onUpdate, Func<GoalDto, Task>? onEdit, Func<GoalDto, Task>? onRemove)
    {
        var (sf, sb) = GoalStatusColors(g.Status);
        var chips = new List<View> { Chip(g.Status.ToString(), sf, sb) };
        if (g.Status == GoalStatus.Active) { var (hf, hb) = HealthColors(g.Health); chips.Add(Chip(Health(g.Health), hf, hb)); }
        chips.Add(Chip($"{g.Weight:0.##}% weight", Body, Color.FromArgb("#F1F5F9")));
        var stack = Stack(6, Bold(g.Title), Chips([.. chips]));
        if (g.Description is { Length: > 0 }) stack.Children.Add(Small(g.Description));
        stack.Children.Add(Text(g.Measure == GoalMeasure.Target
            ? $"Target {Value(g.Target, g.Unit)} ({(g.Direction == KpiDirection.HigherIsBetter ? "higher" : "lower")} is better) · actual {Value(g.Actual, g.Unit)}"
              + (g.Achievement is { } a ? $" · {a:0.#}%" : "")
            : $"Milestones · {g.Progress}% done", 13));
        stack.Children.Add(Progress(g.ProgressPercent));
        var meta = $"Due {g.DueDate:d MMM yyyy}" + (g.Supports is null ? "" : $" · supports {g.Supports}");
        stack.Children.Add(Small(meta, Faint));
        var actions = new HorizontalStackLayout { Spacing = 8 };
        if (onUpdate is not null && g.CanCheckIn) actions.Children.Add(SmallButton("Update progress", async (_, _) => await onUpdate(g)));
        if (onEdit is not null && g.CanEdit) actions.Children.Add(SmallButton("Edit", async (_, _) => await onEdit(g)));
        if (onRemove is not null && g.CanRemove) actions.Children.Add(SmallButton(g.Status == GoalStatus.Proposed ? "Remove" : "Cancel goal", async (_, _) => await onRemove(g), danger: true));
        if (actions.Children.Count > 0) stack.Children.Add(actions);
        return Card(stack);
    }

    public static Border FeedbackCard(FeedbackDto f) => Card(Stack(4,
        Small($"{(f.Kind == FeedbackKind.Praise ? "Praise" : f.Kind == FeedbackKind.Suggestion ? "Suggestion" : "Private note")} from {f.From} · {f.AtUtc.ToLocalTime():d MMM yyyy}"),
        Text(f.Text)));

    /// <summary>An appraisal in a list: cycle, period, stage or final rating; tapping opens it.</summary>
    public static Border AppraisalRow(AppraisalSummaryDto a, bool showName, Func<Task> onTap)
    {
        var (fore, back) = StageColors(a.Stage);
        var right = a.FinalRating is { } r && a.FinalRatingColor is { } c
            ? Chip($"{r} · {a.FinalRatingName}", Color.FromArgb(c), Color.FromArgb(c).WithAlpha(0.12f))
            : Chip(a.StageLabel, fore, back);
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        grid.Add(Stack(2, Bold(showName ? a.EmployeeName : a.Cycle), Small(showName ? $"{a.Cycle} · {a.StageLabel}" + (a.DueNote is null ? "" : $" · {a.DueNote}")
            : $"{a.PeriodStart:d MMM yyyy} – {a.PeriodEnd:d MMM yyyy}" + (a.DueNote is null ? "" : $" · {a.DueNote}"))));
        grid.Add(right, 1);
        var card = Card(grid);
        card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await onTap()) });
        return card;
    }

    /// <summary>Records progress on a goal through a few quick prompts: the actual (or % done), the status, a comment.</summary>
    public static async Task<CheckInRequest?> AskCheckInAsync(Page page, GoalDto g)
    {
        decimal? actual = null;
        int? progress = null;
        if (g.Measure == GoalMeasure.Target)
        {
            var text = await page.DisplayPromptAsync("Update progress", $"{g.Title}\nActual so far ({g.Unit.ToString().ToLowerInvariant()}), target {Value(g.Target, g.Unit)}:",
                "Next", "Cancel", keyboard: Keyboard.Numeric, initialValue: g.Actual?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "");
            if (text is null) return null;
            if ((actual = ParseNumber(text)) is null) { await page.DisplayAlertAsync("Update progress", "Enter a number.", "OK"); return null; }
        }
        else
        {
            var text = await page.DisplayPromptAsync("Update progress", $"{g.Title}\nHow far through is it (0–100%)?", "Next", "Cancel", keyboard: Keyboard.Numeric, initialValue: g.Progress.ToString());
            if (text is null) return null;
            if (!int.TryParse(text.Trim().TrimEnd('%'), out var p) || p is < 0 or > 100) { await page.DisplayAlertAsync("Update progress", "Enter a percentage from 0 to 100.", "OK"); return null; }
            progress = p;
        }
        var health = await page.DisplayActionSheetAsync("How is it going?", "Cancel", null, "On track", "At risk", "Behind");
        if (health is null or "Cancel") return null;
        var comment = await page.DisplayPromptAsync("Update progress", "Anything to add? (optional)", "Save", "Cancel", maxLength: 1000);
        if (comment is null) return null;
        return new CheckInRequest(actual, progress, health == "On track" ? GoalHealth.OnTrack : health == "At risk" ? GoalHealth.AtRisk : GoalHealth.Behind, comment);
    }
}

/// <summary>Five buttons for a 1–5 rating; the one the KPI result suggests carries a dot.</summary>
public sealed class RatingRow : VerticalStackLayout
{
    private readonly List<Button> _buttons = [];
    private readonly Label _name = new() { FontSize = 12, TextColor = Kit.Muted };
    private readonly IReadOnlyList<RatingLevelDto> _scale;
    public int? Value { get; private set; }
    public event EventHandler? Changed;

    public RatingRow(IReadOnlyList<RatingLevelDto> scale, int? value, int? suggested)
    {
        _scale = scale;
        Spacing = 4;
        var row = new HorizontalStackLayout { Spacing = 6 };
        for (var v = 1; v <= 5; v++)
        {
            var rating = v;
            var b = new Button { Text = suggested == v ? $"{v}•" : v.ToString(), WidthRequest = 48, HeightRequest = 42, CornerRadius = 10, FontAttributes = FontAttributes.Bold, Padding = 0 };
            b.Clicked += (_, _) => Set(rating);
            _buttons.Add(b);
            row.Children.Add(b);
        }
        Children.Add(row);
        Children.Add(_name);
        Paint(value);
    }

    private void Set(int value)
    {
        Paint(value);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Paint(int? value)
    {
        Value = value;
        for (var i = 0; i < _buttons.Count; i++)
        {
            var on = value == i + 1;
            _buttons[i].BackgroundColor = on ? Look.Brand : Colors.White;
            _buttons[i].TextColor = on ? Colors.White : Look.Brand;
            _buttons[i].BorderColor = Look.Brand;
            _buttons[i].BorderWidth = 1;
        }
        _name.Text = value is { } v ? _scale.FirstOrDefault(l => l.Value == v)?.Name : "";
    }
}
