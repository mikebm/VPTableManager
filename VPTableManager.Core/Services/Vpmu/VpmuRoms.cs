using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>
/// ROM sets for VPMU's SPIKE 2 machines. VPMU makes them from the machine's SD card image. They're several gigabytes,
/// so tables that use the same set share one copy on the disk.
/// </summary>
public static class VpmuRoms
{
    /// <summary>
    /// About how big the set made from an image is. D&amp;D LE: a 6.5 GB zip, 15.5 GB unzipped, makes 7.9 GB.
    /// </summary>
    public static long SetSize(long imageSize, bool zipped = true) =>
        (long)(imageSize * (zipped ? 1.25 : 0.55));

    /// <summary>The path is a SPIKE 2 ROM set in a table's roms folder.</summary>
    public static bool IsSet(string path) =>
        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
        && Path.GetFileName(Path.GetDirectoryName(path)) is { } dir
        && dir.Equals("roms", StringComparison.OrdinalIgnoreCase)
        && Spike2Sets.Find(Path.GetFileNameWithoutExtension(path)) != null;

    public static string PathIn(InstalledTable table, string rom) =>
        Path.Combine(table.Folder, "pinmame", "roms", rom + ".zip");

    /// <summary>This set in another table's folder, or null.</summary>
    public static string? FindInstalled(Spike2Set set, IEnumerable<InstalledTable> tables) =>
        tables
            .Where(t => t.IsVpx)
            .SelectMany(t => new[] { PathIn(t, set.Name), PathIn(t, set.BuiltName) })
            .FirstOrDefault(File.Exists);

