namespace VPTableManager.Services;

/// <summary>A score made in one game, and whose it is.</summary>
public sealed record ProfileScore(Profile Player, HighScore Score);

/// <summary>Whose the scores of one game are, from the table's scores before and after it.</summary>
public static class GameScores
{
    /// <param name="current">Who was playing when the table started; null for a guest.</param>
    /// <param name="played">What was seen while they were played (<see cref="LiveScores"/>).</param>
    public static IReadOnlyList<ProfileScore> Of(
        IReadOnlyList<HighScores.Snapshot> before,
        IReadOnlyList<HighScores.Snapshot> after,
        IReadOnlyList<Profile> profiles,
        Profile? current,
        LiveSession? played = null
    )
    {
        if (
            after is not [var now, ..]
            || before.FirstOrDefault(x => x.Path == now.Path) is not { } had
        )
        {
            return [];
        }

        // With no list to compare with, the machine's own entries would look new.
        // A list whose best has gone down was reset: what's on it wasn't made now.
        var reset =
            now.Scores.Count > 0
            && had.Scores.Count > 0
            && now.Scores.Max(x => x.Score) < had.Scores.Max(x => x.Score);
        var added =
            had.Scores.Count > 0 && !reset
                ? IScoredSession.Added(had.Scores, [.. now.Scores, .. played?.Listed ?? []])
                : [];
        List<ProfileScore> result = [];
        foreach (var score in added)
        {
            var initials = UserProfiles.InitialsKey(score.Initials);
            if (profiles.FirstOrDefault(p => p.InitialsList.Contains(initials)) is { } owner)
            {
                result.Add(new(owner, score));
            }
        }

        // A score too low for the machine's list is asked no initials: it's the current player's. The best of those
        // played is kept.
        if (current != null)
        {
            // Already counted above when it's on the list under a profile's initials. Under initials nobody has,
            // it's someone else's, unless the current player hasn't given theirs: then there's no telling.
            bool Taken(long score) =>
                added.Any(x =>
                    x.Score == score
                    && (
                        current.InitialsList.Count > 0
                        || profiles.Any(p =>
                            p.InitialsList.Contains(UserProfiles.InitialsKey(x.Initials))
                        )
                    )
                );
            // A number already on the list before may be the machine showing it, not a game.
            var best = (played?.Games ?? [])
                .Where(score => had.Scores.All(x => x.Score != score))
                .Append(HighScores.NewLastScore(before, after) ?? 0)
                .Where(score => score > 0 && !Taken(score))
                .DefaultIfEmpty()
                .Max();
            if (best > 0)
            {
                var initials = current.InitialsList.Count > 0 ? current.InitialsList[0] : "";
                result.Add(new(current, new("Last game", initials, best)));
            }
        }

        return [.. result.OrderBy(x => x.Score.Score)];
    }

    /// <summary>Keeps the game's scores for the cards. Throws when the stats can't be saved.</summary>
    public static void Record(
        string tablePath,
        IReadOnlyList<ProfileScore> scores,
        string? statsPath = null
    )
    {
        if (scores.Count > 0)
        {
            PlayStats.Mutate(
                st =>
                {
                    foreach (var x in scores)
                    {
                        st.RecordScore(tablePath, x.Score.Score, x.Player.Id);
                    }
                },
                statsPath
            );
        }
    }

    /// <summary>
    /// The score of a table's last game, when a profile could still take it as theirs: no profile has it, on the
    /// machine's list or recorded, and it beats the player's best. Null otherwise.
    /// </summary>
    public static long? PastScore(
        HighScores.Snapshot latest,
        IReadOnlyList<Profile> profiles,
        Profile player,
        PlayStats stats,
        string tablePath
    )
    {
        var score = latest.LastScore;
        var taken = profiles.Any(p => stats.BestScoreOf(tablePath, p.Id) == score);
        // On the list under initials: theirs counts already, and anyone else's isn't to be had.
        taken |= latest.Scores.Any(x => x.Score == score && x.Initials.Trim().Length > 0);
        return score > 0 && !taken && score > Best(player, latest.Scores, stats, tablePath)
            ? score
            : null;
    }

    /// <summary>A player's best on a table: from games played here, and the list's entries with their initials.</summary>
    public static long Best(
        Profile player,
        IReadOnlyList<HighScore> board,
        PlayStats stats,
        string tablePath
    ) =>
        IScoredSession
            .Mine(board, player.InitialsList)
            .Select(x => x.Score)
            .Append(stats.BestScoreOf(tablePath, player.Id))
            .Max();
}
