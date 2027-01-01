using System.Globalization;
using VPTableManager.Models;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>A line of the table panel's DETAILS tab; one without a value is a heading.</summary>
public sealed record TableDetail(string Label, string Value)
{
    public bool IsHeading => Value.Length == 0;

    /// <summary>What's known about a table, in full. Lines with nothing to say are left out.</summary>
    /// <param name="game">Its catalog entry, when it's linked to one.</param>
    public static IReadOnlyList<TableDetail> Of(InstalledItem item, VpsGame? game)
    {
        var m = item.Table.Manifest;
        var file = FileOf(item, game);
        List<TableDetail> all = [];

        void Section(string heading, params (string Label, string? Value)[] lines)
        {
            var known = lines
                .Where(l => !string.IsNullOrWhiteSpace(l.Value))
                .Select(l => new TableDetail(l.Label, l.Value!.Trim()))
                .ToList();
            if (known.Count > 0)
            {
                all.Add(new(heading, ""));
                all.AddRange(known);
            }
        }

        Section(
            "PLAYED",
            (
                "Times played",
                item.Plays > 0
                    ? item.Plays.ToString("N0", CultureInfo.InvariantCulture)
                    : "None yet"
            ),
            ("Time", item.MinutesPlayed >= 1 ? Time(item.MinutesPlayed) : null),
            (item.Plays > 0 ? "Last played" : "Last picked", Date(item.LastPlayed)),
            ("Achievements", AfterColon(item.AchievementsInfo))
        );
        Section(
            "THIS TABLE",
            ("Problem", item.IsIncomplete ? "The install was cut off. Reinstall it." : null),
            ("Catalog name", m.OriginalName != m.GameName ? m.OriginalName : null),
            (
                "Engine",
                m.Engine switch
                {
                    TableManifest.FuturePinball => "Future Pinball",
                    TableManifest.PinballFx => "Pinball FX",
                    TableManifest.PinballM => "Pinball M",
                    _ => m.UsesVpmu ? "Visual Pinball X, with VPMU" : "Visual Pinball X",
                }
            ),
            ("New version", item.Update?.Label),
            ("Edition", file?.Edition),
            ("Author's note", file?.Comment)
        );
        Section(
            "THE MACHINE",
            ("Maker", m.Manufacturer ?? game?.Manufacturer),
            ("Year", (m.Year ?? game?.Year) is > 0 and var year ? year.ToString() : null),
            (
                "Type",
                game?.Type switch
                {
                    "SS" => "Solid state",
                    "EM" => "Electro-mechanical",
                    "PM" => "Pure mechanical",
                    var other => other,
                }
            ),
            ("Theme", List(game?.Theme)),
            ("Designers", List(game?.Designers))
        );
        Section(
            "ROM AND ADD-ONS",
            ("ROM", item.HasRomInfo ? item.RomInfo["ROM ".Length..] : null),
            ("ROM status", item.NeedsRom ? item.RomStatus : null),
            ("PuP pack", Addon(item.Pup)),
            ("DMD colours", Addon(item.Colour)),
            ("AltSound", Addon(item.Sound)),
            ("Backglass", Addon(item.Backglass)),
            ("VR patch", item.HasDmdFix ? "Applied" : null)
        );
        Section(
            "ON THIS PC",
            ("Installed", m.InstalledAt > DateTime.UnixEpoch ? Date(m.InstalledAt) : null),
            ("Size", item.SizeBytes > 0 ? DiskUsage.Format(item.SizeBytes) : null),
            ("Render scale", item.TableScale is { } scale ? $"{scale * 100:0}%" : null),
            ("Height in VR", item.TableVrHeight is { } cm ? InstalledItem.VrHeightText(cm) : null),
            (
                "Updates",
                item.IsUpdateTrackingOff ? "Not tracked"
                : item.IsUnlinked ? "Not linked to a catalog version"
                : null
            ),
            ("Collections", List(item.CollectionChoices.Where(c => c.IsIn).Select(c => c.Header))),
            ("File", item.Table.TablePath)
        );
        return all;
    }

    /// <summary>The installed version's entry in the catalog.</summary>
    internal static VpsTableFile? FileOf(InstalledItem item, VpsGame? game) =>
        game?.TableFiles?.Find(f => f.Id == item.Table.Manifest.TableFileId);

    /// <summary>"v2.0 installed (Serum)": the line's label already has the add-on's name.</summary>
    static string? Addon(AddonSlot slot) =>
        slot.Status.StartsWith(slot.Name, StringComparison.Ordinal)
            ? Capital(slot.Status[slot.Name.Length..].TrimStart(':', ' '))
            : slot.Status;

    static string Capital(string text) =>
        text.StartsWith("installed", StringComparison.Ordinal)
        || text.StartsWith("new ", StringComparison.Ordinal)
            ? char.ToUpperInvariant(text[0]) + text[1..]
            : text;

    static string AfterColon(string text) => text[(text.IndexOf(':') + 1)..].Trim();

    internal static string? List(IEnumerable<string>? items) =>
        items == null ? null : string.Join(", ", items.Where(i => !string.IsNullOrWhiteSpace(i)));

    internal static string? Date(DateTime? at) =>
        at?.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    static string Time(double minutes) =>
        minutes >= 60 ? $"{(int)(minutes / 60)} h {(int)(minutes % 60)} m" : $"{(int)minutes} m";
}

/// <summary>What the table panel says under the table's name, whichever tab is showing.</summary>
/// <param name="Version">"Version 2.4 · released 22 Jul 2025"</param>
public sealed record TableSummary(string Version, string Authors, IReadOnlyList<string> Features)
{
    public static TableSummary Of(InstalledItem item, VpsGame? game)
    {
        var m = item.Table.Manifest;
        var file = TableDetail.FileOf(item, game);
        var version = item.VersionInfo.Replace("Table version:", "Version");
        var released = file?.ReleasedAt is > 0 and var at
            ? "released "
                + TableDetail.Date(DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime)
            : "";
        return new(
            string.Join(" · ", new[] { version, released }.Where(s => s.Length > 0)),
            TableDetail.List(m.Authors.Count > 0 ? m.Authors : file?.Authors) ?? "",
            m.Features.Count > 0 ? m.Features : file?.Features ?? []
        );
    }
}
