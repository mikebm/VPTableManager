using System.Xml.Linq;
using VrTableManager.Lobby;

namespace VrTableManager.Services;

/// <summary>The checks and changes behind Setup → Cabinet feedback (DOF).</summary>
public static class DofSetup
{
    const string Section = "Plugin.DOF";
    const string Key = "Enable";

    /// <summary>VPX's DOF plugin, whether or not it's switched on; null when this VPX doesn't have it.</summary>
    public static LobbyDof.Install? VpxPlugin(AppSettings s)
    {
        var folder = Path.Combine(s.VpxDir, "plugins", "dof");
        var dofPath = VpxIniLayers.Effective(s, vr: true).GetValueOrDefault((Section, "DOFPath"));
        var configBase = !string.IsNullOrWhiteSpace(dofPath)
            ? dofPath.Trim()
            : VpxIniLayers.PrefsFolder(s);
        return configBase != null && File.Exists(Path.Combine(folder, LobbyDof.LibDofDll))
            ? new LobbyDof.Install(folder, true, configBase)
            : null;
    }

    /// <summary>The folders the DOF Config Tool's files belong in: one for each DOF on this PC.</summary>
    public static IReadOnlyList<string> ConfigFolders(
        LobbyDof.Install? plugin,
        params IReadOnlyList<LobbyDof.Install?> dotNet
    )
    {
        var folders = new List<string>();
        if (plugin?.LibDofConfigDir is { } dir)
        {
            folders.Add(dir);
        }

        folders.AddRange(dotNet.OfType<LobbyDof.Install>().Select(d => DotNetConfigFolder(d.Folder)));
        return folders
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The ini files a DOF on this PC reads its table configs from.</summary>
    public static IReadOnlyList<string> ConfigFiles(LobbyDof.Install dof)
    {
        if (dof.IsLibDof)
        {
            return LobbyDof.ConfigFiles(dof).ToList();
        }

        var folder = DotNetConfigFolder(dof.Folder);
        return Directory.Exists(folder)
            ? Directory
                .EnumerateFiles(folder, "directoutputconfig*.ini")
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList()
            : [];
    }
    /// <summary>
    /// Where a classic DirectOutput reads its ini files: the IniFilesPath in its global config, else its Config
    /// folder.
    /// </summary>
    public static string DotNetConfigFolder(string dofFolder)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(dofFolder));
        var root =
            name.Equals("x64", StringComparison.OrdinalIgnoreCase)
            || name.Equals("x86", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dofFolder))!
                : dofFolder;
        var config = Path.Combine(root, "Config");
        var global = Path.Combine(config, LobbyDof.GlobalConfigName);
        try
        {
            if (
                File.Exists(global)
                && XDocument.Load(global).Descendants("IniFilesPath").FirstOrDefault()?.Value.Trim()
                    is { Length: > 0 } path
                && Path.IsPathFullyQualified(path)
            )
            {
                return path;
            }
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            // unreadable: DirectOutput's usual folder
        }

        return config;
    }

    /// <summary>The config numbers installed in a folder.</summary>
    public static IReadOnlyList<int> InstalledNumbers(string folder) =>
        Directory.Exists(folder)
            ? Directory
                .EnumerateFiles(folder, "directoutputconfig*.ini")
                .Select(f => Path.GetFileNameWithoutExtension(f)["directoutputconfig".Length..])
                .Select(n => int.TryParse(n, out var number) ? number : 0)
                .Order()
                .ToList()
            : [];

    /// <summary>A warning when the numbers are for some other kind of board; null when they fit.</summary>
    public static string? WrongBoard(DofBoard? board, IReadOnlyList<int> numbers) =>
        board == null
        || board.ConfigNumbers.Count == 0
        || numbers.Count == 0
        || numbers.Any(board.ConfigNumbers.Contains)
            ? null
            : $"The config has no file for a {board.Name} (directoutputconfig{board.ConfigNumbers[0]}.ini). Check which device is picked in the DOF Config Tool.";

    /// <summary>A PinOne serial port named in Cabinet.xml, which DOF mustn't open on an Ultra; null when none is.</summary>
    public static string? PinOneSerialPort(string configFolder)
    {
        if (!Directory.Exists(configFolder))
        {
            return null;
        }

        var cabinet = Path.Combine(configFolder, "Cabinet.xml");
        try
        {
            return File.Exists(cabinet)
                ? XDocument
                    .Load(cabinet)
                    .Descendants("PinOne")
                    .Select(p => p.Element("ComPort")?.Value.Trim())
                    .FirstOrDefault(p =>
                        !string.IsNullOrEmpty(p)
                        && !p.Equals("HID", StringComparison.OrdinalIgnoreCase)
                    )
                : null;
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>The ini files that decide the plugin's setting: each play mode's, or VPX's when overrides are off.</summary>
    static IReadOnlyList<string> PluginInis(AppSettings s)
    {
        if (s.ApplyVpxSettings)
        {
            return
            [
                VpxIniLayers.OverridePath(s, PlayMode.Vr),
                VpxIniLayers.OverridePath(s, PlayMode.Desktop),
                VpxIniLayers.OverridePath(s, PlayMode.Cabinet),
            ];
        }

        return VpxIniLayers.BasePath(s) is { } own ? [own] : [];
    }

    public static bool PluginOnEverywhere(AppSettings s) =>
        new[] { PlayMode.Vr, PlayMode.Desktop, PlayMode.Cabinet }.All(mode =>
            VpxIniLayers.Effective(s, mode).GetValueOrDefault((Section, Key)) == "1"
        );

    /// <summary>Switches the plugin on for every play mode, keeping what was there for <see cref="UndoPlugin"/>.</summary>
    /// <param name="save">Saves the settings. Called before any ini is changed, so Undo survives a failure.</param>
    public static void EnablePlugin(AppSettings s, Action? save = null)
    {
        var inis = PluginInis(s);
        if (inis.Count == 0)
        {
            throw new InvalidOperationException(
                "VPX has no settings file yet. Start VPX once, then try again."
            );
        }

        var before = s.DofPluginBefore ??= [];
        foreach (var ini in inis)
        {
            before.TryAdd(ini, IniFile.Read(ini).GetValueOrDefault((Section, Key)) ?? "");
        }

        save?.Invoke();

        // The app only sets up a mode's file when there is none, so creating one here mustn't skip that.
        if (s.ApplyVpxSettings)
        {
            VpxSetup.EnsureVrIni(s);
            VpxSetup.EnsureDesktopIni(s);
            VpxSetup.EnsureCabinetIni(s);
        }

        foreach (var ini in inis)
        {
            IniFile.Set(ini, Section, Key, "1");
        }
    }
    public static void UndoPlugin(AppSettings s)
    {
        foreach (var (ini, value) in s.DofPluginBefore ?? [])
        {
            if (File.Exists(ini))
            {
                IniFile.Set(ini, Section, Key, value);
            }
        }

        s.DofPluginBefore = null;
    }

    /// <summary>Programs that may hold the output board.</summary>
    static readonly string[] BoardUsers =
    [
        "VPinballX",
        "VPinball",
        "VrLobby",
        "Godot",
        "DofBridge",
        "FPLoader",
        "Future Pinball",
        "PinballFX",
        "PinballM",
        "PinUpMenu",
        "DOFLinx",
        "superdof",
        "DirectOutputConfigTester",
        "pinone-config-tool",
    ];

    /// <summary>The name of a running program that may be using the board, or null.</summary>
    public static string? BoardInUseBy() => BoardUser(RunningPrograms());

    public static string? BoardUser(IEnumerable<string> running) =>
        running.FirstOrDefault(name =>
            BoardUsers.Any(u => name.StartsWith(u, StringComparison.OrdinalIgnoreCase))
        );

    static IEnumerable<string> RunningPrograms()
    {
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            using (p)
            {
                yield return p.ProcessName;
            }
        }
    }
}
