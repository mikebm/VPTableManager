using System.IO.Compression;
using PinballLobby.Tests;
using VPTableManager.Lobby;
using VPTableManager.Models;
using VPTableManager.Services;

namespace SmokeTest;

public class InstallerTests : SmokeBase
{
    [Fact]
    public async Task InstallsCabinetPackAndKeepsFolders()
    {
        var root = Smoke.NewRoot();

        // 2. Installer with a cabinet-style pack: Tables/x.vpx, VPinMAME/roms/rom.zip, Music/a.mp3, plus a VR variant.
        var src = Path.Combine(root, "src");
        Directory.CreateDirectory(Path.Combine(src, "Tables"));
        Directory.CreateDirectory(Path.Combine(src, "VPinMAME", "roms"));
        Directory.CreateDirectory(Path.Combine(src, "Music", "TestTable"));
        File.WriteAllText(Path.Combine(src, "Tables", "Test Table 1.0.vpx"), "desktop");
        File.WriteAllText(Path.Combine(src, "Tables", "Test Table VR 1.0.vpx"), "vr");
        File.WriteAllText(Path.Combine(src, "Tables", "Test Table.directb2s"), "b2s");
        File.WriteAllText(Path.Combine(src, "Music", "TestTable", "theme.mp3"), "mp3");
        using (
            var rom = ZipFile.Open(
                Path.Combine(src, "VPinMAME", "roms", "tt_l1.zip"),
                ZipArchiveMode.Create
            )
        )
        {
            rom.CreateEntry("rom.bin");
        }

        var pack = Path.Combine(root, "pack.zip");
        ZipFile.CreateFromDirectory(src, pack);

        var settings = new AppSettings
        {
            TablesDir = Path.Combine(root, "tables"),
            VpxDir = Path.Combine(root, "vpx"),
        };
        var game = new VpsGame
        {
            Id = "g1",
            Name = "Test Table",
            Manufacturer = "Williams",
            Year = 1992,
            RomFiles = [new VpsFile { Version = "tt_l1" }],
        };
        var tf = new VpsTableFile
        {
            Id = "t1",
            TableFormat = "VPX",
            Version = "1.0",
            Features = ["VR"],
            Authors = ["Someone"],
        };
        var inst = await TableInstaller.InstallAsync(
            pack,
            game,
            tf,
            settings,
            s => Console.WriteLine("   " + s),
            CancellationToken.None
        );
        var folder = Path.Combine(settings.TablesDir, "Test Table (Williams 1992)");
        Check(inst.Folder == folder, "table gets its own folder named Name (Manufacturer Year)");
        Check(
            Path.GetFileName(inst.TablePath) == "Test Table VR 1.0.vpx",
            "VR build chosen as the main table"
        );
        Check(
            File.Exists(Path.Combine(folder, "pinmame", "roms", "tt_l1.zip")),
            "ROM moved to pinmame/roms"
        );
        Check(
            File.Exists(Path.Combine(folder, "music", "TestTable", "theme.mp3")),
            "music folder merged"
        );
        Check(File.Exists(Path.Combine(folder, "Test Table.directb2s")), "backglass kept");
        Check(inst.MissingRoms.Count == 0, "no missing ROMs");

        // Store engines (Pinball FX) may add their own entries on this PC; only look at file tables.
        var scanned = TableInstaller.Scan(settings).Where(t => t.IsVpx).ToList();
        Check(
            scanned.Count == 1 && scanned[0].Manifest.GameId == "g1",
            "scan finds the table via its manifest"
        );
        TableInstaller.Remove(scanned[0]);
        Check(!Directory.Exists(folder), "remove deletes the table folder");

        // 2a. Another table file of an installed game gets a folder of its own; reinstalling the same one reuses its folder.
        var first = await TableInstaller.InstallAsync(
            pack,
            game,
            tf,
            settings,
            _ => { },
            CancellationToken.None
        );
        var tf2 = new VpsTableFile
        {
            Id = "t2",
            TableFormat = "VPX",
            Version = "2.0",
            Authors = ["Other"],
        };
        var second = await TableInstaller.InstallAsync(
            pack,
            game,
            tf2,
            settings,
            _ => { },
            CancellationToken.None
        );
        Check(
            second.Folder == folder + " (2)" && first.Folder == folder,
            "a second table file of the game installs beside the first, not over it"
        );
        var both = TableInstaller.Scan(settings).Where(t => t.IsVpx).ToList();
        Check(
            both.Count == 2
                && both.Any(t => t.Manifest.TableFileId == "t1")
                && both.Any(t => t.Manifest.TableFileId == "t2"),
            "both builds stay listed with their own manifest"
        );
        var again = await TableInstaller.InstallAsync(
            pack,
            game,
            tf,
            settings,
            _ => { },
            CancellationToken.None
        );
        Check(again.Folder == folder, "reinstalling the same table file goes back into its folder");
        foreach (var t in TableInstaller.Scan(settings).Where(t => t.IsVpx))
        {
            TableInstaller.Remove(t);
        }

        // 2a1. A table dragged in: a name you give it, no catalog version, and always a new folder.
        var custom = new VpsTableFile { Id = "", TableFormat = "VPX" };
        Task<InstalledTable> Dragged(string name) =>
            TableInstaller.InstallAsync(
                pack,
                game,
                custom,
                settings,
                _ => { },
                CancellationToken.None,
                customName: name
            );
        // Dragged from beside its backglass and a PuP pack named after it.
        var beside = Path.Combine(root, "beside");
        Directory.CreateDirectory(Path.Combine(beside, "Mod"));
        var loose = Path.Combine(beside, "Mod.vpx");
        // A real table file: music is picked out of the script as VPX stores it.
        var code = System.Text.Encoding.Latin1.GetBytes(
            "Const cGameName = \"tt_l1\"\r\nLoadVPM \"01560000\", \"WPC.VBS\", 3.26\r\nPlayMusic \"played.mp3\""
        );
        using (var cfb = OpenMcdf.RootStorage.Create(loose))
        using (var data = cfb.CreateStorage("GameStg").CreateStream("GameData"))
        {
            data.Write([
                .. BitConverter.GetBytes(4),
                .. "CODE"u8,
                .. BitConverter.GetBytes(code.Length),
                .. code,
            ]);
        }
        File.WriteAllText(Path.Combine(beside, "Mod.nix"), "nix");
        // Another table in the folder, so only what's named after this one comes.
        File.WriteAllText(Path.Combine(beside, "Other.vpx"), "another");
        // Shared folders: this table's files among another's.
        string[] shared =
        [
            @"pinmame\roms\tt_l1.zip",
            @"pinmame\roms\other_l1.zip",
            @"pinmame\cfg\tt_l1.cfg",
            @"vni\tt_l1\pin2dmd.vni",
            @"vni\other_l1\pin2dmd.vni",
            @"music\played.mp3",
            @"music\unplayed.mp3",
        ];
        foreach (var part in shared)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(beside, part))!);
            File.WriteAllText(Path.Combine(beside, part), "x");
        }
        File.WriteAllText(Path.Combine(beside, "Mod.directb2s"), "b2s");
        File.WriteAllText(Path.Combine(beside, "Mod.ini"), "[Player]");
        File.SetAttributes(Path.Combine(beside, "Mod.ini"), FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(beside, "Other.directb2s"), "no");
        File.WriteAllText(Path.Combine(beside, "Mod", "screens.pup"), "x");
        var dropped = await TableInstaller.InstallAsync(
            loose,
            game,
            custom,
            settings,
            _ => { },
            CancellationToken.None,
            customName: "Dropped"
        );
        bool Has(string part) => Path.Exists(Path.Combine(dropped.Folder, part));
        Check(
            Has("Mod.directb2s")
                && Has("Mod.ini")
                && Has("Mod.nix")
                && !Has("Other.directb2s")
                // The script has no PuP, so the pack takes the ROM's name, which PinUP Player starts it by.
                && Has(@"pupvideos\tt_l1\screens.pup"),
            "a dragged table brings the files and PuP pack named after it"
        );
        Check(
            Has(@"pinmame\roms\tt_l1.zip")
                && Has(@"pinmame\cfg\tt_l1.cfg")
                && Has(@"vni\tt_l1\pin2dmd.vni")
                && Has(@"music\played.mp3")
                && !Has(@"pinmame\roms\other_l1.zip")
                && !Has(@"vni\other_l1")
                && !Has(@"music\unplayed.mp3"),
            "from folders shared with other tables, a dragged table brings only what's its"
        );
        Check(
            Has("music")
                && Has("artwork")
                && Has("medias")
                && Has(@"pinmame\roms")
                && Has(@"pinmame\nvram")
                && Has(@"altsound\tt_l1")
                && Has(@"serum\tt_l1")
                && Has(@"vni\tt_l1"),
            "a dragged table gets the folders its extras go in"
        );

        // A dragged folder: all of it comes, and an older copy further down isn't taken for the table.
        var whole = Path.Combine(root, "whole");
        Directory.CreateDirectory(Path.Combine(whole, "Unused", "old"));
        Directory.CreateDirectory(Path.Combine(whole, "pinmame", "cfg"));
        File.WriteAllText(Path.Combine(whole, "Whole.vpx"), "the table");
        File.WriteAllText(
            Path.Combine(whole, "vptm.json"),
            "{\"VpxFile\":\"Whole.vpx\",\"GameId\":\"g1\",\"TableFileId\":\"t1\",\"VrBackglass\":true,\"Features\":[\"VR\"]}"
        );
        // A ROM in the shared VPinMAME folder.
        Directory.CreateDirectory(Path.Combine(settings.VpxDir, "VPinMAME", "roms"));
        File.WriteAllText(Path.Combine(settings.VpxDir, "VPinMAME", "roms", "tt_l1.zip"), "shared");
        File.WriteAllText(
            Path.Combine(whole, "Whole.vpx"),
            "Const cGameName = \"tt_l1\"\r\nLoadVPM \"01560000\", \"WPC.VBS\", 3.26"
        );
        File.WriteAllText(Path.Combine(whole, "pinmame", "cfg", "default.cfg"), "cfg");
        File.WriteAllText(Path.Combine(whole, "Unused", "old", "Whole VR ORIGINAL.vpx"), "old");
        var folderDrop = await TableInstaller.InstallAsync(
            Path.Combine(whole, "Whole.vpx"),
            game,
            custom,
            settings,
            _ => { },
            CancellationToken.None,
            customName: "Whole"
        );
        Check(
            Path.GetFileName(folderDrop.TablePath) == "Whole.vpx"
                && File.Exists(Path.Combine(folderDrop.Folder, "pinmame", "cfg", "default.cfg"))
                && File.Exists(
                    Path.Combine(folderDrop.Folder, "Unused", "old", "Whole VR ORIGINAL.vpx")
                )
                && folderDrop.Manifest.GameName == "Whole",
            "a dragged folder comes whole, and its top .vpx is the table"
        );
        Check(
            folderDrop.Manifest is { VrBackglass: true, TableFileId: "", CustomVersion: true }
                && folderDrop.Manifest.Features.SequenceEqual(["VR"])
                && File.Exists(Path.Combine(folderDrop.Folder, "pinmame", "roms", "tt_l1.zip")),
            "a dragged table keeps what its vptm.json said, and gets the shared ROM"
        );
        Directory.Delete(Path.Combine(settings.VpxDir, "VPinMAME"), recursive: true);

        var versioned = await TableInstaller.InstallAsync(
            pack,
            game,
            tf,
            settings,
            _ => { },
            CancellationToken.None,
            customName: "Versioned"
        );
        Check(
            versioned.Manifest
                is { TableFileId: "t1", CustomVersion: false, GameName: "Versioned" },
            "a dragged table matched to a catalog version gets its update checks"
        );

        // A read-only .vpx, alone at the top, with another table in a folder under it.
        var mixed = Path.Combine(root, "mixed");
        Directory.CreateDirectory(Path.Combine(mixed, "Aliens"));
        var readOnly = Path.Combine(mixed, "Solo.vpx");
        File.WriteAllText(readOnly, "solo");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(mixed, "Aliens", "Aliens.vpx"), "another");
        File.WriteAllText(
            Path.Combine(mixed, "vptm.json"),
            "{\"VpxFile\":\"Solo.vpx\",\"GameId\":\"g1\",\"RemixOriginal\":{\"File\":\"..\\\\x.vpx\",\"Manifest\":{}},\"Features\":null}"
        );
        var solo = await TableInstaller.InstallAsync(
            readOnly,
            game,
            custom,
            settings,
            _ => { },
            CancellationToken.None,
            customName: "Solo"
        );
        Check(
            !Directory.Exists(Path.Combine(solo.Folder, "Aliens"))
                && !File.GetAttributes(solo.TablePath).HasFlag(FileAttributes.ReadOnly)
                && solo.Manifest.RemixOriginal == null,
            "a read-only .vpx imports, another table under its folder stays out, and odd vptm.json paths are dropped"
        );
        File.SetAttributes(readOnly, FileAttributes.Normal);

        // A catalog install of the version you imported gets a folder of its own.
        var imported = await TableInstaller.InstallAsync(
            pack,
            game,
            tf2,
            settings,
            _ => { },
            CancellationToken.None,
            customName: game.Name
        );
        var later = await TableInstaller.InstallAsync(
            pack,
            game,
            tf2,
            settings,
            _ => { },
            CancellationToken.None
        );
        Check(later.Folder != imported.Folder, "a later install leaves an imported table's folder");
        Directory.Delete(imported.Folder, recursive: true);
        Directory.Delete(later.Folder, recursive: true);

        // A dragged folder offers the .vpx files at its top, else those further down.
        var deep = Path.Combine(root, "deep");
        Directory.CreateDirectory(Path.Combine(deep, "Unused"));
        File.WriteAllText(Path.Combine(deep, "Unused", "Aliens.vpx"), "x");
        var under = TableInstaller.VpxIn(deep, 11);
        File.WriteAllText(Path.Combine(deep, "Top.vpx"), "x");
        Check(
            under.Select(Path.GetFileName).SequenceEqual(["Aliens.vpx"])
                && TableInstaller
                    .VpxIn(deep, 11)
                    .Select(Path.GetFileName)
                    .SequenceEqual(["Top.vpx"]),
            "a dragged folder with no .vpx at its top offers the ones further down"
        );

        // Dragged in to replace a table: its folder stays, with what was in it.
        var old = await Dragged("Replace Me");
        var keptScore = Path.Combine(old.Folder, "pinmame", "nvram", "tt_l1.nv");
        Directory.CreateDirectory(Path.GetDirectoryName(keptScore)!);
        File.WriteAllText(keptScore, "score");
        // Set up by hand, as far as the app can tell, with scores of its own.
        File.Delete(Path.Combine(old.Folder, "vptm.json"));
        var emScore = Path.Combine(old.Folder, "user", "VPReg.stg");
        Directory.CreateDirectory(Path.GetDirectoryName(emScore)!);
        File.WriteAllText(emScore, "mine");
        Directory.CreateDirectory(Path.Combine(beside, "user"));
        File.WriteAllText(Path.Combine(beside, "user", "VPReg.stg"), "theirs");
        Task<InstalledTable> Over(string file, CancellationToken token) =>
            TableInstaller.InstallAsync(
                file,
                game,
                custom,
                settings,
                _ => { },
                token,
                replacing: old,
                customName: old.Manifest.GameName
            );
        var newer = Path.Combine(beside, "Mod v2.vpx");
        File.Copy(loose, newer);
        var replaced = await Over(newer, CancellationToken.None);
        Check(
            replaced.Folder == old.Folder
                && replaced.Manifest.GameName == "Replace Me"
                && File.Exists(replaced.TablePath)
                && !File.Exists(old.TablePath)
                && File.ReadAllText(keptScore) == "score",
            "a dragged table can replace one, keeping its folder, name and scores"
        );
        Check(
            File.ReadAllText(emScore) == "mine" && replaced.Manifest.UserFolder,
            "replacing keeps user\\ scores, and a folder you made stays yours"
        );
        Directory.Delete(Path.Combine(beside, "user"), recursive: true);
        // A read-only vptm.json makes the replace fail after the files are copied in.
        var saved = Path.Combine(replaced.Folder, "vptm.json");
        File.SetAttributes(saved, FileAttributes.ReadOnly);
        old = replaced;
        var failed = false;
        try
        {
            await Over(newer, CancellationToken.None);
        }
        catch (UnauthorizedAccessException)
        {
            failed = true;
        }
        File.SetAttributes(saved, FileAttributes.Normal);
        Check(failed && File.Exists(keptScore), "a replace that fails leaves the table's folder");
        File.Delete(newer);
        TableInstaller.Remove(replaced);

        // A new Future Pinball table beside one with the same file name doesn't overwrite it.
        settings.FpDir = Path.Combine(root, "fp");
        Directory.CreateDirectory(settings.FpDir);
        var fpt = Path.Combine(root, "Spin.fpt");
        File.WriteAllText(fpt, "first");
        Task<InstalledTable> Fp(string? name) =>
            TableInstaller.InstallAsync(
                fpt,
                game,
                new VpsTableFile { Id = "", TableFormat = "FP" },
                settings,
                _ => { },
                CancellationToken.None,
                customName: name
            );
        var fpFirst = await Fp(null);
        File.WriteAllText(fpt, "second");
        var fpSecond = await Fp("Spin Again");
        Check(
            File.ReadAllText(fpFirst.TablePath) == "first"
                && Path.GetFileName(fpSecond.TablePath) == "Spin Again.fpt"
                && fpSecond.Manifest.GameName == "Spin Again",
            "a new Future Pinball table keeps off the one with its file name"
        );
        // Replacing the first with a file named like the second leaves the second alone.
        var other = Path.Combine(root, "Spin Again.fpt");
        File.WriteAllText(other, "third");
        var fpThird = await TableInstaller.InstallAsync(
            other,
            game,
            new VpsTableFile { Id = "", TableFormat = "FP" },
            settings,
            _ => { },
            CancellationToken.None,
            replacing: fpFirst
        );
        Check(
            File.ReadAllText(fpSecond.TablePath) == "second"
                && File.ReadAllText(fpThird.TablePath) == "third"
                && fpThird.TablePath == fpFirst.TablePath,
            "replacing a Future Pinball table writes over that one only"
        );

        var mine = await Dragged("Test Table Night Mod");
        var plain = await Dragged(game.Name);
        var plainAgain = await Dragged(game.Name + " (2)");
        Check(
            mine.Folder == Path.Combine(settings.TablesDir, "Test Table Night Mod")
                && mine.Manifest.GameName == "Test Table Night Mod"
                && mine.Manifest.OriginalName == game.Name
                && plain.Folder == folder
                && plain.Manifest.OriginalName == null
                && plainAgain.Folder != folder,
            "a dragged table takes the name given and a new folder"
        );
        Check(
            mine.Manifest is { GameId: "g1", TableFileId: "", CustomVersion: true }
                && CatalogLink.AutoLink(mine, [game]) == CatalogLink.AutoLinkResult.Skipped,
            "a dragged table is linked to the game, to no version, and AUTO-LINK leaves it"
        );
        foreach (var t in TableInstaller.Scan(settings).Where(t => t.IsVpx))
        {
            TableInstaller.Remove(t);
        }

        // 2b. roms\ and VPinMAME\nvram\ beside a .vpx at the archive's root end up where PinMAME looks.
        var flat = Path.Combine(root, "flat");
        Directory.CreateDirectory(Path.Combine(flat, "roms"));
        Directory.CreateDirectory(Path.Combine(flat, "VPinMAME", "nvram"));
        File.WriteAllText(Path.Combine(flat, "Test Table 1.0.vpx"), "desktop");
        File.WriteAllText(Path.Combine(flat, "VPinMAME", "nvram", "tt_l1.nv"), "nv");
        using (
            var rom = ZipFile.Open(Path.Combine(flat, "roms", "tt_l1.zip"), ZipArchiveMode.Create)
        )
        {
            rom.CreateEntry("rom.bin");
        }

        var flatPack = Path.Combine(root, "flat.zip");
        ZipFile.CreateFromDirectory(flat, flatPack);
        var flatInst = await TableInstaller.InstallAsync(
            flatPack,
            game,
            new VpsTableFile { Id = "t1", TableFormat = "VPX" },
            settings,
            _ => { },
            CancellationToken.None
        );
        Check(
            File.Exists(Path.Combine(flatInst.Folder, "pinmame", "roms", "tt_l1.zip"))
                && !Directory.Exists(Path.Combine(flatInst.Folder, "roms")),
            "roms\\ beside the .vpx moves to pinmame\\roms"
        );
        Check(
            File.Exists(Path.Combine(flatInst.Folder, "pinmame", "nvram", "tt_l1.nv"))
                && !Directory.Exists(Path.Combine(flatInst.Folder, "VPinMAME")),
            "VPinMAME\\nvram beside the .vpx moves to pinmame\\nvram"
        );
        // UPDATE TABLE with a zip: no version is picked, so the table is a custom version of its game. The new file
        // has the same name, so the VR patch's backup of the old one goes.
        File.WriteAllText(VrDmdFix.BackupPath(flatInst.TablePath), "old table");
        var byHand = await TableInstaller.InstallAsync(
            flatPack,
            game,
            custom,
            settings,
            _ => { },
            CancellationToken.None,
            replacing: flatInst,
            byHand: true
        );
        Check(
            byHand.Manifest is { GameId: "g1", TableFileId: "", CustomVersion: true }
                && byHand.Manifest.GameName == flatInst.Manifest.GameName
                && byHand.TablePath == flatInst.TablePath
                && !VrDmdFix.HasBackup(byHand.TablePath),
            "a zip put in a table's place keeps its game and drops the old VR patch backup"
        );
        TableInstaller.Remove(byHand);

        // UPDATE TABLE in a folder of yours holding another table: the new file goes in a new folder.
        var yoursDir = Path.Combine(settings.TablesDir, "Mine");
        Directory.CreateDirectory(yoursDir);
        var minePath = Path.Combine(yoursDir, "Mine.vpx");
        var otherPath = Path.Combine(yoursDir, "Test Table 1.0.vpx");
        File.WriteAllText(minePath, "mine");
        File.WriteAllText(otherPath, "other");
        var movedOut = await TableInstaller.InstallAsync(
            flatPack,
            game,
            custom,
            settings,
            _ => { },
            CancellationToken.None,
            replacing: new InstalledTable(
                new TableManifest { GameName = "My Own Name", VpxFile = "Mine.vpx" },
                minePath,
                yoursDir
            ),
            byHand: true
        );
        Check(
            movedOut.Folder != yoursDir
                && File.ReadAllText(otherPath) == "other"
                && !File.Exists(minePath)
                && movedOut.Manifest is { GameName: "My Own Name", UserFolder: false },
            "another table in your folder is left alone, and the name is kept"
        );
        TableInstaller.Remove(movedOut);
        Directory.Delete(yoursDir, recursive: true);

        // 3. Path-traversal entries are ignored
        var evil = Path.Combine(root, "evil.zip");
        using (var z = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            z.CreateEntry("../../escaped.txt");
            z.CreateEntry("ok.vpx");
        }
        TableInstaller.Extract(evil, Path.Combine(root, "x"));
        Check(
            !File.Exists(Path.Combine(root, "..", "escaped.txt"))
                && File.Exists(Path.Combine(root, "x", "ok.vpx")),
            "zip-slip entries skipped"
        );

        // 4. VR ini
        VpxSetup.EnsureVrIni(settings);
        var ini = File.ReadAllText(VpxSetup.VrIniPath(settings));
        Check(ini.Contains("[PlayerVR]") && ini.Contains("AskToTurnOn = 0"), "VR ini enables VR");

        // VPX 10.8.1 rejects -Minimized/-ExtMinimized with -Play ("must be used in conjunction with a
        // command that uses the Win32 editor"), so the launch line must be just [-Ini x] -Play table.
        var vrArgs = Launcher.VpxArgs(@"C:\vpx\VPTableManager-VR.ini", @"C:\t\x.vpx");
        Check(
            vrArgs.SequenceEqual(["-Ini", @"C:\vpx\VPTableManager-VR.ini", "-Play", @"C:\t\x.vpx"]),
            "VR launch args: -Ini <vr ini> -Play <table>"
        );
        Check(
            Launcher.VpxArgs(null, @"C:\t\x.vpx").SequenceEqual(["-Play", @"C:\t\x.vpx"]),
            "desktop launch args: -Play <table>"
        );
        Check(
            !vrArgs.Any(a => a.Contains("Minimized", StringComparison.OrdinalIgnoreCase)),
            "no editor-only -Minimized/-ExtMinimized flags"
        );
    }
}
