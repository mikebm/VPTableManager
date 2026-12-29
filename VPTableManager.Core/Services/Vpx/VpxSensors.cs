using System.Globalization;

namespace VPTableManager.Services;

/// <summary>
/// VPX's nudge, plunger and sound output settings, written into the manager's settings file for each play mode
/// picked, and put back by <see cref="Undo"/>.
/// </summary>
public static class VpxSensors
{
    /// <summary>VPX's "Playfield Output Mode" choices, in the order it numbers them.</summary>
    public static IReadOnlyList<string> SoundModes { get; } =
    [
        "2 front channels",
        "2 rear channels",
        "Up to 6 channels, rear at lockbar",
        "Up to 6 channels, front at lockbar",
        "6ch side and rear at lockbar, legacy mixing",
        "6ch side and rear at lockbar, new mixing",
        "Front right channel only",
    ];

    /// <summary>VPX's "Backglass Output Mode" choices, in the order it numbers them.</summary>
    public static IReadOnlyList<string> BackglassModes { get; } =
    ["2 front channels", "Front left channel only"];

    /// <summary>The mode Cleveland's four exciters are set up for.</summary>
    public const int SsfMode = 5;

    /// <summary>The value of one unit of a PinOne's velocity axis in m/s, from Cleveland's guide.</summary>
    public const double PinOneVelocityScale = 0.2048;

