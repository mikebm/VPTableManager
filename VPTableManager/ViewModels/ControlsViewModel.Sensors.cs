using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// Setup → VPX controls: nudge and plunger on a cabinet board.
public sealed partial class ControlsViewModel
{
    public IReadOnlyList<string> AxisNames { get; } =
    [
        "Axis 1 (X)",
        "Axis 2 (Y)",
        "Axis 3 (Z)",
        "Axis 4 (Rx)",
        "Axis 5 (Ry)",
        "Axis 6 (Rz)",
        "Axis 7",
        "Axis 8",
    ];

    public ObservableCollection<ControllerAxes> Boards { get; } = [];

    [ObservableProperty]
    public partial ControllerAxes? SensorBoard { get; set; }

    [ObservableProperty]
    public partial bool NudgeUsesVelocity { get; set; } = true;

    [ObservableProperty]
    public partial int NudgeAxisX { get; set; } = 3;

    [ObservableProperty]
    public partial int NudgeAxisY { get; set; } = 4;

    [ObservableProperty]
    public partial double NudgeScale { get; set; } = VpxSensors.PinOneVelocityScale;

    [ObservableProperty]
    public partial bool NudgeInvertX { get; set; }

    [ObservableProperty]
    public partial bool NudgeInvertY { get; set; }

    [ObservableProperty]
    public partial int PlungerAxis { get; set; } = 2;

    [ObservableProperty]
    public partial bool PlungerInvert { get; set; }

    [ObservableProperty]
    public partial bool SensorsForVr { get; set; } = true;

    [ObservableProperty]
    public partial bool SensorsForCabinet { get; set; } = true;

    [ObservableProperty]
    public partial bool SensorsForDesktop { get; set; }

    [ObservableProperty]
    public partial string AxisReadout { get; set; } = "";

    [ObservableProperty]
    public partial string SensorStatus { get; set; } = "";

    DispatcherTimer? _axisTimer;

    /// <summary>Where each axis was when reading started, to say which one has moved.</summary>
    IReadOnlyList<short> _axisStart = [];

    // Position axes are X and Y on the board; speed axes are Rx and Ry.
    partial void OnNudgeUsesVelocityChanged(bool value)
    {
        NudgeAxisX = value ? 3 : 0;
        NudgeAxisY = value ? 4 : 1;
        NudgeScale = value ? VpxSensors.PinOneVelocityScale : 1;
    }

    partial void OnSensorBoardChanged(ControllerAxes? value)
    {
        _axisStart = value?.Values ?? [];
        if (value != null && value.Device != _formDevice)
        {
            _formDevice = value.Device;
            ReadSensors(value.Device);
        }
    }

    /// <summary>The board the form was filled from, so later changes to it aren't overwritten.</summary>
    string? _formDevice;

    /// <summary>Starts the form from what VPX has on this board, so SAVE doesn't replace it with defaults.</summary>
    void ReadSensors(string device)
    {
        try
        {
            var mode = SensorModes().DefaultIfEmpty(PlayMode.Cabinet).First();
            var ini = VpxIniLayers.Effective(Settings, mode);
            (string Device, int Axis, double Scale)? Saved(string key) =>
                VpxSensors.Parse(ini.GetValueOrDefault(("Input", key))) is { } m
                && m.Device == device
                && m.Axis < AxisNames.Count
                    ? m
                    : null;

            // VPX can have several sensors: the first on this board is the one shown.
            for (var i = 0; i < 4; i++)
            {
                var velocity =
                    ini.GetValueOrDefault(("Input", $"Mapping.Nudge{i}.Type")) is "1" or "2";
                var (x, y) = velocity ? ("VelX", "VelY") : ("X", "Y");
                if (
                    Saved($"Mapping.Nudge{i}.{x}") is { } left
                    && Saved($"Mapping.Nudge{i}.{y}") is { } front
                )
                {
                    NudgeUsesVelocity = velocity; // first: it resets the axes
                    NudgeAxisX = left.Axis;
                    NudgeAxisY = front.Axis;
                    NudgeScale = Math.Abs(left.Scale);
                    NudgeInvertX = left.Scale < 0;
                    NudgeInvertY = front.Scale < 0;
                    break;
                }
            }

            for (var i = 0; i < 4; i++)
            {
                if (Saved($"Mapping.Plunger{i}.Position") is { } plunger)
                {
                    PlungerAxis = plunger.Axis;
                    PlungerInvert = plunger.Scale < 0;
                    break;
                }
            }
        }
        catch (Exception e)
        {
            SensorStatus = "Couldn't read VPX's nudge and plunger settings: " + e.Message;
        }
    }

    public bool IsReadingBoard => _axisTimer != null;

    /// <summary>Reading stopped because another window came to the front, and starts again on the way back.</summary>
    public bool ResumeReading { get; set; }

