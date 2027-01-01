using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VPTableManager.Services;

// VPMU's SPIKE 2 games. VPMU writes the .nv only when the table closes, but the running game keeps two audits in
// memory: the total of all scores and the games finished, with a checksum. They're found by what the .nv says they
// were, and watched. A one-player game adds one game, and its score to the total.
public sealed partial class LiveScores
{
    readonly Spike2Games? spike2;

    LiveScores(string path, Spike2Games spike2, Action<string> log)
    {
        (this.path, this.spike2, this.log) = (path, spike2, log);
        (machine, nv, score, list) = ("", [], _ => null, _ => []);
    }

    LiveSession Spike2Session()
    {
        long? saved = null;
        try
        {
            saved = Spike2Scores.Totals(File.ReadAllBytes(path))?.Games;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        var games = spike2!.Done(saved);
        if (games.Count > 0)
        {
            log(
                "games seen: "
                    + string.Join(
                        "; ",
                        games.Select(g => g.ToString("N0", CultureInfo.InvariantCulture))
                    )
            );
        }

        return new(games, []);
    }

    [SupportedOSPlatform("windows")]
    void FollowSpike2(int id)
    {
        using var vpx = Process.GetProcessById(id);
        var handle = OpenProcess(QueryAndRead, false, id);
        if (handle == 0)
        {
            log("scores aren't followed, Visual Pinball couldn't be opened for reading");
            return;
        }

        try
        {
            var pattern = spike2!.Pattern;
            var places = new List<nint>();
            var audits = new byte[Spike2Games.Length];
            var tries = 0;
            // The game takes a while to start. It has to be found before the first game ends.
            while (!vpx.WaitForExit(places.Count > 0 ? 500 : 10_000))
            {
                if (places.Count == 0)
                {
                    places = FindAll(handle, pattern);
                    if (places.Count > 0)
                    {
                        log("following each game's score");
                    }
                    else if (++tries == 6)
                    {
                        log("scores aren't followed, the game's totals weren't found");
                        return;
                    }

                    continue;
                }

                for (var i = 0; i < places.Count; i++)
                {
                    if (ReadProcessMemory(handle, places[i], audits, audits.Length, out _))
                    {
                        spike2.Read(i, audits);
                    }
                }
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>Everywhere in the process that holds these bytes.</summary>
    [SupportedOSPlatform("windows")]
    static List<nint> FindAll(nint process, byte[] pattern)
    {
        const int Most = 200;
        List<nint> found = [];
        var chunk = new byte[1 << 22];
        nint address = 0;
        var size = Marshal.SizeOf<Region>();
        while (found.Count < Most && VirtualQueryEx(process, address, out var region, size) != 0)
        {
            var end = region.BaseAddress + region.RegionSize;
            if (
                region.State == Committed
                && region.Type != Mapped
                && (region.Protect & Writable) != 0
                && (region.Protect & (Guard | NoCache | WriteCombine)) == 0
            )
            {
                // Overlapped by one byte less than the pattern: each place is found once.
                for (var at = region.BaseAddress; at < end; at += chunk.Length - pattern.Length + 1)
                {
                    var want = (int)Math.Min(chunk.Length, end - at);
                    if (!ReadProcessMemory(process, at, chunk, want, out var got))
                    {
                        continue;
                    }

                    ReadOnlySpan<byte> data = chunk.AsSpan(0, (int)got);
                    for (var from = 0; found.Count < Most; )
                    {
                        var next = data[from..].IndexOf(pattern);
                        if (next < 0)
                        {
                            break;
                        }

                        found.Add(at + from + next);
                        from += next + 1;
                    }
                }
            }

            if (end <= address)
            {
                break;
            }

            address = end;
        }

        return found;
    }
}

/// <summary>
/// Turns the audits as read over and over, in each place they were found, into one score for each one-player game.
/// </summary>
/// <param name="total">The total of all scores before the table started.</param>
/// <param name="games">The games finished before the table started, at least one.</param>
public sealed class Spike2Games(long total, long games)
{
    /// <summary>The total (8 bytes), the games (4) and the checksum (2).</summary>
    public const int Length = 14;

    const int Held = 4; // readings, half a second apart: a game for several players adds them one by one

    sealed record Place((long Total, long Games) Settled)
    {
        public (long Total, long Games) Seen { get; set; } = Settled;
        public int Times { get; set; }
    }

    readonly Dictionary<int, Place> places = [];
    readonly SortedDictionary<long, long> scores = [];

    /// <summary>What the audits hold before the table's first game.</summary>
    public byte[] Pattern
    {
        get
        {
            var bytes = new byte[12];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, total);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)games);
            return bytes;
        }
    }

    /// <param name="place">Which of the places found this was read from.</param>
    public void Read(int place, ReadOnlySpan<byte> audits)
    {
        var sum = 0;
        foreach (var b in audits[..12])
        {
            sum += b;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(audits[12..]) != (ushort)~sum)
        {
            return; // being written, or the memory is something else now
        }

        var now = (
            Total: BinaryPrimitives.ReadInt64LittleEndian(audits),
            Games: (long)BinaryPrimitives.ReadUInt32LittleEndian(audits[8..])
        );
        if (!places.TryGetValue(place, out var at))
        {
            places[place] = at = new((total, games));
        }

        if (now != at.Seen)
        {
            (at.Seen, at.Times) = (now, 1);
        }
        else if (++at.Times == Held && now != at.Settled)
        {
            Count(at.Settled, now);
            places[place] = new(now);
        }
    }

    void Count((long Total, long Games) from, (long Total, long Games) to)
    {
        if (to.Games == from.Games + 1 && to.Total > from.Total)
        {
            scores[to.Games] = to.Total - from.Total;
        }
    }

    /// <summary>The one-player games' scores, first to last.</summary>
    /// <param name="saved">The games finished, as the .nv says after the table closed; null when it doesn't.</param>
    public IReadOnlyList<long> Done(long? saved)
    {
        // The table may have closed before the last change had held.
        foreach (var at in places.Values)
        {
            Count(at.Settled, at.Seen);
        }

        return [.. scores.Where(x => saved == null || x.Key <= saved).Select(x => x.Value)];
    }
}
