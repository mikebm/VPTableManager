using System.IO.Compression;
using VPTableManager.Models;
using VPTableManager.Services;
using VPTableManager.ViewModels;

namespace SmokeTest;

/// <summary>Tables that run with VPMU: finding them, their ROM sets, and VPMU's release files.</summary>
public class VpmuTests : SmokeBase
{
    const string Script =
        "Const cGameName = \"dnd_111h\"\r\nSub Table1_Init\r\n"
        + "\tSet Controller = CreateObject(\"VPMU.Controller\") : Controller.GameName = cGameName\r\nEnd Sub\r\n";

    static InstalledTable Table(string root, string name, string script, params string[] features)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        var vpx = Path.Combine(folder, name + ".vpx");
        File.WriteAllText(vpx, script);
        return new InstalledTable(
            new TableManifest { GameName = name, VpxFile = name + ".vpx", Features = [.. features] },
            vpx,
            folder
        );
    }

    [Fact]
    public void FindsVpmuTables()
    {
        var root = Smoke.NewRoot();
        VpxRomInfo Inspect(string script) => RomDetector.Inspect(Table(root, "t", script).TablePath);

        Check(
            Inspect(Script)
                is { UsesVpmu: true, UsesPinMame: false, NoRomNeeded: false, RomName: "dnd_111h" },
            "a table that creates VPMU.Controller needs its ROM, and not from PinMAME"
        );
        Check(
            Inspect(
                "Const cGameName = \"jaws_102h\"\r\nLoadVPMALT \"\", \"spike2.vbs\", 3.61\r\n"
            )
                is { UsesVpmu: true, UsesPinMame: false },
            "the older way of loading VPMU counts too"
        );
        Check(
            Inspect(
                "Const cGameName = \"mm_109c\"\r\n' LoadVPMALT \"\", \"spike2.vbs\", 3.61\r\nLoadVPM \"03060000\", \"WPC.VBS\", 3.1\r\n"
            )
                is { UsesVpmu: false, UsesPinMame: true },
            "a commented-out line doesn't make it a VPMU table"
        );
    }

    [Fact]
    public void FollowsTheVpmuControllersVariable()
    {
        // Hot Wheels: cGameName is for DOF and the backglass, and the controller has a name of its own.
        const string Start =
            "Const cGameName = \"Hot_Wheels\"\r\nConst HWG_Set = \"hotwheels_211024\"\r\nDim HWG\r\nSub EmuStart\r\n"
            + "\tSet FlexDMD = CreateObject(\"FlexDMD.FlexDMD\")\r\n\tFlexDMD.GameName = \"flex\"\r\n"
            + "\tSet HWG = CreateObject(\"VPMU.Controller\")\r\n";
        Check(
            RomDetector.ControllerRomFromScript(Start + "\tHWG.GameName = HWG_Set\r\nEnd Sub\r\n")
                == "hotwheels_211024"
                && RomDetector.ControllerRomFromScript(
                    Start + "\tWith HWG\r\n\t\t.GameName = HWG_Set\r\n\tEnd With\r\nEnd Sub\r\n"
                ) == "hotwheels_211024"
                && RomDetector.ControllerRomFromScript(
                    Start + "\tMyHWG.GameName = \"other\"\r\nEnd Sub\r\n"
                ) == null,
            "the ROM is the one given to VPMU's controller, whatever the script calls it"
        );
    }

    [Fact]
    public void RomNameComesFromTheVpmuController()
    {
        // Galactic Tank Force: cGameName is the backglass's name, and the ROM has a constant of its own.
        var t = Table(
            Smoke.NewRoot(),
            "gtf",
            "Const VpSet = \"tank_260727b\"\r\nConst cGameName = \"gtf_ap\"\r\nSub Table1_Init\r\n"
                + "\tSet C = CreateObject(\"VPMU.Controller\") : C.GameName = VpSet : C.HandleMechanics = 1\r\nEnd Sub\r\n"
        );
        RomRequirements.Update(t, new AppSettings());
        Check(
            t.MissingRoms.SequenceEqual(["tank_260727b"]),
            "a VPMU table's ROM is the one its controller is given, not cGameName"
        );
        Check(
            VpmuUpdate.Find("tank_260727b") is { Locked: true } tank
                && tank.Page.Contains("american-pinball.com")
                && tank.IsFile("tank-gamecode_26.07.27B (1).pkg")
                && tank.IsFile("tank-gamecode_24.04.08.pkg")
                && tank.HasVersion("tank-gamecode_26.07.27B (1).pkg") == true
                && tank.HasVersion("tank-gamecode_24.04.08.pkg") == false
                && !tank.IsFile("houdini-gamecode_21.10.25.pkg")
                && VpmuUpdate.Find("tank_270101")?.HasVersion("tank-gamecode_27.01.01.pkg") == true
                && VpmuUpdate.Find("scooby_260930")!.HasVersion("v2026.09.30.14.scooby") == true
                && VpmuUpdate.Find("tcm_121")!.HasVersion("tcm-1_21.pkg") == true
                && VpmuUpdate.Find("acnc_1105")!.HasVersion("ac-gamecode (2).pkg") == null
                && VpmuUpdate.Find("mmr_300") is { Locked: false, PartsMb: 0 } madness
                && madness.Page.EndsWith("chicago-gaming.com/coinop/medieval-madness/update")
                && madness.HasVersion("MedievalMadness300Installer.7z") == true
                && madness.IsFile("MedievalMadness310Installer.7z")
                && madness.HasVersion("MedievalMadnessInstaller.7z") == null
                && !madness.IsFile("MedievalMadness_PuPPack.7z")
                && !madness.IsFile("MonsterBash103Installer.7z")
                && VpmuUpdate.Find("ccr_115") == null,
            "knows the maker's download for its game, and which version the set needs"
        );
    }

    [Fact]
    public void ScriptBeatsTheNoRomTag()
    {
        var t = Table(Smoke.NewRoot(), "mando", Script, RomRequirements.NoRomFeature);
        RomRequirements.Update(t, new AppSettings());
        Check(
            t.Manifest is { UsesVpmu: true, RomNames: ["dnd_111h"], ScriptUsesNoPinMame: false }
                && t.MissingRoms.SequenceEqual(["dnd_111h"])
                && t.Manifest.RomCheck == RomRequirements.Version,
            "a VPMU table asks for its ROM even when the catalog says no ROM"
        );
    }

    [Fact]
    public void OtherVersionCanBeUndone()
    {
        var t = Table(Smoke.NewRoot(), "old", Script.Replace("dnd_111h", "dnd_110h"));
        var s = new AppSettings();
        RomRequirements.Update(t, s);
        var alias = Path.Combine(t.Folder, "pinmame", "alias.txt");
        RomRequirements.WriteAlias(Path.GetDirectoryName(alias)!, "other", "afm_113b");

        VpmuRoms.UseOtherVersion(t, "dnd_110h", "dnd_111h");
        RomRequirements.Update(t, s);
        Check(
            t.Manifest is { RomNames: ["dnd_111h"], RomAlias: "dnd_110h" }
                && File.ReadAllLines(alias).Contains("dnd_110h,dnd_111h"),
            "another version of the ROM stays chosen after the next check"
        );

        VpmuRoms.UndoOtherVersion(t, "dnd_110h");
        Check(
            t.Manifest is { RomNames: ["dnd_110h"], RomAlias: null }
                && File.ReadAllLines(alias).SequenceEqual(["other,afm_113b"]),
            "undo asks for the table's version again and leaves other aliases"
        );
    }

    [Fact]
    public void AliasSetUpByHandIsUsed()
    {
        var t = Table(Smoke.NewRoot(), "alias", Script);
        var pinmame = Path.Combine(t.Folder, "pinmame");
        RomRequirements.WriteAlias(pinmame, "dnd_111h", "dnd_112h");
        RomRequirements.Update(t, new AppSettings());
        Check(
            t.Manifest is { RomNames: ["dnd_111h"], RomAlias: null },
            "an alias to a set that isn't there is ignored"
        );
        Directory.CreateDirectory(Path.Combine(pinmame, "roms"));
        File.WriteAllText(VpmuRoms.PathIn(t, "dnd_112h"), "set");
        RomRequirements.Update(t, new AppSettings());
        Check(
            t.Manifest is { RomNames: ["dnd_112h"], RomAlias: "dnd_111h" }
                && t.MissingRoms.Count == 0,
            "an alias to a set that's there is used, so no ROM is missing"
        );
    }

    [Fact]
    public void DiscardOnlyDeletesBuilds()
    {
        var pinmame = Path.Combine(Smoke.NewRoot(), "pinmame");
        string Set(params string[] folders)
        {
            var dir = Path.Combine([pinmame, .. folders]);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "dnd_111h.zip");
            File.WriteAllText(file, "set");
            return file;
        }
        var installed = Set("roms");
        var built = Set("vptm-build", "1234abcd");
        VpmuRoms.Discard(installed);
        Check(File.Exists(installed), "a set that isn't in a build folder is left alone");
        VpmuRoms.Discard(built);
        Check(
            !Directory.Exists(Path.Combine(pinmame, "vptm-build")) && File.Exists(installed),
            "a finished build's folder is deleted"
        );
        Check(
            VpmuRoms.SetSize(15_500_000_000, zipped: false) is > 7_900_000_000 and < 9_500_000_000
                && VpmuRoms.SetSize(6_500_000_000) is > 7_900_000_000 and < 9_500_000_000,
            "a zipped and an unzipped image of one card give about the same set size"
        );
    }

    [Fact]
    public void VpmuTablesOnTheSpreadsheet()
    {
        static bool Is(
            string name,
            string comment = "",
            string maker = "Stern",
            int year = 2025,
            string date = "2026-12-29",
            string url = "https://vpuniverse.com/files/file/1-a-table/",
            params string[] features
        ) =>
            VpmuTables.Matches(
                new VpsGame { Name = name, Manufacturer = maker, Year = year },
                new VpsTableFile
                {
                    TableFormat = "VPX",
                    Comment = comment,
                    CreatedAt = DateTimeOffset.Parse(date + "T00:00:00Z").ToUnixTimeMilliseconds(),
                    Urls = [new VpsUrl { Url = url }],
                    Features = [.. features],
                }
            );

        Check(
            Is("Dungeons & Dragons The Tyrant's Eye", features: ["Fleep", "VR", "nFozzy"])
                && Is("Batman (66 Premium)", year: 2016)
                && Is("Iron Maiden Legacy of the Beast", year: 2018)
                && Is("Avengers Infinity Quest", year: 2020),
            "a new table of a SPIKE 2 machine counts without saying VPMU"
        );
        Check(
            Is("The Mandalorian", "VPMU MOD of The Mandalorian", features: ["no ROM"])
                && Is("Galactic Tank Force", "VPMU", maker: "American Pinball", year: 2023)
                && Is("The Beatles", date: "2026-12-01", url: "https://x/33981-the-beatles-vpmu/"),
            "one that says VPMU in its comment or link counts"
        );
        Check(
            !Is("Dungeons & Dragons The Tyrant's Eye", date: "2026-11-01")
                && !Is("Rush", features: ["no ROM"])
                && !Is("Teenage Mutant Ninja Turtles", features: ["VPU Patch"])
                && !Is("Iron Maiden", year: 1982)
                && !Is("Avengers", year: 2012)
                && !Is("John Wick Legend", maker: "Original")
                && !Is("Houdini", maker: "American Pinball"),
            "older tables, ones without a ROM, remixes and other machines don't"
        );
    }

    [Fact]
    public void SetsAndSternsImages()
    {
        const string Base = "https://f002.backblazeb2.com/file/gamecode/";
        var cards = SternCards.Parse(
            $"<a data-url=\"{Base}a/dungeons_and_dragons_le-1_11_0_spike2.Release.16G.sdcard.raw.zip\" href=\"#\">"
                + $"<a data-url=\"{Base}a/dungeons_and_dragons_le-1_11_0_spike2.Release.16G.sdcard.raw.zip\">"
                + $"<a data-url=\"{Base}a/dungeons_and_dragons_pro-1_11_0_spike2.Release.16G.sdcard.raw.zip\">"
                + $"<a data-url=\"{Base}b/batman-1_14_0.Release.8G.sdcard.raw.zip\">"
                + $"<a data-url=\"{Base}c/star_wars_elg-1_10_0_spike3.Release.64G.sdcard-secure.raw.zip\">"
                + $"<a data-url=\"{Base}c/star_wars_elg-1_10_0_spike2.Release.8G.sdcard.raw.zip\">"
        );
        Check(
            cards.Count == 4
                && cards.All(c => !c.FileName.Contains("spike3"))
                && cards[0] is { Image: "dungeons_and_dragons_le", Version: "1.11.0" },
            "reads each SPIKE 2 image on Stern's page once, and no SPIKE 3 ones"
        );

        Spike2Offer? Offer(string rom) => SternCards.OfferFor(Spike2Sets.Find(rom)!, cards);
        Check(
            Offer("dnd_111h") is { IsOtherVersion: false, Card.Image: "dungeons_and_dragons_le" }
                && Offer("dnd_110h")
                    is { IsOtherVersion: true, Set.Name: "dnd_111h", Card.Image: "dungeons_and_dragons_le" }
                && Offer("dnd_110") is { Set.Name: "dnd_111", Card.Image: "dungeons_and_dragons_pro" }
                && Offer("venom_107") is { Card: null }
                && Offer("jpark_115hc") is null,
            "the exact version, else the same edition's, never Pro for LE, and none for a mod"
        );
        Check(
            Spike2Sets.Find("bm66_114s") is { BuiltName: "bm66_114h", Name: "bm66_114s" }
                && Spike2Sets.Find("uxm_098h") is { Version: "0.98.0" }
                && Spike2Sets.Find("mm_109c") is null
                && Spike2Sets.Find("afm_113b") is null,
            "knows SPIKE 2 sets by name, and no older machine's"
        );
        var dnd = Spike2Sets.Find("dnd_111h")!;
        Check(
            SternCards.IsImageOf(
                "dungeons_and_dragons_le-1_11_0_spike2.Release.16G.sdcard.raw (1).zip",
                dnd
            )
                && !SternCards.IsImageOf(cards[1].FileName, dnd),
            "tells the LE's image from the Pro's"
        );
    }

    [Fact]
    public void SetsAreSharedNotCopied()
    {
        var root = Smoke.NewRoot();
        var a = Table(root, "a", Script);
        var b = Table(root, "b", Script);
        var first = VpmuRoms.PathIn(a, "dnd_111h");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        File.WriteAllText(first, "set");
        var set = Spike2Sets.Find("dnd_111h")!;

        Check(
            VpmuRoms.FindInstalled(set, [b, a]) == first,
            "finds a set another table already has"
        );
        var second = VpmuRoms.Install(first, b, set.Name);
        if (OperatingSystem.IsWindows())
        {
            // The same file on the disk: what's written to one shows in the other.
            File.AppendAllText(second, "!");
            Check(File.ReadAllText(first) == "set!", "two tables share one copy of the set");
        }

        var other = Path.Combine(root, "dnd_111h.zip");
        File.WriteAllText(other, "new");
        TableInstaller.AddRom(b, other);
        Check(
            File.ReadAllText(second) == "new" && File.ReadAllText(first) != "new",
            "replacing one table's set doesn't change the other's"
        );
        File.Delete(second);
        Check(File.Exists(first), "removing one table's set leaves the other's");
    }

    [Fact]
    public void VpmuCollection()
    {
        static bool In(TableManifest m) =>
            SmartCollections
                .FindBuiltIn("VPMU")!
                .Test(
                    SmartTable.From(new InstalledTable(m, "t.vpx", ""), null, new PlayStats()),
                    DateTime.Now
                );
        Check(
            In(new TableManifest { UsesVpmu = true, RomNames = ["dnd_111h"] })
                && In(
                    new TableManifest
                    {
                        UsesVpmu = true,
                        RomNames = ["dnd_111h"],
                        RomAlias = "dnd_110h",
                    }
                )
                && In(new TableManifest { UsesVpmu = true, RomNames = ["alien_40"] })
                && !In(new TableManifest { RomNames = ["mm_109c"] }),
            "the VPMU collection holds installed VPMU tables of any maker, and no PinMAME ones"
        );
    }

    [Fact]
    public void ScoreWindowOnDesktop()
    {
        var root = Smoke.NewRoot();
        var s = new AppSettings { VpxDir = Path.Combine(root, "vpx") };
        Directory.CreateDirectory(s.VpxDir);
        var spike2 = new TableManifest { UsesVpmu = true, RomNames = ["dnd_111h"] };
        Display[] screens = [new("TV [0, 0]", "TV", 0, 0, 3840, 2160, true)];
        string? Value(PlayMode mode, string key, TableManifest? m = null) =>
            VpmuRoms
                .LaunchSettings(s, m ?? spike2, mode, screens)
                .Where(x => x.Key == key)
                .Select(x => x.Value)
                .FirstOrDefault();

        Check(
            Value(PlayMode.Desktop, "ScoreViewOutput") == "2"
                && int.Parse(Value(PlayMode.Desktop, "ScoreViewWndX")!) > 1920
                && Value(PlayMode.Cabinet, "ScoreViewOutput") == null
                && Value(PlayMode.Vr, "ScoreViewOutput") == null
                && Value(PlayMode.Desktop, "ScoreViewOutput", new TableManifest()) == null,
            "a SPIKE 2 table's LCD shows in the playfield window, on desktop only"
        );
        IniFile.Set(VpxSetup.DesktopIniPath(s), "ScoreView", "ScoreViewWndX", "40");
        Check(
            Value(PlayMode.Desktop, "ScoreViewWndX") == null
                && Value(PlayMode.Desktop, "ScoreViewWndY") != null,
            "a place the player set is kept, and the rest is filled in"
        );
        IniFile.Set(VpxSetup.DesktopIniPath(s), "ScoreView", "ScoreViewOutput", "0");
        Check(
            Value(PlayMode.Desktop, "ScoreViewOutput") == null,
            "a score window the player has set up is left alone"
        );
    }

    [Fact]
    public void ReleaseFiles()
    {
        var release = VpmuSetup.ParseLatest(
            """
            {"tag_name":"v1.4.6","assets":[
              {"name":"SHA256SUMS.txt","browser_download_url":"http://x/sums"},
              {"name":"VPMU-v1.4.6-linux-x64.tar.gz","browser_download_url":"http://x/linux"},
              {"name":"VPMU-v1.4.6-windows-x64-setup.exe","browser_download_url":"http://x/setup"}]}
            """
        );
        Check(
            release
                is {
                    Version: "1.4.6",
                    FileName: "VPMU-v1.4.6-windows-x64-setup.exe",
                    Url: "http://x/setup",
                    SumsUrl: "http://x/sums"
                },
            "finds VPMU's Windows setup and its checksums"
        );
        const string Sums = "aa11  VPMU-v1.4.6-linux-x64.tar.gz\r\nbb22  VPMU-v1.4.6-windows-x64-setup.exe\r\n";
        Check(
            VpmuSetup.ChecksumFor(Sums, release!.FileName) == "bb22"
                && VpmuSetup.ChecksumFor(Sums, "other.exe") == null,
            "reads the setup's checksum"
        );
        Check(
            VpmuSetup.IsNewer("1.4.10", "1.4.9")
                && !VpmuSetup.IsNewer("1.4.6", "1.4.6")
                && !VpmuSetup.IsNewer("1.4.5", "1.4.6"),
            "compares versions as numbers"
        );
    }

    [Fact]
    public async Task ImageIsUsedWhereItWasSaved()
    {
        var root = Smoke.NewRoot();
        var downloads = Path.Combine(root, "Downloads");
        Directory.CreateDirectory(downloads);
        var set = Spike2Sets.Find("dnd_111h")!;
        const string Le = "dungeons_and_dragons_le-1_11_0_spike2.Release.16G.sdcard.raw.zip";
        var dl = new AssistedDownloader(
            _ =>
                Task.Run(async () =>
                {
                    await Task.Delay(300);
                    File.WriteAllText(Path.Combine(downloads, Le.Replace("_le-", "_pro-")), "pro");
                    await Task.Delay(700);
                    File.WriteAllText(Path.Combine(downloads, Le), "le");
                }),
            downloads
        )
        {
            PollInterval = TimeSpan.FromMilliseconds(100),
        };
        var job = new JobItem("test")
        {
            FileNames = [set.Name],
            FileTypes = [".zip"],
            TakesFile = name => SternCards.IsImageOf(name, set),
        };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        limit.Token.Register(job.Cts.Cancel);
        var got = await dl.WaitForFileAsync("https://example.com/", job, Le);
        Check(
            got == Path.Combine(downloads, Le) && job.TakeSourceFiles().SequenceEqual([got]),
            "takes the image it asked for, not the Pro's, without copying it"
        );
    }

    [Fact]
    public void KnowsWhichTablesCanBeConverted()
    {
        const string wpc = "LoadVPM \"01560000\", \"WPC.VBS\", 3.46\r\n";
        Check(
            VpmuPatcher.SetFor("Const cGameName = \"afm_113b\"\r\n" + wpc) == "afmr_100"
                && VpmuPatcher.SetFor("Const cGameName = \"mm_109c\"\r\n" + wpc) == "mmr_300",
            "a Williams table with a remake gets the remake's set"
        );
        Check(
            VpmuPatcher.SetFor("Const cGameName = \"ft_l5\"\r\n" + wpc) == null
                && VpmuPatcher.SetFor("Const cGameName = \"afm_113b\"\r\n' " + wpc) == null
                && VpmuPatcher.SetFor(
                    "Const cGameName = \"afm_113b\"\r\n" + wpc + "Sub LoadVPMALT(a, b, c)\r\nEnd Sub\r\n"
                ) == null,
            "not one without a remake, one that doesn't load PinMAME, or one the patcher refuses"
        );
        Check(
            VpmuPatcher.SetFor("' JP's Deadpool\r\nConst cGameName = \"jpsdeadpool\"") == "dpool_116"
                && VpmuPatcher.SetFor(
                    "' JP's Deadpool\r\nConst cGameName = \"jpsdeadpool\"\r\nPupFlasher3.Visible = 1"
                ) == null,
            "a table with a map is known by its script"
        );
        Check(
            VpmuPatcher.MadeFor("dpool_116") != null && VpmuPatcher.MadeFor("afmr_100") == null,
            "only a table with a map needs its set first"
        );
        var release = VpmuPatcher.ParseLatest(
            """{"tag_name":"v0.2.12","assets":[{"name":"vpmu-patcher-windows-x64.zip","digest":"sha256:c0ca","browser_download_url":"https://example.com/p.zip"}]}"""
        );
        Check(
            release is { Version: "0.2.12", Sha256: "c0ca", Url: "https://example.com/p.zip" },
            "finds the patcher's download and its checksum"
        );
        Check(
            VpmuPatcher.ParseLatest(
                """{"tag_name":"v1","assets":[{"name":"vpmu-patcher-windows-x64.zip","browser_download_url":"https://example.com/p.zip"}]}"""
            ) == null,
            "a download with no checksum isn't used"
        );
    }

    [Fact]
    public void OldScriptLeftInTheFileIsIgnored()
    {
        var vpx = Path.Combine(Smoke.NewRoot(), "Converted.vpx");
        using (var root = OpenMcdf.RootStorage.Create(vpx))
        {
            // Read first by a scan of the whole file.
            using (var old = root.CreateStream("Old"))
            {
                old.Write(
                    System.Text.Encoding.Latin1.GetBytes(
                        "Const cGameName = \"afm_113b\"\r\nLoadVPM \"01560000\", \"WPC.VBS\", 3.46\r\n".PadRight(8192)
                    )
                );
            }
            using var data = root.CreateStorage("GameStg").CreateStream("GameData");
            data.Write([.. Rec("CODE", []), .. Str(Script.PadRight(8192))]);
        }
        Check(
            RomDetector.Inspect(vpx) is { RomName: "dnd_111h", UsesVpmu: true, UsesPinMame: false },
            "the script VPX runs counts, not an older one still in the file"
        );
    }

    [Fact]
    public void ReplacedBackglassGetsAnotherKey()
    {
        var file = Path.Combine(Smoke.NewRoot(), "Table.directb2s");
        File.WriteAllText(file, "first");
        var first = DirectB2s.KeyFor(file);
        Check(first == DirectB2s.KeyFor(file), "the same file keeps its key");
        File.WriteAllText(file, "another one");
        var second = DirectB2s.KeyFor(file);
        Check(first != second, "a replaced backglass gets another key, so the card loads it");
        Check(
            DirectB2s.PathOf(first) == file && DirectB2s.PathOf(second) == file,
            "both name the file"
        );
        Check(DirectB2s.PathOf("https://example.com/a.webp") == null, "a web picture isn't one");
    }

    [Fact]
    public void ReadsTheMakersPage()
    {
        const string page =
            "<a href=\"https://x.example/a/tank-gamecode_25.08.28.pkg\">old</a><a href='/b/tank-gamecode_26.07.27B.pkg'>new</a>"
            + "<a href=\"https://x.example/v26.11.30/2026.11.24.looney\">v2026.11.24.looney</a><a href=\"/code_H78.pkg\">v1.19</a>";
        Check(
            VpmuUpdate.Find("tank_260727b")!.OnPage(page) == "tank-gamecode_26.07.27B.pkg",
            "picks the version the table needs when the page has several"
        );
        var looney = VpmuUpdate.Find("looney_261016")!;
        Check(
            looney.OnPage(page) is { } other && looney.HasVersion(other) == false,
            "sees that the page only has another version"
        );
        var halloween = VpmuUpdate.Find("halloween_119")!;
        Check(
            halloween.OnPage(page) == "code_H78.pkg" && halloween.HasVersion("code_H78.pkg") == null,
            "the 78 in a file's name isn't its version"
        );
        Check(VpmuUpdate.Find("houdini_211025")!.OnPage(page) == null, "a page without the file");
        Check(
            VpmuUpdate.Find("alien_40") != null
                && VpmuUpdate.Find("alien_414") == null
                && VpmuUpdate.PageFor("alien_414") != null
                && VpmuUpdate.PageFor("ccr_115") == null,
            "a set made from two files is left to the VPMU app"
        );
    }

    [Fact]
    public void KeepsThePatchersWarnings()
    {
        var said = VpmuPatcher.Warnings(
            "table.vpx\r\n  ! the table has no object named sw12\r\n  ! to play, VPMU needs dpool_116.zip in C:\\roms\r\n  done\r\n"
        );
        Check(said.SequenceEqual(["the table has no object named sw12"]), "but not where the ROM set goes");
    }

    [Fact]
    public async Task WaitsForAMakersFile()
    {
        var downloads = Path.Combine(Smoke.NewRoot(), "Downloads");
        Directory.CreateDirectory(downloads);
        var update = VpmuUpdate.Find("tank_260727b")!;
        const string tank = "tank-gamecode_26.07.27B.pkg";
        var dl = new AssistedDownloader(
            _ =>
                Task.Run(async () =>
                {
                    await Task.Delay(300);
                    File.WriteAllText(Path.Combine(downloads, "houdini-gamecode_21.10.25.pkg"), "h");
                    await Task.Delay(500);
                    File.WriteAllText(Path.Combine(downloads, tank), "tank");
                }),
            downloads
        )
        {
            PollInterval = TimeSpan.FromMilliseconds(100),
        };
        var job = new JobItem("test") { FileTypes = [".pkg"], TakesFile = update.IsFile };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        limit.Token.Register(job.Cts.Cancel);
        Check(
            await dl.WaitForFileAsync(update.Page, job, update.Files)
                == Path.Combine(downloads, tank),
            "takes the maker's file it asked for, a type tables don't come in"
        );
    }

    [Fact]
    public async Task InstallAndUpdateKeepLayoutAndRom()
    {
        var root = Smoke.NewRoot();
        var s = new AppSettings { TablesDir = Path.Combine(root, "tables"), VpxDir = root };
        var game = new VpsGame { Id = "g", Name = "Dungeons & Dragons LE" };
        string Pack(string name, string script, bool layout)
        {
            var zip = Path.Combine(root, name + ".zip");
            using var z = ZipFile.Open(zip, ZipArchiveMode.Create);
            void Add(string file, string text)
            {
                using var w = new StreamWriter(z.CreateEntry(file).Open());
                w.Write(text);
            }
            Add(name + ".vpx", script);
            if (layout)
            {
                Add(name + ".nix", "layout of " + name);
            }
            return zip;
        }
        Task<InstalledTable> Install(string zip, string version, InstalledTable? old = null) =>
            TableInstaller.InstallAsync(
                zip,
                game,
                new VpsTableFile
                {
                    Id = "f",
                    TableFormat = "VPX",
                    Version = version,
                    Features = [RomRequirements.NoRomFeature],
                },
                s,
                _ => { },
                CancellationToken.None,
                old
            );
        string Layout(InstalledTable t) =>
            Path.ChangeExtension(t.TablePath, TableInstaller.ScoreLayoutExt);

        var one = await Install(Pack("DnD 1.0", Script, true), "1.0");
        Check(
            File.Exists(Layout(one)) && one.Manifest is { UsesVpmu: true, RomNames: ["dnd_111h"] },
            "installs the LCD layout beside the table, and asks for its ROM"
        );
        VpmuRoms.UseOtherVersion(one, "dnd_111h", "dnd_112h");
        TableInstaller.SaveManifest(one);

        var two = await Install(Pack("DnD 1.1", Script, false), "1.1", one);
        Check(
            !File.Exists(Layout(one)) && File.ReadAllText(Layout(two)) == "layout of DnD 1.0",
            "an update without a layout keeps the one it had, under the new name"
        );
        Check(
            two.Manifest is { RomNames: ["dnd_112h"], RomAlias: "dnd_111h" },
            "an update keeps the ROM version chosen for the table"
        );

        var three = await Install(Pack("DnD 1.2", Script, true), "1.2", two);
        Check(
            !File.Exists(Layout(two)) && File.ReadAllText(Layout(three)) == "layout of DnD 1.2",
            "an update with a layout replaces the old one"
        );
    }
}
