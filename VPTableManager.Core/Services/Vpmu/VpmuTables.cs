using System.Text.RegularExpressions;
using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>Finds the tables on the spreadsheet that run with VPMU.</summary>
public static partial class VpmuTables
{
    /// <summary>VPMU's first release. A table that came out before it can't run with VPMU.</summary>
    static readonly long Released = new DateTimeOffset(
        2026,
        12,
        6,
        0,
        0,
        0,
        TimeSpan.Zero
    ).ToUnixTimeMilliseconds();

    /// <summary>
    /// The table runs with VPMU, as far as the spreadsheet shows. It has no tag for that, but most say VPMU in their
    /// comment or link. One that doesn't counts when it's a table of a real Stern SPIKE 2 machine, came out after VPMU
    /// did, and isn't marked "no ROM". Once it's installed, its script decides.
    /// </summary>
    public static bool Matches(VpsGame game, VpsTableFile file)
    {
        if (!VpsCatalog.IsVpx(file))
        {
            return false;
        }
        var text = string.Join(
            ' ',
            [file.Comment, file.Edition, .. (file.Urls ?? []).Select(u => u.Url)]
        );
        return MentionRegex().IsMatch(text)
            || (
                string.Equals(game.Manufacturer, "Stern", StringComparison.OrdinalIgnoreCase)
                && game.Year >= 2016 // the first SPIKE 2 machine; Stern has used some names before
                && Spike2Sets.IsMachineName(game.Name)
                && file.ReleasedAt >= Released
                && !VpsCatalog.HasFeature(file, RomRequirements.NoRomFeature)
                && !VpuRemix.IsRemix(file) // a patch for an older table
            );
    }

    [GeneratedRegex("vpmu", RegexOptions.IgnoreCase)]
    private static partial Regex MentionRegex();
}
