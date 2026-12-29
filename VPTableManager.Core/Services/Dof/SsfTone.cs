namespace VPTableManager.Services;

/// <summary>One thing to feel or hear: a tone on some of a sound card's channels.</summary>
public sealed record SsfTest(
    string Name,
    IReadOnlyList<int> Channels,
    int Hz,
    TimeSpan Length,
    double Level = 0.5
);

/// <summary>A speaker channel: Equalizer APO's name, Windows' name and its place in 7.1.</summary>
public sealed record SoundChannel(string ApoName, string Name, int Index);

/// <summary>
/// Tones for surround sound feedback (exciters and a bass shaker), which run on sound, not DOF.
/// </summary>
public static class SsfTone
{
    static readonly TimeSpan Buzz = TimeSpan.FromSeconds(1),
        Rumble = TimeSpan.FromSeconds(2);

    const int BuzzHz = 120,
        RumbleHz = 45;

    /// <summary>Windows' speaker names in channel order, for 2, 4, 6 (5.1) and 8 (7.1) channels.</summary>
    static string[] Speakers(int channels) =>
        channels switch
        {
            2 => ["Front left", "Front right"],
            4 => ["Front left", "Front right", "Rear left", "Rear right"],
            6 => ["Front left", "Front right", "Center", "Subwoofer", "Rear left", "Rear right"],
            8 =>
            [
                "Front left",
                "Front right",
                "Center",
                "Subwoofer",
                "Rear left",
                "Rear right",
                "Side left",
                "Side right",
            ],
            _ => [.. Enumerable.Range(1, Math.Max(0, channels)).Select(n => "Channel " + n)],
        };

    /// <summary>
    /// A test for each speaker of a device, leaving out Center and Subwoofer, which a cabinet's amplifier doesn't
    /// use. The bass shaker has its own (<see cref="ShakerFind"/>).
    /// </summary>
    public static IReadOnlyList<SsfTest> Tests(int channels) =>
        [
            .. Speakers(channels)
                .Select((name, i) => new SsfTest(name, [i], BuzzHz, Buzz))
                .Where(t => t.Name is not ("Center" or "Subwoofer")),
        ];

    static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    // Quiet enough that the largest boost doesn't clip it.
    const double TickLevel = 0.2;

    /// <summary>Short sounds for comparing boost settings, in 7.1 channel order.</summary>
    public static SsfTest ExciterTick { get; } =
        new("Exciters", [4, 5, 6, 7], BuzzHz, Tick, TickLevel);

    public static SsfTest BackboxTick { get; } =
        new("Backbox speakers", [0, 1], 600, Tick, TickLevel);

    public static SsfTest ShakerTick(IReadOnlyList<SoundChannel> channels) =>
        new("Bass shaker", [.. channels.Select(c => c.Index)], RumbleHz, Tick * 3, TickLevel);

    /// <summary>A longer low tone, to find the channels that move the shaker.</summary>
    public static SsfTest ShakerFind(IReadOnlyList<SoundChannel> channels) =>
        new(
            string.Join(", ", channels.Select(c => c.Name)),
            [.. channels.Select(c => c.Index)],
            RumbleHz,
            Rumble
        );

    /// <summary>The channels of 7.1 that an amplifier may make the shaker's signal from.</summary>
    public static IReadOnlyList<SoundChannel> AllChannels { get; } =
    [
        new("L", "Front left", 0),
        new("R", "Front right", 1),
        new("RL", "Rear left", 4),
        new("RR", "Rear right", 5),
        new("SL", "Side left", 6),
        new("SR", "Side right", 7),
    ];

    /// <summary>The saved choice (APO names, spaces between), else the front pair.</summary>
    public static IReadOnlyList<SoundChannel> ShakerChannels(string? saved)
    {
        var names = (saved ?? "L R").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. AllChannels.Where(c => names.Contains(c.ApoName))];
    }

    /// <summary>Interleaved samples: a sine on the test's channels, silence on the rest, faded in and out gently.</summary>
    public static float[] Samples(SsfTest test, int channels, int sampleRate)
    {
        var frames = (int)(test.Length.TotalSeconds * sampleRate);
        var fade = sampleRate / 20;
        var samples = new float[frames * channels];
        for (var frame = 0; frame < frames; frame++)
        {
            // A rounded fade: a straight one still clicks on the low tones.
            var ramp = Math.Min(1, Math.Min(frame, frames - 1 - frame) / (double)fade);
            var gain = test.Level * (1 - Math.Cos(Math.PI * ramp)) / 2;
            var value = (float)(gain * Math.Sin(2 * Math.PI * test.Hz * frame / sampleRate));
            foreach (var channel in test.Channels.Where(c => c < channels))
            {
                samples[frame * channels + channel] = value;
            }
        }

        return samples;
    }
}
