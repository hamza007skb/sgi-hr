using Hrms.Core.Contracts;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>A manager's team: reviews and goals waiting for them, then each direct report's progress.</summary>
public class TeamPage : AppPage
{
    private readonly ApiClient _api;
    private readonly VerticalStackLayout _body = new() { Padding = 16, Spacing = 12 };
    private readonly RefreshView _refresh;

    public TeamPage(ApiClient api)
    {
        _api = api;
        Title = "My team";
        BackgroundColor = Kit.Page;
        _refresh = new RefreshView { RefreshColor = Look.Brand, Content = new ScrollView { Content = _body } };
        _refresh.Refreshing += async (_, _) => { await LoadAsync(false); _refresh.IsRefreshing = false; };
        Content = _refresh;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private Task LoadAsync(bool showBusy = true) => RunAsync(async () =>
    {
        var team = await _api.GetAsync<TeamDto>("performance/team");
        _body.Children.Clear();
        if (team.Waiting.Count > 0)
        {
            _body.Children.Add(Kit.Heading("Waiting for you"));
            foreach (var a in team.Waiting) _body.Children.Add(Kit.AppraisalRow(a, true, () => Shell.Current.GoToAsync($"appraisal?id={a.Id}")));
        }
        _body.Children.Add(Kit.Heading("Direct reports"));
        foreach (var m in team.Members)
        {
            var chips = new List<View>();
            if (m.Proposed > 0) chips.Add(Kit.Chip($"{m.Proposed} goal(s) to agree", Color.FromArgb("#92400E"), Color.FromArgb("#FEF3C7")));
            if (m.Stage is { } s) { var (f, b) = Kit.StageColors(s); chips.Add(Kit.Chip(m.StageLabel!, f, b)); }
            var card = Kit.Card(Kit.Stack(6, Kit.Bold(m.Name), Kit.Small(m.Designation), Kit.Chips([.. chips]),
                Kit.Progress(m.ProgressPercent), Kit.Small($"{m.Goals} agreed goal(s) · {m.ProgressPercent}% average progress")));
            card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Shell.Current.GoToAsync($"teammember?employeeId={m.EmployeeId}")) });
            _body.Children.Add(card);
        }
        if (team.Members.Count == 0) _body.Children.Add(Kit.Small("Nobody reports to you. Direct reports come from Reports to on each employee."));
    }, showBusy);
}

/// <summary>One direct report: their goals (agree, edit, update), feedback and private notes, and appraisals.</summary>
[QueryProperty(nameof(EmployeeId), "employeeId")]
public class TeamMemberPage : AppPage
{
    private readonly ApiClient _api;
    public string? EmployeeId { get; set; }
    private readonly VerticalStackLayout _body = new() { Padding = 16, Spacing = 12 };