    /// <summary>VPX numbers a joystick's axes from 512, in SDL's order.</summary>
    static string Mapping(string device, int axis, char kind, double scale) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{device};{512 + axis};{kind};0.000000;{scale:F6};1.000000"
        );

    /// <summary>
    /// One nudge sensor on the board. With <paramref name="velocity"/> it's VPX's cabinet sensor reading the board's
    /// speed axes; without, a game controller's position axes.
    /// </summary>
    public static IReadOnlyList<(string Section, string Key, string Value)> Nudge(
        string device,
        bool velocity,
        int axisX,
        int axisY,
        double scale,
        bool invertX,
        bool invertY
    )
    {
        if (axisX == axisY)
        {
            throw new ArgumentException("Pick a different axis for each direction.");
        }

        var kind = velocity ? 'V' : 'P';
        var (x, y) = velocity ? ("VelX", "VelY") : ("X", "Y");
        return
        [
            ("Input", "NudgeSensorCount", "1"),
            ("Input", "Mapping.Nudge0.Type", velocity ? "2" : "0"),
            ("Input", "Mapping.Nudge0.Strength", "1.0"),
            (
                "Input",
                "Mapping.Nudge0." + x,
                Mapping(device, axisX, kind, invertX ? -scale : scale)
            ),
            (
                "Input",
                "Mapping.Nudge0." + y,
                Mapping(device, axisY, kind, invertY ? -scale : scale)
            ),
        ];
    }

    public static IReadOnlyList<(string Section, string Key, string Value)> Plunger(
        string device,
        int axis,
        bool invert
    ) =>
        [
            ("Input", "PlungerSensorCount", "1"),
            ("Input", "Mapping.Plunger0.Position", Mapping(device, axis, 'P', invert ? -1 : 1)),
        ];

    /// <summary>
    /// VPX's three sound outputs and their output modes. A null device is Windows' default for the playfield and
    /// backglass, and off for haptics, which are a second copy of the playfield sounds.
    /// </summary>
    public static IReadOnlyList<(string Section, string Key, string Value)> Sound(
        string? playfield,
        int playfieldMode,
        string? backglass,
        int backglassMode,
        string? haptic,
        int hapticMode
    )
    {
        static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        return
        [
            ("Player", "SoundDevice", playfield ?? ""),
            ("Player", "Sound3D", Number(playfieldMode)),
            ("Player", "SoundDeviceBG", backglass ?? ""),
            ("Player", "Sound3DBackglass", Number(backglassMode)),
            ("Player", "SoundDeviceHaptic", haptic ?? ""),
            ("Player", "Sound3DHaptic", Number(hapticMode)),
        ];
    }

    /// <param name="save">Saves the app's settings. Called before any file is changed, so Undo survives a failure.</param>
    public static void Apply(
        AppSettings s,
        IReadOnlyList<PlayMode> modes,
        IReadOnlyList<(string Section, string Key, string Value)> entries,
        Action? save = null
    )
    {
        if (modes.Count == 0)
        {
            throw new InvalidOperationException("Tick at least one way of playing.");
        }

        if (!s.ApplyVpxSettings)
        {
            throw new InvalidOperationException(
                "The manager's VPX settings are switched off, so VPX wouldn't read these. Switch them on first."
            );
        }

        // First, since setting up a cabinet file can copy the desktop one: what Undo puts back is what's there now.
        // The app only sets up a mode's file when there is none, so creating one here mustn't skip that.
        foreach (var mode in modes)
        {
            if (mode == PlayMode.Vr)
            {
                VpxSetup.EnsureVrIni(s);
            }
            else if (mode == PlayMode.Cabinet)
            {
                VpxSetup.EnsureCabinetIni(s);
            }
            else
            {
                VpxSetup.EnsureDesktopIni(s);
            }
        }

        var before = s.VpxSensorsBefore ??= [];
        foreach (var mode in modes)
        {
            var ini = VpxIniLayers.OverridePath(s, mode);
            var file = IniFile.Read(ini);
            if (!before.TryGetValue(ini, out var kept))
            {
                before[ini] = kept = [];
            }

            foreach (var (section, key, _) in entries)
            {
                kept.TryAdd(section + "/" + key, file.GetValueOrDefault((section, key)) ?? "");
            }
        }

        save?.Invoke();

        var own = VpxIniLayers.BasePath(s) is { } path ? IniFile.Read(path) : IniFile.Read("");
        foreach (var mode in modes)
        {
            var ini = VpxIniLayers.OverridePath(s, mode);
            foreach (var section in entries.GroupBy(e => e.Section))
            {
                VpxIniLayers.SetOverrides(ini, section.Key, section.Select(e => (e.Key, e.Value)));
                // Empty means VPX's default, also over a value in the player's VPinballX.ini.
                VpxIniLayers.NoteSetToDefault(
                    ini,
                    section.Key,
                    section
                        .Where(e =>
                            e.Value == ""
                            && !string.IsNullOrEmpty(own.GetValueOrDefault((e.Section, e.Key)))
                        )
                        .Select(e => e.Key)
                        .ToList()
                );
            }
        }
    }

    /// <summary>Nudge and plunger are in VPX's [Input], sound in [Player].</summary>
    public const string SensorSection = "Input",
        SoundSection = "Player";

    public static bool CanUndo(AppSettings s, string section) =>
        s.VpxSensorsBefore?.Values.Any(v => v.Keys.Any(k => k.StartsWith(section + "/"))) == true;

    /// <summary>Puts back what each file had in this section before the first <see cref="Apply"/>.</summary>
    public static void Undo(AppSettings s, string section)
    {
        foreach (var (ini, values) in s.VpxSensorsBefore ?? [])
        {
            var names = values.Keys.Where(k => k.StartsWith(section + "/")).ToList();
            if (File.Exists(ini))
            {
                foreach (var name in names)
                {
                    VpxIniLayers.SetOverrides(
                        ini,
                        section,
                        [(name[(section.Length + 1)..], values[name])]
                    );
                }

                IniFile.RemoveEmpty(ini, sections: true);
            }

            foreach (var name in names)
            {
                values.Remove(name);
            }
        }

        foreach (var done in s.VpxSensorsBefore?.Where(f => f.Value.Count == 0).ToList() ?? [])
        {
            s.VpxSensorsBefore!.Remove(done.Key);
        }
    }

    /// <summary>A sensor mapping as <see cref="Nudge"/> and <see cref="Plunger"/> write it, or null.</summary>
    public static (string Device, int Axis, double Scale)? Parse(string? mapping)
    {
        var parts = mapping?.Split(';');
        return
            parts is { Length: 6 }
            && int.TryParse(parts[1], out var axis)
            && axis >= 512
            && double.TryParse(
                parts[4],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var scale
            )
            ? (parts[0], axis - 512, scale)
            : null;
    }
}
