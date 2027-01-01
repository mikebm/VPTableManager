using VPTableManager.Models;
using VPTableManager.Services;
using VPTableManager.ViewModels;

/// <summary>The details in My Tables' table panel.</summary>
public class TablePanelTests
{
    static InstalledItem ItemOf(TableManifest m) =>
        new(new InstalledTable(m, @"C:\Tables\AFM\afm.vpx", @"C:\Tables\AFM"));

    static string? Value(IReadOnlyList<TableDetail> details, string label) =>
        details.FirstOrDefault(d => d.Label == label)?.Value;

    [Fact]
    public void ShowsInFullWhatTheManifestAndTheCatalogSay()
    {
        var item = ItemOf(
            new()
            {
                GameName = "My AFM",
                OriginalName = "Attack from Mars",
                TableFileId = "f1",
                Version = "v1.3",
                Authors = ["VPW", "nFozzy", "Sixtoe"],
                RomNames = ["afm_113b"],
            }
        );
        var game = new VpsGame
        {
            Type = "SS",
            Theme = ["Aliens", "Mars"],
            TableFiles =
            [
                new()
                {
                    Id = "f1",
                    Comment = "Needs VPX 10.8",
                    Features = ["VR", "FSS"],
                },
            ],
        };
        var details = TableDetail.Of(item, game);
        var summary = TableSummary.Of(item, game);

        Assert.Equal("Version 1.3", summary.Version);
        Assert.Equal("VPW, nFozzy, Sixtoe", summary.Authors);
        Assert.Equal(["VR", "FSS"], summary.Features); // the manifest has none: the catalog's

        Assert.Equal("Attack from Mars", Value(details, "Catalog name"));
        Assert.Equal("afm_113b", Value(details, "ROM"));
        Assert.Equal("Solid state", Value(details, "Type"));
        Assert.Equal("Aliens, Mars", Value(details, "Theme"));
        Assert.Equal("Needs VPX 10.8", Value(details, "Author's note"));
        Assert.Equal(@"C:\Tables\AFM\afm.vpx", Value(details, "File"));
    }

    [Fact]
    public void LeavesOutWhatIsNotKnown()
    {
        var item = ItemOf(new() { GameName = "Loose table" });
        var details = TableDetail.Of(item, null);
        var summary = TableSummary.Of(item, null);

        Assert.Equal(("", "", 0), (summary.Version, summary.Authors, summary.Features.Count));
        Assert.DoesNotContain(details, d => d.Label is "THE MACHINE" or "Author's note");
        // No heading without lines under it.
        Assert.False(details[^1].IsHeading);
        Assert.DoesNotContain(
            details.Zip(details.Skip(1)),
            pair => pair.First.IsHeading && pair.Second.IsHeading
        );
    }
}
