using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace VPTableManager.Services;

/// <summary>
/// Installs and updates VPMU (github.com/VPMUnleashed/vpmu), the VPX plugin that runs Stern SPIKE 2 machines and some
/// other makers'. VPMU's setup does the install: the app downloads it, checks it and runs it for the VPX the app uses.
/// </summary>
public static class VpmuSetup
{
    public const string PluginId = "VPMU";
    const string LatestApi = "https://api.github.com/repos/VPMUnleashed/vpmu/releases/latest";
    const string SumsFile = "SHA256SUMS.txt";
    const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{346FABBE-4FB7-43BF-B145-3C9D53E00803}_is1";

    /// <summary>
    /// VPMU.exe, which makes ROM sets; null when it isn't there. It's looked for in the folder the player chose, else
    /// found by itself. VPTM_VPMU_DIR is its folder, for tests.
    /// </summary>
    public static string? ExePath(AppSettings s) =>
        Environment.GetEnvironmentVariable("VPTM_VPMU_DIR") is { Length: > 0 } test ? ExeIn(test)
        : s.VpmuDir.Length > 0 ? ExeIn(s.VpmuDir)
        : DetectDir(s) is { } dir ? ExeIn(dir)
        : null;

    static string? ExeIn(string dir) =>
        Path.Combine(dir, "VPMU.exe") is var exe && File.Exists(exe) ? exe : null;

    /// <summary>
    /// The folder of a VPMU that's on this PC: where its setup put it, else its usual folder or one in or beside the
    /// VPX folder. Null when none of them has VPMU.exe.
    /// </summary>
    public static string? DetectDir(AppSettings s)
    {
        string?[] dirs =
        [
            InstallLocation(),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "VPMU"
            ),
            InFolder(s.VpxDir),
            InFolder(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(s.VpxDir))),
            InFolder(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
        ];
        return dirs.OfType<string>().FirstOrDefault(d => ExeIn(d) != null);

