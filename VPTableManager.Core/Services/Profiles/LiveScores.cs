using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>
/// The scores of each game played while a ROM table runs, not only the last: PinMAME's copy of the machine's memory
/// is found inside Visual Pinball and read (never written) as the games go. When it can't be found, the score file
/// read after the game is all there is.
/// </summary>
public sealed partial class LiveScores
{
    static readonly ConcurrentDictionary<int, LiveScores> Running = new();

    readonly string path; // the score file
    readonly string machine; // what a pointer to the memory is remembered under
    bool byPointer;
    readonly byte[] nv; // the saved memory, as it was before the game
    readonly long before;
    readonly Func<byte[], long?> score; // reads player 1's score out of the memory
    readonly Func<byte[], IReadOnlyList<HighScore>> list; // and the high score list
    readonly Action<string> log;
    readonly List<Place> places = [];
    Thread? thread;

    sealed record Place(nint At, GameFinals Game)
    {
        public byte[]? First { get; set; }
        public bool Changed { get; set; }
        public HashSet<HighScore> Sampled { get; set; } = [];

        /// <summary>List entries seen twice running, by score: the latest initials for it.</summary>
        public Dictionary<long, HighScore> Listed { get; } = [];
    }

    LiveScores(
        string path,
        string machine,
        byte[] nv,
        long before,
        Func<byte[], long?> score,
        Func<byte[], IReadOnlyList<HighScore>> list,
        Action<string> log
    )
    {
        (this.path, this.machine, this.nv, this.before) = (path, machine, nv, before);
        (this.score, this.list, this.log) = (score, list, log);
    }

    /// <summary>
    /// Before VPX starts. Null when there's nothing to follow: a guest, no saved scores to know the memory by, or a
    /// map that doesn't say where the score is. Never throws.
    /// </summary>
    public static LiveScores? Prepare(
        AppSettings s,
        string vpx,
        TableManifest? manifest,
        Action<string> log
    )
    {
        try
        {
            if (!OperatingSystem.IsWindows() || manifest == null || UserProfiles.Current(s) == null)
            {
                return null;
            }

            var table = new InstalledTable(manifest, vpx, Path.GetDirectoryName(vpx)!);
            if (HighScores.TakeSnapshots(table) is not [var latest, ..])
            {
                return null;
            }

            if (Spike2Scores.IsNvram(latest.Path))
            {
                // With no game finished yet there's nothing to know the totals by.
                return Spike2Scores.Totals(File.ReadAllBytes(latest.Path)) is var (total, games)
                    && games > 0
                    ? new(
                        latest.Path,
                        new Spike2Games(total, games),
                        line => log($"{Path.GetFileName(vpx)}: {line}")
                    )
                    : null;
            }

            if (
                HighScores.MapFor(Path.GetFileNameWithoutExtension(latest.Path))
                is not var (map, platform)
            )
            {
                return null;
            }

            var name = Path.GetFileName(vpx);
            var score = HighScores.LastScoreDecoder(map, platform);
            var nv = File.ReadAllBytes(latest.Path);
            // A map whose place for the score isn't in the saved memory can't be followed.
            return score(nv) == null
                ? null
                : new(
                    latest.Path,
                    (string?)JsonNode.Parse(map)?["_metadata"]?["platform"]
                        ?? Path.GetFileNameWithoutExtension(latest.Path),
                    nv,
                    latest.LastScore,
                    score,
                    memory => HighScores.Decode(map, platform, memory, champions: false),
                    line => log($"{name}: {line}")
                );
        }
        catch (Exception e)
        {
            log($"{Path.GetFileName(vpx)}: scores aren't followed: {e.Message}");
            return null;
        }
    }

