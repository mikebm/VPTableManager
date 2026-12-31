using System.Text.Json;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>One game's new scores for one gameroom.</summary>
/// <param name="User">The gameroom, by the name in its address.</param>
/// <param name="Player">The name they're sent under.</param>
/// <param name="Table">The table's file name, for the log.</param>
/// <param name="Scores">Lowest first.</param>
public sealed record IScoredParcel(
    string User,
    string Player,
    string Table,
    DateTime Made,
    IReadOnlyList<HighScore> Scores
)
{
    // What says which of the gameroom's games is the table's (IScored.GamesFor), as it was when it was played.
    public string GameId { get; init; } = "";
    public string TableFileId { get; init; } = "";
    public Dictionary<string, int>? Picked { get; init; }

    /// <summary>"game id:score" of those that have had an answer, so none is sent twice.</summary>
    public HashSet<string> Answered { get; init; } = [];
}

/// <summary>
/// Scores on their way to iScored. Each parcel is a file from before it's sent until iScored has answered, so one that
/// couldn't go (no connection, the PC switched off) goes later: when the app next starts, or after the next game. The
/// file is held open while its parcel is sent, which keeps another process of the app from sending it too.
/// </summary>
public static class IScoredOutbox
{
    /// <summary>A score older than this has had its chances: the gameroom is gone, or can't be read.</summary>
    static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    static string Dir => Path.Combine(AppSettings.DataDir, "iscored", "unsent");

    /// <summary>
    /// Sends new scores, trying three times for each gameroom. False when some had to be left for later.
    /// </summary>
    public static async Task<bool> SendAsync(
        IReadOnlyList<IScoredParcel> parcels,
        Action<string> log,
        WorldScores.Fetch? fetch = null,
        Func<TimeSpan, Task>? wait = null
    )
    {
        // All of them are on disk before the first goes: that one can take a while.
        var held = parcels.Select(p => (Parcel: p, File: Create(p, log))).ToList();
        var all = true;
        foreach (var (parcel, file) in held)
        {
            all &= await SendAsync(parcel, file, 3, log, fetch, wait ?? Task.Delay);
        }

        return all;
    }

    /// <summary>Tries once more to send what couldn't go before. Never throws.</summary>
    public static async Task ResendAsync(
        AppSettings s,
        Action<string> log,
        WorldScores.Fetch? fetch = null
    )
    {
        try
        {
            if (!s.IScoredEnabled || !Directory.Exists(Dir))
            {
                return;
            }

            List<(IScoredParcel Parcel, FileStream File)> held = [];
            foreach (var path in Directory.GetFiles(Dir, "*.json"))
            {
                if (Open(path) is not { } file)
                {
                    continue; // being sent
                }

                var parcel = Read(file);
                if (
                    parcel != null
                    && DateTime.UtcNow - parcel.Made < MaxAge
                    && s.IScoredRooms.Contains(parcel.User, StringComparer.OrdinalIgnoreCase)
                )
                {
                    held.Add((parcel, file));
                    continue;
                }

                if (parcel != null)
                {
                    log(
                        $"{parcel.Table}: iScored: a score that couldn't be sent to {parcel.User} was dropped, it's too old or the gameroom was removed"
                    );
                }

                Discard(file, log);
            }

            foreach (var (parcel, file) in held.OrderBy(x => x.Parcel.Made))
            {
                await SendAsync(parcel, file, 1, log, fetch, Task.Delay);
            }
        }
        catch (Exception e)
        {
            log("iScored: couldn't send the scores left from before: " + e.Message);
        }
    }

