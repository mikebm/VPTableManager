using System.Globalization;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>
/// One line of a board, taken apart for the manager's scores window. A line with neither a rank nor a value is a
/// heading or a note.
/// </summary>
/// <param name="Note">The date, or what the entry is champion of.</param>
public sealed record ScoreRow(string Rank, string Name, string Value, string Note)
{
    public bool IsHeading => Rank.Length == 0 && Value.Length == 0 && Note.Length == 0;

    public bool IsChampion => Rank == ScoreRows.ChampionMark;

    /// <summary>The path of a picture shown in place of the rank; "" for none.</summary>
    public string Icon { get; init; } = "";
    public bool HasIcon => Icon.Length > 0;

    /// <summary>The picture is faint until the player has the achievement.</summary>
    public double IconOpacity => IsChampion ? 1 : 0.3;

    /// <summary>A line under a heading saying what it covers.</summary>
    public string Hint { get; init; } = "";
}

/// <summary>Rows from a table's own high scores, and from the text boards PINemHi downloads.</summary>
public static partial class ScoreRows
{
    public const string ChampionMark = "★";

    public const string ModeHeading = "Mode champions";
    public const string ModeHint = "The best at one thing on this table, such as a single mode.";

    /// <summary>
    /// The table's own entries: the grand champion, the ranked list counted from 1st, then the other titles under a
    /// heading of their own. Some are known by initials only and have no score.
    /// </summary>
    public static IReadOnlyList<ScoreRow> Local(IReadOnlyList<HighScore> scores)
    {
        List<ScoreRow> rows = [];
        List<ScoreRow> titles = [];
        var rank = 0;
        foreach (var s in scores)
        {
            var name = s.Initials.Trim().ToUpperInvariant();
            var value = s.Score > 0 ? s.Score.ToString("N0", CultureInfo.InvariantCulture) : "";
            var champion = s.Label.Contains("champ", StringComparison.OrdinalIgnoreCase);
            if (champion && s.Label.Contains("grand", StringComparison.OrdinalIgnoreCase))
            {
                rows.Add(new(ChampionMark, name, value, s.Label));
            }
            else if (champion || s.Score <= 0)
            {
                titles.Add(new("", name, value, s.Label));
            }
            else
            {
                rows.Add(new((++rank).ToString(CultureInfo.InvariantCulture), name, value, ""));
            }
        }

        if (titles.Count > 0)
        {
            rows.Add(new("", ModeHeading, "", "") { Hint = ModeHint });
            rows.AddRange(titles);
        }

        return rows;
    }

    // ---- HomeTeam ----

    const int HomeTeamBest = 25;

    static string AchievementCount(IReadOnlyList<HomeTeamAchievement> all) =>
        $"{all.Count(a => a.Completed)} of {all.Count} achievements";

    static string AchievementPoints(IReadOnlyList<HomeTeamAchievement> all) =>
        $"{all.Where(a => a.Completed).Sum(a => a.Points):N0} of {all.Sum(a => a.Points):N0} points";

    /// <summary>Every achievement: the ones the player has, the ones they've started, then the rest.</summary>
    public static IReadOnlyList<ScoreRow> Achievements(
        string player,
        IReadOnlyList<HomeTeamAchievement> all
    ) =>
        [
            new("", $"{player}: {AchievementCount(all)}, {AchievementPoints(all)}", "", ""),
            .. all.Select(a => new ScoreRow(
                a.Completed ? ChampionMark : "",
                a.Title,
                a.Completed ? $"{a.Points} points" : ProgressOf(a),
                a.CompletedAt is { } at
                    ? $"{a.Description} ({at.ToString("d MMM yyyy", CultureInfo.InvariantCulture)})"
                    : a.Description
            )
            {
                Icon = a.Icon,
            }),
        ];

    /// <summary>The same in a few lines, for the lobby: the count, the newest ones, and the nearest to being done.</summary>
    public static IReadOnlyList<string> AchievementLines(
        string player,
        IReadOnlyList<HomeTeamAchievement> all
    )
    {
        var next = all.Where(a => !a.Completed && a.Progress > 0).Take(4).ToList();
        return
        [
            player,
            AchievementCount(all),
            AchievementPoints(all),
            .. all.Where(a => a.Completed).Take(7 - next.Count).Select(a => $"{ChampionMark} {a.Title}"),
            .. next.Select(a => $"  {a.Title}  {ProgressOf(a)}"),
        ];
    }

    static string ProgressOf(HomeTeamAchievement a) =>
        a.Goal > 1 ? $"{Math.Min(a.Progress, a.Goal):N0} / {a.Goal:N0}" : $"{a.Points} points";

    static string NameOf(HomeTeamScore s) => s.Name.Length > 0 ? s.Name : "Guest";

    /// <summary>The best scores HomeTeam kept.</summary>
    public static IReadOnlyList<ScoreRow> HomeTeam(IReadOnlyList<HomeTeamScore> scores) =>
        [
            .. scores
                .Take(HomeTeamBest)
                .Select(
                    (s, i) =>
                        new ScoreRow(
                            (i + 1).ToString(CultureInfo.InvariantCulture),
                            NameOf(s),
                            s.Score.ToString("N0", CultureInfo.InvariantCulture),
                            s.Time?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? ""
                        )
                ),
        ];

    /// <summary>The same as text in columns, for the lobby.</summary>
    public static IReadOnlyList<string> HomeTeamLines(IReadOnlyList<HomeTeamScore> scores)
    {
        var best = scores.Take(10).ToList();
        var wide = best.Max(s => NameOf(s).Length);
        return
        [
            .. best.Select(
                (s, i) =>
                    $"{i + 1, 2}  {NameOf(s).PadRight(wide)}  "
                    + s.Score.ToString("N0", CultureInfo.InvariantCulture).PadLeft(15)
            ),
        ];
    }

    /// <summary>A downloaded board's lines; one that isn't an entry is shown as it is, as a heading.</summary>
    public static IReadOnlyList<ScoreRow> Board(IReadOnlyList<string> lines)
    {
        List<ScoreRow> rows = [];
        foreach (var line in lines.Select(l => l.Trim()))
        {
            // "<<< Attack From Mars >>>": the window already says which table it is.
            if (line.Length == 0 || line.StartsWith("<<<", StringComparison.Ordinal))
            {
                continue;
            }

            if (Scored().Match(line) is { Success: true } s)
            {
                rows.Add(
                    new(s.Groups[1].Value, s.Groups[3].Value, s.Groups[2].Value, s.Groups[4].Value)
                );
            }
            else if (Cup().Match(line) is { Success: true } c)
            {
                rows.Add(new(c.Groups[1].Value, c.Groups[2].Value, c.Groups[3].Value, ""));
            }
            else
            {
                rows.Add(new("", line, "", ""));
            }
        }

        return rows;
    }

    // 1   586.805.900      PLAYER  2026-12-12 07:52:19   (rank, score, name, date)
    [GeneratedRegex(
        @"^(\d+)\s+(\d[\d.,]*)\s+(.+?)\s+(\d{4}-\d\d-\d\d)(?:\s+\d\d:\d\d(?::\d\d)?)?$"
    )]
    private static partial Regex Scored();

    // 1    ALE 54 (VPA Team)      20.180 Points
    [GeneratedRegex(@"^(\d+)\s+(.+?)\s{2,}(\d[\d.,]* Points)$")]
    private static partial Regex Cup();
}
