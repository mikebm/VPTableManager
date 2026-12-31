using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>
/// Turns Home Team on or off in a SPIKE 2 game, as its operator menu does. The game keeps its settings by number in
/// VPMU's .nv file. The numbers differ between games, so they're looked up by name in the game's program.
/// </summary>
public static class HomeTeamSwitch
{
    const string EnableName = "ENABLE HOME TEAM";
    const string SignInName = "HOME TEAM MENU LOGS IN USER #1";
    const int EnableOn = 2;

    /// <summary>What the game is set to.</summary>
    /// <param name="Enabled">Home Team is on.</param>
    /// <param name="SignsIn">Player 1 is signed in without using the game's Home Team menu.</param>
    public sealed record State(bool Enabled, bool SignsIn);

    /// <summary>Home Team is on in the game and signs player 1 in. False when that can't be read, too.</summary>
    public static bool IsOn(InstalledTable table)
    {
        try
        {
            return Read(table) is { Enabled: true, SignsIn: true };
        }
        catch (Exception e) when (IsExpected(e))
        {
            return false;
        }
    }

    /// <summary>
    /// Before a launch: turns it on when the player wants that for every game. Only once in each game, so one the
    /// player turned off stays off. Nothing that goes wrong here stops the launch.
    /// </summary>
    public static void TurnOnOnce(AppSettings s, InstalledTable table, Action<string> log)
    {
        try
        {
            if (!IsWanted(s, table))
            {
                return;
            }
            if (Saved(table) is { } saved)
            {
                if (File.Exists(MarkOf(saved.Nv)))
                {
                    return;
                }
                if (IsOn(table))
                {
                    Mark(saved.Nv);
                    return;
                }
            }
            Set(s, table, on: true);
            log($"{table.Manifest.GameName}: turned achievements on");
        }
        catch (Exception e)
        {
            log($"{table.Manifest.GameName}: achievements weren't turned on: {e.Message}");
        }
    }

    /// <summary>A file beside the .nv that says the game has been turned on or off once.</summary>
    static string MarkOf(string nv) => nv + ".vptm-achievements";

    static void Mark(string nv)
    {
        try
        {
            File.WriteAllText(MarkOf(nv), "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The game is turned on once more at the next launch, at worst.
        }
    }

    static bool IsWanted(AppSettings s, InstalledTable table) =>
        s.HomeTeamTurnOn == true
        && HomeTeam.IsOn(s)
        && HomeTeam.TitleFor(table.Manifest) != null
        && HomeTeam.PluginDir(s) != null;

    /// <summary>The next launch runs the game for a few seconds first (<see cref="MakeSettings"/>).</summary>
    public static bool NeedsFirstRun(AppSettings s, InstalledTable table)
    {
        try
        {
            return IsWanted(s, table)
                && Saved(table) == null
                && Viewer(s) != null
                && Sets(table).FirstOrDefault() is { } set
                && Numbers(set).Enable > 0;
        }
        catch (Exception)
        {
            return false; // only for the status text
        }
    }

    /// <summary>When the game last saved, or null.</summary>
    public static DateTime? SavedAt(InstalledTable table)
    {
        try
        {
            return Saved(table) is { } saved ? File.GetLastWriteTimeUtc(saved.Nv) : null;
        }
        catch (Exception e) when (IsExpected(e))
        {
            return null;
        }
    }

    /// <summary>A reason to show the player, not a mistake in the app.</summary>
    public static bool IsExpected(Exception e) =>
        e
            is IOException
                or UnauthorizedAccessException
                or InvalidOperationException
                or InvalidDataException;

    /// <summary>What the game is set to now. Throws with the reason when that can't be read.</summary>
    public static State Read(InstalledTable table)
    {
        var (nv, set) = Find(table);
        var (enable, signIn, game) = Numbers(set);
        var data = ReadShared(nv);
        // The game keeps a few copies; the last number is the newest.
        var newest = Copies(data, game).MaxBy(c => c.Name, StringComparer.Ordinal)!;
        return new(newest.Value(data, enable) != 0, newest.Value(data, signIn) != 0);
    }

    /// <summary>Reads a file without keeping the game from saving it meanwhile.</summary>
    static byte[] ReadShared(string path)
    {
        using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );
        var data = new byte[file.Length];
        file.ReadExactly(data);
        return data;
    }