    public TeamMemberPage(ApiClient api)
    {
        _api = api;
        Title = "Team member";
        BackgroundColor = Kit.Page;
        Content = new ScrollView { Content = _body };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        var m = await _api.GetAsync<TeamMemberDetailDto>($"performance/team/{EmployeeId}");
        Title = m.Name;
        _body.Children.Clear();
        _body.Children.Add(Kit.Card(Kit.Stack(2, Kit.Bold(m.Name, 17), Kit.Small(m.Designation))));

        _body.Children.Add(Kit.Heading("Goals"));
        var proposed = m.Goals.Count(g => g.Status == Hrms.Core.Enums.GoalStatus.Proposed);
        if (proposed > 0)
            _body.Children.Add(Kit.Positive($"Agree {proposed} proposed goal(s)", async (_, _) =>
            {
                MessageResponse? done = null;
                if (await RunAsync(async () => done = await _api.PostAsync<MessageResponse>($"performance/team/{m.EmployeeId}/agree-goals", null)))
                {
                    await DisplayAlertAsync("Goals agreed", done!.Message, "OK");
                    await LoadAsync();
                }
            }));
        foreach (var g in m.Goals)
            _body.Children.Add(Kit.GoalCard(g, UpdateAsync, g2 => Shell.Current.GoToAsync($"goaledit?id={g2.Id}"), RemoveAsync));
        if (m.Goals.Count == 0) _body.Children.Add(Kit.Small("No goals yet."));
        _body.Children.Add(Kit.Secondary("Add a goal", async (_, _) => await Shell.Current.GoToAsync($"goaledit?employeeId={m.EmployeeId}")));

        _body.Children.Add(Kit.Heading("Feedback and notes"));
        _body.Children.Add(Kit.Secondary("Add feedback or a private note", async (_, _) => await Shell.Current.GoToAsync($"feedback?employeeId={m.EmployeeId}")));
        foreach (var f in m.Feedback) _body.Children.Add(Kit.FeedbackCard(f));

        if (m.Appraisals.Count > 0)
        {
            _body.Children.Add(Kit.Heading("Appraisals"));
            foreach (var a in m.Appraisals) _body.Children.Add(Kit.AppraisalRow(a, false, () => Shell.Current.GoToAsync($"appraisal?id={a.Id}")));
        }
    });

    private async Task UpdateAsync(GoalDto g)
    {
        if (await Kit.AskCheckInAsync(this, g) is not { } request) return;
        if (await RunAsync(() => _api.PostAsync<GoalDto>($"performance/goals/{g.Id}/checkin", request))) await LoadAsync();
    }

    private async Task RemoveAsync(GoalDto g)
    {
        var proposed = g.Status == Hrms.Core.Enums.GoalStatus.Proposed;
        if (!await DisplayAlertAsync(proposed ? "Remove goal" : "Cancel goal",
                proposed ? $"Remove \"{g.Title}\"?" : $"Cancel \"{g.Title}\"? It stays on record but no longer counts.", proposed ? "Remove" : "Cancel goal", "Keep")) return;
        if (await RunAsync(() => _api.PostAsync($"performance/goals/{g.Id}/remove", null))) await LoadAsync();
    }
}

/// <summary>Praise or a suggestion for a colleague; for a manager, also a private note only they and HR see.</summary>
[QueryProperty(nameof(EmployeeId), "employeeId")]
public class FeedbackPage : AppPage
{
    private readonly ApiClient _api;
    public string? EmployeeId { get; set; }
    private List<PersonDto> _people = [];
    private List<PersonDto> _shown = [];
    private readonly SearchBar _search = new() { Placeholder = "Search by name or code" };
    private readonly Picker _person = new() { Title = "Choose a colleague" };
    private readonly Picker _kind = new();
    private readonly Editor _text = Kit.Editor("Be specific: what they did, and the difference it made.", null);

    public FeedbackPage(ApiClient api)
    {
        _api = api;
        Title = "Give feedback";
        BackgroundColor = Kit.Page;
        _search.TextChanged += (_, _) => Filter();
        _person.SelectedIndexChanged += (_, _) => Kinds();
        Content = new ScrollView
        {
            Content = Kit.Pad(Kit.Stack(12,
                Kit.Card(Kit.Stack(6, Kit.FieldLabel("To"), _search, _person, Kit.FieldLabel("Kind"), _kind, Kit.FieldLabel("Feedback"), _text,
                    Kit.Small("Praise and suggestions are shared with the person and their reviewer. Private notes are seen only by you and HR."))),
                Kit.Primary("Send", async (_, _) => await SendAsync()),
                Kit.Spinner(this)))
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_people.Count > 0) return;
        await RunAsync(async () =>
        {
            _people = await _api.GetAsync<List<PersonDto>>("performance/people");
            Filter();
            if (int.TryParse(EmployeeId, out var id) && _shown.FindIndex(p => p.Id == id) is var i and >= 0) _person.SelectedIndex = i;
        });
    }

