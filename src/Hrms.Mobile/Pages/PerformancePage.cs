using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>
/// My performance: what's waiting (goals to agree, a self-review, a result to acknowledge, peer
/// requests), my goals with progress, my appraisals and the feedback I've received.
/// </summary>
public class PerformancePage : AppPage
{
    private readonly ApiClient _api;
    private readonly VerticalStackLayout _body = new() { Padding = 16, Spacing = 12 };
    private readonly RefreshView _refresh;

    public PerformancePage(ApiClient api)
    {
        _api = api;
        Title = "My performance";
        BackgroundColor = Kit.Page;
        _refresh = new RefreshView { RefreshColor = Look.Brand, Content = new ScrollView { Content = _body } };
        _refresh.Refreshing += async (_, _) => { await LoadAsync(force: true); _refresh.IsRefreshing = false; };
        Content = _refresh;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private Task LoadAsync(bool force = false) => ShowAsync<PerformanceHomeDto>(_api, "performance", Render, force);

    private void Render(PerformanceHomeDto home)
    {
        _body.Children.Clear();

        // What's waiting, most pressing first.
        foreach (var a in home.Appraisals.Where(a => a.Stage is AppraisalStage.GoalSetting or AppraisalStage.SelfReview or AppraisalStage.Released))
        {
            var (text, button) = a.Stage switch
            {
                AppraisalStage.GoalSetting => ($"{a.Cycle}: agree your goals with your manager.", "Open"),
                AppraisalStage.SelfReview => ($"{a.Cycle}: your self-review is open.", "Start self-review"),
                _ => ($"{a.Cycle}: your result is ready. Read it and acknowledge it.", "See result")
            };
            _body.Children.Add(Banner(text + (a.DueNote is null ? "" : $" {a.DueNote}."), button, () => Go($"appraisal?id={a.Id}")));
        }
        foreach (var r in home.PeerRequests)
            _body.Children.Add(Banner($"{r.RequestedBy} asked for your feedback on {r.About}.", "Give feedback", () => Go($"peer?id={r.Id}")));
        if (home.HasTeam)
            _body.Children.Add(Banner(home.TeamWaiting > 0 ? $"{home.TeamWaiting} item(s) from your team are waiting for you." : "Your team's goals and reviews.",
                "My team", () => Go("team"), quiet: home.TeamWaiting == 0));

        // Goals.
        _body.Children.Add(Kit.Heading("My goals"));
        var proposed = home.Goals.Count(g => g.Status == GoalStatus.Proposed);
        if (proposed > 0)
            _body.Children.Add(Kit.Primary($"Send {proposed} proposed goal(s) to my manager", async (_, _) => await SubmitGoalsAsync()));
        foreach (var g in home.Goals)
            _body.Children.Add(Kit.GoalCard(g, UpdateAsync, g2 => Go($"goaledit?id={g2.Id}"), RemoveAsync));
        if (home.Goals.Count == 0) _body.Children.Add(Kit.Small("No goals yet. Propose your goals for the year; your manager agrees them."));
        _body.Children.Add(Kit.Secondary("Propose a goal", async (_, _) => await Go("goaledit")));

        // Appraisals.
        _body.Children.Add(Kit.Heading("My appraisals"));
        foreach (var a in home.Appraisals) _body.Children.Add(Kit.AppraisalRow(a, false, () => Go($"appraisal?id={a.Id}")));
        if (home.Appraisals.Count == 0) _body.Children.Add(Kit.Small("No appraisals yet."));

        // Feedback.
        _body.Children.Add(Kit.Heading("Feedback I've received"));
        foreach (var f in home.Feedback) _body.Children.Add(Kit.FeedbackCard(f));
        if (home.Feedback.Count == 0) _body.Children.Add(Kit.Small("Nothing yet."));
        _body.Children.Add(Kit.Secondary("Give feedback to a colleague", async (_, _) => await Go("feedback")));
        _body.Children.Add(Kit.Small("Improvement plans and HR's tools are on the web portal.", Kit.Faint));
    }

    private static Border Banner(string text, string button, Func<Task> onTap, bool quiet = false)
    {
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10 };
        grid.Add(new Label { Text = text, TextColor = quiet ? Kit.Body : Color.FromArgb("#1E1B4B"), FontAttributes = quiet ? FontAttributes.None : FontAttributes.Bold, VerticalOptions = LayoutOptions.Center });
        grid.Add(Kit.SmallButton(button, async (_, _) => await onTap()), 1);
        return Kit.Card(grid, quiet ? Colors.White : Color.FromArgb("#EEF2FF"), quiet ? null : Color.FromArgb("#C7D2FE"));
    }

    private static Task Go(string route) => Shell.Current.GoToAsync(route);

    private async Task UpdateAsync(GoalDto g)
    {
        if (await Kit.AskCheckInAsync(this, g) is not { } request) return;
        if (await RunAsync(() => _api.PostAsync<GoalDto>($"performance/goals/{g.Id}/checkin", request))) await LoadAsync();
    }

    private async Task RemoveAsync(GoalDto g)
    {
        if (!await DisplayAlertAsync("Remove goal", $"Remove \"{g.Title}\"?", "Remove", "Keep")) return;
        if (await RunAsync(() => _api.PostAsync($"performance/goals/{g.Id}/remove", null))) await LoadAsync();
    }

    private async Task SubmitGoalsAsync()
    {
        MessageResponse? done = null;
        if (await RunAsync(async () => done = await _api.PostAsync<MessageResponse>("performance/goals/submit", null)))
            await DisplayAlertAsync("Goals sent", done!.Message, "OK");
    }
}
