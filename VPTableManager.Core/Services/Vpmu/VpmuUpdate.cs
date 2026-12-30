namespace VPTableManager.Services;

/// <summary>The software VPMU makes another maker's ROM set from (Stern's are <see cref="SternCards"/>).</summary>
/// <param name="Rom">The set it makes.</param>
/// <param name="FileName">What the maker's download is called.</param>
/// <param name="Page">The maker's page with it.</param>
/// <param name="Locked">VPMU needs a key for it, which the player has to get. The app has none.</param>
public sealed record VpmuUpdate(string Rom, string FileName, string Page, bool Locked)
{
    const string AmericanPinball = "https://www.american-pinball.com/support/updates";
    const string Spooky = "https://www.spookypinball.com/game-support/";

    /// <summary>From the table in VPMU's README, "Making a ROM set": the sets made from one file with a known name.</summary>
    static readonly VpmuUpdate[] All =
    [
        new("tank_260727b", "tank-gamecode_26.07.27B.pkg", AmericanPinball, true),
        new("houdini_211025", "houdini-gamecode_21.10.25.pkg", AmericanPinball, true),
        new("hotwheels_211024", "hotwheels-gamecode_21.10.24.pkg", AmericanPinball, true),
        new("evildead_261030", "2026.10.30.ed", Spooky, false),
        new("scooby_260930", "v2026.09.30.14.scooby", Spooky, false),
        new("beetlejuice_261119", "v2026.11.19.11.beetlejuice", Spooky, false),
        new("tcm_121", "tcm-1_21.pkg", Spooky, false),
        new("acnc_1105", "ac-gamecode.pkg", Spooky, true),
        new("rickmorty_230322", "rm-gamecode-20230322.pkg", Spooky, true),
    ];

    public static VpmuUpdate? Find(string rom) =>
        All.FirstOrDefault(u => u.Rom.Equals(rom, StringComparison.OrdinalIgnoreCase));

    /// <summary>The file has this download's name, or that name with a browser's " (1)".</summary>
    public bool IsFile(string name) =>
        Path.GetExtension(name)
            .Equals(Path.GetExtension(FileName), StringComparison.OrdinalIgnoreCase)
        && System
            .Text.RegularExpressions.Regex.Replace(
                Path.GetFileNameWithoutExtension(name),
                @" \(\d+\)$",
                ""
            )
            .Equals(Path.GetFileNameWithoutExtension(FileName), StringComparison.OrdinalIgnoreCase);
}
