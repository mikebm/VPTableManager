using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>
/// The software VPMU makes another maker's ROM set from (Stern's are <see cref="SternCards"/>). There is one entry for
/// each game, for all its versions: VPMU knows which versions it can run.
/// </summary>
/// <param name="Rom">The set the table asks for, such as tank_260727b: the game, then the version.</param>
/// <param name="Files">What the maker calls the file. The * stands for the version.</param>
/// <param name="Page">The maker's page with it.</param>
/// <param name="Lock">What VPMU needs to open it. The player has to get that: the app has none.</param>
/// <param name="PartsMb">How much VPMU may download for the game to run on, such as Python; 0 for nothing.</param>
/// <param name="Latest">A link that always leads to the newest file; null when the page names its files.</param>
public sealed partial record VpmuUpdate(
    string Rom,
    string Files,
    string Page,
    VpmuUpdate.LockKind Lock = VpmuUpdate.LockKind.None,
    int PartsMb = 50,
    string? Latest = null
)
{
    public enum LockKind
    {
        None,
        Key,
        Passphrase,
    }

    public bool Locked => Lock != LockKind.None;

    /// <summary>"key" or "passphrase", for the text the player sees.</summary>
    public string KeyWord => Lock == LockKind.Passphrase ? "passphrase" : "key";

    const string AmericanPinball = "https://www.american-pinball.com/support/updates";
    const string Spooky = "https://www.spookypinball.com/game-support/";
    const string PinballBrothers = "https://pinballbrothers.freshdesk.com/support/solutions/";
    const string DutchPinball = "https://dutchpinball.com/support";
    const string BarrelsOfFun = "https://shop.kollectfun.com/";

    /// <summary>
    /// The games made from one file, with the set's name up to its version. From the table in VPMU's README, "Making a
    /// ROM set", and the update pages on Chicago Gaming's site. That site has no download for Cactus Canyon.
    /// </summary>
    static readonly VpmuUpdate[] Games =
    [
        new("tank_", "tank-gamecode_*.pkg", AmericanPinball, LockKind.Key),
        new("houdini_", "houdini-gamecode_*.pkg", AmericanPinball, LockKind.Key),
        new("hotwheels_", "hotwheels-gamecode_*.pkg", AmericanPinball, LockKind.Key),
        new("evildead_", "*.ed", Spooky),
        new("scooby_", "*.scooby", Spooky),
        new("beetlejuice_", "*.beetlejuice", Spooky),
        new("tcm_", "tcm-*.pkg", Spooky),
        new("acnc_", "ac-gamecode*.pkg", Spooky, LockKind.Key),
        new("rickmorty_", "rm-gamecode*.pkg", Spooky, LockKind.Key),
        new("halloween_", "code_H78*.pkg", Spooky, LockKind.Passphrase),
        new("ultraman_", "code_UM*.pkg", Spooky, LockKind.Passphrase),
        new("looney_", "*.looney", Spooky, PartsMb: 1024),
        // Only this version: a newer one is made from two files.
        new("alien_40", "clonezilla-live-alien*.iso", PinballBrothers + "articles/80000843825", PartsMb: 0),
        ChicagoGaming("mmr_", "MedievalMadness*Installer.7z", "medieval-madness"),
        ChicagoGaming("afmr_", "AFMInstall*.7z", "attack-from-mars"),
        ChicagoGaming("mbr_", "MonsterBash*Installer.7z", "monster-bash"),
        ChicagoGaming("pulpf_", "PFPInstall*.7z", "pulp-fiction"),
    ];

    /// <summary>
    /// The makers' pages for games whose set the app can't have made: VPMU needs several files or keys. The player makes
    /// the set in the VPMU app.
    /// </summary>
    static readonly (string Rom, string Page)[] MadeInVpmu =
    [
        ("alien_414", PinballBrothers + "articles/80001140693"),
        ("predator_", PinballBrothers + "articles/80001185762"),
        ("tbl_", DutchPinball),
        ("bop2_", DutchPinball),
        ("dune_", BarrelsOfFun + "dune-code-update/"),
        ("winchester_", BarrelsOfFun + "winchester-code-update/"),
    ];

    /// <summary>The maker's page for a set the player has to make in the VPMU app; null when none is known.</summary>
    public static string? PageFor(string rom) =>
        MadeInVpmu.FirstOrDefault(p => rom.StartsWith(p.Rom, StringComparison.OrdinalIgnoreCase)).Page;

    static VpmuUpdate ChicagoGaming(string rom, string files, string game)
    {
        var page = $"https://www.chicago-gaming.com/coinop/{game}/update";
        return new(rom, files, page, PartsMb: 0, Latest: page + "/latest");
    }

    public static VpmuUpdate? Find(string rom) =>
        Games.FirstOrDefault(g => rom.StartsWith(g.Rom, StringComparison.OrdinalIgnoreCase)) is { } game
            ? game with { Rom = rom }
            : null;

    /// <summary>The file is this game's, in any version.</summary>
    public bool IsFile(string name) => FileSystemName.MatchesSimpleExpression(Files, WithoutCopyNumber(name));

    /// <summary>
    /// Whether the file's name has the version the table needs: 26.07.27B for tank_260727b. Null when the name has no
    /// version. It's a guess: VPMU decides.
    /// </summary>
    public bool? HasVersion(string name)
    {
        // What the * stands for: "300" in MedievalMadness300Installer.7z.
        var star = Files.IndexOf('*');
        name = WithoutCopyNumber(name);
        if (star < 0 || name.Length < Files.Length - 1)
        {
            return null;
        }
        var plain = NotLetterOrDigit().Replace(name[star..^(Files.Length - star - 1)], "");
        return plain.Any(char.IsDigit)
            ? plain.Contains(Rom[(Rom.IndexOf('_') + 1)..], StringComparison.OrdinalIgnoreCase)
            : null;
    }

    /// <summary>
    /// The file the maker's page has now, without downloading it: the version the table needs when it's there. The size
    /// is null when it isn't known. Null when the page can't be read or names no file.
    /// </summary>
    public async Task<(string Name, long? Size)?> OfferedAsync(CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            if (Latest == null)
            {
                return OnPage(await Http.Client.GetStringAsync(Page, limit.Token)) is { } found
                    ? (found, null)
                    : null;
            }
            using var request = new HttpRequestMessage(HttpMethod.Head, Latest);
            using var response = await Http.Client.SendAsync(request, limit.Token);
            // The link redirects to the file. Without one, the site answers with a page.
            var name = Path.GetFileName(response.RequestMessage?.RequestUri?.LocalPath ?? "");
            return response.IsSuccessStatusCode && IsFile(name)
                ? (name, response.Content.Headers.ContentLength)
                : null;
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

    /// <summary>This game's file in a page's HTML: the version the table needs, else the first one; or null.</summary>
    public string? OnPage(string html)
    {
        var names = FileNames()
            .Matches(html)
            .Select(m => m.Value)
            .Where(n => IsFile(n) && (Files[0] != '*' || HasVersion(n) != null))
            .ToList();
        return names.Find(n => HasVersion(n) == true) ?? names.FirstOrDefault();
    }

    [GeneratedRegex(@"[\w.-]+\.[A-Za-z0-9]+\b")]
    private static partial Regex FileNames();

    /// <summary>The name without the " (1)" a browser adds.</summary>
    static string WithoutCopyNumber(string name) => CopyNumber().Replace(name, "");

    [GeneratedRegex(@" \(\d+\)(?=\.[^.]+$)")]
    private static partial Regex CopyNumber();

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NotLetterOrDigit();
}