    /// <summary>
    /// Turns it on, with player 1 signed in, or off. The .nv file, which has the high scores too, is copied first: to
    /// .bak the first time, which is never written over, and to .bak2 after that.
    /// </summary>
    public static void Set(AppSettings s, InstalledTable table, bool on)
    {
        if (Launcher.IsVpxRunning(s))
        {
            // The game saves its settings when it closes, over these.
            throw new InvalidOperationException("Close Visual Pinball X first.");
        }
        if (on)
        {
            MakeSettings(s, table);
        }
        var (nv, set) = Find(table);
        var (enable, signIn, game) = Numbers(set);
        var data = File.ReadAllBytes(nv);
        foreach (var copy in Copies(data, game))
        {
            copy.Change(data, enable, on ? EnableOn : 0);
            if (on)
            {
                copy.Change(data, signIn, 1);
            }
            copy.FixChecksums(data);
        }
        Copies(data, game); // throws if anything doesn't add up

        File.Copy(nv, nv + (File.Exists(nv + ".bak") ? ".bak2" : ".bak"), overwrite: true);
        var temp = nv + ".vptm-new";
        try
        {
            File.WriteAllBytes(temp, data);
            File.Move(temp, nv, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
        Mark(nv);
    }

    /// <summary>
    /// The SPIKE 2 ROM set the table runs. All that are there when none has the table's ROM name; other versions stay
    /// in the folder after a change of version.
    /// </summary>
    static List<string> Sets(InstalledTable table)
    {
        var roms = Path.Combine(table.Folder, "pinmame", "roms");
        if (!Directory.Exists(roms))
        {
            return [];
        }
        var all = Directory.EnumerateFiles(roms, "*.zip").Where(VpmuRoms.IsSet).ToList();
        var runs = all.Where(set =>
                table.Manifest.RomNames.Contains(
                    Path.GetFileNameWithoutExtension(set),
                    StringComparer.OrdinalIgnoreCase
                )
            )
            .ToList();
        return runs.Count > 0 ? runs : all;
    }

    static string NvOf(InstalledTable table, string set) =>
        Path.Combine(
            table.Folder,
            "pinmame",
            "nvram",
            Path.GetFileNameWithoutExtension(set) + ".nv"
        );

    /// <summary>
    /// The table's settings file, and the ROM set it belongs to: the last one played, when there are more. Null when
    /// the game hasn't run yet.
    /// </summary>
    static (string Nv, string Set)? Saved(InstalledTable table) =>
        Sets(table)
            .Select(set => (Nv: NvOf(table, set), Set: set))
            .Where(x => File.Exists(x.Nv))
            .OrderByDescending(x => File.GetLastWriteTimeUtc(x.Nv))
            .Select(x => ((string, string)?)x)
            .FirstOrDefault();

    static (string Nv, string Set) Find(InstalledTable table) =>
        Saved(table)
        ?? throw new InvalidOperationException(
            Sets(table).Count == 0
                ? "The table has no ROM set yet. Get it first."
                : "The game has no saved settings yet. It makes them the first time it runs. Play the table once, close it, and try again."
        );

    // ---- The first run ----

    /// <summary>
    /// A game makes its settings file the first time it runs. When there is none yet, this runs the game for a few
    /// seconds with VPMU's viewer, without a window or sound, and puts the file it made in place. Does nothing when
    /// the viewer isn't there or the game makes none.
    /// </summary>
    static void MakeSettings(AppSettings s, InstalledTable table)
    {
        if (Saved(table) != null || Sets(table).FirstOrDefault() is not { } set)
        {
            return;
        }
        var game = Numbers(set).All; // throws for a game without the setting, before it's run for nothing
        if (Viewer(s) is not { } viewer)
        {
            return;
        }
        var temp = Path.Combine(Path.GetTempPath(), "vptm-vpmu-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // 10 seconds is enough on most PCs.
            foreach (var seconds in (int[])[10, 30])
            {
                Directory.CreateDirectory(temp);
                Run(viewer, set, seconds, temp);
                var made = Path.Combine(temp, Path.GetFileNameWithoutExtension(set) + ".nv");
                if (File.Exists(made) && IsComplete(made, game))
                {
                    var nv = NvOf(table, set);
                    Directory.CreateDirectory(Path.GetDirectoryName(nv)!);
                    File.Move(made, nv);
                    return;
                }
                Directory.Delete(temp, recursive: true);
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The viewer didn't start: the player is told to play the table once.
        }
        finally
        {
            VpmuPatcher.TryDelete(temp);
        }
    }

    /// <summary>VPMU's viewer, which runs a game without VPX; null when it isn't there.</summary>
    static string? Viewer(AppSettings s) =>
        VpmuSetup.ExePath(s) is { } vpmu
        && Path.Combine(Path.GetDirectoryName(vpmu)!, "vpmu_view.exe") is var viewer
        && File.Exists(viewer)
            ? viewer
            : null;

    static bool IsComplete(string nv, List<Limits?> game)
    {
        try
        {
            return Copies(File.ReadAllBytes(nv), game).Count > 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    static void Run(string viewer, string set, int seconds, string folder)
    {
        var psi = new ProcessStartInfo(viewer)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(viewer)!,
        };
        foreach (
            var arg in (string[])
                [
                    Path.GetFileNameWithoutExtension(set),
                    "--seconds",
                    seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "--mute",
                    "--vpm",
                    folder,
                    "--roms",
                    Path.GetDirectoryName(set)!,
                    "--nvram",
                    folder,
                ]
        )
        {
            psi.ArgumentList.Add(arg);
        }
        using var process = Process.Start(psi);
        if (process?.WaitForExit(TimeSpan.FromSeconds(seconds + 30)) == false)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
    }

    // ---- The game's program: the names of its settings ----

    /// <summary>A setting's lowest and highest value.</summary>
    readonly record struct Limits(int Min, int Max);

    static readonly ConcurrentDictionary<
        (string Set, DateTime Written),
        (int Enable, int SignIn, List<Limits?> All)
    > Known = new();

    /// <summary>The numbers for a ROM set, looked up once: the cards ask each time a table was played.</summary>
    static (int Enable, int SignIn, List<Limits?> All) Numbers(string set) =>
        Known.GetOrAdd((set, File.GetLastWriteTimeUtc(set)), k => FindNumbers(k.Set));

    /// <summary>
    /// The numbers of the two settings, and every setting's limits by number. The program has a table of its settings:
    /// 44 bytes each, with a pointer to the name, and the default, lowest and highest value 20, 16 and 12 bytes before
    /// it. The first one is called INVALID and has number 0.
    /// </summary>
    static (int Enable, int SignIn, List<Limits?> All) FindNumbers(string set)
    {
        const int Size = 44;
        var program = Program(set);
        var parts = Segments(program);

        int? Offset(uint address)
        {
            foreach (var p in parts)
            {
                if (address >= p.Address && address - p.Address < p.Length)
                {
                    return (int)(address - p.Address + p.Offset);
                }
            }
            return null;
        }
        string? NameAt(int at)
        {
            if (at < 20 || at + 4 > program.Length || Offset(U32(program, at)) is not { } start)
            {
                return null;
            }
            var text = program.AsSpan(start, Math.Min(100, program.Length - start));
            var end = text.IndexOf((byte)0);
            return end > 0 && !text[..end].ContainsAnyExceptInRange((byte)32, (byte)126)
                ? Encoding.ASCII.GetString(text[..end])
                : null;
        }

        var name = program.AsSpan().IndexOf(Encoding.ASCII.GetBytes("\0" + EnableName + "\0"));
        if (name < 0)
        {
            throw new InvalidOperationException(
                "This version of the game's software has no Home Team setting."
            );
        }
        name++;
        var part = parts.FirstOrDefault(p => name >= p.Offset && name - p.Offset < p.Length);
        var pointer = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(pointer, (uint)(name - part.Offset) + part.Address);

        for (var from = 0; ; )
        {
            var found = program.AsSpan(from).IndexOf(pointer);
            if (found < 0)
            {
                throw Unknown();
            }
            var enableAt = from + found;
            from = enableAt + 1;
            if (NameAt(enableAt + Size) != SignInName)
            {
                continue;
            }
            var first = enableAt;
            while (NameAt(first) is { } n && n != "INVALID")
            {
                first -= Size;
            }
            if (NameAt(first) != "INVALID")
            {
                continue;
            }
            List<Limits?> all = [];
            for (var at = first; NameAt(at) != null; at += Size)
            {
                var limits = new Limits((int)U32(program, at - 16), (int)U32(program, at - 12));
                // Other data that looks like a name can follow the table.
                all.Add(limits.Min < limits.Max ? limits : null);
            }
            var enable = (enableAt - first) / Size;
            return
                all[enable] == new Limits(0, EnableOn) && all[enable + 1] == new Limits(0, 1)
                ? (enable, enable + 1, all)
                : throw Unknown();
        }
    }

    /// <summary>The game's program, from its ROM set.</summary>
    static byte[] Program(string set)
    {
        using var zip = ZipFile.OpenRead(set);
        var entry = zip.Entries.FirstOrDefault(e => e.Name == "game") ?? throw Unknown();
        if (entry.Length > 100 * 1024 * 1024)
        {
            throw Unknown();
        }
        using var stream = entry.Open();
        var data = new byte[entry.Length];
        stream.ReadExactly(data);
        return data;
    }

    /// <summary>Where the parts of the program (a 32-bit ELF file) are in the file, and in memory when it runs.</summary>
    static List<(uint Offset, uint Address, uint Length)> Segments(byte[] program)
    {
        if (program.Length < 52 || !program.AsSpan(0, 5).SequenceEqual("\u007fELF\u0001"u8))
        {
            throw Unknown();
        }
        var at = U32(program, 28);
        var size = BinaryPrimitives.ReadUInt16LittleEndian(program.AsSpan(42));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(program.AsSpan(44));
        List<(uint, uint, uint)> parts = [];
        for (var i = 0; i < count; i++)
        {
            var o = (long)at + i * size;
            if (o + 32 > program.Length)
            {
                throw Unknown();
            }
            var (offset, length) = (U32(program, (int)o + 4), U32(program, (int)o + 16));
            if (U32(program, (int)o) == 1 && (long)offset + length <= program.Length)
            {
                parts.Add((offset, U32(program, (int)o + 8), length));
            }
        }
        return parts;
    }

    // ---- The .nv file: the values ----

    /// <summary>One copy of the settings: a file of the game's, inside the .nv file.</summary>
    /// <param name="Start">Where it starts.</param>
    /// <param name="End">Where it ends.</param>
    /// <param name="Values">Where the values start: 8 bytes each, the value, its checksum and three empty bytes.</param>
    /// <param name="FileSum">Where the checksum of the whole file is.</param>
    sealed record Copy(string Name, int Start, int End, int Values, int Count, int FileSum)
    {
        int SumAt => Start + 0x38;

        int At(int number) =>
            number >= 1 && number <= Count ? Values + 8 * (number - 1) : throw Unknown();

        static byte Sum(byte[] d, int at) => (byte)~(d[at] + d[at + 1] + d[at + 2] + d[at + 3]);

        public int Value(byte[] d, int number) =>
            Sum(d, At(number)) == d[At(number) + 4] ? (int)U32(d, At(number)) : throw Unknown();

        public void Change(byte[] d, int number, int value)
        {
            var at = At(number);
            BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(at), value);
            d[at + 4] = Sum(d, at);
        }

        uint BodySum(byte[] d)
        {
            var section = Start + 0x2c;
            var length = (long)U32(d, section + 4) - 0xc;
            return length > 0 && section + 0x14 + length <= End
                ? Crc32(d.AsSpan(section + 0x14, (int)length))
                : throw Unknown();
        }

        public void FixChecksums(byte[] d)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(SumAt), BodySum(d));
            BinaryPrimitives.WriteUInt32LittleEndian(
                d.AsSpan(FileSum),
                Crc32(d.AsSpan(Start, End - Start))
            );
        }

        /// <summary>The checksums are right, and the values are within the limits the game's program has for them.</summary>
        public bool Fits(byte[] d, List<Limits?> game)
        {
            if (
                U32(d, SumAt) != BodySum(d)
                || U32(d, FileSum) != Crc32(d.AsSpan(Start, End - Start))
            )
            {
                return false;
            }
            var (within, all) = (0, 0);
            for (var number = 1; number <= Count && number < game.Count; number++)
            {
                if (game[number] is { } limits)
                {
                    all++;
                    var value = (int)U32(d, At(number));
                    within += value >= limits.Min && value <= limits.Max ? 1 : 0;
                }
            }
            // A few settings of the game's have other values. One number off, about a quarter don't fit.
            return all >= 40 && within >= all * 0.95;
        }
    }

    /// <summary>The copies of the settings in a .nv file. Throws when one isn't as expected.</summary>
    static List<Copy> Copies(byte[] d, List<Limits?> game)
    {
        List<Copy> copies = [];
        for (var from = 0; ; )
        {
            var found = d.AsSpan(from).IndexOf("NFI2"u8);
            if (found < 0)
            {
                break;
            }
            var start = from + found;
            from = start + 4;
            // "…/LKRAM/00000003", then the file's length
            var before = d.AsSpan(Math.Max(0, start - 48)..start);
            var name = before.IndexOf("/LKRAM/"u8);
            if (name < 0 || name + 7 > before.Length - 4)
            {
                continue;
            }
            var end = start + 0x40 <= d.Length ? start + 8L + U32(d, start + 4) : long.MaxValue;
            if (end > d.Length)
            {
                throw Unknown();
            }
            var (values, count) = ValuesIn(d, start, (int)end);
            var copy = new Copy(
                Encoding.ASCII.GetString(before[(name + 7)..^4]),
                start,
                (int)end,
                values,
                count,
                FileSumAfter(d, (int)end)
            );
            copies.Add(copy.Fits(d, game) ? copy : throw Unknown());
        }
        return copies.Count > 0 ? copies : throw Unknown();
    }

    /// <summary>The settings are the first block with 8 bytes for each entry and more than 64 entries.</summary>
    static (int Values, int Count) ValuesIn(byte[] d, int start, int end)
    {
        for (var at = start; ; at += 4)
        {
            var found = d.AsSpan(at, end - at).IndexOf("NMEM"u8);
            if (found < 0 || at + found + 28 > end)
            {
                throw Unknown();
            }
            at += found;
            var count = U32(d, at + 16);
            if (U32(d, at + 12) == 8 && count > 0x40 && at + 28 + 8L * count <= end)
            {
                return (at + 28, (int)count);
            }
        }
    }

    /// <summary>The file "….crc32" comes right after: 01, the name's length, the name, and 4 as its length.</summary>
    static int FileSumAfter(byte[] d, int end)
    {
        var after = d.AsSpan(end, Math.Min(96, d.Length - end));
        var ending = after.IndexOf(".crc32\x04\0\0\0"u8);
        return
            after.Length > 4
            && after[0] == 1
            && after[3] == '/'
            && ending > 0
            && after[3..ending].IndexOf((byte)0) < 0
            && ending + 14 <= after.Length
            ? end + ending + 10
            : throw Unknown();
    }

    static InvalidOperationException Unknown() =>
        new(
            "The app doesn't know how this game keeps its settings, so nothing was changed. Use the game's operator menu instead: ENABLE HOME TEAM = 2, and HOME TEAM MENU LOGS IN USER #1 = 1."
        );

    static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = ~0u;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc >> 1) ^ (0xEDB88320 & (0 - (crc & 1)));
            }
        }
        return ~crc;
    }
}
