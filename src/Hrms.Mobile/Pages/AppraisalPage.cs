using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>
/// One appraisal, as the person opening it may see and act on it: goal setting, the self-review,
/// the manager's review, the second-level sign-off, and the employee's acknowledgement of the
/// result. The server decides what's visible and editable (the Can… flags); this screen lays it out.
/// </summary>
[QueryProperty(nameof(AppraisalId), "id")]
public class AppraisalPage : AppPage
{
    private readonly ApiClient _api;
    public string? AppraisalId { get; set; }

    private AppraisalDto? _a;
    private readonly VerticalStackLayout _body = new() { Spacing = 12 };
    private readonly List<(AppraisalItemDto Item, RatingRow Rating, Editor Comment, Entry? Actual)> _lines = [];
    private Editor? _achievements, _challenges, _training, _strengths, _improvements, _development, _comment, _response, _secondComment;
    private Picker? _potential, _probation;
    private Entry? _increment;
    private Switch? _promotion, _plan;
    private readonly Label _live = new() { FontSize = 13, TextColor = Kit.Body, HorizontalOptions = LayoutOptions.Center };

    public AppraisalPage(ApiClient api)
    {
        _api = api;
        Title = "Appraisal";
        BackgroundColor = Kit.Page;
        Content = new ScrollView { Content = Kit.Pad(Kit.Stack(12, _body, Kit.Spinner(this))) };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        // Back from a goal form: goals may have changed. Mid-review: keep what's been typed.
        if (_a is not null && (_a.CanEditSelf || _a.CanEditManager)) return;
        await LoadAsync();
    }

    private Task LoadAsync() => int.TryParse(AppraisalId, out var id)
        ? RunAsync(async () => Render(await _api.GetAsync<AppraisalDto>($"performance/appraisals/{id}")))
        : Task.CompletedTask;

    // ---- layout ---------------------------------------------------------------------------------

    private void Render(AppraisalDto a)
    {
        _a = a;
        Title = a.IsSelf ? a.Cycle : a.EmployeeName;
        _body.Children.Clear();
        _lines.Clear();

        var (sf, sb) = Kit.StageColors(a.Stage);
        _body.Children.Add(Kit.Card(Kit.Stack(4,
            Kit.Bold(a.EmployeeName, 17),
            Kit.Small(string.Join(" · ", new[] { a.Designation, a.Department }.Where(x => !string.IsNullOrEmpty(x)))),
            Kit.Text($"{a.Cycle} · {a.PeriodStart:d MMM yyyy} – {a.PeriodEnd:d MMM yyyy}", 13),
            Kit.Small($"{a.Form} form: {a.GoalsWeight}% goals, {100 - a.GoalsWeight}% competencies"),
            Kit.Small($"Reviewer: {a.Reviewer ?? "HR"}" + (a.SecondReviewer is null ? "" : $", then {a.SecondReviewer}")),
            Kit.Chips(Kit.Chip(a.StageLabel, sf, sb)),
            a.DueNote is null ? Kit.Small("") : Kit.Small(a.DueNote, Color.FromArgb("#B45309")))));
        if (a.ReturnNote is not null)
            _body.Children.Add(Kit.Card(Kit.Text($"Sent back: {a.ReturnNote}", 13, Color.FromArgb("#92400E")), Color.FromArgb("#FFFBEB"), Color.FromArgb("#FDE68A")));

        if (a.Stage == AppraisalStage.GoalSetting) RenderGoalSetting(a);
        if (a.Items.Count > 0)
        {
            RenderLines(a, "Goals and KPIs", a.Items.Where(i => !i.IsCompetency).ToList(), a.GoalsWeight);
            RenderLines(a, "Competencies", a.Items.Where(i => i.IsCompetency).ToList(), 100 - a.GoalsWeight);
        }
        RenderSelfText(a);
        RenderManagerText(a);
        RenderScores(a);
        RenderActions(a);
        UpdateLive();
    }

