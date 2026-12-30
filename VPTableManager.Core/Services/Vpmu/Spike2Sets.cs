using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>One edition of a Stern SPIKE 2 machine.</summary>
/// <param name="Prefix">What its ROM names start with: "dnd" in dnd_111h.</param>
/// <param name="Suffix">What they end with, after the version: "h" for an LE.</param>
/// <param name="Image">What Stern's SD card images for it are named; null for a player-made mod, which Stern has no image of.</param>
/// <param name="BuiltAs">The suffix VPMU gives the set it builds, when that isn't this one's.</param>
public sealed record Spike2Machine(
    string Prefix,
    string Suffix,
    string? Image,
    string Title,
    string? BuiltAs = null
);

/// <summary>A SPIKE 2 ROM set: a machine's edition, and the version of its software.</summary>
public sealed record Spike2Set(Spike2Machine Machine, string Digits)
{
    public string Name => $"{Machine.Prefix}_{Digits}{Machine.Suffix}";

    /// <summary>What VPMU names the set it builds for this one. The files are the same.</summary>
    public string BuiltName =>
        $"{Machine.Prefix}_{Digits}{Machine.BuiltAs ?? Machine.Suffix}";

    /// <summary>"1.11.0" for dnd_111h.</summary>
    public string Version => $"{Digits[0]}.{Digits[1..]}.0";

    public string Title => $"{Machine.Title} {Version}";

    /// <summary>Another version of the same edition (never a Pro for an LE).</summary>
    public bool SameEdition(Spike2Set other) =>
        Machine.Image != null
        && Machine.Image == other.Machine.Image
        && !Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads ROM set names and table names with the list of machines in <see cref="Spike2Machines"/>.</summary>
public static partial class Spike2Sets
{
    /// <summary>The set with this ROM name ("dnd_111h"), or null when it isn't a SPIKE 2 machine's.</summary>
    public static Spike2Set? Find(string? romName)
    {
        if (romName == null || NameRegex().Match(romName) is not { Success: true } m)
        {
            return null;
        }
        var machine = Spike2Machines.All.FirstOrDefault(x =>
            x.Prefix.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)
            && x.Suffix.Equals(m.Groups[3].Value, StringComparison.OrdinalIgnoreCase)
        );
        return machine == null ? null : new Spike2Set(machine, m.Groups[2].Value);
    }

    /// <summary>The name has a SPIKE 2 machine's in it: "Batman (66 Premium)" has Batman 66's.</summary>
    public static bool IsMachineName(string name)
    {
        var words = $" {string.Join(' ', TableSearch.Words(name))} ";
        return MachineNames.Any(words.Contains);
    }

    /// <summary>What isn't always written in a machine's name.</summary>
    static readonly HashSet<string> EditionWords =
    [
        "the",
        "le",
        "pro",
        "sle",
        "mod",
        "home",
        "edition",
        "60th",
        "anniversary",
        "007",
    ];

    /// <summary>" iron maiden " for "Iron Maiden: Legacy of the Beast LE".</summary>
    static readonly string[] MachineNames =
    [
        .. Spike2Machines.All
            .Select(m =>
                $" {string.Join(' ', TableSearch.Words(m.Title.Split(':')[0]).Where(w => !EditionWords.Contains(w)))} "
            )
            .Distinct(),
    ];

    [GeneratedRegex("^([a-z0-9]+)_([0-9]{3})([a-z]*)$", RegexOptions.IgnoreCase)]
    private static partial Regex NameRegex();
}

/// <summary>An SD card image listed on Stern's site.</summary>
public sealed record SternCard(string Image, string Version, string FileName, string Url)
{
    /// <summary>"111" for version 1.11.0, as ROM names write it; null when they can't.</summary>
    public string? Digits =>
        Version.Split('.') is [{ Length: 1 } major, { Length: 2 } minor, "0"]
            ? major + minor
            : null;
}

/// <summary>What to do about a ROM set: the image on Stern's page that has it, or the nearest there is.</summary>
/// <param name="Card">The image to get; null when the page has none for this edition.</param>
/// <param name="Set">The set that image makes.</param>
/// <param name="IsOtherVersion">It's another version than the table asks for.</param>
public sealed record Spike2Offer(SternCard? Card, Spike2Set Set, bool IsOtherVersion);

/// <summary>
/// Stern's page of SD card images. The app only reads which images the page lists and how big they are: the player
/// downloads the image in a browser, where Stern's license is shown.
/// </summary>
public static partial class SternCards
{
    public const string PageUrl = "https://www.sternpinball.com/support/sd-cards/";

    public static async Task<List<SternCard>> ListAsync(CancellationToken ct) =>
        Parse(await Http.Client.GetStringAsync(PageUrl, ct));

    /// <summary>The SPIKE 2 images linked on the page. SPIKE 3 ones are left out: VPMU doesn't run those machines.</summary>
    public static List<SternCard> Parse(string html) =>
        [
            .. LinkRegex()
                .Matches(html.Replace("\\/", "/"))
                .Where(m =>
                    !m.Groups["file"].Value.Contains("spike3", StringComparison.OrdinalIgnoreCase)
                )
                .Select(m => new SternCard(
                    m.Groups["image"].Value,
                    m.Groups["version"].Value.Replace('_', '.'),
                    m.Groups["file"].Value,
                    m.Value
                ))
                .DistinctBy(c => c.FileName),
        ];

    /// <summary>
    /// The image for <paramref name="wanted"/>, else the newest of the same edition, with the set that makes.
    /// Null for a mod: another version of the machine isn't the same game.
    /// </summary>
    public static Spike2Offer? OfferFor(Spike2Set wanted, IReadOnlyList<SternCard> cards)
    {
        if (wanted.Machine.Image is not { } image)
        {
            return null;
        }
        var mine = cards
            .Where(c => c.Image.Equals(image, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (mine.FirstOrDefault(c => c.Version == wanted.Version) is { } exact)
        {
            return new(exact, wanted, false);
        }
        var newest = mine
            .Where(c => c.Digits != null)
            .OrderByDescending(c => c.Digits, StringComparer.Ordinal)
            .FirstOrDefault();
        return newest == null
            ? new(null, wanted, false)
            : new(newest, wanted with { Digits = newest.Digits! }, true);
    }

    /// <summary>The file is an SD card image for this set: its name, or that name with a browser's " (1)".</summary>
    public static bool IsImageOf(string fileName, Spike2Set set) =>
        fileName.StartsWith(
            $"{set.Machine.Image}-{set.Version.Replace('.', '_')}",
            StringComparison.OrdinalIgnoreCase
        ) && fileName.Contains(".sdcard.raw", StringComparison.OrdinalIgnoreCase);

    /// <summary>The image's size in bytes, asked of the server without downloading it; null when it doesn't say.</summary>
    public static async Task<long?> SizeAsync(SternCard card, CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Head, card.Url);
            using var response = await Http.Client.SendAsync(request, limit.Token);
            return response.IsSuccessStatusCode ? response.Content.Headers.ContentLength : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    [GeneratedRegex(
        "https://[^\"'<>\\s]+/(?<file>(?<image>[a-z0-9_]+)-(?<version>[0-9]+_[0-9]+_[0-9]+)[^\"'<>/\\s]*\\.sdcard\\.raw\\.zip)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex LinkRegex();
}
