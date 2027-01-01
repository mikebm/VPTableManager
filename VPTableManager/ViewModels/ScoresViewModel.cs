using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>One board in the scores window. The world one is filled in once pinemhi.com has answered.</summary>
public sealed partial class ScoreBoard(string tab, string updated, IReadOnlyList<ScoreRow> rows)
    : ObservableObject
{
    public string Tab { get; } = tab;

    /// <summary><see cref="LeaderboardPage.Id"/>.</summary>
    public string Id { get; init; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpdated))]
    public partial string Updated { get; set; } = updated;

    [ObservableProperty]
    public partial IReadOnlyList<ScoreRow> Rows { get; set; } = rows;

    /// <summary>The players to choose from; empty when the board isn't split.</summary>
    public IReadOnlyList<ScorePart> Parts { get; init; } = [];
    public bool HasParts => Parts.Count > 1;

    [ObservableProperty]
    public partial ScorePart? Part { get; set; }

    partial void OnPartChanged(ScorePart? value)
    {
        if (value != null)
        {
            Rows = value.Rows;
        }
    }

    public string Note { get; init; } = "";
    public bool HasNote => Note.Length > 0;

    public bool HasUpdated => Updated.Length > 0;
}

/// <summary>A table's scores window: its boards, one to a tab.</summary>
public sealed record ScoresViewModel(string Table, IReadOnlyList<ScoreBoard> Boards)
{
    const string WorldTab = "WORLD TOP 10";
    const string WorldNote = "World scores come from pinemhi.com, looked up when you open them.";
    const string PinemhiNote = "PINemHi updates this when you play the table.";

    public const string AchievementsTab = "ACHIEVEMENTS";

    const string LocalTab = "ON THIS PC";
    const string PlayersTab = "PLAYER SCORES";

    /// <summary>Open at the achievements, not at the scores.</summary>
    public bool StartAtAchievements { get; init; }

    /// <summary>The tab to open at. For scores: this PC's, else HomeTeam's, else the first that has scores.</summary>
    public int StartIndex
    {
        get
        {
            var tabs = Boards.Select(b => b.Tab).ToList();
            var index = StartAtAchievements
                ? tabs.IndexOf(AchievementsTab)
                : new[]
                {
                    tabs.IndexOf(LocalTab),
                    tabs.IndexOf(PlayersTab),
                    tabs.FindIndex(t => t != AchievementsTab),
                }.FirstOrDefault(i => i >= 0);
            return Math.Max(0, index);
        }
    }
    public string Heading =>
        Boards.Any(b => b.Tab == AchievementsTab) ? "SCORES AND ACHIEVEMENTS" : "HIGH SCORES";

    public ScoreBoard? Local => Boards.FirstOrDefault(b => b.Tab == LocalTab);
    public ScoreBoard? World => Boards.FirstOrDefault(b => b.Tab == WorldTab);

    /// <summary>There are boards besides this PC's and the world's: achievements, PINemHi's, iScored's.</summary>
    public bool HasOthers => Boards.Any(b => b != Local && b != World);

    public bool HasBoards => Boards.Count > 0;
    public bool NoBoards => Boards.Count == 0;

    /// <param name="world">
    /// The table is one to look up: there's a world tab, showing PINemHi's downloaded board until the answer comes.
    /// </param>
    public static ScoresViewModel From(
        string table,
        IReadOnlyList<LeaderboardPage> pages,
        bool world
    )
    {
        List<ScoreBoard> boards =
        [
            .. pages.Select(p => new ScoreBoard(
                // "PINemHi: your best" → "YOUR BEST"; its "world best" is the world tab.
                TabOf(p),
                Leaderboards.When(p),
                p.Rows.Count > 0 ? p.Rows : ScoreRows.Board(p.Lines)
            )
            {
                Id = p.Id,
                Parts = p.Parts,
                Part = p.Parts.FirstOrDefault(),
                Note =
                    p.Title == "PINemHi: world best" ? (world ? WorldNote : "")
                    : p.Title.StartsWith("PINemHi:", StringComparison.Ordinal) ? PinemhiNote
                    : p.Note,
            }),
        ];
        if (world && boards.All(b => b.Tab != WorldTab))
        {
            // Second, after the table's own scores when it has some.
            boards.Insert(
                Math.Min(1, boards.Count),
                new(WorldTab, "", [new("", "Looking it up on pinemhi.com…", "", "")])
                {
                    Note = WorldNote,
                }
            );
        }

        return new(table, boards);
    }

    static string TabOf(LeaderboardPage p) =>
        p.Title == "PINemHi: world best"
            ? WorldTab
            : p.Title[(p.Title.IndexOf(':') + 1)..].Trim().ToUpperInvariant();

    /// <summary>Newer copies of boards with an id that are in the window.</summary>
    public void Update(IReadOnlyList<LeaderboardPage> pages)
    {
        foreach (var p in pages)
        {
            if (Boards.FirstOrDefault(b => b.Id == p.Id) is { } board)
            {
                board.Rows = p.Rows;
                board.Updated = Leaderboards.When(p);
            }
        }
    }

    /// <summary>pinemhi.com's answer; a failure leaves an earlier download on show.</summary>
    public void SetWorld(WorldBoard world)
    {
        if (Boards.FirstOrDefault(b => b.Tab == WorldTab) is not { } board)
        {
            return;
        }

        if (world.Fetched is { } at)
        {
            board.Rows = world.Rows;
            // The game is named: a retheme shows the machine whose ROM it plays.
            board.Updated =
                $"{world.Game} on pinemhi.com, "
                + at.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
        }
        else if (!board.HasUpdated)
        {
            board.Rows = [new("", world.Note, "", "")];
        }
    }
}