    private void RenderGoalSetting(AppraisalDto a)
    {
        var total = a.Goals.Where(g => g.Status != GoalStatus.Cancelled).Sum(g => g.Weight);
        _body.Children.Add(Kit.Heading("Goals for this period"));
        _body.Children.Add(Kit.Small(a.IsSelf
            ? $"Propose your goals, with weights adding up to 100% (now {total:0.##}%). Your manager agrees them, then the review starts."
            : $"Agree the goals (weights add up to {total:0.##}% of 100%), then start the review."));
        foreach (var g in a.Goals)
            _body.Children.Add(Kit.GoalCard(g, null, a.IsSelf || a.CanManageGoals ? g2 => Shell.Current.GoToAsync($"goaledit?id={g2.Id}") : null, null));
        if (a.Goals.Count == 0) _body.Children.Add(Kit.Small("No goals for this period yet."));
        var proposed = a.Goals.Count(g => g.Status == GoalStatus.Proposed);
        if (a.IsSelf)
        {
            _body.Children.Add(Kit.Secondary("Propose a goal", async (_, _) => await Shell.Current.GoToAsync($"goaledit?cycleId={CycleOf(a)}")));
            if (proposed > 0) _body.Children.Add(Kit.Primary($"Send {proposed} goal(s) to my manager", async (_, _) => await PostAsync("performance/goals/submit", null, "Goals sent")));
        }
        if (a.CanManageGoals)
        {
            _body.Children.Add(Kit.Secondary("Add a goal", async (_, _) => await Shell.Current.GoToAsync($"goaledit?employeeId={a.EmployeeId}&cycleId={CycleOf(a)}")));
            if (proposed > 0) _body.Children.Add(Kit.Positive($"Agree {proposed} proposed goal(s)", async (_, _) => await PostAsync($"performance/team/{a.EmployeeId}/agree-goals", null, "Goals agreed")));
        }
        if (a.CanStartReview)
            _body.Children.Add(Kit.Primary("Start the review", async (_, _) =>
            {
                if (!await DisplayAlertAsync("Start the review", $"Lock in these goals and open the {(a.HasSelfReview ? "self-review" : "review")}?", "Start", "Not yet")) return;
                await SendAsync($"performance/appraisals/{a.Id}/start", null, "The review is open.");
            }));
    }

    /// <summary>The cycle these goals are for.</summary>
    private static int CycleOf(AppraisalDto a) => a.CycleId;

    private void RenderLines(AppraisalDto a, string heading, List<AppraisalItemDto> items, int share)
    {
        if (items.Count == 0) return;
        _body.Children.Add(Kit.Heading($"{heading} · {share}% of the score"));
        var editing = a.CanEditSelf || a.CanEditManager;
        foreach (var i in items)
        {
            var stack = Kit.Stack(6, Kit.Bold(i.Title), Kit.Small(i.IsCompetency ? $"Weight {i.Weight:0.##}" : $"Weight {i.Weight:0.##}%"));
            if (i.Description is { Length: > 0 } d)
                stack.Children.Add(Kit.Small(i.IsCompetency ? string.Join("\n", d.Split('\n').Select(l => "• " + l)) : d));
            Entry? actual = null;
            if (i.Measure == GoalMeasure.Target)
            {
                stack.Children.Add(Kit.Text($"Target {Kit.Value(i.Target, i.Unit)} ({(i.Direction == KpiDirection.LowerIsBetter ? "lower" : "higher")} is better)", 13));
                if (editing)
                {
                    actual = Kit.Number("Actual result", i.Actual);
                    stack.Children.Add(Kit.FieldLabel("Actual"));
                    stack.Children.Add(actual);
                }
                else stack.Children.Add(Kit.Text($"Actual {Kit.Value(i.Actual, i.Unit)}", 13));
                if (i.Achievement is { } ach)
                    stack.Children.Add(Kit.Small($"{ach:0.#}% achieved → suggests {Kit.RatingName(i.SuggestedRating, a.Scale)}", Color.FromArgb("#B45309")));
            }
            if (i.SelfRating is not null && !a.CanEditSelf)
            {
                stack.Children.Add(Kit.Small(a.IsSelf ? "Your rating" : "Employee's rating"));
                stack.Children.Add(Kit.Rating(i.SelfRating, a.Scale));
                if (i.SelfComment is not null) stack.Children.Add(Kit.Text(i.SelfComment, 13));
            }
            if (i.ManagerRating is not null && !a.CanEditManager)
            {
                stack.Children.Add(Kit.Small("Manager's rating"));
                stack.Children.Add(Kit.Rating(i.ManagerRating, a.Scale));
                if (i.ManagerComment is not null) stack.Children.Add(Kit.Text(i.ManagerComment, 13));
            }
            if (editing)
            {
                var rating = new RatingRow(a.Scale, a.CanEditSelf ? i.SelfRating : i.ManagerRating, i.SuggestedRating);
                rating.Changed += (_, _) => UpdateLive();
                var comment = Kit.Editor(a.CanEditSelf ? "Evidence: what you did and the result" : "Why this rating", a.CanEditSelf ? i.SelfComment : i.ManagerComment);
                stack.Children.Add(Kit.FieldLabel(a.CanEditSelf ? "Your rating" : "Your rating as manager"));
                stack.Children.Add(rating);
                stack.Children.Add(comment);
                _lines.Add((i, rating, comment, actual));
            }
            _body.Children.Add(Kit.Card(stack));
        }
    }

