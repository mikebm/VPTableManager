using System.Diagnostics;
using System.Text.RegularExpressions;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>
/// HomeTeam ("vpmu-net", by bennball3): a VPX plugin that keeps Stern's Home Team players, achievements and scores for
/// SPIKE 2 games on this PC. The player downloads it. This installs it, and turns it on for the games it knows.
/// Its players and progress are in <see cref="HomeTeamData"/>.
/// </summary>
public static partial class HomeTeam
{
    public const string PluginId = "VPMUNet";
    public const string PageUrl =
        "https://mega.nz/file/o49mHJRQ#2oNjd6-o17weowc27JdvxUCGeqtWuJnUjGtfbO-AioQ";
    const string FolderName = "vpmu-net";
    const string DataFolder = "data";

    /// <summary>The plugin's plugin.cfg always says 0.1.0, so the version in the download's name is kept here.</summary>
    const string VersionFile = "installed-version.txt";

    /// <summary>What a copy of the plugin has to have in it.</summary>
    static readonly string[] Needed =
    [
        "plugin.cfg",
        "vpmu-net64.dll",
        Path.Combine("agent", "service.py"),
        Path.Combine("data-skeleton", "hometeam.json"),
    ];

    /// <summary>HomeTeam's codes for the games, by what their ROM names start with.</summary>
    static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["aero"] = "ARS",
        ["aiq"] = "AIQ",
        ["beatles"] = "BBB",
        ["bksor"] = "SOR",
        ["bm66"] = "BAT",
        ["dnd"] = "DND",
        ["dpool"] = "DED",
        ["ehoh"] = "EHH",
        ["ff"] = "FOO",
        ["godzilla"] = "ZIL",
        ["gotg"] = "GRD",
        ["iron"] = "MDN",
        ["jaws"] = "JWS",
        ["jb007"] = "BND",
        ["jb60"] = "JBV",
        ["jpark"] = "JRP",
        ["jw"] = "WCK",
        ["kkong"] = "SKK",
        ["lz"] = "ZEP",
        ["mando"] = "MAN",
        ["mtlr"] = "MET",
        ["munsters"] = "MUN",
        ["rush"] = "RSH",
        ["stle"] = "STR",
        ["stp"] = "STR",
        ["swars"] = "SW",
        ["tmnt"] = "TUR",
        ["uxm"] = "XM2",
        ["venom"] = "VEN",
    };

    /// <summary>HomeTeam's code for a table's game ("DND"); null when HomeTeam doesn't cover it.</summary>
    public static string? TitleFor(TableManifest table)
    {
        if (
            !table.UsesVpmu
            || table.RomNames.Select(Spike2Sets.Find).FirstOrDefault(x => x != null)
                is not { Machine: var machine }
        )
        {
            return null;
        }
        return (machine.Prefix, machine.Suffix) switch
        {
            ("jpark", "e") => "JPP",
            ("swars", "e") => "SWH",
            _ => Titles.GetValueOrDefault(machine.Prefix),
        };
    }

    // ---- What's installed ----

    /// <summary>Where VPX loads it from; null when VPX has no settings folder yet.</summary>
    static string? TargetDir(AppSettings s) =>
        VpxIniLayers.PrefsFolder(s) is { } prefs
            ? Path.Combine(prefs, "plugins", FolderName)
            : null;

    /// <summary>The installed plugin's folder; null when there is none.</summary>
    public static string? PluginDir(AppSettings s) =>
        TargetDir(s) is { } dir && File.Exists(Path.Combine(dir, "plugin.cfg")) ? dir : null;

    /// <summary>The players, progress and scores; null when HomeTeam isn't installed.</summary>
    public static HomeTeamData? Data(AppSettings s) =>
        PluginDir(s) is { } dir ? new HomeTeamData(dir, Path.Combine(dir, DataFolder)) : null;

    /// <summary>"1.2.0"; "" when it was installed by hand, null when it isn't installed.</summary>
    public static string? InstalledVersion(AppSettings s)
    {
        if (PluginDir(s) is not { } dir)
        {
            return null;
        }
        try
        {
            return File.ReadAllText(Path.Combine(dir, VersionFile)).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>
    /// Why the plugin did nothing the last time a table ran, from its log; null when it worked, or hasn't run. It
    /// switches itself off for a VPMU it doesn't know.
    /// </summary>
    public static string? Problem(AppSettings s)
    {
        if (PluginDir(s) is not { } dir)
        {
            return null;
        }
        string? problem = null;
        try
        {
            foreach (var line in EndOf(Path.Combine(dir, "vpmu-net.log")).Split('\n'))
            {
                if (ProblemRegex().Match(line) is { Success: true } m)
                {
                    problem = m.Value.Trim();
                }
                else if (WorkedRegex().IsMatch(line))
                {
                    problem = null;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return problem;
    }

    /// <summary>The last part of a log: at its highest level HomeTeam logs every call. "" when there is none.</summary>
    static string EndOf(string log)
    {
        const int Most = 256 * 1024;
        if (!File.Exists(log))
        {
            return "";
        }
        using var file = new FileStream(
            log,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );
        file.Seek(-Math.Min(Most, file.Length), SeekOrigin.End);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    // ---- Installing ----

    /// <summary>Why it can't be installed now, or null.</summary>
    public static string? WhyNot(AppSettings s) =>
        !OperatingSystem.IsWindows() ? "HomeTeam only runs on Windows."
        : VpmuSetup.InstalledVersion(s) == null
            ? "Install VPMU first. HomeTeam works together with it."
        : Launcher.IsVpxRunning(s) ? "Close Visual Pinball X first."
        : null;

    /// <summary>The file is HomeTeam's, by its name.</summary>
    public static bool IsDownload(string file) =>
        Path.GetFileName(file).StartsWith(FolderName, StringComparison.OrdinalIgnoreCase)
        && Path.GetExtension(file).ToLowerInvariant() is ".rar" or ".zip" or ".7z";

    /// <summary>"1.2.0" for vpmu-net-1.2.0-win.rar; "" when the name has none.</summary>
    public static string VersionOf(string file) =>
        VersionRegex().Match(Path.GetFileName(file)).Groups[1].Value;

    /// <summary>
    /// Installs the plugin from a download, or updates it. The players and their progress stay. When it fails, the
    /// copy that was there is put back.
    /// </summary>
    public static void Install(AppSettings s, string archive, Action<string> status)
    {
        if (WhyNot(s) is { } why)
        {
            throw new InvalidOperationException(why);
        }
        var target = TargetDir(s)!;
        // Beside the plugins folder: on the same drive, so files only have to be moved, and VPX doesn't look there.
        var prefs = VpxIniLayers.PrefsFolder(s)!;
        var unpacked = Path.Combine(prefs, FolderName + ".new");
        var old = Path.Combine(prefs, FolderName + ".old");
        try
        {
            DeleteFolder(unpacked);
            status("Unpacking HomeTeam…");
            TableInstaller.Extract(archive, unpacked);
            var source =
                FindPlugin(unpacked)
                ?? throw new InvalidDataException(
                    $"{Path.GetFileName(archive)} isn't HomeTeam: it has no vpmu-net plugin in it."
                );
            File.WriteAllText(Path.Combine(source, VersionFile), VersionOf(archive));

            if (Directory.Exists(target))
            {
                status("Closing HomeTeam's dashboard…");
                StopDashboard(s);
            }
            // VPX may have been started while it unpacked.
            if (WhyNot(s) is { } whyNow)
            {
                throw new InvalidOperationException(whyNow);
            }
            Directory.CreateDirectory(target);
            using var running =
                HomeTeamData.TryLock(Path.Combine(target, DataFolder))
                ?? throw new InvalidOperationException("A table is running. Close it first.");
            status("Installing HomeTeam…");
            Swap(source, target, old);
        }
        finally
        {
            TryDeleteFolder(unpacked); // or the next install does it
        }
        try
        {
            new HomeTeamData(target, Path.Combine(target, DataFolder)).AddMissingFiles();
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // It's installed. Setup says what's wrong with the player files.
        }
    }

    /// <summary>The plugin's folder in an unpacked download: at the top, or one or two folders down.</summary>
    static string? FindPlugin(string root) =>
        new[] { root }
            .Concat(
                Directory.EnumerateDirectories(
                    root,
                    "*",
                    new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }
                )
            )
            .FirstOrDefault(d =>
                Needed.All(f => File.Exists(Path.Combine(d, f)))
                && IniFile
                    .Read(Path.Combine(d, "plugin.cfg"))
                    .GetValueOrDefault(("configuration", "id"), "")
                    .Trim('"') == PluginId
            );

    /// <summary>
    /// Puts everything in <paramref name="source"/> in place of what's in the plugin's folder, except its data. Files
    /// the player or HomeTeam added there stay, as they do when the new folder is copied over the old one.
    /// </summary>
    static void Swap(string source, string target, string old)
    {
        List<(string From, string To)> moved = [];
        void Move(string from, string to)
        {
            Directory.Move(from, to); // files too
            moved.Add((from, to));
        }
        void MoveAll(string from, string to)
        {
            foreach (var entry in Directory.GetFileSystemEntries(from))
            {
                var name = Path.GetFileName(entry);
                if (!name.Equals(DataFolder, StringComparison.OrdinalIgnoreCase))
                {
                    Move(entry, Path.Combine(to, name));
                }
            }
        }
        try
        {
            // Left by an update that was cut off, or that couldn't delete it.
            if (Directory.Exists(old))
            {
                KeepAdded(old, target, Move);
                DeleteFolder(old);
                moved.Clear();
            }
            Directory.CreateDirectory(old);
            MoveAll(target, old);
            MoveAll(source, target);
            KeepAdded(old, target, Move);
        }
        catch (Exception e)
        {
            var stuck = 0;
            foreach (var (from, to) in Enumerable.Reverse(moved))
            {
                try
                {
                    Directory.Move(to, from);
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException)
                {
                    stuck++;
                }
            }
            throw new IOException(
                stuck == 0
                    ? $"HomeTeam's files are in use, so nothing was changed. Close its dashboard and Visual Pinball X, then try again. ({e.Message})"
                    : $"HomeTeam's files are in use, and it's only partly installed now. Your players and progress are safe. Close its dashboard and Visual Pinball X, then install it again. ({e.Message})",
                e
            );
        }
        TryDeleteFolder(old); // or the next update does it
    }

    /// <summary>
    /// Moves back what the new copy doesn't have: a backup the player made, or a descriptor HomeTeam made for a newer
    /// VPMU. Not its log, which is about the old copy.
    /// </summary>
    static void KeepAdded(string old, string target, Action<string, string> move)
    {
        foreach (var folder in (string[])["", "descriptors"])
        {
            var from = Path.Combine(old, folder);
            var to = Path.Combine(target, folder);
            if (!Directory.Exists(from) || !Directory.Exists(to))
            {
                continue;
            }
            foreach (var entry in Directory.GetFileSystemEntries(from))
            {
                var dest = Path.Combine(to, Path.GetFileName(entry));
                if (
                    !Path.Exists(dest)
                    && !entry.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
                )
                {
                    move(entry, dest);
                }
            }
        }
    }

    static void TryDeleteFolder(string dir)
    {
        try
        {
            DeleteFolder(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void DeleteFolder(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- The dashboard ----

    /// <summary>
    /// Opens HomeTeam's dashboard in the browser with HomeTeam's script, starting it if it isn't running. The first time,
    /// Windows asks whether other devices may reach it.
    /// </summary>
    /// <returns>Whether it opened, and what the script said: the address for a phone, or what went wrong.</returns>
    public static (bool Opened, string Said) OpenDashboard(AppSettings s) =>
        PluginDir(s) is { } dir
            // Long enough for someone to answer Windows' question.
            ? RunDashboard(dir, "open", TimeSpan.FromMinutes(3))
            : throw new InvalidOperationException("HomeTeam isn't installed.");

    /// <summary>
    /// Stops the dashboard, if it runs. False when it didn't stop: its files can't be replaced then, and an update says so.
    /// </summary>
    public static bool StopDashboard(AppSettings s) =>
        PluginDir(s) is not { } dir
        || !File.Exists(DashboardScript(dir))
        || RunDashboard(dir, "stop", TimeSpan.FromSeconds(20)).Ok;

    /// <summary>The port the dashboard always uses.</summary>
    const int DashboardPort = 7462;

    /// <summary>The dashboard is running, whoever started it.</summary>
    public static bool IsDashboardRunning() =>
        System
            .Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Any(l => l.Port == DashboardPort);

    static string DashboardScript(string dir) => Path.Combine(dir, "web", "dashboard.ps1");

    static (bool Ok, string Said) RunDashboard(string dir, string action, TimeSpan wait)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            WorkingDirectory = dir,
        };
        foreach (
            var arg in (string[])
                ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", DashboardScript(dir), action]
        )
        {
            psi.ArgumentList.Add(arg);
        }
        using var process =
            Process.Start(psi) ?? throw new InvalidOperationException("PowerShell didn't start.");
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(wait))
        {
            return (false, "It took too long to answer.");
        }
        // The dashboard it started may still hold the output open.
        return (process.ExitCode == 0, output.Wait(2000) ? output.Result.Trim() : "");
    }

    /// <summary>The address for a phone in what the dashboard's script said, or null.</summary>
    public static string? PhoneAddress(string said) =>
        AddressRegex()
            .Matches(said)
            .Select(m => m.Value)
            .FirstOrDefault(a => !a.Contains("localhost", StringComparison.OrdinalIgnoreCase));

    // ---- Playing ----

    /// <summary>
    /// HomeTeam is used. Without the app's VPX settings a launch can't turn it on, so then it isn't.
    /// </summary>
    public static bool IsOn(AppSettings s) => s.HomeTeamEnabled && s.ApplyVpxSettings;

    /// <summary>Turns the plugin on or off for one launch of a table it covers; nothing for other tables.</summary>
    public static List<(string Section, string Key, string Value)> LaunchSettings(
        AppSettings s,
        TableManifest table
    ) =>
        TitleFor(table) != null && PluginDir(s) != null
            ? [("Plugin." + PluginId, "Enable", s.HomeTeamEnabled ? "1" : "0")]
            : [];

    /// <summary>
    /// The players to choose from before a table starts, the one the game signs in first. Empty when there's nothing
    /// to ask: fewer than two, a table HomeTeam doesn't cover, or HomeTeam is off.
    /// </summary>
    public static IReadOnlyList<HomeTeamPlayer> PlayersToAsk(AppSettings s, TableManifest table)
    {
        // With profiles, or a guest, the current pick says who is playing.
        if (
            UserProfiles.Any(s)
            || s.HomeTeamImported
            || s.CurrentProfile == UserProfiles.GuestId
            || !IsOn(s)
            || TitleFor(table) == null
            || Data(s) is not { } data
        )
        {
            return [];
        }
        try
        {
            var players = data.Players().Where(p => !string.IsNullOrEmpty(p.Uuid)).ToList();
            var first = HomeTeamData.DefaultOf(players);
            return players.Count < 2 ? [] : [.. players.OrderBy(p => p == first ? 0 : 1)];
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return [];
        }
    }

    [GeneratedRegex(@"(the plugin stays off|could not start the agent).*", RegexOptions.IgnoreCase)]
    private static partial Regex ProblemRegex();

    [GeneratedRegex("http://[^ \\t\\r\\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex AddressRegex();

    [GeneratedRegex(@"\b(hooked VPMU|started the agent)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WorkedRegex();

    [GeneratedRegex(@"vpmu-net[-_ ]v?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase)]
    private static partial Regex VersionRegex();
}
