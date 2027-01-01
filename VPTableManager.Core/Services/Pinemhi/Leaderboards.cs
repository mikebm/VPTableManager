using System.Globalization;
using VPTableManager.Lobby;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>One board of a table's scores, to show in the lobby or the manager.</summary>
/// <param name="Updated">When PINemHi last downloaded it, or HomeTeam wrote it; null for the table's own scores.</param>
public sealed record LeaderboardPage(string Title, IReadOnlyList<string> Lines, DateTime? Updated)
{
    /// <summary>Tells boards apart that can have the same title; "" for those that can't.</summary>
    public string Id { get; init; } = "";

    /// <summary>The table's own entries or HomeTeam's, all of them; empty for PINemHi's boards, which are only text.</summary>
    public IReadOnlyList<ScoreRow> Rows { get; init; } = [];

    /// <summary>The same board for each player, player 1 first; empty when it isn't split.</summary>
    public IReadOnlyList<ScorePart> Parts { get; init; } = [];

    /// <summary>Where the scores come from, when that needs saying.</summary>
    public string Note { get; init; } = "";
}

/// <summary>One player's part of a board.</summary>
public sealed record ScorePart(string Name, IReadOnlyList<ScoreRow> Rows);

/// <summary>
/// A table's boards: the scores in its own memory, HomeTeam's achievements and scores, then what PINemHi's monitor last
/// downloaded for its ROM, and the iScored gamerooms as last read. Nothing is fetched here; the files change when a game is played.
/// </summary>
public static class Leaderboards
{
    public const string LocalTitle = "On this PC";

    static readonly (string Folder, string Title)[] Online =
    [
        ("TOP10_Personal", "PINemHi: your best"),
        ("TOP10_Best", "PINemHi: world best"),
        ("TOP10_Friends", "PINemHi: friends"),
        ("TOP10_Cup", "PINemHi: cup standings"),
        ("TOP10_Personal_5min", "PINemHi: your best, 5 minutes"),
        ("TOP10_Best_5min", "PINemHi: world best, 5 minutes"),
        ("TOP10_Friends_5min", "PINemHi: friends, 5 minutes"),
        ("TOP10_Cup_5min", "PINemHi: cup standings, 5 minutes"),
        ("TOP10_Personal_Specials", "PINemHi: your specials"),
    ];

    /// <summary>The lobby's boards: the current player's best on the table, when they have one, then the rest.</summary>
    public static IReadOnlyList<LeaderboardPage> WithBest(AppSettings s, InstalledTable table)
    {
        var pages = Read(s, table);
        return Best(s, table) is var (name, score)
            ? [new("Best", [name, score], null), .. pages]
            : pages;
    }

    /// <summary>
    /// The manager's scores window: the current player's best heads this PC's board, whether or not it made the
    /// machine's list.
    /// </summary>
    public static IReadOnlyList<LeaderboardPage> ForWindow(AppSettings s, InstalledTable table)
    {
        var pages = Read(s, table);
        if (Best(s, table) is not var (name, score))
        {
            return pages;
        }

        var local = pages.FirstOrDefault(p => p.Title == LocalTitle);
        var mine = new LeaderboardPage(LocalTitle, [name, score, .. local?.Lines ?? []], null)
        {
            Rows = [new("", name, score, ""), .. local?.Rows ?? []],
        };
        return [mine, .. pages.Where(p => p != local)];
    }

    /// <summary>"YOUR BEST" and the current player's best score on the table; null when there's none.</summary>
    public static (string Name, string Score)? Best(AppSettings s, InstalledTable table)
    {
        if (!table.IsVpx || UserProfiles.Current(s) is not { } player)
        {
            return null;
        }

        var best = GameScores.Best(
            player,
            HighScores.Read(table),
            PlayStats.Load(),
            table.TablePath
        );
        return best > 0
            ? (
                player.IsOwner ? "YOUR BEST" : $"{player.Name.ToUpperInvariant()}'S BEST",
                best.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
            )
            : null;
    }

    /// <summary>Every board there is for a table; empty when there's nothing to show. Reads files.</summary>
    public static IReadOnlyList<LeaderboardPage> Read(AppSettings s, InstalledTable table)
    {
        List<LeaderboardPage> pages = [];
        var scores = table.IsVpx ? HighScores.Read(table) : [];
        if (LobbyText.HighScoreLines(scores) is { Count: > 0 } local)
        {
            pages.Add(new(LocalTitle, local, null) { Rows = ScoreRows.Local(scores) });
        }

        pages.AddRange(HomeTeamPages(s, table));
        pages.AddRange(PinemhiPages(s, table));
        pages.AddRange(IScored.Pages(s, table));
        return pages;
    }

    /// <summary>
    /// The default player's achievements, and the best scores of every player, from HomeTeam. None for a table it
    /// doesn't cover.
    /// </summary>
    public static IReadOnlyList<LeaderboardPage> HomeTeamPages(
        AppSettings s,
        InstalledTable table
    ) => FromHomeTeam(s, table, HomeTeamPages) ?? [];

