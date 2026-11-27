using Hrms.Core.Contracts;
using Hrms.Core.Enums;
using Hrms.Mobile.Services;

namespace Hrms.Mobile.Pages;

/// <summary>
/// Proposes or changes a goal: one of your own (it waits for your manager), or, for a manager, a
/// team member's (agreed at once). Picking a KPI fills in its unit, direction and usual target.
/// </summary>
[QueryProperty(nameof(GoalId), "id")]
[QueryProperty(nameof(EmployeeId), "employeeId")]
[QueryProperty(nameof(CycleId), "cycleId")]
public class GoalEditPage : AppPage
{
    private readonly ApiClient _api;
    public string? GoalId { get; set; }
    public string? EmployeeId { get; set; }
    public string? CycleId { get; set; }

    private GoalFormDto? _form;
    private GoalDto? _goal;
    private bool _loaded;

    private readonly Picker _kpi = new() { Title = "A goal of its own" };
    private readonly Entry _title = new() { Placeholder = "e.g. Settle 90% of motor claims within 15 days", MaxLength = 300 };
    private readonly Editor _description = Kit.Editor("How it will be measured, and what's in scope", null);
    private readonly Picker _measure = new() { ItemsSource = new[] { "Numeric target", "Milestones / project" } };
    private readonly Picker _unit = new() { ItemsSource = Enum.GetNames<KpiUnit>() };
    private readonly Picker _direction = new() { ItemsSource = new[] { "Higher is better", "Lower is better" } };
    private readonly Entry _target = Kit.Number("Target", null);
    private readonly Entry _progress = Kit.Number("0", 0);
    private readonly Entry _weight = Kit.Number("e.g. 40", null);
    private readonly Label _weightHint = Kit.Small("");
    private readonly Picker _perspective = new() { ItemsSource = new[] { "Financial", "Customer", "Internal process", "People and learning" } };
    private readonly DatePicker _start = new() { Format = "d MMM yyyy" };
    private readonly DatePicker _due = new() { Format = "d MMM yyyy" };
    private readonly Picker _cycle = new() { Title = "Counted by due date" };
    private readonly Picker _supports = new() { Title = "Not linked" };
    private readonly Picker _status = new() { ItemsSource = new[] { "Active", "Completed" } };
    private readonly VerticalStackLayout _targetFields, _progressField, _statusField;
    private readonly Button _save;

    public GoalEditPage(ApiClient api)
    {
        _api = api;
        Title = "Goal";
        BackgroundColor = Kit.Page;
        _targetFields = Kit.Stack(6, Kit.FieldLabel("Unit"), _unit, Kit.FieldLabel("Better when"), _direction, Kit.FieldLabel("Target"), _target);
        _progressField = Kit.Stack(6, Kit.FieldLabel("Done so far (%)"), _progress);
        _statusField = Kit.Stack(6, Kit.FieldLabel("Status"), _status);
        _save = Kit.Primary("Save", async (_, _) => await SaveAsync());
        _kpi.SelectedIndexChanged += (_, _) => OnKpiChanged();
        _measure.SelectedIndexChanged += (_, _) => Sync();
        _weight.TextChanged += (_, _) => ShowWeight();
        Content = new ScrollView
        {
            Content = Kit.Pad(Kit.Stack(12,
                Kit.Card(Kit.Stack(6,
                    Kit.Small("A good goal is SMART: specific, measurable, achievable, relevant and time-bound."),
                    Kit.FieldLabel("From the KPI library (optional)"), _kpi,
                    Kit.FieldLabel("Goal"), _title,
                    Kit.FieldLabel("Details"), _description,
                    Kit.FieldLabel("Measured by"), _measure,
                    _targetFields, _progressField,
                    Kit.FieldLabel("Weight (%)"), _weight, _weightHint,
                    Kit.FieldLabel("Perspective"), _perspective,
                    Kit.FieldLabel("From"), _start, Kit.FieldLabel("Due"), _due,
                    Kit.FieldLabel("For appraisal cycle"), _cycle,
                    Kit.FieldLabel("Supports"), _supports,
                    _statusField)),
                _save,
                Kit.Spinner(this)))
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_loaded) return;
        await RunAsync(async () =>
        {
            if (int.TryParse(GoalId, out var id)) _goal = await _api.GetAsync<GoalDto>($"performance/goals/{id}");
            var employee = _goal?.EmployeeId.ToString() ?? EmployeeId;
            _form = await _api.GetAsync<GoalFormDto>($"performance/goals/form?employeeId={employee}&goalId={_goal?.Id}");
            Fill();
            _loaded = true;
        });
    }