    /// <summary>
    /// Puts the file at <paramref name="dest"/> as a hard link, so it takes no more space. It's copied when that isn't
    /// possible (another drive). A file already there is replaced, not written into: other tables may share it.
    /// </summary>
    public static void Share(string src, string dest)
    {
        if (Path.GetFullPath(src).Equals(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var temp = dest + ".vptm-new";
        File.Delete(temp);
        try
        {
            if (!OperatingSystem.IsWindows() || !CreateHardLinkW(temp, src, IntPtr.Zero))
            {
                File.Copy(src, temp);
            }
            File.Move(temp, dest, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreateHardLinkW(string link, string existing, IntPtr security);

    /// <summary>
    /// In the table's pinmame folder: each build has a folder in it. It's on the table's drive, so moving the set into
    /// place is instant.
    /// </summary>
    const string BuildFolder = "vptm-build";

    /// <summary>Folders of builds that are running, or whose set isn't installed yet.</summary>
    static readonly HashSet<string> InUse = new(StringComparer.OrdinalIgnoreCase);

    static readonly SemaphoreSlim OneBuild = new(1);
    static volatile Process? _running;

    /// <summary>
    /// Has VPMU make a ROM set from an SD card image. Returns the set, still outside the roms folder:
    /// <see cref="Install"/> or <see cref="Discard"/> comes next. VPMU checks every file against its list.
    /// </summary>
    public static async Task<string> BuildAsync(
        string image,
        InstalledTable table,
        Action<string> status,
        IProgress<double>? progress,
        CancellationToken ct
    )
    {
        var exe =
            VpmuSetup.ExePath
            ?? throw new InvalidOperationException("VPMU isn't installed, and it makes the ROM set.");
        var root = Path.GetFullPath(Path.Combine(table.Folder, "pinmame", BuildFolder));
        var outDir = Path.Combine(root, Guid.NewGuid().ToString("N")[..8]);
        await OneBuild.WaitAsync(ct);
        try
        {
            CleanLeftovers(root);
            lock (InUse)
            {
                InUse.Add(outDir);
            }
            Directory.CreateDirectory(outDir);
            var expected = SetSize(
                new FileInfo(image).Length,
                zipped: image.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            );
            // The size is an estimate, so only a clear shortage stops it.
            if (TableImport.FreeSpace(outDir) is { } free && free < expected * 0.8)
            {
                throw new InvalidOperationException(
                    $"Not enough space: the ROM set needs about {TableImport.Gigabytes(expected)} and the table's drive has "
                        + $"{TableImport.Gigabytes(free)} free. {Path.GetFileName(image)} was kept, so you can try again with ADD ROM."
                );
            }

            status("VPMU is making the ROM set. This takes a few minutes…");
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            };
            foreach (var arg in (string[])["--build", image, "--out", outDir])
            {
                psi.ArgumentList.Add(arg);
            }
            using var process =
                Process.Start(psi) ?? throw new InvalidOperationException("VPMU didn't start.");
            _running = process;
            var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                var exit = process.WaitForExitAsync(ct);
                while (await Task.WhenAny(exit, Task.Delay(1000, ct)) != exit)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(Math.Min(0.99, SizeOf(outDir) / (double)expected));
                }
                await exit;
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }

            var log = (await output + "\n" + await errors).Replace('\r', '\n');
            var set = Directory.EnumerateFiles(outDir, "*.zip").FirstOrDefault();
            if (process.ExitCode != 0 || set == null)
            {
                throw new InvalidOperationException(
                    $"VPMU couldn't make a ROM set from {Path.GetFileName(image)}. {Reason(log)}"
                );
            }
            progress?.Report(1);
            return set;
        }
        catch
        {
            Discard(Path.Combine(outDir, "set.zip"));
            throw;
        }
        finally
        {
            _running = null;
            OneBuild.Release();
        }
    }

    /// <summary>The names of the sets the installed VPMU runs; empty when it can't say.</summary>
    public static async Task<HashSet<string>> KnownSetsAsync()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (VpmuSetup.ExePath is not { } exe)
        {
            return names;
        }
        try
        {
            using var process = Process.Start(
                new ProcessStartInfo(exe, "--games")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                }
            )!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            string text;
            try
            {
                text = await process.StandardOutput.ReadToEndAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return names;
            }
            // "dnd_111h <tab> Missing <tab> Dungeons & Dragons (Limited Edition 1.11.0)"
            names.UnionWith(
                text.Split('\n').Where(l => l.Contains('\t')).Select(l => l.Split('\t')[0].Trim())
            );
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { }
        return names;
    }

    /// <summary>VPMU's own explanation, from the end of what it wrote.</summary>
    static string Reason(string log)
    {
        var lines = log.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var said =
            lines.LastOrDefault(l => l.StartsWith("Not built", StringComparison.OrdinalIgnoreCase))
            ?? lines.LastOrDefault();
        return said == null ? "" : "VPMU says: " + said;
    }

    static long SizeOf(string dir)
    {
        try
        {
            return new DirectoryInfo(dir)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Sum(f => f.Length);
        }
        catch (IOException)
        {
            return 0; // a file VPMU just renamed: the next look has it
        }
    }

    /// <summary>
    /// Puts a set in the table's roms folder as <paramref name="rom"/>.zip. One VPMU just built is moved, any other
    /// is linked.
    /// </summary>
    public static string Install(string set, InstalledTable table, string rom)
    {
        var dest = PathIn(table, rom);
        Share(set, dest);
        Discard(set);
        return dest;
    }

    /// <summary>Deletes the folder a build made its set in. Any other set is left alone.</summary>
    public static void Discard(string set)
    {
        var dir = Path.GetDirectoryName(set)!;
        if (Path.GetFileName(Path.GetDirectoryName(dir)) != BuildFolder)
        {
            return;
        }
        lock (InUse)
        {
            InUse.Remove(dir);
        }
        CleanLeftovers(Path.GetDirectoryName(dir)!);
    }

    /// <summary>Deletes build folders that no build is using: finished ones, and those of a build that was cut off.</summary>
    static void CleanLeftovers(string root)
    {
        try
        {
            if (!Directory.Exists(root))
            {
                return;
            }
            foreach (var dir in Directory.EnumerateDirectories(root).ToList())
            {
                bool used;
                lock (InUse)
                {
                    used = InUse.Contains(dir);
                }
                if (!used)
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            if (!Directory.EnumerateFileSystemEntries(root).Any())
            {
                Directory.Delete(root);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Tried again at the table's next build.
        }
    }

    /// <summary>The app is closing: stops VPMU, and deletes what it had written.</summary>
    public static void StopBuild()
    {
        if (_running is not { } process)
        {
            return;
        }
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(3000);
        }
        catch (Exception e)
            when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It had just ended.
        }
        List<string> dirs;
        lock (InUse)
        {
            dirs = [.. InUse];
        }
        foreach (var dir in dirs)
        {
            Discard(Path.Combine(dir, "set.zip"));
        }
    }

    /// <summary>
    /// Runs the table with another version of its ROM: VPMU reads pinmame\alias.txt, as PinMAME does. The caller saves
    /// the manifest.
    /// </summary>
    public static void UseOtherVersion(InstalledTable table, string wanted, string other)
    {
        RomRequirements.WriteAlias(Path.Combine(table.Folder, "pinmame"), wanted, other);
        table.Manifest.RomAlias = wanted;
        table.Manifest.RomNames = [other];
        table.Manifest.RomParents = [];
    }

    /// <summary>
    /// Undoes <see cref="UseOtherVersion"/>: the table runs <paramref name="wanted"/>, the ROM its script asks for. The
    /// other version's set stays in the folder. The caller saves the manifest.
    /// </summary>
    public static void UndoOtherVersion(InstalledTable table, string wanted)
    {
        RomRequirements.RemoveAlias(Path.Combine(table.Folder, "pinmame"), wanted);
        table.Manifest.RomNames = [wanted];
        table.Manifest.RomAlias = null;
    }

    // ---- Playing ----

    /// <summary>
    /// Settings for one launch of a VPMU table. The plugin is on. On desktop a SPIKE 2 table's LCD shows in a corner of
    /// the playfield window, since VPX's score window is off by default. A player who has set that window up keeps it.
    /// </summary>
    public static List<(string Section, string Key, string Value)> LaunchSettings(
        AppSettings s,
        TableManifest table,
        PlayMode mode,
        IReadOnlyList<Display>? displays = null
    )
    {
        var result = new List<(string, string, string)>();
        if (!table.UsesVpmu)
        {
            return result;
        }
        if (VpmuSetup.InstalledVersion(s) != null)
        {
            result.Add(("Plugin." + VpmuSetup.PluginId, "Enable", "1"));
        }
        if (mode != PlayMode.Desktop || !table.RomNames.Any(r => Spike2Sets.Find(r) != null))
        {
            return result;
        }

        const string Section = "ScoreView";
        var ini = VpxIniLayers.Effective(s, mode);
        string Get(string section, string key) => ini.GetValueOrDefault((section, key), "");
        if (Get(Section, "ScoreViewOutput") != "")
        {
            return result;
        }
        result.Add((Section, "ScoreViewOutput", "2"));
        string[] place = ["ScoreViewWndX", "ScoreViewWndY", "ScoreViewWidth", "ScoreViewHeight"];
        displays ??= Displays.All();
        var screen =
            displays.FirstOrDefault(d => d.Id == Get("Player", "PlayfieldDisplay"))
            ?? displays.FirstOrDefault(d => d.Primary);
        var width = screen?.Width ?? 0;
        if (
            Get("Player", "PlayfieldFullScreen") != "1"
            && int.TryParse(Get("Player", "PlayfieldWidth"), out var window)
            && window > 0
        )
        {
            width = window;
        }
        if (width <= 0)
        {
            return result;
        }
        // The LCD's shape (1360 x 768), a third of the window's width, at the top right.
        var margin = width / 100;
        var w = width * 35 / 100;
        int[] values = [width - w - margin, margin, w, w * 768 / 1360];
        // A place the player moved it to is kept.
        result.AddRange(
            place
                .Zip(values, (key, value) => (Section, key, value.ToString()))
                .Where(p => Get(p.Section, p.key) == "")
        );
        return result;
    }
}