    /// <summary>Lists the controllers and shows the picked one's axes until the section is left.</summary>
    [RelayCommand]
    void ReadBoard()
    {
        if (_joysticks == null)
        {
            _joysticks = JoystickCapture.TryOpen(Settings, out var why);
            if (_joysticks == null)
            {
                SensorStatus = why ?? "Couldn't read controllers.";
                return;
            }
        }

        if (_axisTimer == null)
        {
            _axisTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _axisTimer.Tick += (_, _) => ShowAxes();
            _axisTimer.Start();
        }

        _axisStart = [];
        if (ShowAxes())
        {
            SensorStatus =
                Boards.Count == 0 ? "No controller found. Plug in the board (joystick mode)." : "";
        }
    }

    /// <summary>False when the controllers couldn't be read; reading stops then.</summary>
    bool ShowAxes()
    {
        try
        {
            UpdateAxes();
            return true;
        }
        catch (Exception e)
        {
            ReleaseControllers();
            SensorStatus = "Couldn't read the controllers: " + e.Message;
            return false;
        }
    }

    void UpdateAxes()
    {
        if (_joysticks == null)
        {
            return;
        }

        var found = _joysticks.Axes();
        if (!found.Select(b => b.Device).SequenceEqual(Boards.Select(b => b.Device)))
        {
            var picked = SensorBoard?.Device;
            Boards.Clear();
            foreach (var board in found)
            {
                Boards.Add(board);
            }

            SensorBoard =
                Boards.FirstOrDefault(b => b.Device == picked)
                ?? Boards.FirstOrDefault(b =>
                    b.Name.Contains("PinOne", StringComparison.OrdinalIgnoreCase)
                )
                ?? Boards.FirstOrDefault();
        }

        var now = found.FirstOrDefault(b => b.Device == SensorBoard?.Device)?.Values;
        if (now == null)
        {
            AxisReadout = "";
            return;
        }

        if (_axisStart.Count != now.Count)
        {
            _axisStart = now;
        }

        var moved = Enumerable
            .Range(0, now.Count)
            .OrderByDescending(i => Math.Abs(now[i] - _axisStart[i]))
            .FirstOrDefault();
        AxisReadout =
            string.Join(
                "\n",
                now.Select(
                    (v, i) =>
                        $"{AxisNames.ElementAtOrDefault(i) ?? "Axis " + (i + 1)}: {v / 32768.0, 6:F2}"
                )
            )
            // Always there, so what's below doesn't jump as it comes and goes.
            + "\nMoved furthest: "
            + (
                now.Count > 0 && Math.Abs(now[moved] - _axisStart[moved]) > 3000
                    ? AxisNames.ElementAtOrDefault(moved)
                    : "none yet"
            );
    }

    void StopReadingBoard()
    {
        _axisTimer?.Stop();
        _axisTimer = null;
        AxisReadout = "";
    }

    List<PlayMode> SensorModes()
    {
        var modes = new List<PlayMode>();
        if (SensorsForVr)
        {
            modes.Add(PlayMode.Vr);
        }

        if (SensorsForCabinet)
        {
            modes.Add(PlayMode.Cabinet);
        }

        if (SensorsForDesktop)
        {
            modes.Add(PlayMode.Desktop);
        }

        return modes;
    }

    [RelayCommand]
    void SaveNudge() =>
        SaveSensors(
            "Nudge",
            device =>
                VpxSensors.Nudge(
                    device,
                    NudgeUsesVelocity,
                    NudgeAxisX,
                    NudgeAxisY,
                    NudgeScale,
                    NudgeInvertX,
                    NudgeInvertY
                )
        );

    [RelayCommand]
    void SavePlunger() =>
        SaveSensors("Plunger", device => VpxSensors.Plunger(device, PlungerAxis, PlungerInvert));

    void SaveSensors(
        string what,
        Func<string, IReadOnlyList<(string Section, string Key, string Value)>> entries
    )
    {
        if (SensorBoard is not { } board)
        {
            SensorStatus = "Press READ THE BOARD and pick your board first.";
            return;
        }

        try
        {
            VpxSensors.Apply(Settings, SensorModes(), entries(board.Device), Settings.Save);
            SensorStatus = $"✓ {what} saved. It's used from the next table you start.";
        }
        catch (Exception e)
        {
            SensorStatus = $"Couldn't save: {e.Message}";
        }
    }

    [RelayCommand]
    void UndoSensors()
    {
        if (!VpxSensors.CanUndo(Settings, VpxSensors.SensorSection))
        {
            SensorStatus = "Nothing to undo.";
            return;
        }

        try
        {
            VpxSensors.Undo(Settings, VpxSensors.SensorSection);
            Settings.Save();
            _formDevice = null;
            SensorStatus = "✓ Put back the nudge and plunger settings from before.";
        }
        catch (Exception e)
        {
            SensorStatus = $"Couldn't undo: {e.Message}";
        }
    }
}
