using System.IO.Compression;
using LegacyLauncher;
using VPTableManager.Services;

namespace SmokeTest;

/// <summary>Taking over what VR Table Manager (the app's name before the rename) left on disk.</summary>
public class LegacyRenameTests : SmokeBase
{
    [Fact]
    public void OldFilesAreRenamedWhenFirstNeeded()
    {
        var root = Smoke.NewRoot();
        Check(
            LegacyNames.Old("VPTableManager-VR.ini") == "VrTableManager-VR.ini"
                && LegacyNames.Old(".vptm.json") == ".vrtm.json"
                && LegacyNames.Old("' VP Table Manager: x") == "' VR Table Manager: x",
            "old names: worked out from the new ones"
        );

        File.WriteAllText(Path.Combine(root, "vrtm.json"), "old");
        var manifest = TableInstaller.ManifestIn(root);
        Check(
            manifest == Path.Combine(root, "vptm.json")
                && File.ReadAllText(manifest) == "old"
                && !File.Exists(Path.Combine(root, "vrtm.json")),
            "old manifest: renamed"
        );
        File.WriteAllText(Path.Combine(root, "vrtm.json"), "stale");
        Check(
            File.ReadAllText(TableInstaller.ManifestIn(root)) == "old",
            "old manifest: the new one wins"
        );

        var data = Path.Combine(root, "VrTableManager");
        Directory.CreateDirectory(data);
        var held = Path.Combine(data, "settings.json");
        File.WriteAllText(held, "{}");
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Check(
                LegacyNames.In(root, "VPTableManager") == data,
                "old data folder: used as it is while a file in it is open"
            );
        }

