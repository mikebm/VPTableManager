using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>What the app knows about one kind of output board.</summary>
/// <param name="ConfigNumbers">The directoutputconfigNN.ini numbers the Config Tool uses for it. Empty: not checked.</param>
/// <param name="ToolRepo">The GitHub repository that releases the board's settings tool. Null when there's none.</param>
/// <param name="Advice">What to set on the board before testing.</param>
public sealed record DofBoard(
    string Id,
    string Name,
    IReadOnlyList<int> ConfigNumbers,
    string? ToolRepo,
    IReadOnlyList<string> Advice
)
{
    /// <summary>The page with the tool's releases.</summary>
    public string? SettingsUrl =>
        ToolRepo == null ? null : $"https://github.com/{ToolRepo}/releases/latest";
}

/// <summary>The boards Setup knows, and a guess at which one is plugged in.</summary>
public static partial class DofBoards
{
    const string PinOneTool = "philipellisis/PinOne";

    const string OldPinOneTool = "philipellisis/arduino-virtual-pinball-board";

    const string PinOneTimes =
        "In the PinOne tool's output settings, set each output's type and, for solenoids without life extenders, a time limit (Set Value After, or Turn Off After).";

    const string PinOneExtenders =
        "Don't lower Max Value on outputs that have life extenders.";

    const string MakersTool =
        "In the board maker's tool, set a time limit for every output with a solenoid or motor.";

    public static IReadOnlyList<DofBoard> All { get; } =
    [
        new(
            "pinone-ultra",
            "PinOne Ultra",
            [11],
            PinOneTool,
            [
                PinOneTimes,
                PinOneExtenders,
                "A solenoid that fires for the wrong button is set on the tool's Settings page, under Button Triggers. Use the sliders on the Outputs page to find each solenoid's output number, then give each flipper button its output and click Save Config.",
                "With DirectOutput 3.2.9763 or newer installed, turn off Legacy RS232 DOF Fallback and click Save Config.",
            ]
        ),
        new("pinone", "PinOne (original)", [11], OldPinOneTool, [PinOneTimes, PinOneExtenders]),
        new(
            "pinone-mini",
            "PinOne Mini",
            [11],
            PinOneTool,
            [
                PinOneTimes,
                PinOneExtenders,
                "The Mini has two high-power outputs. With two solenoids, use Combine Toys in the DOF Config Tool so flippers, slingshots and bumpers share them.",
            ]
        ),
        new("pinscape", "Pinscape (KL25Z)", Range(51, 16), null, [MakersTool]),
        new("pinscape-pico", "Pinscape Pico", Range(120, 16), null, [MakersTool]),
        new("ledwiz", "LedWiz", Range(1, 16), null, [MakersTool]),
        new("dudescab", "DudesCab", Range(90, 5), null, [MakersTool]),
        new("other", "Another board", [], null, [MakersTool]),
    ];

    static int[] Range(int first, int count) => [.. Enumerable.Range(first, count)];

    public static DofBoard? ById(string? id) => All.FirstOrDefault(b => b.Id == id);

    /// <summary>
    /// The board the USB devices suggest, for the player to confirm: the IDs can't tell every board apart (a PinOne
    /// Mini looks like any PinOne). Null when none is recognised.
    /// </summary>
    public static DofBoard? Suggest(IEnumerable<string> deviceIds)
    {
        foreach (var raw in deviceIds)
        {
            var m = UsbId().Match(raw);
            if (!m.Success)
            {
                continue;
            }

            var vid = m.Groups[1].Value.ToUpperInvariant();
            var pid = Convert.ToInt32(m.Groups[2].Value, 16);
            var id = (vid, pid) switch
            {
                ("39F5", >= 0x9200 and <= 0x92FF) => "pinone-ultra",
                ("0E8F", 0x9207) => "pinone",
                ("1209", 0xEAEA) => "pinscape",
                ("FAFA", >= 0x00F0 and <= 0x00FF) => "ledwiz",
                _ => null,
            };
            if (id != null)
            {
                return ById(id);
            }
        }

        return null;
    }

    [GeneratedRegex(@"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})")]
    private static partial Regex UsbId();

    /// <summary>The IDs of the USB and HID devices plugged in now (USB\VID_39F5&amp;PID_9208\…).</summary>
    public static IReadOnlyList<string> ConnectedDevices()
    {
        var ids = new List<string>();
        if (!OperatingSystem.IsWindows())
        {
            return ids;
        }

        var set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, AllClasses | Present);
        if (set == -1)
        {
            return ids;
        }

        try
        {
            var data = new DeviceInfo { Size = Marshal.SizeOf<DeviceInfo>() };
            var buffer = new char[512];
            for (var i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                if (SetupDiGetDeviceInstanceId(set, ref data, buffer, buffer.Length, out var n))
                {
                    ids.Add(new string(buffer, 0, Math.Max(0, n - 1)));
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        return ids;
    }

    const int Present = 0x02,
        AllClasses = 0x04;

    [StructLayout(LayoutKind.Sequential)]
    struct DeviceInfo
    {
        public int Size;
        public Guid Class;
        public int Instance;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")]
    static extern nint SetupDiGetClassDevs(
        IntPtr classGuid,
        string? enumerator,
        IntPtr window,
        int flags
    );

    [DllImport("setupapi.dll")]
    static extern bool SetupDiEnumDeviceInfo(nint set, int index, ref DeviceInfo data);

    [DllImport(
        "setupapi.dll",
        CharSet = CharSet.Unicode,
        EntryPoint = "SetupDiGetDeviceInstanceIdW"
    )]
    static extern bool SetupDiGetDeviceInstanceId(
        nint set,
        ref DeviceInfo data,
        [Out] char[] id,
        int size,
        out int needed
    );

    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyDeviceInfoList(nint set);
}
