using System.Text.Encodings.Web;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Microsoft.AspNetCore.Html;

namespace Hrms.Web.Infrastructure;

/// <summary>How performance values look on screen: units, ratings and stages.</summary>
public static class PerfUi
{
    public static string Value(decimal? v, KpiUnit? unit) => v is not { } x ? "—" : unit switch
    {
        KpiUnit.Percent => $"{x:#,##0.##}%",
        KpiUnit.Days => $"{x:#,##0.##} day{(x == 1 ? "" : "s")}",
        KpiUnit.Hours => $"{x:#,##0.##} h",
        KpiUnit.Score => $"{x:0.##} / 5",
        _ => x.ToString("#,##0.##")
    };

    /// <summary>A coloured pill with the level's name, or a dash when not rated.</summary>
    public static IHtmlContent Rating(int? value, IEnumerable<RatingLevel> scale, bool showNumber = true)
    {
        if (value is not { } v) return new HtmlString("<span class=\"text-muted\">—</span>");
        var level = scale.FirstOrDefault(l => l.Value == v);
        var name = HtmlEncoder.Default.Encode(level?.Name ?? v.ToString());
        var color = HtmlEncoder.Default.Encode(level?.Color ?? "#64748b");
        return new HtmlString($"<span class=\"rating-pill\" style=\"--rc:{color}\">{(showNumber ? $"<b>{v}</b>" : "")}{name}</span>");
    }

    public static string Score(decimal? score) => score?.ToString("0.00") ?? "—";

    public static string StageLabel(AppraisalStage s) => s switch
    {
        AppraisalStage.GoalSetting => "Goal setting",
        AppraisalStage.SelfReview => "Self-review",
        AppraisalStage.ManagerReview => "Manager review",
        AppraisalStage.SecondReview => "Second-level review",
        AppraisalStage.HrReview => "With HR",
        AppraisalStage.Released => "Released",
        _ => "Acknowledged"
    };

    public static string StageBadge(AppraisalStage s) => s switch
    {
        AppraisalStage.GoalSetting => "text-bg-secondary",
        AppraisalStage.SelfReview => "text-bg-info",
        AppraisalStage.ManagerReview => "text-bg-warning",
        AppraisalStage.SecondReview => "text-bg-warning",
        AppraisalStage.HrReview => "text-bg-primary",
        AppraisalStage.Released => "text-bg-success",
        _ => "text-bg-dark"
    };

    public static string CycleBadge(CycleStatus s) => s switch
    {
        CycleStatus.Draft => "text-bg-secondary",
        CycleStatus.Open => "text-bg-primary",
        CycleStatus.Released => "text-bg-success",
        _ => "text-bg-dark"
    };

    public static string HealthBadge(GoalHealth h) => h switch
    {
        GoalHealth.OnTrack => "text-bg-success",
        GoalHealth.AtRisk => "text-bg-warning",
        _ => "text-bg-danger"
    };

    public static string GoalStatusBadge(GoalStatus s) => s switch
    {
        GoalStatus.Proposed => "text-bg-warning",
        GoalStatus.Active => "text-bg-primary",
        GoalStatus.Completed => "text-bg-success",
        _ => "text-bg-secondary"
    };

    public static string PlanBadge(PlanStatus s) => s switch
    {
        PlanStatus.Active => "text-bg-warning",
        PlanStatus.Extended => "text-bg-warning",
        PlanStatus.Successful => "text-bg-success",
        PlanStatus.Unsuccessful => "text-bg-danger",
        _ => "text-bg-secondary"
    };

    public static string FeedbackIcon(FeedbackKind k) => k switch
    {
        FeedbackKind.Praise => "bi-trophy text-warning",
        FeedbackKind.Suggestion => "bi-lightbulb text-primary",
        _ => "bi-lock text-muted"
    };
}