    private void Filter()
    {
        var q = _search.Text?.Trim() ?? "";
        _shown = _people.Where(p => q.Length == 0 || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Code.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        _person.ItemsSource = _shown.Select(p => $"{p.Name} ({p.Code})").ToList();
        if (_shown.Count == 1) _person.SelectedIndex = 0;
        Kinds();
    }

    private PersonDto? Selected => _person.SelectedIndex >= 0 && _person.SelectedIndex < _shown.Count ? _shown[_person.SelectedIndex] : null;

    private void Kinds()
    {
        var kinds = new List<string> { "Praise", "Suggestion" };
        if (Selected?.CanNote == true) kinds.Add("Private note");
        var keep = _kind.SelectedIndex;
        _kind.ItemsSource = kinds;
        _kind.SelectedIndex = keep >= 0 && keep < kinds.Count ? keep : 0;
    }

    private async Task SendAsync()
    {
        if (Selected is not { } p) { await DisplayAlertAsync("Give feedback", "Choose who it's for.", "OK"); return; }
        if (string.IsNullOrWhiteSpace(_text.Text)) { await DisplayAlertAsync("Give feedback", "Write your feedback.", "OK"); return; }
        var kind = _kind.SelectedIndex switch { 1 => Hrms.Core.Enums.FeedbackKind.Suggestion, 2 => Hrms.Core.Enums.FeedbackKind.PrivateNote, _ => Hrms.Core.Enums.FeedbackKind.Praise };
        MessageResponse? done = null;
        if (!await RunAsync(async () => done = await _api.PostAsync<MessageResponse>("performance/feedback", new GiveFeedbackRequest(p.Id, kind, _text.Text.Trim())))) return;
        await DisplayAlertAsync("Thank you", done!.Message, "OK");
        await Shell.Current.GoToAsync("..");
    }
}

/// <summary>A colleague's input to someone's review, asked for by their reviewer (360° feedback).</summary>
[QueryProperty(nameof(RequestId), "id")]
public class PeerPage : AppPage
{
    private readonly ApiClient _api;
    public string? RequestId { get; set; }
    private readonly VerticalStackLayout _body = new() { Spacing = 12 };

    public PeerPage(ApiClient api)
    {
        _api = api;
        Title = "Feedback requested";
        BackgroundColor = Kit.Page;
        Content = new ScrollView { Content = Kit.Pad(Kit.Stack(12, _body, Kit.Spinner(this))) };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_body.Children.Count > 0) return;
        await RunAsync(async () =>
        {
            var r = await _api.GetAsync<PeerRequestDto>($"performance/peer/{RequestId}");
            _body.Children.Add(Kit.Card(Kit.Stack(4, Kit.Bold(r.About, 17), Kit.Small(string.Join(" · ", new[] { r.AboutDesignation, r.Cycle }.Where(x => x is not null))),
                Kit.Small($"{r.RequestedBy} is reviewing {r.About.Split(' ')[0]} and asked for your view. Your answers go to the reviewer and HR, not to {r.About.Split(' ')[0]}."))));
            if (r.Answered) { _body.Children.Add(Kit.Text("You've already answered this request. Thank you.")); return; }
            var scale = new List<RatingLevelDto>
            {
                new(5, "Outstanding", null, 0, "#15803D"), new(4, "Very good", null, 0, "#4D7C0F"), new(3, "Good", null, 0, "#4F46E5"),
                new(2, "Could be better", null, 0, "#D97706"), new(1, "Rarely meets expectations", null, 0, "#B91C1C")
            };
            var rating = new RatingRow(scale, null, null);
            var strengths = Kit.Editor("What do they do well?", null);
            var improvements = Kit.Editor("What could they do better?", null);
            _body.Children.Add(Kit.Card(Kit.Stack(6, Kit.FieldLabel("Overall, how well do they work with you?"), rating,
                Kit.FieldLabel("What they do well (required)"), strengths, Kit.FieldLabel("What they could do better"), improvements)));
            _body.Children.Add(Kit.Primary("Send feedback", async (_, _) => await AnswerAsync(new PeerFeedbackDto(rating.Value, strengths.Text, improvements.Text, false))));
            _body.Children.Add(Kit.Secondary("I can't comment", async (_, _) =>
            {
                if (await DisplayAlertAsync("Decline", "Decline to give feedback?", "Decline", "Cancel")) await AnswerAsync(new PeerFeedbackDto(null, null, null, true));
            }));
        });
    }

    private async Task AnswerAsync(PeerFeedbackDto answer)
    {
        MessageResponse? done = null;
        if (!await RunAsync(async () => done = await _api.PostAsync<MessageResponse>($"performance/peer/{RequestId}", answer))) return;
        await DisplayAlertAsync("Thank you", done!.Message, "OK");
        await Shell.Current.GoToAsync("..");
    }
}