    /// <summary>
    /// "12 of 45" for the default player in each table, and a summary: the newest ones, and the nearest to
    /// being done. "" where HomeTeam has nothing. Reads HomeTeam's files once for all the tables.
    /// </summary>
    public static IReadOnlyList<(string Count, string Summary)> AchievementCounts(
        AppSettings s,
        IReadOnlyList<TableManifest> tables
    )
    {
        var titles = tables.Select(HomeTeam.TitleFor).ToList();
        IReadOnlyDictionary<string, IReadOnlyList<HomeTeamAchievement>>? all = null;
        var player = "";
        try
        {
            if (titles.Any(t => t != null) && HomeTeam.Data(s) is { } data)
            {
                all = data.DefaultPlayers(titles.OfType<string>());
                player = HomeTeamData.DefaultOf(data.Players())?.Name ?? "";
            }
        }
        catch (Exception e) when (CantRead(e)) { } // Setup says why
        return
        [
            .. titles.Select(t =>
                t != null && all?.GetValueOrDefault(t) is { Count: > 0 } list
                    ? (
                        $"{list.Count(a => a.Completed)} of {list.Count}",
                        string.Join('\n', ScoreRows.AchievementLines(player, list))
                    )
                    : ("", "")
            ),
        ];
    }

    static bool CantRead(Exception e) =>
        e
            is IOException
                or UnauthorizedAccessException
                or InvalidDataException
                or System.Text.Json.JsonException;

    static T? FromHomeTeam<T>(
        AppSettings s,
        InstalledTable table,
        Func<HomeTeamData, string, T?> read
    )
        where T : class
    {
        if (HomeTeam.TitleFor(table.Manifest) is not { } title || HomeTeam.Data(s) is not { } data)
        {
            return null;
        }

        try
        {
            return read(data, title);
        }
        catch (Exception e) when (CantRead(e))
        {
            return null; // a file of HomeTeam's that can't be read: Setup says so
        }
    }

    static List<LeaderboardPage> HomeTeamPages(HomeTeamData data, string title)
    {
        List<LeaderboardPage> pages = [];
        var updated = data.Changed() ?? DateTime.Now;
        var players = data.Players();
        var first = HomeTeamData.DefaultOf(players);
        // One player's list is long enough, so each has a tab.
        List<HomeTeamPlayer> split =
            players.Count > 1 ? [.. players.OrderBy(p => p == first ? 0 : 1)] : [];
        if (
            first is { } player
            && data.Achievements(title, player.Uuid ?? "") is { Count: > 0 } all
        )
        {
            pages.Add(
                new("Achievements", ScoreRows.AchievementLines(player.Name, all), updated)
                {
                    Rows = ScoreRows.Achievements(player.Name, all),
                    Parts =
                    [
                        .. split.Select(p => new ScorePart(
                            p.Name,
                            ScoreRows.Achievements(p.Name, data.Achievements(title, p.Uuid ?? ""))
                        )),
                    ],
                }
            );
        }
        var scores = data.ScoresFor(title);
        if (scores.Count > 0)
        {
            pages.Add(
                new("Player scores", ScoreRows.HomeTeamLines(scores), updated)
                {
                    Rows = ScoreRows.HomeTeam(scores),
                    Parts =
                        split.Count == 0
                            ? []
                            : [new("Everyone", ScoreRows.HomeTeam(scores)), .. ScoresOf()],
                    Note =
                        "Finished games kept by HomeTeam. The game's high score table is separate.",
                }
            );
        }
        return pages;

        IEnumerable<ScorePart> ScoresOf() =>
            split
                .Select(p => new ScorePart(
                    p.Name,
                    ScoreRows.HomeTeam([
                        .. scores.Where(x =>
                            x.Uuid.Length > 0
                            && x.Uuid.Equals(p.Uuid, StringComparison.OrdinalIgnoreCase)
                        ),
                    ])
                ))
                .Where(p => p.Rows.Count > 0);
    }

    /// <summary>PINemHi's boards for a table it's in use for; none otherwise.</summary>
    public static IReadOnlyList<LeaderboardPage> PinemhiPages(AppSettings s, InstalledTable table)
    {
        if (!Pinemhi.Shows(s, table))
        {
            return [];
        }

        List<LeaderboardPage> pages = [];
        var boards = Pinemhi.BoardsDir(s.PinemhiDir);
        var names = table.Manifest.RomNames.ToList();
        if (Pinemhi.RomlessName(table.TablePath) is { } romless)
        {
            names.Add(romless);
        }

        foreach (var (folder, title) in Online)
        {
            var cup = folder.Contains("Cup", StringComparison.Ordinal);
            var files = cup
                ? [Path.Combine(boards, folder, "cup.txt")]
                : names.Select(r => Path.Combine(boards, folder, r + ".txt"));
            var file = files
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (file != null && Lines(file) is { Count: > 0 } lines)
            {
                pages.Add(new(title, lines, File.GetLastWriteTime(file)));
            }
        }

        return pages;
    }

    /// <summary>"updated 12 Dec 18:50", or nothing for the table's own scores.</summary>
    public static string When(LeaderboardPage page) =>
        page.Updated is { } at
            ? "updated " + at.ToString("d MMM HH:mm", CultureInfo.InvariantCulture)
            : "";

    /// <summary>A board's text without its "PINEMHI ONLINE LEADERBOARD" heading and blank ends.</summary>
    internal static IReadOnlyList<string> Lines(string file)
    {
        string text;
        try
        {
            text = PlayStats.ReadShared(file) ?? ""; // the monitor may be writing it
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        if (text.Contains("NOT SUPPORTED", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var lines = text.ReplaceLineEndings("\n")
            .Split('\n')
            .Select(l => l.TrimEnd())
            .SkipWhile(l => l.Length == 0 || l.StartsWith("PINEMHI", StringComparison.Ordinal))
            .ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }
}
