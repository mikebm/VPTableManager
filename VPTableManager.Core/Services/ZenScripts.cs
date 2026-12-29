using System.Globalization;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>
/// The app's own UEVR Lua scripts for Zen's games. It manages those files in the game's UEVR
/// scripts folder and leaves any other script alone.
/// </summary>
public static class ZenScripts
{
    public const string CameraScript = "vptm_camera.lua";

    /// <summary>Finds the loaded table and logs it; the camera script follows it.</summary>
    public const string TableScript = "vptm_table.lua";

    /// <summary>Diagnostics: lists what the game has loaded, and shows hidden parts.</summary>
    public const string InventoryScript = "vptm_inventory.lua";
    public const string CabinetScript = "vptm_cabinet.lua";

    /// <summary>Makes the Quest controllers' triggers flip as well as their grips.</summary>
    public const string QuestScript = "vptm_quest.lua";

    static readonly Regex StartLine = new(@"^local START_MODE, [^\r\n]*", RegexOptions.Multiline);
    static readonly Regex KeyboardLine = new(@"^local KEYBOARD = [^\r\n]*", RegexOptions.Multiline);
    static readonly Regex SpotsLine = new(@"^local MENU_SPOTS = [^\r\n]*", RegexOptions.Multiline);
    static readonly Regex TablesLine = new(
        @"^local TABLE_PLACES = [^\r\n]*",
        RegexOptions.Multiline
    );

    /// <summary>A script as it is built into the app.</summary>
    public static string ScriptText(string name)
    {
        using var stream =
            typeof(ZenScripts).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} isn't built into the app.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static string CameraScriptText() => ScriptText(CameraScript);

    /// <summary>
    /// The camera script with the player's placement, the positions of single tables, and the keyboard
    /// on or off, written into it.
    /// </summary>
    public static string CameraScriptText(
        ZenCamera camera,
        bool keyboard,
        IReadOnlyDictionary<int, ZenCamera>? tables = null,
        IReadOnlyDictionary<string, ZenSpot>? spots = null
    ) => Fill(CameraScriptText(), camera.Normalized(), keyboard, tables, spots);

    static string Fill(
        string script,
        ZenCamera camera,
        bool keyboard,
        IReadOnlyDictionary<int, ZenCamera>? tables,
        IReadOnlyDictionary<string, ZenSpot>? spots = null
    )
    {
        var menus = string.Concat(
            (spots ?? new Dictionary<string, ZenSpot>())
                // The names are written into Lua: nothing but letters, digits, _ and -.
                .Where(s =>
                    s.Key.Length > 0
                    && s.Key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
                )
                // The middle of the world is a camera the game hadn't placed yet, saved by an older script:
                // it would put you on the floor.
                .Where(s => s.Value is not { X: 0, Y: 0, Z: 0 })
                .OrderBy(s => s.Key, StringComparer.Ordinal)
                .Select(s =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $" [\"{s.Key}\"] = {{ {s.Value.X}, {s.Value.Y}, {s.Value.Z}, {s.Value.Yaw} }},"
                    )
                )
        );
        script = SpotsLine.Replace(
            script,
            "local MENU_SPOTS = {" + menus + (menus == "" ? "}" : " }")
        );
        var places = string.Concat(
            (tables ?? new Dictionary<int, ZenCamera>())
                .OrderBy(t => t.Key)
                .Select(t => (t.Key, Place: t.Value.Normalized()))
                .Select(t =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $" [{t.Key}] = {{ \"{t.Place.Mode}\", {t.Place.Height}, {t.Place.Turn}, {t.Place.Forward}, {t.Place.Side} }},"
                    )
                )
        );
        script = StartLine.Replace(
            script,
            string.Create(
                CultureInfo.InvariantCulture,
                $"local START_MODE, START_HEIGHT, START_TURN, START_FORWARD, START_SIDE = \"{camera.Mode}\", {camera.Height}, {camera.Turn}, {camera.Forward}, {camera.Side}"
            )
        );
        script = TablesLine.Replace(
            script,
            "local TABLE_PLACES = {" + places + (places == "" ? "}" : " }")
        );
        return KeyboardLine.Replace(script, "local KEYBOARD = " + (keyboard ? "true" : "false"));
    }

    /// <summary>
    /// Puts the camera script into <paramref name="profileDir"/>'s scripts folder, or takes it out
    /// when <paramref name="wanted"/> is false. A copy that was edited, or is from another version of
    /// the app, is kept as .bak; one that only holds other placements is not.
    /// </summary>
    public static void Apply(
        string profileDir,
        bool wanted,
        ZenCamera? camera = null,
        bool keyboard = false,
        IReadOnlyDictionary<int, ZenCamera>? tables = null,
        IReadOnlyDictionary<string, ZenSpot>? spots = null
    ) =>
        Install(
            profileDir,
            CameraScript,
            wanted ? CameraScriptText(camera ?? new ZenCamera(), keyboard, tables, spots) : null,
            existing => Fill(existing, new ZenCamera(), false, null) == CameraScriptText()
        );

    /// <summary>The same for a script with nothing written into it.</summary>
    public static void ApplyFixed(string profileDir, string name, bool wanted) =>
        Install(
            profileDir,
            name,
            wanted ? ScriptText(name) : null,
            existing => existing == ScriptText(name)
        );

    /// <summary>
    /// Takes out a script from before the rename. One that differs from today's only by the names is deleted; any
    /// other is kept as .bak, which UEVR doesn't run.
    /// </summary>
    static void SetAside(string script, Func<string, bool> unedited)
    {
        if (!File.Exists(script) || !LegacyNames.MayRename(script))
        {
            return;
        }

        if (unedited(LegacyNames.New(File.ReadAllText(script))))
        {
            File.Delete(script);
            return;
        }

        // Never over a .bak already there: that one is the player's edited copy.
        var backup = File.Exists(script + ".bak") ? script + ".old.bak" : script + ".bak";
        File.Move(script, backup, overwrite: true);
    }

    static void Install(string profileDir, string name, string? text, Func<string, bool> unedited)
    {
        var path = Path.Combine(profileDir, "scripts", name);
        SetAside(Path.Combine(profileDir, "scripts", LegacyNames.Old(name)), unedited);
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path);
            if (existing == text)
            {
                return;
            }

            if (!unedited(existing))
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }

            File.Delete(path);
        }

        if (text != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }
}
