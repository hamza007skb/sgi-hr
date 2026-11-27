namespace Hrms.Core.Contracts;

/// <summary>One person on a birthday or work anniversary banner. <see cref="IsMe"/>: the person looking at it.</summary>
public sealed record CelebrationPerson(string FullName, string FirstName, int Years, bool IsMe)
{
    public static CelebrationPerson From(CelebrationDto c) =>
        new(c.Name, c.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? c.Name, c.Years, c.IsMe);
}

/// <summary>What a banner says: a small label, the heading and the wish.</summary>
public sealed record CelebrationWording(string Kicker, string Title, string Message);

/// <summary>
/// The wording of the birthday and work anniversary banners, shared by the web dashboards and the
/// app so they say the same. The viewer's own day is addressed to them; no one's age is mentioned.
/// </summary>
public static class CelebrationText
{
    /// <summary>"Ali", "Ali and Sara", "Ali, Sara and Omar".</summary>
    public static string Names(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count > 1 ? $"{string.Join(", ", list[..^1])} and {list[^1]}" : list.FirstOrDefault() ?? "";
    }

    public static string Years(int n) => n == 1 ? "1 year" : $"{n} years";

    /// <summary>The viewer first when it's their day, then everyone else.</summary>
    private static List<CelebrationPerson> MeFirst(IReadOnlyList<CelebrationPerson> people) => people.OrderByDescending(p => p.IsMe).ToList();

    public static CelebrationWording Birthday(IReadOnlyList<CelebrationPerson> people, string company)
    {
        var ordered = MeFirst(people);
        var others = ordered.Where(p => !p.IsMe).Select(p => p.FirstName).ToList();
        var mine = ordered.Count > 0 && ordered[0].IsMe;
        var title = $"Happy Birthday, {Names(ordered.Select(p => p.FirstName))}!";
        return mine
            ? new("It's your birthday!", title,
                $"Wishing you{(others.Count > 0 ? $" and {Names(others)}" : "")} a wonderful year ahead, filled with happiness, good health and success. Everyone at {company} hopes you have a lovely day!")
            : new(people.Count == 1 ? "Birthday today" : $"{people.Count} birthdays today", title,
                $"Wishing {Names(ordered.Select(p => p.FirstName))} a wonderful year ahead, filled with happiness, good health and success. Don't forget to send your wishes today!");
    }

    public static CelebrationWording Anniversary(IReadOnlyList<CelebrationPerson> people, string company)
    {
        var ordered = MeFirst(people);
        var title = $"Happy Work Anniversary, {Names(ordered.Select(p => p.FirstName))}!";
        if (ordered.Count > 0 && ordered[0].IsMe)
            return new("Your work anniversary", title,
                $"Congratulations on {Years(ordered[0].Years)} with {company}! Thank you for your dedication, hard work and everything you bring to the team. Here's to many more years together.");
        return people.Count == 1
            ? new("Work anniversary today", title,
                $"Congratulations to {ordered[0].FullName} on {Years(ordered[0].Years)} with {company}! Thank you for the dedication and hard work. Here's to many more years together.")
            : new($"{people.Count} work anniversaries today", title,
                $"Congratulations to {Names(ordered.Select(p => p.FirstName))} on their milestones with {company}! Thank you for the dedication and hard work. Here's to many more years together.");
    }
}