    private void Fill()
    {
        var f = _form!;
        Title = _goal is not null ? "Edit goal" : f.IsOwner ? "Propose a goal" : $"Goal for {f.EmployeeName.Split(' ')[0]}";
        _kpi.ItemsSource = new[] { "— A goal of its own —" }.Concat(f.Kpis.Select(k => k.Department is null ? k.Name : $"{k.Name} · {k.Department}")).ToList();
        _cycle.ItemsSource = new[] { "— Counted by due date —" }.Concat(f.Cycles.Select(c => c.Name)).ToList();
        _supports.ItemsSource = new[] { "— Not linked —" }.Concat(f.Supports.Select(s => s.Name)).ToList();
        _save.Text = f.IsOwner ? "Save proposal" : "Save and agree";

        var today = DateTime.Today;
        if (_goal is { } g)
        {
            _kpi.SelectedIndex = g.KpiId is { } k ? f.Kpis.FindIndex(x => x.Id == k) + 1 : 0;
            (_title.Text, _description.Text) = (g.Title, g.Description);
            _measure.SelectedIndex = g.Measure == GoalMeasure.Target ? 0 : 1;
            _unit.SelectedIndex = (int)g.Unit - 1;
            _direction.SelectedIndex = g.Direction == KpiDirection.HigherIsBetter ? 0 : 1;
            _target.Text = g.Target?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            _weight.Text = g.Weight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            _perspective.SelectedIndex = (int)g.Perspective - 1;
            (_start.Date, _due.Date) = (g.StartDate.ToDateTime(TimeOnly.MinValue), g.DueDate.ToDateTime(TimeOnly.MinValue));
            _cycle.SelectedIndex = g.AppraisalCycleId is { } c ? f.Cycles.FindIndex(x => x.Id == c) + 1 : 0;
            _supports.SelectedIndex = g.OrgGoalId is { } o ? f.Supports.FindIndex(x => x.Id == o) + 1 : 0;
            _status.SelectedIndex = g.Status == GoalStatus.Completed ? 1 : 0;
        }
        else
        {
            (_kpi.SelectedIndex, _measure.SelectedIndex, _unit.SelectedIndex, _direction.SelectedIndex, _perspective.SelectedIndex) = (0, 0, 0, 0, 2);
            (_start.Date, _due.Date) = (new DateTime(today.Year, 1, 1), new DateTime(today.Year, 12, 31));
            _cycle.SelectedIndex = int.TryParse(CycleId, out var c) ? f.Cycles.FindIndex(x => x.Id == c) + 1 : f.Cycles.Count > 0 ? 1 : 0;
            (_supports.SelectedIndex, _status.SelectedIndex) = (0, 0);
        }
        // Only a manager changing an agreed goal can mark it completed.
        _statusField.IsVisible = !f.IsOwner && _goal is { Status: not GoalStatus.Proposed };
        Sync();
        ShowWeight();
    }

    private KpiOptionDto? SelectedKpi => _form is { } f && _kpi.SelectedIndex > 0 ? f.Kpis[_kpi.SelectedIndex - 1] : null;

    private void OnKpiChanged()
    {
        if (SelectedKpi is { } k && _loaded)
        {
            _measure.SelectedIndex = 0;
            _unit.SelectedIndex = (int)k.Unit - 1;
            _direction.SelectedIndex = k.Direction == KpiDirection.HigherIsBetter ? 0 : 1;
            _perspective.SelectedIndex = (int)k.Perspective - 1;
            if (string.IsNullOrWhiteSpace(_target.Text) && k.DefaultTarget is { } t) _target.Text = t.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(_title.Text)) _title.Text = k.Name;
            if (string.IsNullOrWhiteSpace(_description.Text)) _description.Text = k.Formula;
        }
        Sync();
    }

    private void Sync()
    {
        var target = _measure.SelectedIndex != 1;
        _targetFields.IsVisible = target;
        _progressField.IsVisible = !target && _goal is null;
        _unit.IsEnabled = _direction.IsEnabled = SelectedKpi is null;
    }

    private void ShowWeight()
    {
        if (_form is null) return;
        var total = _form.OtherWeight + (Kit.ParseNumber(_weight.Text) ?? 0);
        _weightHint.Text = $"Other open goals: {_form.OtherWeight:0.##}%. With this one: {total:0.##}%" + (total == 100 ? " ✓" : " (all of a period's goals should add up to 100%)");
    }

    private async Task SaveAsync()
    {
        if (_form is null) return;
        if (string.IsNullOrWhiteSpace(_title.Text)) { await DisplayAlertAsync("Goal", "Give the goal a title.", "OK"); return; }
        if (Kit.ParseNumber(_weight.Text) is not { } weight) { await DisplayAlertAsync("Goal", "Enter the weight as a percentage.", "OK"); return; }
        var measure = _measure.SelectedIndex == 1 ? GoalMeasure.Milestone : GoalMeasure.Target;
        var request = new SaveGoalRequest(_form.EmployeeId, _title.Text.Trim(), _description.Text, measure, SelectedKpi?.Id,
            (KpiUnit)(Math.Max(0, _unit.SelectedIndex) + 1), _direction.SelectedIndex == 1 ? KpiDirection.LowerIsBetter : KpiDirection.HigherIsBetter,
            _goal?.Baseline, Kit.ParseNumber(_target.Text), (int)(Kit.ParseNumber(_progress.Text) ?? 0), weight,
            (ScorecardPerspective)(Math.Max(0, _perspective.SelectedIndex) + 1),
            DateOnly.FromDateTime(_start.Date ?? DateTime.Today), DateOnly.FromDateTime(_due.Date ?? DateTime.Today),
            _supports.SelectedIndex > 0 ? _form.Supports[_supports.SelectedIndex - 1].Id : null,
            _cycle.SelectedIndex > 0 ? _form.Cycles[_cycle.SelectedIndex - 1].Id : null,
            _statusField.IsVisible && _status.SelectedIndex == 1 ? GoalStatus.Completed : GoalStatus.Active);
        var path = _goal is null ? "performance/goals" : $"performance/goals/{_goal.Id}";
        if (!await RunAsync(() => _api.PostAsync<GoalDto>(path, request))) return;
        if (_form.IsOwner && _goal is null)
            await DisplayAlertAsync("Goal saved", "When all your goals are entered, send them to your manager to agree.", "OK");
        await Shell.Current.GoToAsync("..");
    }
}
