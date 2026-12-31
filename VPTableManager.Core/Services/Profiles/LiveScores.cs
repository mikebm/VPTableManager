using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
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

    readonly byte[] nv; // the saved memory, as it was before the game
    readonly long before;
    readonly string map;
    readonly string? platform;
    readonly Action<string> log;
    readonly List<GameFinals> games = [];
    Thread? thread;

    LiveScores(byte[] nv, long before, string map, string? platform, Action<string> log) =>
        (this.nv, this.before, this.map, this.platform, this.log) = (
            nv,
            before,
            map,
            platform,
            log
        );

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
            if (
                HighScores.TakeSnapshots(table) is not [var latest, ..]
                || HighScores.MapFor(Path.GetFileNameWithoutExtension(latest.Path))
                    is not var (map, platform)
                || JsonNode.Parse(map)?["game_state"]?["scores"] == null
            )
            {
                return null;
            }

            var name = Path.GetFileName(vpx);
            return new(
                File.ReadAllBytes(latest.Path),
                latest.LastScore,
                map,
                platform,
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
                Follow(id);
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

    /// <summary>Each game's score from a table that has closed; empty when it wasn't followed.</summary>
    public static IReadOnlyList<long> Of(Process game) =>
        Running.TryGetValue(game.Id, out var live) ? live.Games() : [];

    /// <summary>Waits for the table to have closed.</summary>
    public IReadOnlyList<long> Games()
    {
        if (thread?.Join(TimeSpan.FromSeconds(30)) == false)
        {
            return [];
        }

        return [.. games.SelectMany(g => g.Done())];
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
            List<nint> places = [];
            // The machine takes a while to start up.
            for (var tries = 0; places.Count == 0; tries++)
            {
                if (vpx.WaitForExit(10_000))
                {
                    return;
                }

                if (tries == 6)
                {
                    log("scores aren't followed, the machine's memory wasn't found");
                    return;
                }

                places = Find(handle, nv);
            }

            log("following each game's score");
            var followed = places.Select(at => (At: at, Game: new GameFinals(before))).ToList();
            games.AddRange(followed.Select(x => x.Game));
            var memory = new byte[nv.Length];
            while (!vpx.WaitForExit(500))
            {
                foreach (var (at, game) in followed)
                {
                    // Memory that no longer looks like the machine's has been given to something else.
                    if (
                        ReadProcessMemory(handle, at, memory, memory.Length, out _)
                        && Alike(memory, nv) > nv.Length / 2
                    )
                    {
                        game.Read(HighScores.DecodeLastScore(map, platform, memory));
                    }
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
        var same = 0;
        for (var i = 0; i < a.Length; i++)
        {
            same += a[i] == b[i] ? 1 : 0;
        }

        return same;
    }

    /// <summary>
    /// Where the process holds memory like the saved one. Every telling 8-byte piece of the file is looked for, and
    /// each find points to where the whole would start, so bytes that have changed since don't matter.
    /// </summary>
    [SupportedOSPlatform("windows")]
    static List<nint> Find(nint process, byte[] nv)
    {
        var pieces = new Dictionary<ulong, int>();
        var seen = new HashSet<ulong>();
        for (var o = 0; o + 8 <= nv.Length; o++)
        {
            if (nv.AsSpan(o, 8).ToArray().Distinct().Count() < 5)
            {
                continue;
            }

            var v = BitConverter.ToUInt64(nv, o);
            if (seen.Add(v))
            {
                pieces[v] = o;
            }
            else
            {
                pieces.Remove(v); // in the file twice: says nothing about where
            }
        }

        static int Hash(ulong v) => (int)((v * 0x9E3779B97F4A7C15UL) >> 44);
        var maybe = new bool[1 << 20]; // skips the dictionary for almost every position
        foreach (var v in pieces.Keys)
        {
            maybe[Hash(v)] = true;
        }

        var found = new Dictionary<nint, int>();
        var chunk = new byte[1 << 22];
        nint address = 0;
        var size = Marshal.SizeOf<Region>();
        while (VirtualQueryEx(process, address, out var region, size) != 0)
        {
            var end = region.BaseAddress + region.RegionSize;
            // Committed and readable (not no-access, not a guard page).
            if (region.State == Committed && (region.Protect & NoAccessOrGuard) == 0)
            {
                for (var at = region.BaseAddress; at < end; at += chunk.Length - 7)
                {
                    var want = (int)Math.Min(chunk.Length, end - at);
                    if (!ReadProcessMemory(process, at, chunk, want, out var got))
                    {
                        continue;
                    }

                    for (var i = 0; i + 8 <= got; i++)
                    {
                        var v = BitConverter.ToUInt64(chunk, i);
                        if (maybe[Hash(v)] && pieces.TryGetValue(v, out var offset))
                        {
                            var start = at + i - offset;
                            found[start] = found.GetValueOrDefault(start) + 1;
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
                    ReadProcessMemory(process, x.Key, all, all.Length, out _)
                    && Alike(all, nv) > nv.Length / 2
                )
                .Select(x => x.Key),
        ];
    }

    const int QueryAndRead = 0x0400 | 0x0010;
    const uint Committed = 0x1000;
    const uint NoAccessOrGuard = 0x101;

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
    static extern int VirtualQueryEx(nint process, nint address, out Region region, int length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ReadProcessMemory(
        nint process,
        nint address,
        byte[] buffer,
        int size,
        out nint read
    );
}

/// <summary>
/// Turns the score as read over and over into one score per game. A number counts once it has held still, and a
/// game is over when the score goes down.
/// </summary>
/// <param name="before">The score the machine still shows from before the table started.</param>
public sealed class GameFinals(long before)
{
    const int Held = 3; // readings, half a second apart

    readonly List<long> finals = [];
    long seen = -1;
    int times;
    long game;

    public void Read(long score)
    {
        if (score != seen)
        {
            (seen, times) = (score, 1);
            return;
        }

        if (++times != Held || (game == 0 && finals.Count == 0 && score == before))
        {
            return;
        }

        if (score < game)
        {
            finals.Add(game);
        }

        game = score;
    }

    public IReadOnlyList<long> Done() => game > 0 ? [.. finals, game] : [.. finals];
}
