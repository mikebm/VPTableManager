using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VPTableManager.Services;

/// <summary>Boost in dB for the exciters, the front pair and the bass shaker.</summary>
public sealed record Boost(int Exciters, int Front, int Shaker)
{
    public static Boost None { get; } = new(0, 0, 0);
}

/// <summary>
/// Makes surround channels louder than Windows can, through Equalizer APO: a file of the app's own in APO's config
/// folder, included from config.txt and limited to one sound device.
/// </summary>
public static partial class ExciterBoost
{
    public const string DownloadUrl = "https://sourceforge.net/projects/equalizerapo/";

    public const int Max = 12;

    public const string FileName = "vptm-exciters.txt";

    const string IncludeLine = "Include: " + FileName;

    /// <summary>Equalizer APO's config folder, or null when it isn't installed.</summary>
    public static string? ConfigFolder()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
        var folder =
            key?.GetValue("ConfigPath") as string
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "EqualizerAPO",
                "config"
            );
        return File.Exists(Path.Combine(folder, "config.txt")) ? folder : null;
    }

    /// <summary>
    /// Whether APO is installed on this output. It notes each output its Device Selector is ticked for, by the GUID
    /// that ends Windows' device id.
    /// </summary>
    public static bool IsInstalledOn(string deviceId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var guid = deviceId[(deviceId.LastIndexOf('.') + 1)..];
        using var key = Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\EqualizerAPO\Child APOs\" + guid
        );
        return key != null;
    }

    /// <summary>APO's tool for picking the outputs it's installed on, or null. Older versions call it Configurator.</summary>
    public static string? DeviceSelector()
    {
        if (ConfigFolder() is not { } config || Path.GetDirectoryName(config) is not { } folder)
        {
            return null;
        }

        return new[] { "DeviceSelector.exe", "Configurator.exe" }
            .Select(name => Path.Combine(folder, name))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// APO looks for every word of the pattern in the device's connection and device names, which Windows shows as
    /// "Connection (Device)".
    /// </summary>
    public static string DevicePattern(string deviceName) =>
        Regex
            .Replace(deviceName.Replace('(', ' ').Replace(')', ' ').Replace(';', ' '), @"\s+", " ")
            .Trim();

    public static string Text(string deviceName, Boost boost, string? shaker = null)
    {
        var text = new List<string>
        {
            "# Written by VP Table Manager (Setup, Cabinet feedback).",
            string.Create(
                CultureInfo.InvariantCulture,
                $"# boost exciters={boost.Exciters} front={boost.Front} shaker={boost.Shaker}"
            ),
            "Device: " + DevicePattern(deviceName),
        };
        void Gain(string channels, int db)
        {
            if (db != 0)
            {
                text.Add("Channel: " + channels);
                text.Add(string.Create(CultureInfo.InvariantCulture, $"Preamp: {db} dB"));
            }
        }

        Gain("RL RR SL SR", boost.Exciters);
        Gain("L R", boost.Front);
        // Only the low end of the channels the amplifier makes the shaker's signal from is raised. The two boosts
        // add up on a channel, so together they stop at the limit.
        var channels = SsfTone.ShakerChannels(shaker);
        void Low(int preamp, params string[] group)
        {
            var picked = channels.Select(c => c.ApoName).Where(group.Contains).ToList();
            var db = Math.Min(boost.Shaker, Max - preamp);
            if (db > 0 && picked.Count > 0)
            {
                text.Add("Channel: " + string.Join(" ", picked));
                text.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Filter: ON LS Fc 80 Hz Gain {db} dB"
                    )
                );
            }
        }

        Low(boost.Exciters, "RL", "RR", "SL", "SR");
        Low(boost.Front, "L", "R");

        // So nothing after the include is limited to this device.
        text.Add("Channel: all");
        text.Add("Device: all");
        return string.Join("\r\n", text) + "\r\n";
    }

    /// <summary>Takes over a boost saved under the old file name, and the line in config.txt that loads it.</summary>
    static void AdoptOld(string folder)
    {
        var old = Path.Combine(folder, LegacyNames.Old(FileName));
        var file = Path.Combine(folder, FileName);
        var config = Path.Combine(folder, "config.txt");
        if (!File.Exists(old) || !File.Exists(config) || !LegacyNames.MayRename(old))
        {
            return;
        }

        // The new file, then the line that loads it, then the old file: stopping at any point leaves config.txt
        // loading a file that's there, and the next call carries on.
        try
        {
            if (!File.Exists(file))
            {
                File.Copy(old, file);
            }

            var (text, encoding) = Load(config);
            var line = "Include: " + LegacyNames.Old(FileName);
            File.WriteAllBytes(
                config,
                encoding.GetBytes(
                    text.Replace(line, IncludeLine, StringComparison.OrdinalIgnoreCase)
                )
            );
            File.Delete(old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // tried again next time
    }

    public static Boost Read(string folder)
    {
        AdoptOld(folder);
        var file = Path.Combine(folder, FileName);
        return File.Exists(file) && Saved().Match(File.ReadAllText(file)) is { Success: true } m
            ? new(Number(m, 1), Number(m, 2), Number(m, 3))
            : Boost.None;

        static int Number(Match m, int group) =>
            int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>Writes the boost, or takes it out when every value is zero.</summary>
    public static void Apply(string folder, string deviceName, Boost boost, string? shaker = null)
    {
        AdoptOld(folder);
        boost = new(Limit(boost.Exciters), Limit(boost.Front), Limit(boost.Shaker));
        if (boost == Boost.None)
        {
            Remove(folder);
            return;
        }

        File.WriteAllText(Path.Combine(folder, FileName), Text(deviceName, boost, shaker));
        var config = Path.Combine(folder, "config.txt");
        var (text, encoding) = Load(config);
        if (!HasInclude(text))
        {
            var backup = LegacyNames.Beside(config, ".vptm-backup");
            if (!File.Exists(backup))
            {
                File.Copy(config, backup);
            }

            var gap = text.Length == 0 || text.EndsWith('\n') ? "" : "\r\n";
            File.WriteAllBytes(config, encoding.GetBytes(text + gap + IncludeLine + "\r\n"));
        }

        static int Limit(int db) => Math.Clamp(db, 0, Max);
    }

    /// <summary>Takes the include line and the app's file out. The rest of config.txt stays as it is.</summary>
    public static void Remove(string folder)
    {
        AdoptOld(folder);
        var config = Path.Combine(folder, "config.txt");
        if (File.Exists(config))
        {
            var (text, encoding) = Load(config);
            if (HasInclude(text))
            {
                File.WriteAllBytes(config, encoding.GetBytes(IncludePattern().Replace(text, "")));
            }
        }

        var file = Path.Combine(folder, FileName);
        if (File.Exists(file))
        {
            File.Delete(file);
        }
    }

    /// <summary>config.txt's own volume lines, which change the sound besides the boost.</summary>
    public static IReadOnlyList<string> OtherPreamps(string folder) =>
        [
            .. File.ReadLines(Path.Combine(folder, "config.txt"))
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("Preamp:", StringComparison.OrdinalIgnoreCase)),
        ];

    /// <summary>
    /// The file's text in an encoding that writes back the same bytes: Latin-1 keeps every byte of an ANSI or UTF-8
    /// file as it is.
    /// </summary>
    static (string Text, Encoding Encoding) Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var encoding = bytes is [0xFF, 0xFE, ..] ? Encoding.Unicode : Encoding.Latin1;
        return (encoding.GetString(bytes), encoding);
    }

    /// <summary>The device the saved boost is for, as <see cref="DevicePattern"/> writes it, or null.</summary>
    public static string? SavedDevice(string folder)
    {
        var file = Path.Combine(folder, FileName);
        return File.Exists(file)
            ? File.ReadLines(file)
                .FirstOrDefault(l => l.StartsWith("Device: ", StringComparison.Ordinal))
                ?["Device: ".Length..]
            : null;
    }

    static bool HasInclude(string text) => IncludePattern().IsMatch(text);

    [GeneratedRegex(
        @"^Include: vptm-exciters\.txt[ \t]*(\r?\n|$)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase
    )]
    private static partial Regex IncludePattern();

    [GeneratedRegex(@"# boost exciters=(\d+) front=(\d+) shaker=(\d+)")]
    private static partial Regex Saved();
}