        Check(
            LegacyNames.In(root, "VPTableManager") == Path.Combine(root, "VPTableManager")
                && File.Exists(Path.Combine(root, "VPTableManager", "settings.json")),
            "old data folder: renamed with what's in it"
        );
    }

    [Fact]
    public void TestRunsRenameNothingOutsideTemp()
    {
        var outside = Path.Combine(AppContext.BaseDirectory, "rename-guard");
        Directory.CreateDirectory(outside);
        var old = Path.Combine(outside, "vrtm.json");
        File.WriteAllText(old, "{}");
        try
        {
            Check(
                TableInstaller.ManifestIn(outside) == old && File.Exists(old),
                "outside the temp folder: the old file is used as it is"
            );
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void OldSettingsFilesAndBackupsAreTakenOver()
    {
        var root = Smoke.NewRoot();
        var s = new AppSettings
        {
            VpxDir = Path.Combine(root, "vpx"),
            TablesDir = Path.Combine(root, "tables"),
        };
        Directory.CreateDirectory(s.VpxDir);
        Directory.CreateDirectory(Path.Combine(s.TablesDir, "A"));
        var ini = "[Player]\r\nBGSet = 1\r\n[VrTableManager.Defaults]\r\nPlayer/AAFactor = 1\r\n";
        File.WriteAllText(Path.Combine(s.VpxDir, "VrTableManager-Desktop.ini"), ini);
        var path = VpxSetup.DesktopIniPath(s);
        Check(
            path.EndsWith("VPTableManager-Desktop.ini")
                && File.ReadAllText(path) == ini.Replace("VrTable", "VPTable"),
            "old VPX settings file: renamed, its section too"
        );

        var zip = Path.Combine(root, "old.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "vpx/VrTableManager-VR.ini", "tables/A/vrtm.json" })
            {
                using var w = new StreamWriter(archive.CreateEntry(name).Open());
                w.Write(ini);
            }
        }

        Backup.Restore(zip, s);
        Check(
            File.ReadAllText(Path.Combine(s.VpxDir, "VPTableManager-VR.ini"))
                .Contains("[VPTableManager.Defaults]")
                && File.Exists(Path.Combine(s.TablesDir, "A", "vptm.json")),
            "backup from before the rename: restored under the new names"
        );
    }

    [Fact]
    public void SavedPathsFollowARenamedFolder()
    {
        var root = Smoke.NewRoot();
        var old = Path.Combine(root, "VrTableManager");
        var now = Path.Combine(root, "VPTableManager");
        var saved = Path.Combine(old, "PINemHi");
        Directory.CreateDirectory(old);
        Check(
            LegacyNames.Moved(saved, old, now) == saved,
            "saved path: kept while the old folder is there"
        );
        Directory.Move(old, now);
        Check(
            LegacyNames.Moved(saved, old, now) == Path.Combine(now, "PINemHi")
                && LegacyNames.Moved(root, old, now) == root,
            "saved path: follows the renamed folder, others left alone"
        );
    }

    [Fact]
    public void WhatWasWrittenBeforeTheRenameIsStillRecognised()
    {
        var profile = Smoke.NewRoot();
        var graphics = Path.Combine(profile, "user_script.txt");
        File.WriteAllLines(
            graphics,
            ["# Written by VR Table Manager before each VR launch (Setup, Pinball FX & M).", "x"]
        );
        ZenGraphics.ApplyTo(profile, 0, "", "");
        Check(!File.Exists(graphics), "old graphics script: still the app's to change");

        var script = Path.Combine(profile, "scripts", "vrtm_table.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, LegacyNames.Old(ZenScripts.ScriptText(ZenScripts.TableScript)));
        ZenScripts.ApplyFixed(profile, ZenScripts.TableScript, true);
        Check(
            !File.Exists(script) && !File.Exists(script + ".bak"),
            "old UEVR script that wasn't edited: deleted"
        );

        Check(
            CabinetChecks.FromLog("VRTM check: 3 Name | OK\n").ContainsKey(3),
            "old log line: still read"
        );
    }

    [Fact]
    public void OldScriptBlocksAreReplaced()
    {
        const string script = "Option Explicit\r\nDim a\r\n";
        foreach (
            var (call, begin, end) in new[]
            {
                (
                    "VrtmPlaceVrBackglass ' VR Table Manager: VPX's VR backglass onto the cabinet (call)",
                    "' VR Table Manager: VPX's VR backglass onto the cabinet (begin)",
                    "' VR Table Manager: VPX's VR backglass onto the cabinet (end)"
                ),
                (
                    "VrtmPinemhiStart ' VR Table Manager: PINemHi leaderboard panel (call)",
                    "' VR Table Manager: PINemHi leaderboard panel (begin)",
                    "' VR Table Manager: PINemHi leaderboard panel (end)"
                ),
            }
        )
        {
            var old =
                $"Option Explicit\r\n{call}\r\nDim a\r\n\r\n{begin}\r\nSub x\r\nEnd Sub\r\n{end}";
            var now = PinemhiPanel.WithScript(VrBackglass.WithScript(old, null), null);
            Check(now == script, $"old script block: taken out ({begin})");
        }

        var romless =
            "a\r\n' VR Table Manager: PINemHi code for a table without a ROM (begin)\r\nb\r\n"
            + "' VR Table Manager: PINemHi code for a table without a ROM (end)\r\nc\r\n";
        Check(
            PinemhiRomless.Without(romless) == "a\r\nc\r\n",
            "old script block: code for a table without a ROM taken out"
        );
    }

    [Fact]
    public void OldUevrScriptsAreSetAside()
    {
        var profile = Smoke.NewRoot();
        var scripts = Path.Combine(profile, "scripts");
        Directory.CreateDirectory(scripts);
        var old = Path.Combine(scripts, "vrtm_table.lua");
        File.WriteAllText(old, "-- old");
        ZenScripts.ApplyFixed(profile, ZenScripts.TableScript, true);
        Check(
            !File.Exists(old)
                && File.ReadAllText(old + ".bak") == "-- old"
                && File.Exists(Path.Combine(scripts, "vptm_table.lua")),
            "old UEVR script: kept as .bak, the new one installed"
        );
    }

    [Fact]
    public void OldExePassesItsArgumentsOn()
    {
        var app = Smoke.NewRoot();
        var args = Forward.Arguments(
            [
                "--play",
                @"C:\t\a b.vpx",
                "--return",
                @"C:\app\VrLobby\bin\VrLobby.exe",
                "--return-arg",
                "VrLobby.exe",
            ],
            app
        );
        Check(
            args.SequenceEqual([
                "--play",
                @"C:\t\a b.vpx",
                "--return",
                Path.Combine(app, "PinballLobby", "bin", "PinballLobby.exe"),
                "--return-arg",
                "VrLobby.exe",
            ]),
            "VrTableManager.exe: arguments passed on, a --return to the old lobby pointed at the new one"
        );
    }

    [Fact]
    public void OldLobbyFilesGoOnceTheNewLobbyIsThere()
    {
        var app = Smoke.NewRoot();
        void Put(string file)
        {
            var path = Path.Combine(app, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }

        Put(@"VrLobby\bin\VrLobby.exe");
        Put(@"VrLobby\bin\VrLobby.pck");
        Put(@"VrLobby\data_VrLobby_windows_x86_64\a.dll");
        Put("VrTableManager.Core.dll");
        Put("VrTableManager.exe");
        Check(
            LegacyInstall.RemoveOldFiles(app).Count == 0,
            "old lobby: kept while there's no new one"
        );

        Put(@"PinballLobby\bin\PinballLobby.exe");
        Put(@"PinballLobby\bin\PinballLobby.pck");
        using (
            new FileStream(
                Path.Combine(app, @"VrLobby\bin\VrLobby.exe"),
                FileMode.Open,
                FileAccess.Read,
                FileShare.None
            )
        )
        {
            Check(
                LegacyInstall.RemoveOldFiles(app).Count == 0,
                "old lobby: left alone while it's running"
            );
        }

        LegacyInstall.RemoveOldFiles(app);
        Check(
            !Directory.Exists(Path.Combine(app, "VrLobby"))
                && !File.Exists(Path.Combine(app, "VrTableManager.Core.dll"))
                && File.Exists(Path.Combine(app, "VrTableManager.exe")),
            "old lobby and program files: removed, VrTableManager.exe kept"
        );
    }
}