    private void RenderSelfText(AppraisalDto a)
    {
        if (a.CanEditSelf)
        {
            _achievements = Kit.Editor("What you achieved this period", a.Achievements, 4000);
            _challenges = Kit.Editor("What got in the way", a.Challenges, 4000);
            _training = Kit.Editor("Training or support you'd like", a.TrainingNeeds);
            _body.Children.Add(Kit.Heading("Your review of the period"));
            _body.Children.Add(Kit.Card(Kit.Stack(6, Kit.FieldLabel("Main achievements (required)"), _achievements,
                Kit.FieldLabel("Challenges"), _challenges, Kit.FieldLabel("Training wanted"), _training)));
            return;
        }
        if ((a.Achievements ?? a.Challenges ?? a.TrainingNeeds) is null) return;
        var s = Kit.Stack(6);
        AddText(s, "Achievements", a.Achievements);
        AddText(s, "Challenges", a.Challenges);
        AddText(s, "Training wanted", a.TrainingNeeds);
        _body.Children.Add(Kit.Heading(a.IsSelf ? "Your self-review" : "Employee's self-review"));
        _body.Children.Add(Kit.Card(s));
    }

    private void RenderManagerText(AppraisalDto a)
    {
        if (a.CanEditManager)
        {
            _strengths = Kit.Editor("What they do well", a.Strengths, 4000);
            _improvements = Kit.Editor("Where they should improve", a.Improvements, 4000);
            _development = Kit.Editor("Training, projects or coaching agreed", a.DevelopmentPlan, 4000);
            _comment = Kit.Editor("Your overall view of the year", a.ManagerComment, 4000);
            _potential = new Picker { Title = "Choose", ItemsSource = new[] { "High: ready for a bigger role", "Medium: can grow in the role", "Low: best in the current role" } };
            _potential.SelectedIndex = a.Potential switch { Potential.High => 0, Potential.Medium => 1, Potential.Low => 2, _ => -1 };
            _increment = Kit.Number("From the rating scale", a.RecommendedIncrementPercent);
            _promotion = new Switch { IsToggled = a.RecommendPromotion == true, OnColor = Look.Brand };
            _plan = new Switch { IsToggled = a.RecommendImprovementPlan == true, OnColor = Look.Brand };
            var s = Kit.Stack(6, Kit.FieldLabel("Strengths"), _strengths, Kit.FieldLabel("Areas to improve"), _improvements,
                Kit.FieldLabel("Development plan"), _development, Kit.FieldLabel("Overall comment (required)"), _comment,
                Kit.Small("Seen only by reviewers and HR:", Kit.Faint), Kit.FieldLabel("Potential (required)"), _potential,
                Kit.FieldLabel("Recommended increment (%)"), _increment, Toggle("Recommend for promotion", _promotion), Toggle("Recommend an improvement plan", _plan));
            if (a.CycleType == CycleType.Probation)
            {
                _probation = new Picker { Title = "Choose", ItemsSource = new[] { "Confirm", "Extend probation", "Do not confirm" } };
                _probation.SelectedIndex = a.ProbationOutcome is { } p ? (int)p - 1 : -1;
                s.Children.Add(Kit.FieldLabel("Probation (required)"));
                s.Children.Add(_probation);
            }
            _body.Children.Add(Kit.Heading("Your assessment"));
            _body.Children.Add(Kit.Card(s));
            return;
        }
        if ((a.Strengths ?? a.Improvements ?? a.DevelopmentPlan ?? a.ManagerComment) is null) return;
        var view = Kit.Stack(6);
        AddText(view, "Strengths", a.Strengths);
        AddText(view, "Areas to improve", a.Improvements);
        AddText(view, "Development plan", a.DevelopmentPlan);
        AddText(view, "Overall", a.ManagerComment);
        if (a.Potential is not null)
            view.Children.Add(Kit.Small($"Potential: {a.Potential} · increment {(a.RecommendedIncrementPercent is { } r ? $"{r:0.##}%" : "from the scale")}"
                + (a.RecommendPromotion == true ? " · promotion" : "") + (a.RecommendImprovementPlan == true ? " · improvement plan" : "")
                + (a.ProbationOutcome is { } po ? $" · probation: {po}" : "")));
        if (a.SecondReviewerComment is not null) AddText(view, "Second-level reviewer", a.SecondReviewerComment);
        _body.Children.Add(Kit.Heading($"Manager's assessment{(a.ManagerName is null ? "" : $" · {a.ManagerName}")}"));
        _body.Children.Add(Kit.Card(view));
    }

    private void RenderScores(AppraisalDto a)
    {
        var s = Kit.Stack(6);
        if (a.SelfScore is { } self) s.Children.Add(Kit.Text($"Self score {self:0.00}", 13));
        if (a.ManagerScore is { } m)
        {
            s.Children.Add(Kit.Small($"Goals {a.GoalsScore:0.00} · competencies {a.CompetenciesScore:0.00}"));
            s.Children.Add(Kit.Text($"Manager score {m:0.00}", 13));
            s.Children.Add(Kit.Rating(a.ManagerRating, a.Scale));
        }
        if (a.FinalRating is not null)
        {
            s.Children.Add(Kit.FieldLabel("Final rating"));
            s.Children.Add(Kit.Rating(a.FinalRating, a.Scale));
            if (a.HrComment is not null) s.Children.Add(Kit.Text(a.HrComment, 13));
        }
        if (s.Children.Count == 0) return;
        _body.Children.Add(Kit.Heading("Scores"));
        _body.Children.Add(Kit.Card(s));
    }

    private void RenderActions(AppraisalDto a)
    {
        if (a.CanEditSelf || a.CanEditManager)
        {
            _body.Children.Add(_live);
            _body.Children.Add(Kit.Secondary("Save draft", async (_, _) => await SaveReviewAsync(submit: false)));
            _body.Children.Add(Kit.Primary("Submit", async (_, _) =>
            {
                var next = a.CanEditSelf ? "your manager" : a.HasSecondReview && a.SecondReviewer is not null ? a.SecondReviewer : "HR";
                if (await DisplayAlertAsync("Submit", $"Submit this review to {next}? It can't be changed afterwards.", "Submit", "Not yet"))
                    await SaveReviewAsync(submit: true);
            }));
        }
        if (a.CanReturn && a.CanEditManager)
            _body.Children.Add(Kit.Danger($"Send back to {a.EmployeeName.Split(' ')[0]}", async (_, _) => await ReturnAsync()));
        if (a.CanSecondReview)
        {
            _secondComment = Kit.Editor("Your comments (needed if you send it back)", null, 4000);
            _body.Children.Add(Kit.Heading("Your sign-off"));
            _body.Children.Add(Kit.Card(_secondComment));
            _body.Children.Add(Kit.Positive("Agree, pass to HR", async (_, _) =>
                await SendAsync($"performance/appraisals/{a.Id}/second", new SecondReviewRequest(_secondComment.Text, true), "Agreed and passed to HR.")));
            _body.Children.Add(Kit.Danger("Send back to the manager", async (_, _) =>
                await SendAsync($"performance/appraisals/{a.Id}/second", new SecondReviewRequest(_secondComment.Text, false), "Sent back to the manager.")));
        }
        if (a.CanAcknowledge)
        {
            _response = Kit.Editor("Your comments (needed if you disagree)", null, 4000);
            _body.Children.Add(Kit.Heading("Acknowledge your appraisal"));
            _body.Children.Add(Kit.Card(Kit.Stack(6, Kit.Small("Acknowledging confirms you've read it. If you disagree, say why: HR will follow it up."), _response)));
            _body.Children.Add(Kit.Positive("I agree", async (_, _) =>
                await SendAsync($"performance/appraisals/{a.Id}/acknowledge", new AcknowledgeRequest(true, _response.Text), "Thank you. Your appraisal is complete.")));
            _body.Children.Add(Kit.Danger("I disagree", async (_, _) =>
                await SendAsync($"performance/appraisals/{a.Id}/acknowledge", new AcknowledgeRequest(false, _response.Text), "Recorded. HR will follow it up.")));
        }
        if (a.AcknowledgedAtUtc is { } at)
            _body.Children.Add(Kit.Card(Kit.Stack(4, Kit.Bold($"{(a.EmployeeAgrees == true ? "Agreed" : "Disagreed")} on {at.ToLocalTime():d MMM yyyy}", 14),
                Kit.Text(a.EmployeeResponse, 13))));
    }

    private static Grid Toggle(string text, Switch toggle)
    {
        var g = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        g.Add(new Label { Text = text, TextColor = Kit.Body, VerticalOptions = LayoutOptions.Center });
        g.Add(toggle, 1);
        return g;
    }

    private static void AddText(VerticalStackLayout s, string label, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        s.Children.Add(Kit.FieldLabel(label));
        s.Children.Add(Kit.Text(text, 13));
    }

    /// <summary>The score so far from the ratings on screen: weighted averages combined by the form's split, as the server works it out.</summary>
    private void UpdateLive()
    {
        if (_a is null || _lines.Count == 0) return;
        decimal? Avg(bool competency)
        {
            var rated = _lines.Where(l => l.Item.IsCompetency == competency && l.Rating.Value is not null && l.Item.Weight > 0).ToList();
            var w = rated.Sum(l => l.Item.Weight);
            return w == 0 ? null : rated.Sum(l => l.Rating.Value!.Value * l.Item.Weight) / w;
        }
        var (g, c) = (Avg(false), Avg(true));
        var overall = g is null ? c : c is null ? g : g * _a.GoalsWeight / 100m + c * (100 - _a.GoalsWeight) / 100m;
        if (overall is not { } o) { _live.Text = ""; return; }
        var level = _a.Scale.FirstOrDefault(l => o >= l.MinScore) ?? _a.Scale.LastOrDefault();
        _live.Text = $"Score so far {o:0.00} · {level?.Name}";
    }

    // ---- actions ------------------------------------------------------------------------------

    private List<ItemRatingDto> Ratings() =>
        _lines.Select(l => new ItemRatingDto(l.Item.Id, l.Rating.Value, l.Comment.Text, l.Actual is null ? null : Kit.ParseNumber(l.Actual.Text))).ToList();

    private async Task SaveReviewAsync(bool submit)
    {
        if (_a is not { } a) return;
        object request;
        string path;
        if (a.CanEditSelf)
        {
            request = new SelfReviewRequest(Ratings(), _achievements?.Text, _challenges?.Text, _training?.Text, submit);
            path = $"performance/appraisals/{a.Id}/self";
        }
        else
        {
            decimal? increment = null;
            if (!string.IsNullOrWhiteSpace(_increment?.Text) && (increment = Kit.ParseNumber(_increment.Text)) is null)
            {
                await DisplayAlertAsync("Review", "Enter the recommended increment as a number, or leave it blank.", "OK");
                return;
            }
            Potential? potential = _potential?.SelectedIndex switch { 0 => Potential.High, 1 => Potential.Medium, 2 => Potential.Low, _ => null };
            ProbationOutcome? probation = _probation is { SelectedIndex: >= 0 } p ? (ProbationOutcome)(p.SelectedIndex + 1) : null;
            request = new ManagerReviewRequest(Ratings(), _strengths?.Text, _improvements?.Text, _development?.Text, _comment?.Text, potential, increment,
                _promotion?.IsToggled == true, _plan?.IsToggled == true, probation, submit);
            path = $"performance/appraisals/{a.Id}/manager";
        }
        AppraisalDto? saved = null;
        if (!await RunAsync(async () => saved = await _api.PostAsync<AppraisalDto>(path, request))) return;
        if (submit)
        {
            await DisplayAlertAsync("Submitted", a.CanEditSelf ? "Your self-review has gone to your manager." : $"Your review of {a.EmployeeName} has been submitted.", "OK");
            await Shell.Current.GoToAsync("..");
        }
        else
        {
            Render(saved!);
            await DisplayAlertAsync("Saved", "Draft saved. Submit when you're ready.", "OK");
        }
    }

    private async Task ReturnAsync()
    {
        if (_a is not { } a) return;
        var note = await DisplayPromptAsync("Send back", $"What should {a.EmployeeName.Split(' ')[0]} change?", "Send back", "Cancel", maxLength: 900);
        if (string.IsNullOrWhiteSpace(note)) return;
        await SendAsync($"performance/appraisals/{a.Id}/return", new ReturnRequest(note), "Sent back with your note.");
    }

    /// <summary>Posts a step that answers with the appraisal as it now stands, and shows it.</summary>
    private async Task SendAsync(string path, object? body, string done)
    {
        AppraisalDto? next = null;
        if (!await RunAsync(async () => next = await _api.PostAsync<AppraisalDto>(path, body))) return;
        Render(next!);
        await DisplayAlertAsync("Done", done, "OK");
    }

    /// <summary>Posts a goal-setting step that answers with a message, then reloads.</summary>
    private async Task PostAsync(string path, object? body, string title)
    {
        MessageResponse? message = null;
        if (!await RunAsync(async () => message = await _api.PostAsync<MessageResponse>(path, body))) return;
        await DisplayAlertAsync(title, message!.Message, "OK");
        await LoadAsync();
    }
}