    /// <summary>The table is running: follow it until it closes.</summary>
    public void Watch(Process game)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var id = game.Id;
        thread = new Thread(() =>
        {
            try
            {
                if (spike2 != null)
                {
                    FollowSpike2(id);
                }
                else
                {
                    Follow(id);
                }
            }
            catch (Exception e)
            {
                log("scores aren't followed: " + e.Message);
            }
        })
        {
            Name = "Live scores",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal, // never ahead of the table
        };
        Running[id] = this;
        thread.Start();
    }

    /// <summary>What a table that has closed was seen to score; null when it wasn't followed.</summary>
    public static LiveSession? Of(Process game) =>
        Running.TryRemove(game.Id, out var live) ? live.Session() : null;

    /// <summary>A table that isn't followed: nothing left under its process id is its own.</summary>
    public static void Forget(Process game) => Running.TryRemove(game.Id, out _);

    /// <summary>
    /// Waits for the table to have closed. Only readings that end as the score file does are trusted: anything else
    /// was a copy, or memory that had been given to something else.
    /// </summary>
    public LiveSession? Session()
    {
        // The local record and iScored both ask, on their own threads: read and logged once.
        lock (sessionLock)
        {
            if (!sessionRead)
            {
                session = ReadSession();
                sessionRead = true;
            }

            return session;
        }
    }

    readonly Lock sessionLock = new();
    LiveSession? session;
    bool sessionRead;

    LiveSession? ReadSession()
    {
        if (thread?.Join(TimeSpan.FromSeconds(10)) == false)
        {
            return null;
        }

        if (spike2 != null)
        {
            return Spike2Session();
        }

        long? saved;
        try
        {
            saved = score(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var trusted = places.Where(p => saved is { } last && p.Game.Ends(last)).ToList();
        if (trusted.Count == 0 && places.Any(p => p.Game.HasReadings))
        {
            log("the score followed doesn't match the saved one, so only the saved one counts");
        }

        List<long> games = [.. trusted.SelectMany(p => p.Game.Done())];
        // What led to the wrong memory isn't worth keeping.
        if (byPointer && trusted.Count == 0 && places.Any(p => p.Game.HasReadings))
        {
            Remember([]);
        }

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

        return new(games, [.. trusted.SelectMany(p => p.Listed.Values)]);
    }

    [SupportedOSPlatform("windows")]
    void Follow(int id)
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
            var searching = new Stopwatch(); // the searching only, not the waiting
            var (tries, wholeSearched) = (0, false);
            var memory = new byte[nv.Length];
            var reads = 0;
            var again = 0;
            var remembered = Pointers().GetValueOrDefault(machine);
            var quick = remembered != null;
            var waited = 0; // seconds spent on the remembered pointer
            var learned = false;
            // The machine takes a while to start up.
            while (
                !vpx.WaitForExit(
                    places.Count > 0 ? 500
                    : quick ? 1000
                    : 10_000
                )
            )
            {
                if (places.Count == 0)
                {
                    if (quick)
                    {
                        waited++;
                        if (Follow(vpx, handle, remembered!) is { } known)
                        {
                            byPointer = true;
                            places.Add(new Place(known, new GameFinals(before)));
                            log($"following each game's score (remembered pointer, {waited} s)");
                        }
                        else if (waited == 30)
                        {
                            quick = false;
                            log("the remembered pointer led nowhere, searching");
                        }

                        continue;
                    }

                    if (tries == 6 || searching.Elapsed > TimeSpan.FromMinutes(1))
                    {
                        log("scores aren't followed, the machine's memory wasn't found");
                        return;
                    }

                    searching.Start();
                    var found = Find(handle, nv, aligned: true);
                    // Once, in case this memory doesn't start on an 8-byte boundary.
                    if (found.Count == 0 && ++tries >= 3 && !wholeSearched)
                    {
                        found = Find(handle, nv, aligned: false);
                        wholeSearched = true;
                    }

                    searching.Stop();
                    if (found.Count > 0)
                    {
                        places.AddRange(found.Select(at => new Place(at, new GameFinals(before))));
                        log(
                            $"following each game's score (found in {searching.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s)"
                        );
                    }

                    continue;
                }

                // Only memory that is changing is the running machine's, so worth a pointer to.
                if (++reads >= 20 && !learned && !byPointer && places.Any(p => p.Changed))
                {
                    learned = true;
                    var pointers = places
                        .Where(p => p.Changed)
                        .SelectMany(p => PointersTo(vpx, handle, p.At))
                        .ToList();
                    Remember(pointers);
                    log(
                        pointers.Count > 0
                            ? $"remembered {pointers.Count} pointer(s) to the score, so the next start needn't search"
                            : "no pointer to the score's memory in PinMAME, so it's searched for each time"
                    );
                }

                foreach (var place in places)
                {
                    // Memory that no longer looks like the machine's has been given to something else.
                    if (
                        !ReadProcessMemory(handle, place.At, memory, memory.Length, out _)
                        || Alike(memory, nv) <= nv.Length / 2
                    )
                    {
                        continue;
                    }

                    place.First ??= [.. memory];
                    place.Changed = place.Changed || !memory.AsSpan().SequenceEqual(place.First);
                    if (score(memory) is { } reading)
                    {
                        place.Game.Read(reading);
                    }

                    if (reads % 4 == 0)
                    {
                        var now = list(memory).ToHashSet();
                        foreach (var entry in now.Where(place.Sampled.Contains))
                        {
                            place.Listed[entry.Score] = entry;
                        }

                        place.Sampled = now;
                    }
                }

                // A running machine's memory keeps changing: none that does means only dead copies were found.
                if (reads == 60 && again < 2 && places.All(p => !p.Changed))
                {
                    (again, reads, tries, quick, byPointer) = (again + 1, 0, 0, false, false);
                    places.Clear();
                }
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    static int Alike(byte[] a, byte[] b)
    {
        var (same, i) = (0, 0);
        for (; i <= a.Length - Vector256<byte>.Count; i += Vector256<byte>.Count)
        {
            var equal = Vector256.Equals(Vector256.Create(a, i), Vector256.Create(b, i));
            same += BitOperations.PopCount(equal.ExtractMostSignificantBits());
        }

        for (; i < a.Length; i++)
        {
            same += a[i] == b[i] ? 1 : 0;
        }

        return same;
    }

    /// <summary>
    /// Where the process holds memory like the saved one. Telling 8-byte pieces of the file are looked for, and each
    /// find points to where the whole would start, so bytes that have changed since don't matter.
    /// </summary>
    /// <param name="aligned">
    /// Only whole 8-byte words, for memory that starts on an 8-byte boundary: an eighth of the looking.
    /// </param>
    [SupportedOSPlatform("windows")]
    static List<nint> Find(nint process, byte[] nv, bool aligned)
    {
        var step = aligned ? 8 : 1;
        var pieces = new Dictionary<ulong, int>();
        var seen = new HashSet<ulong>();
        for (var o = 0; o + 8 <= nv.Length; o += step)
        {
            var v = BitConverter.ToUInt64(nv, o);
            if (Kinds(v) < 5)
            {
                continue;
            }

            if (seen.Add(v))
            {
                pieces[v] = o;
            }
            else
            {
                pieces.Remove(v); // in the file twice: says nothing about where
            }
        }

        static int Kinds(ulong v)
        {
            Span<byte> bytes = stackalloc byte[8];
            BitConverter.TryWriteBytes(bytes, v);
            var kinds = 0;
            for (var i = 0; i < bytes.Length; i++)
            {
                kinds += bytes[..i].Contains(bytes[i]) ? 0 : 1;
            }

            return kinds;
        }

        static int Hash(ulong v) => (int)((v * 0x9E3779B97F4A7C15UL) >> 44);
        var maybe = new bool[1 << 20]; // skips the dictionary for almost every position
        foreach (var v in pieces.Keys)
        {
            maybe[Hash(v)] = true;
        }

        if (pieces.Count == 0)
        {
            return [];
        }

        var found = new Dictionary<nint, int>();
        void Look(ulong v, nint at)
        {
            if (maybe[Hash(v)] && pieces.TryGetValue(v, out var offset))
            {
                var start = at - offset;
                found[start] = found.GetValueOrDefault(start) + 1;
            }
        }

        var chunk = new byte[1 << 22];
        // Regions start on a page, so whole chunks stay on 8-byte boundaries. Unaligned pieces may straddle two.
        var advance = aligned ? chunk.Length : chunk.Length - 7;
        nint address = 0;
        var size = Marshal.SizeOf<Region>();
        while (VirtualQueryEx(process, address, out var region, size) != 0)
        {
            var end = region.BaseAddress + region.RegionSize;
            // Committed and writable: the machine's memory is written as it plays. Code and fixed data are skipped.
            // Not files mapped in, nor graphics memory (uncached, write-combined), which is very slow to read.
            if (
                region.State == Committed
                && region.Type != Mapped
                && (region.Protect & Writable) != 0
                && (region.Protect & (Guard | NoCache | WriteCombine)) == 0
            )
            {
                for (var at = region.BaseAddress; at < end; at += advance)
                {
                    var want = (int)Math.Min(chunk.Length, end - at);
                    if (!ReadProcessMemory(process, at, chunk, want, out var got))
                    {
                        continue;
                    }

                    var read = chunk.AsSpan(0, (int)got);
                    if (aligned)
                    {
                        var words = MemoryMarshal.Cast<byte, ulong>(read);
                        for (var i = 0; i < words.Length; i++)
                        {
                            Look(words[i], at + i * 8);
                        }
                    }
                    else
                    {
                        for (var i = 0; i + 8 <= read.Length; i++)
                        {
                            Look(BitConverter.ToUInt64(chunk, i), at + i);
                        }
                    }
                }
            }

            if (end <= address)
            {
                break;
            }

            address = end;
        }

        var all = new byte[nv.Length];
        return
        [
            .. found
                .OrderByDescending(x => x.Value)
                .Take(8)
                .Where(x =>
                    x.Value >= Math.Min(8, pieces.Count)
                    && ReadProcessMemory(process, x.Key, all, all.Length, out _)
                    && Alike(all, nv) > nv.Length / 2
                )
                .Select(x => x.Key),
        ];
    }

    const int QueryAndRead = 0x0400 | 0x0010;
    const uint Committed = 0x1000;
    const uint Writable = 0x04 | 0x08 | 0x40 | 0x80;
    const uint Guard = 0x100;
    const uint NoCache = 0x200;
    const uint WriteCombine = 0x400;
    const uint Mapped = 0x40000;

    [StructLayout(LayoutKind.Sequential)]
    struct Region
    {
        public nint BaseAddress;
        public nint AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern nint OpenProcess(int access, bool inherit, int id);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll")]
    static extern nint VirtualQueryEx(nint process, nint address, out Region region, nint length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ReadProcessMemory(
        nint process,
        nint address,
        byte[] buffer,
        nint size,
        out nint read
    );
}

/// <summary>What a followed table was seen to score.</summary>
/// <param name="Games">Each one-player game's score.</param>
/// <param name="Listed">Entries seen on the high score list meanwhile, some since pushed off it.</param>
public sealed record LiveSession(IReadOnlyList<long> Games, IReadOnlyList<HighScore> Listed);

/// <summary>
/// Turns the score as read over and over into one score per game. A number counts once it has held still, and a
/// game is over when the score goes down.
/// </summary>
/// <param name="before">The score the machine still shows from before the table started.</param>
public sealed class GameFinals(long before)
{
    const int Held = 3; // readings, half a second apart

    readonly List<long> finals = [];
    long? seen;
    long? held;
    int times;
    long game;
    bool several; // more than one player, until a one-player game starts
    int multi; // readings running with more than one player
    long first; // player 1's score at the first of them

    /// <param name="score">
    /// Player 1's; while more than one player is playing, -1 less player 1's score.
    /// </param>
    public void Read(long score)
    {
        if (score < 0)
        {
            ReadSeveral(score);
            return;
        }

        multi = 0;
        if (score != seen)
        {
            (seen, times) = (score, 1);
            return;
        }

        if (++times != Held)
        {
            return;
        }

        held = score;
        if (several && score != 0)
        {
            return;
        }

        several = false;
        if (game == 0 && finals.Count == 0 && score == before)
        {
            return;
        }

        if (score < game)
        {
            finals.Add(game);
        }

        game = score;
    }

    // Player 1's score changes as the game is played, so it's the number of players that has to hold, not the score.
    void ReadSeveral(long score)
    {
        seen = score;
        times = 1;
        if (multi++ == 0)
        {
            first = -1 - score;
        }

        if (multi < Held)
        {
            return;
        }

        held = score;
        if (!several)
        {
            // Lower than the game held: that one had ended before this one began. Else it was player 1's part of
            // this one, which isn't a game of their own.
            if (first < game)
            {
                finals.Add(game);
            }

            (game, several) = (0, true);
        }
    }

    /// <summary>A score has held still long enough to count.</summary>
    public bool HasReadings => held != null;

    /// <summary>The readings end with what the score file holds.</summary>
    public bool Ends(long saved) => saved == seen || saved == held;

    public IReadOnlyList<long> Done() => game > 0 ? [.. finals, game] : [.. finals];
}
