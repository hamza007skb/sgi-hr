using Hrms.Core.Entities;
using Hrms.Core.Enums;

namespace Hrms.Core.Performance;

/// <summary>
/// How ratings add up. Everything is on the 1–5 scale: each goal and competency is rated, goals and
/// competencies are averaged by weight, and the two parts are combined by the form's split. The
/// company's rating scale turns the result into a rating.
/// </summary>
public static class AppraisalScoring
{
    /// <summary>Achievement above this counts no further, so one runaway number can't carry a review.</summary>
    public const decimal AchievementCap = 150m;

    /// <summary>
    /// KPI achievement in %: actual ÷ target when higher is better, target ÷ actual when lower is
    /// better (beating a 15-day target with 12 days is 125%). Null when it can't be worked out.
    /// </summary>
    public static decimal? Achievement(KpiDirection direction, decimal? target, decimal? actual)
    {
        if (target is not { } t || actual is not { } a) return null;
        decimal result;
        if (direction == KpiDirection.HigherIsBetter)
        {
            if (t <= 0) return null;
            result = a / t * 100m;
        }
        else
        {
            if (t < 0 || a < 0) return null;
            if (a == 0) return AchievementCap; // nothing at all against a lower-is-better target: as good as it gets
            if (t == 0) return 0m;
            result = t / a * 100m;
        }
        return Math.Round(Math.Clamp(result, 0m, AchievementCap), 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>The rating an achievement earns: the highest level whose "KPI achievement from" it reaches.</summary>
    public static int? SuggestedRating(decimal? achievement, IEnumerable<RatingLevel> scale) =>
        achievement is { } a ? scale.Where(l => a >= l.MinAchievement).OrderByDescending(l => l.Value).Select(l => (int?)l.Value).FirstOrDefault() ?? Lowest(scale) : null;

    /// <summary>The rating an overall score earns: the highest level whose "score from" it reaches.</summary>
    public static int? RatingFor(decimal? score, IEnumerable<RatingLevel> scale) =>
        score is { } s ? scale.Where(l => s >= l.MinScore).OrderByDescending(l => l.Value).Select(l => (int?)l.Value).FirstOrDefault() ?? Lowest(scale) : null;

    private static int? Lowest(IEnumerable<RatingLevel> scale) => scale.OrderBy(l => l.Value).Select(l => (int?)l.Value).FirstOrDefault();

    /// <summary>Weighted average of the rated lines; lines without a rating, or with no weight, don't count. Null if none count.</summary>
    public static decimal? WeightedAverage(IEnumerable<(int? Rating, decimal Weight)> lines)
    {
        var rated = lines.Where(l => l.Rating is not null && l.Weight > 0).ToList();
        var total = rated.Sum(l => l.Weight);
        return total == 0 ? null : Math.Round(rated.Sum(l => l.Rating!.Value * l.Weight) / total, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// The two parts combined by the form's split (goals weight %, competencies get the rest). A
    /// part with nothing rated hands its share to the other, so a form without competencies still
    /// scores on goals alone.
    /// </summary>
    public static decimal? Overall(decimal? goals, decimal? competencies, int goalsWeight)
    {
        if (goals is null && competencies is null) return null;
        if (goals is null || goalsWeight <= 0) return competencies ?? goals;
        if (competencies is null || goalsWeight >= 100) return goals;
        return Math.Round(goals.Value * goalsWeight / 100m + competencies.Value * (100 - goalsWeight) / 100m, 2, MidpointRounding.AwayFromZero);
    }

    public record Scores(decimal? Goals, decimal? Competencies, decimal? Overall);

    /// <summary>The scores from one rater's ratings (self or manager) on an appraisal's lines.</summary>
    public static Scores Score(IEnumerable<AppraisalItem> items, int goalsWeight, bool manager)
    {
        var list = items.ToList();
        var goals = WeightedAverage(list.Where(i => !i.IsCompetency).Select(i => (manager ? i.ManagerRating : i.SelfRating, i.Weight)));
        var competencies = WeightedAverage(list.Where(i => i.IsCompetency).Select(i => (manager ? i.ManagerRating : i.SelfRating, i.Weight)));
        return new Scores(goals, competencies, Overall(goals, competencies, goalsWeight));
    }

    /// <summary>The company's starting scale; HR edits it under Performance → Setup.</summary>
    public static List<RatingLevel> DefaultScale() =>
    [
        new() { Value = 5, Name = "Outstanding", Description = "Far exceeded every objective and is a role model for others.", MinScore = 4.5m, MinAchievement = 110, SuggestedIncrementPercent = 12, GuidelinePercent = 10, Color = "#15803d" },
        new() { Value = 4, Name = "Exceeds expectations", Description = "Exceeded most objectives and often went beyond the role.", MinScore = 3.5m, MinAchievement = 100, SuggestedIncrementPercent = 9, GuidelinePercent = 20, Color = "#4d7c0f" },
        new() { Value = 3, Name = "Meets expectations", Description = "Achieved the objectives: solid, reliable performance.", MinScore = 2.5m, MinAchievement = 90, SuggestedIncrementPercent = 6, GuidelinePercent = 50, Color = "#4f46e5" },
        new() { Value = 2, Name = "Needs improvement", Description = "Missed some objectives; development is needed.", MinScore = 1.5m, MinAchievement = 75, SuggestedIncrementPercent = 3, GuidelinePercent = 15, Color = "#d97706" },
        new() { Value = 1, Name = "Unsatisfactory", Description = "Missed most objectives; an improvement plan is needed.", MinScore = 0, MinAchievement = 0, SuggestedIncrementPercent = 0, GuidelinePercent = 5, Color = "#b91c1c" },
    ];

    /// <summary>Places someone on the 9-box grid: performance (rating) low/medium/high by thirds of the scale.</summary>
    public static Potential PerformanceBand(int rating) => rating >= 4 ? Enums.Potential.High : rating == 3 ? Enums.Potential.Medium : Enums.Potential.Low;
}