        static string? InFolder(string? parent) =>
            string.IsNullOrEmpty(parent) ? null : Path.Combine(parent, "VPMU");
    }

    static string? InstallLocation()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") as string is { Length: > 0 } dir ? dir : null;
    }

    /// <summary>
    /// The folder of the VPMU plugin the app's VPX loads; null when it has none. As VPX and VPMU's setup find it: any
    /// plugin folder whose plugin.cfg has VPMU's id, in VPX's program folder first.
    /// </summary>
    public static string? PluginDir(AppSettings s) =>
        ((string?[])[s.VpxDir, VpxIniLayers.PrefsFolder(s)])
            .Where(d => !string.IsNullOrEmpty(d))
            .Select(d => Path.Combine(d!, "plugins"))
            .Where(Directory.Exists)
            .SelectMany(d => Directory.GetDirectories(d).Order(StringComparer.OrdinalIgnoreCase))
            .FirstOrDefault(IsPlugin);

    /// <summary>A folder VPX takes for VPMU: a plugin without its library, such as a leftover, isn't one.</summary>
    static bool IsPlugin(string dir)
    {
        var cfg = Path.Combine(dir, "plugin.cfg");
        if (!File.Exists(cfg))
        {
            return false;
        }
        var ini = IniFile.Read(cfg);
        string Get(string section, string key) =>
            ini.GetValueOrDefault((section, key), "").Trim('"');
        if (!Get("configuration", "id").Equals(PluginId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var library = Get("libraries", "windows.x64");
        return !OperatingSystem.IsWindows()
            || (library.Length > 0 && File.Exists(Path.Combine(dir, library)));
    }

    /// <summary>The version of that plugin ("1.4.6"); null when there is none.</summary>
    public static string? InstalledVersion(AppSettings s) =>
        PluginDir(s) is { } dir
            ? IniFile
                .Read(Path.Combine(dir, "plugin.cfg"))
                .GetValueOrDefault(("configuration", "version"), "")
                .Trim('"')
            : null;

    /// <summary>Both parts are there: the plugin for the app's VPX, and the program that makes ROM sets.</summary>
    public static bool IsInstalled(AppSettings s) =>
        ExePath(s) != null && InstalledVersion(s) != null;

    /// <summary>A VPMU release: its setup, and the file with the checksums.</summary>
    public sealed record Release(string Version, string FileName, string Url, string SumsUrl);

    public static async Task<Release?> FindLatestAsync(CancellationToken ct) =>
        OperatingSystem.IsWindows()
            ? ParseLatest(await GitHubApi.GetStringAsync(LatestApi, ct))
            : null;

    public static Release? ParseLatest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        string? setup = null,
            setupUrl = null,
            sums = null;
        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString()!;
            var url = asset.GetProperty("browser_download_url").GetString()!;
            if (name.EndsWith("-windows-x64-setup.exe", StringComparison.OrdinalIgnoreCase))
            {
                (setup, setupUrl) = (name, url);
            }
            else if (name.Equals(SumsFile, StringComparison.OrdinalIgnoreCase))
            {
                sums = url;
            }
        }
        return setup == null || setupUrl == null || sums == null
            ? null
            : new Release(
                doc.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v', 'V'),
                setup,
                setupUrl,
                sums
            );
    }

    public static bool IsNewer(string latest, string installed) =>
        Version.TryParse(latest, out var a) && Version.TryParse(installed, out var b)
            ? a > b
            : latest != installed;

    /// <summary>The checksum for a file in SHA256SUMS.txt ("hash  name" lines), or null.</summary>
    public static string? ChecksumFor(string sums, string fileName) =>
        sums.Split('\n')
            .Select(l => l.Split((char[])[' ', '\t', '\r'], 2, StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(p =>
                p.Length == 2
                && p[1].Trim().TrimStart('*').Equals(fileName, StringComparison.OrdinalIgnoreCase)
            )
            ?[0];

    /// <summary>Why VPMU can't be installed now, or null. Its setup refuses for the same reasons.</summary>
    public static string? WhyNot(AppSettings s) =>
        !OperatingSystem.IsWindows() ? "The app can only install VPMU on Windows."
        : VpxSetup.FindExe(s) == null
            ? "Install Visual Pinball X first, on Setup → Visual Pinball X."
        : Launcher.IsVpxRunning(s) ? "Close Visual Pinball X first."
        : VpxIniLayers.PrefsFolder(s) is not { } prefs
        || !File.Exists(Path.Combine(prefs, "VPinballX.ini"))
            ? "Start Visual Pinball X once and close it. VPMU needs the settings file it makes."
        : ChosenFolderProblem(s);

    /// <summary>Why VPMU can't be installed or updated in the folder the player chose; null when it can, or none is.</summary>
    public static string? ChosenFolderProblem(AppSettings s)
    {
        if (s.VpmuDir.Length == 0)
        {
            return null;
        }
        if (FolderProblem(s, s.VpmuDir) is { } why)
        {
            return why + " Change the VPMU folder on Setup → Visual Pinball X.";
        }
        // VPMU's own rule for moving it: the old files would stay, and uninstalling would put the old plugin back.
        return InstallLocation() is { } last && ExeIn(last) != null && !SameFolder(last, s.VpmuDir)
            ? $"VPMU's setup installed it in {Path.TrimEndingDirectorySeparator(last)}. To move it, uninstall it first "
                + "(Windows Settings → Apps), or clear the VPMU folder on Setup → Visual Pinball X to keep using it there."
            : null;
    }

    /// <summary>Why VPMU's setup would refuse the folder, or null. It asks for no administrator rights.</summary>
    static string? FolderProblem(AppSettings s, string dir)
    {
        if (!Path.IsPathFullyQualified(dir))
        {
            return $"{dir} isn't a full folder path.";
        }
        var exists = Directory.Exists(dir);
        if (
            SameFolder(dir, s.VpxDir)
            || (exists && Directory.EnumerateFiles(dir, "VPinballX*.exe").Any())
        )
        {
            return $"{dir} is Visual Pinball X's program folder. VPMU needs a folder of its own, such as {Path.Combine(dir, "VPMU")}.";
        }
        if (File.Exists(Path.Combine(dir, "VPinballX.ini")))
        {
            return $"{dir} is Visual Pinball X's settings folder. VPMU needs a folder of its own.";
        }
        if (File.Exists(Path.Combine(dir, "plugin.cfg")))
        {
            return $"{dir} is a plugin's folder. VPMU needs a folder of its own.";
        }
        return CanWriteIn(dir)
            ? null
            : $"VPMU's setup can't write in {dir}: it doesn't ask for administrator rights.";
    }

    static bool SameFolder(string a, string b) =>
        b.Length > 0
        && Path.TrimEndingDirectorySeparator(Path.GetFullPath(a))
            .Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                StringComparison.OrdinalIgnoreCase
            );

    /// <summary>A file can be made in the folder, or in the nearest one above it that exists.</summary>
    static bool CanWriteIn(string dir)
    {
        var there = dir;
        while (!Directory.Exists(there) && Path.GetDirectoryName(there) is { } parent)
        {
            there = parent;
        }
        try
        {
            using var file = new FileStream(
                Path.Combine(there, $"vptm-write-check-{Guid.NewGuid():N}.tmp"),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                1,
                FileOptions.DeleteOnClose
            );
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The folder to give VPMU's setup; null to leave it to the setup, which keeps the folder of its last install. A
    /// copy the setup didn't make is updated where it is, unless the setup would refuse that folder.
    /// </summary>
    static string? TargetDir(AppSettings s) =>
        s.VpmuDir.Length > 0 ? s.VpmuDir
        : InstallLocation() is { } last && ExeIn(last) != null ? null
        : DetectDir(s) is { } found && FolderProblem(s, found) == null ? found
        : null;

    public static async Task InstallAsync(
        AppSettings s,
        Release release,
        Action<string> status,
        IProgress<double>? progress,
        CancellationToken ct
    )
    {
        if (WhyNot(s) is { } why)
        {
            throw new InvalidOperationException(why);
        }

        var dir = Path.Combine(
            Path.GetTempPath(),
            "vptm-vpmu-" + Guid.NewGuid().ToString("N")[..8]
        );
        Directory.CreateDirectory(dir);
        try
        {
            status($"Downloading VPMU {release.Version}…");
            var setup = Path.Combine(dir, "VPMU-setup.exe");
            await Http.DownloadFileAsync(release.Url, setup, progress, ct);
            var expected =
                ChecksumFor(await Http.Client.GetStringAsync(release.SumsUrl, ct), release.FileName)
                ?? throw new InvalidDataException(
                    $"VPMU's release has no checksum for {release.FileName}, so it wasn't installed."
                );
            await using (var f = File.OpenRead(setup))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "The VPMU download doesn't match its checksum, so it wasn't installed. Try again."
                    );
                }
            }
            // VPX may have been started during the download.
            if (WhyNot(s) is { } whyNow)
            {
                throw new InvalidOperationException(whyNow);
            }

            status($"Installing VPMU {release.Version}…");
            var log = Path.Combine(AppSettings.DataDir, "vpmu-setup.log");
            Directory.CreateDirectory(AppSettings.DataDir);
            var target = TargetDir(s);
            var psi = new ProcessStartInfo(setup) { UseShellExecute = false };
            foreach (
                var arg in (string[])
                    [
                        "/SILENT",
                        "/NORESTART",
                        "/SUPPRESSMSGBOXES",
                        "/VPXUSER=" + VpxIniLayers.PrefsFolder(s),
                        "/VPXAPP=" + Path.GetDirectoryName(VpxSetup.FindExe(s)),
                        "/LOG=" + log,
                    ]
            )
            {
                psi.ArgumentList.Add(arg);
            }
            // Without it, the setup keeps the folder of its last install, else takes its usual one.
            if (target != null)
            {
                psi.ArgumentList.Add("/DIR=" + target);
            }
            using var process =
                Process.Start(psi)
                ?? throw new InvalidOperationException("VPMU's setup didn't start.");
            // Not cancelled partway: that would leave half an install.
            await process.WaitForExitAsync(CancellationToken.None);
            if (process.ExitCode != 0 || !IsInstalled(s))
            {
                throw new InvalidOperationException(
                    $"VPMU's setup didn't finish (code {process.ExitCode}). Its log is {log}."
                );
            }
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