    /// <summary>True when there's nothing left to send. Lets go of the file, and deletes it then.</summary>
    static async Task<bool> SendAsync(
        IScoredParcel parcel,
        FileStream? file,
        int attempts,
        Action<string> log,
        WorldScores.Fetch? fetch,
        Func<TimeSpan, Task> wait
    )
    {
        void Say(string line) => log($"{parcel.Table}: iScored: {line}");
        var finished = false;
        try
        {
            for (var attempt = 1; !finished; attempt++)
            {
                try
                {
                    await SendOnceAsync(parcel, file, Say, fetch);
                    finished = true;
                }
                catch (Exception e) when (IScored.IsNoAnswer(e))
                {
                    if (attempt >= attempts || e is InvalidDataException)
                    {
                        Say(
                            $"couldn't send to {parcel.User}: {e.Message}"
                                + (file != null ? " It's kept, and tried again later" : "")
                        );
                        break;
                    }

                    // The second wait is longer than the minute iScored counts its limit of requests over.
                    await wait(TimeSpan.FromSeconds(attempt == 1 ? 5 : 65));
                }
            }
        }
        catch (Exception e)
        {
            Say($"{parcel.User}: {e.Message}"); // the other gamerooms still get theirs
        }

        if (finished && file != null)
        {
            Discard(file, log);
        }
        else
        {
            file?.Dispose();
        }

        return finished;
    }

    static async Task SendOnceAsync(
        IScoredParcel parcel,
        FileStream? file,
        Action<string> say,
        WorldScores.Fetch? fetch
    )
    {
        // Read again each time: a send that got no answer may have arrived, and then the score is there.
        var room = await IScored.ReadAsync(parcel.User, fetch);
        var games = IScored.GamesFor(
            room,
            new TableManifest
            {
                GameId = parcel.GameId,
                TableFileId = parcel.TableFileId,
                IScoredGames = parcel.Picked,
            }
        );
        if (games.Count == 0)
        {
            say($"nothing sent to {room.Name}, it has no game for this table");
            return;
        }

        var sent = false;
        foreach (var game in games)
        {
            // Lowest first, so a game that keeps several scores gets them all; else only the best.
            var scores =
                game.ManyScoresEach ? parcel.Scores
                : game.Ascending ? parcel.Scores.Take(1)
                : parcel.Scores.TakeLast(1);
            foreach (var x in scores)
            {
                var key = $"{game.Id}:{x.Score}";
                if (parcel.Answered.Contains(key))
                {
                    continue;
                }

                var result = await IScored.SubmitAsync(
                    room,
                    game,
                    parcel.Player,
                    x.Initials,
                    x.Score,
                    fetch
                );
                parcel.Answered.Add(key);
                Write(file, parcel);
                sent |= result.Sent;
                say($"{x.Score:N0} to {game.Name} in {room.Name}: {result.Message}");
            }
        }

        if (sent)
        {
            try
            {
                await IScored.ReadAsync(parcel.User, fetch); // for the boards
            }
            catch (Exception e) when (IScored.IsNoAnswer(e))
            { /* they're read again when they're opened */
            }
        }
    }

    // ---- Files ----

    /// <summary>Null when it can't be kept: it's sent all the same, only not again later.</summary>
    static FileStream? Create(IScoredParcel parcel, Action<string> log)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var file = Hold(Path.Combine(Dir, $"{Guid.NewGuid():N}.json"), FileMode.CreateNew);
            Write(file, parcel);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log($"{parcel.Table}: iScored: couldn't keep a copy of the score: {e.Message}");
            return null;
        }
    }

    static FileStream? Open(string path)
    {
        try
        {
            return Hold(path, FileMode.Open);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Shared for deleting only, so it can be deleted before it's let go.
    static FileStream Hold(string path, FileMode mode) =>
        new(path, mode, FileAccess.ReadWrite, FileShare.Delete);

    static IScoredParcel? Read(FileStream file)
    {
        try
        {
            return JsonSerializer.Deserialize<IScoredParcel>(file);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return null; // cut off while it was written
        }
    }

    static void Write(FileStream? file, IScoredParcel parcel)
    {
        if (file == null)
        {
            return;
        }

        try
        {
            file.SetLength(0);
            JsonSerializer.Serialize(file, parcel);
            file.Flush(flushToDisk: true);
        }
        catch (IOException)
        { /* the score still goes */
        }
    }

    static void Discard(FileStream file, Action<string> log)
    {
        try
        {
            using (file)
            {
                File.Delete(file.Name);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log($"iScored: couldn't delete {file.Name}: {e.Message}");
        }
    }
}
