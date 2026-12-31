using System.Diagnostics;
using System.Text.RegularExpressions;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>
/// iScored for one game played: the table's high scores are read before VPX starts and again once it has closed, and
/// those that are a sending profile's (<see cref="GameScores"/>) go to the gamerooms that have the table. On a thread of its own, which keeps
/// this process alive until they've gone.
/// </summary>
public sealed partial class IScoredSession
{
    readonly AppSettings settings;
    readonly InstalledTable table;
    readonly IReadOnlyList<HighScores.Snapshot> before;

    // As when the table started: the player can be switched while it runs.
    readonly IReadOnlyList<Profile> profiles;
    readonly Profile? current;
    readonly Action<string> log; // with the table's name before each line
    readonly Action<string> logAll;

    IScoredSession(AppSettings s, InstalledTable table, Action<string> log)
    {
        settings = s;
        this.table = table;
        logAll = log;
        this.log = line => log($"{Path.GetFileName(table.TablePath)}: iScored: {line}");
        before = HighScores.TakeSnapshots(table);
        profiles = UserProfiles.All(s);
        current = UserProfiles.Current(s);
    }

    /// <summary>Before VPX starts. Null when iScored takes no part in this game. Never throws.</summary>
    public static IScoredSession? Begin(
        AppSettings s,
        string vpx,
        TableManifest? manifest,
        Action<string> log
    )
    {
        if (!s.IScoredEnabled || manifest == null || manifest.IScoredOff)
        {
            return null;
        }

        var table = new InstalledTable(manifest, vpx, Path.GetDirectoryName(vpx)!);
        if (!table.IsVpx)
        {
            return null;
        }

        if (IScored.Missing(s) is { } missing)
        {
            log(
                $"iScored: scores aren't sent, {missing} (Setup → Profiles, or Leaderboards for gamerooms)"
            );
            return null;
        }

        return new(s, table, log);
    }

    /// <summary>The game is running: its new scores are sent once this process exits.</summary>
    public void Watch(Process game, LiveScores? live = null)
    {
        Process? vpx = null;
        try
        {
            vpx = Process.GetProcessById(game.Id); // a handle of its own: the caller disposes theirs
        }
        catch (ArgumentException) { } // already gone

        new Thread(() =>
        {
            try
            {
                using (vpx)
                {
                    vpx?.WaitForExit();
                }

                if (SendAsync(live?.Games()).GetAwaiter().GetResult())
                {
                    IScoredOutbox.ResendAsync(settings, logAll).GetAwaiter().GetResult();
                }
            }
            catch (Exception e)
            {
                log(e.Message);
            }
        })
        {
            Name = "iScored",
            IsBackground = false,
        }.Start();
    }

    /// <summary>False when iScored couldn't be reached, and scores were left for later.</summary>
    async Task<bool> SendAsync(IReadOnlyList<long>? games)
    {
        var afterAll = HighScores.TakeSnapshots(table);
        if (afterAll is not [{ Scores.Count: > 0 } after, ..])
        {
            log("nothing sent, this table's high scores can't be read");
            return true;
        }

        // The machine's own list comes with scores in it, which nobody here made.
        if (before.FirstOrDefault(x => x.Path == after.Path) is not { Scores.Count: > 0 } had)
        {
            log(
                "nothing sent, there were no high scores to compare with from before this game. Scores from the next game on are sent"
            );
            return true;
        }

        var played = GameScores.Of(this.before, afterAll, profiles, current, games);
        var mine = played.Where(x => IScored.Sends(x.Player)).GroupBy(x => x.Player).ToList();
        if (mine.Count == 0)
        {
            var added = Added(had.Scores, after.Scores);
            log(
                played.Count > 0 ? "nothing sent, the player's scores aren't sent to iScored"
                : added.Count == 0 ? "no new high score"
                : "nothing sent, the new high scores have other initials: "
                    + string.Join(", ", added.Select(x => $"\"{x.Initials.Trim()}\"").Distinct())
            );
            return true;
        }

        return await IScoredOutbox.SendAsync(
            [
                .. from player in mine
                from user in settings.IScoredRooms
                select new IScoredParcel(
                    user,
                    player.Key.Scoreboard,
                    Path.GetFileName(table.TablePath),
                    DateTime.UtcNow,
                    [.. player.Select(x => x.Score)]
                )
                {
                    GameId = table.Manifest.GameId,
                    TableFileId = table.Manifest.TableFileId,
                    Picked = table.Manifest.IScoredGames,
                },
            ],
            logAll
        );
    }

    /// <summary>The scores that weren't in the list before, lowest first.</summary>
    public static IReadOnlyList<HighScore> Added(
        IReadOnlyList<HighScore> before,
        IReadOnlyList<HighScore> after
    )
    {
        // By score and initials: a new one moves the others down, so the same score gets another label.
        var had = before.Select(x => (x.Initials, x.Score)).ToHashSet();
        return
        [
            .. after
                .Where(x =>
                    x.Score > 0
                    && !OtherList().IsMatch(x.Label)
                    && !had.Contains((x.Initials, x.Score))
                )
                .DistinctBy(x => (x.Initials, x.Score))
                .OrderBy(x => x.Score),
        ];
    }

    public static IReadOnlyList<HighScore> Mine(
        IReadOnlyList<HighScore> scores,
        IReadOnlyList<string> initials
    ) => [.. scores.Where(x => initials.Contains(x.Initials.Trim().ToUpperInvariant()))];

    // Lists some machines keep beside the high scores, which aren't scores of a normal game.
    [GeneratedRegex("buy-?in|best agent|river master", RegexOptions.IgnoreCase)]
    private static partial Regex OtherList();
}
