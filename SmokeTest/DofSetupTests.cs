using System.IO.Compression;
using VPTableManager.Services;

/// <summary>Setup → Cabinet feedback: the board guess, the config zip, the plugin switch and the test effects.</summary>
public class DofSetupTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run(Smoke.NewRoot()));

    public static IEnumerable<(bool, string)> Run(string root)
    {
        yield return (
            DofBoards.Suggest([@"USB\VID_046D&PID_C52B\1", @"USB\VID_39F5&PID_9208\2"])?.Id
                == "pinone-ultra"
                && DofBoards.Suggest([@"USB\VID_0E8F&PID_9207\1"])?.Id == "pinone"
                && DofBoards.Suggest([@"HID\VID_1209&PID_EAEA&MI_00\1"])?.Id == "pinscape"
                && DofBoards.Suggest([@"USB\VID_046D&PID_C52B\1"]) == null,
            "DOF setup: the board is guessed from its USB ID"
        );

        yield return (
            DofBoards.ConnectedDevices().Count > 0,
            "DOF setup: the devices plugged in can be listed"
        );

        string Zip(string name, params (string File, string Text)[] files)
        {
            var path = Path.Combine(root, name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (file, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                writer.Write(text);
            }

            return path;
        }

        Directory.CreateDirectory(root);
        var config = Path.Combine(root, "directoutputconfig");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "directoutputconfig51.ini"), "old pinscape");
        File.WriteAllText(Path.Combine(config, "directoutputconfig11.ini"), "old");
        File.WriteAllText(Path.Combine(config, "Cabinet.xml"), "mine");

        var other = Zip("photos.zip", ("cat.jpg", "x"));
        var good = Zip(
            "download.zip",
            ("directoutputconfig11.ini", "new"),
            ("sub/tablemappings.xml", "map"),
            ("Cabinet.xml", "theirs"),
            (@"../escape.txt", "x")
        );
        File.WriteAllText(Path.Combine(root, "partial.zip"), "PK");

        yield return (
            DofConfigZip.Numbers(good) is [11]
                && DofConfigZip.Numbers(other) == null
                && DofConfigZip.Numbers(Path.Combine(root, "partial.zip")) == null,
            "DOF setup: only a zip with a directoutputconfig file is taken"
        );

        var installed = DofConfigZip.Install(good, config);
        yield return (
            installed.Count == 2
                && File.ReadAllText(Path.Combine(config, "directoutputconfig11.ini")) == "new"
                && File.Exists(Path.Combine(config, "tablemappings.xml"))
                && !File.Exists(Path.Combine(config, "directoutputconfig51.ini"))
                && File.ReadAllText(Path.Combine(config, "Cabinet.xml")) == "mine"
                && !File.Exists(Path.Combine(root, "escape.txt"))
                && DofSetup.InstalledNumbers(config) is [11],
            "DOF setup: a config replaces the old one, keeping Cabinet.xml"
        );

        DofConfigZip.Undo(config);
        yield return (
            File.ReadAllText(Path.Combine(config, "directoutputconfig11.ini")) == "old"
                && File.ReadAllText(Path.Combine(config, "directoutputconfig51.ini"))
                    == "old pinscape"
                && !File.Exists(Path.Combine(config, "tablemappings.xml"))
                && !DofConfigZip.CanUndo(config),
            "DOF setup: Undo puts the old config back"
        );

        var ultra = DofBoards.ById("pinone-ultra");
        yield return (
            DofSetup.WrongBoard(ultra, [51]) != null
                && DofSetup.WrongBoard(ultra, [11, 30]) == null
                && DofSetup.WrongBoard(ultra, []) == null,
            "DOF setup: a config for another board is noticed"
        );

        var cabinet = Path.Combine(root, "cabinet");
        Directory.CreateDirectory(cabinet);
        void Cabinet(string port) =>
            File.WriteAllText(
                Path.Combine(cabinet, "Cabinet.xml"),
                $"<Cabinet><OutputControllers><PinOne><ComPort>{port}</ComPort></PinOne></OutputControllers></Cabinet>"
            );
        Cabinet("COM9");
        var serial = DofSetup.PinOneSerialPort(cabinet);
        Cabinet("HID");
        yield return (
            serial == "COM9" && DofSetup.PinOneSerialPort(cabinet) == null,
            "DOF setup: a PinOne serial port in Cabinet.xml is noticed"
        );

        var effects = DofTest.Effects(
            "dof_test,E101,E103,E105,E106,E108,E102,E104,E107,E109,E110,E119 1500 I40,E112 1500"
        );
        yield return (
            effects.Count == 12
                && effects[0] is { Element: 101, Name: "Left flipper" }
                && effects[0].Length == TimeSpan.FromMilliseconds(700)
                && effects[^1] is { Element: 119, Name: "Strobe" }
                && effects[^1].Length == TimeSpan.FromMilliseconds(1800)
                && DofTest.Effects(null).Count == 0,
            "DOF setup: the test effects and their lengths come from the dof_test row"
        );

        yield return (
            DofSetup.BoardUser(["explorer", "VPinballX64"]) == "VPinballX64"
                && DofSetup.BoardUser(["explorer", "VPTableManager"]) == null,
            "DOF setup: a running table holds the test back"
        );

        // A backup folder of the player's own is never taken for one of the app's.
        var mine = Directory.CreateDirectory(Path.Combine(config, "backup-mine")).FullName;
        var couldUndo = DofConfigZip.CanUndo(config);
        DofConfigZip.Install(good, config);
        DofConfigZip.Undo(config);
        yield return (
            !couldUndo
                && Directory.Exists(mine)
                && File.ReadAllText(Path.Combine(config, "directoutputconfig11.ini")) == "old",
            "DOF setup: Undo leaves the player's own folders alone"
        );

        // Two folders, the second with its file held open: neither changes.
        var second = Directory.CreateDirectory(Path.Combine(root, "second")).FullName;
        var held = Path.Combine(second, "directoutputconfig11.ini");
        File.WriteAllText(held, "second");
        var failed = false;
        using (File.Open(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try
            {
                DofConfigZip.Install(good, [config, second]);
            }
            catch (IOException)
            {
                failed = true;
            }
        }

        yield return (
            failed
                && File.ReadAllText(Path.Combine(config, "directoutputconfig11.ini")) == "old"
                && File.ReadAllText(Path.Combine(config, "directoutputconfig51.ini"))
                    == "old pinscape"
                && File.ReadAllText(held) == "second"
                && !DofConfigZip.CanUndo(config, second),
            "DOF setup: a config that can't be installed everywhere is installed nowhere"
        );

        // A later install into one folder only: Undo steps that one back, not both.
        DofConfigZip.Install(good, [config, second]);
        Thread.Sleep(20);
        DofConfigZip.Install(good, config);
        DofConfigZip.Undo(config, second);
        yield return (
            File.ReadAllText(Path.Combine(config, "directoutputconfig11.ini")) == "new"
                && File.ReadAllText(held) == "new",
            "DOF setup: Undo only takes back the last install"
        );

        yield return (
            DofTest.Effects("dof_test,E112 200,E112 1500")[0].Length
                == TimeSpan.FromMilliseconds(1800),
            "DOF setup: a shared element is given its longest toy"
        );

        yield return (
            DofKits.All.Select(k => k.Id).Distinct().Count() == DofKits.All.Count
                && DofKits.ById("four")!.Steps.Contains("6 Flipper Right, 7 Right Solenoid"),
            "DOF setup: each solenoid kit has its layout"
        );

        var speakers = SsfTone.Tests(8);
        var side = speakers.Single(s => s.Name == "Side left");
        var samples = SsfTone.Samples(side, 8, 48000);
        yield return (
            speakers.Count == 6
                && samples.Length == 48000 * 8
                && samples.Where((_, i) => i % 8 == 6).Any(v => v > 0.4f)
                && samples.Where((_, i) => i % 8 != 6).All(v => v == 0)
                && SsfTone.Tests(2).Count == 2,
            "DOF setup: each speaker test sounds on its channel alone"
        );

        var nudge = VpxSensors.Nudge("SDLJoy_x_1", true, 3, 4, 0.2048, false, true);
        yield return (
            nudge.Contains(("Input", "Mapping.Nudge0.Type", "2"))
                && nudge.Contains(
                    ("Input", "Mapping.Nudge0.VelX", "SDLJoy_x_1;515;V;0.000000;0.204800;1.000000")
                )
                && nudge.Contains(
                    ("Input", "Mapping.Nudge0.VelY", "SDLJoy_x_1;516;V;0.000000;-0.204800;1.000000")
                )
                && VpxSensors
                    .Plunger("SDLJoy_x_1", 2, false)
                    .Contains(
                        (
                            "Input",
                            "Mapping.Plunger0.Position",
                            "SDLJoy_x_1;514;P;0.000000;1.000000;1.000000"
                        )
                    ),
            "DOF setup: nudge and plunger are written as VPX reads them"
        );
        var sound = VpxSensors.Sound("Amp", 5, null, 1, "Amp", 0);
        yield return (
            sound.Contains(("Player", "SoundDevice", "Amp"))
                && sound.Contains(("Player", "SoundDeviceBG", ""))
                && sound.Contains(("Player", "Sound3DBackglass", "1"))
                && sound.Contains(("Player", "Sound3DHaptic", "0")),
            "DOF setup: each sound output gets its device and output mode"
        );

        var apo = Path.Combine(Path.GetTempPath(), "vptm-apo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(apo);
        var apoConfig = Path.Combine(apo, "config.txt");
        File.WriteAllText(apoConfig, "Preamp: -6 dB\r\nInclude: example.txt");
        ExciterBoost.Apply(apo, "Speakers (USB Amp)", new(6, 0, 30), "L R");
        ExciterBoost.Apply(apo, "Speakers (USB Amp)", new(6, 0, 30), "L R");
        var written = File.ReadAllText(Path.Combine(apo, ExciterBoost.FileName));
        var included = File.ReadAllText(apoConfig);
        var read = ExciterBoost.Read(apo);
        ExciterBoost.Remove(apo);
        yield return (
            written.Contains("Device: Speakers USB Amp\r\n")
                && written.Contains("Channel: RL RR SL SR\r\nPreamp: 6 dB")
                && written.Contains("Gain 12 dB")
                && written.EndsWith("Device: all\r\n")
                && read == new Boost(6, 0, 12)
                && included
                    == "Preamp: -6 dB\r\nInclude: example.txt\r\nInclude: vptm-exciters.txt\r\n"
                && File.ReadAllText(apoConfig) == "Preamp: -6 dB\r\nInclude: example.txt\r\n"
                && !File.Exists(Path.Combine(apo, ExciterBoost.FileName)),
            "DOF setup: the exciter boost goes in and comes out of Equalizer APO's config"
        );
        Directory.Delete(apo, true);

        var capped = ExciterBoost.Text("Amp", new(12, 4, 12), "L R RL");
        yield return (
            !capped.Contains("Channel: RL\r\nFilter")
                && capped.Contains("Channel: L R\r\nFilter: ON LS Fc 80 Hz Gain 8 dB")
                && VpxSensors.Parse("SDLJoy_x_1;515;V;0.000000;-0.204800;1.000000")
                    == ("SDLJoy_x_1", 3, -0.2048),
            "DOF setup: two boosts together stop at the limit, and a saved sensor reads back"
        );

        var release = DofBoardTool.Parse(
            """
            {"tag_name":"v3.4.0","assets":[
              {"name":"pinone-config-tool.AppImage","size":1,"browser_download_url":"a"},
              {"name":"pinone-config-tool.2.2.2.exe","size":2,"browser_download_url":"b"}]}
            """
        );
        yield return (
            release
                is { Version: "v3.4.0", File: "pinone-config-tool.2.2.2.exe", Url: "b", Size: 2 },
            "DOF setup: the Windows settings tool is picked from a release"
        );

        var ini = Path.Combine(root, "directoutputconfig11.ini");
        File.WriteAllText(ini, "single");
        var wrapped = DofConfigZip.ZipOf(ini);
        yield return (
            DofConfigZip.Numbers(wrapped) is [11],
            "DOF setup: a single config ini installs like a zip"
        );
        File.Delete(wrapped);

        var vpx = Directory.CreateDirectory(Path.Combine(root, "vpx")).FullName;
        var settings = new AppSettings { VpxDir = vpx, ApplyVpxSettings = true };
        File.WriteAllText(VpxSetup.VrIniPath(settings), "[Plugin.DOF]\nEnable = 0\n");
        var saved = false;
        DofSetup.EnablePlugin(settings, () => saved = true);
        var on = DofSetup.PluginOnEverywhere(settings);
        var cabinetIni = IniFile.Read(VpxSetup.CabinetIniPath(settings));
        DofSetup.UndoPlugin(settings);
        yield return (
            saved
                && on
                && settings.DofPluginBefore == null
                && IniFile.Read(VpxSetup.VrIniPath(settings))[("Plugin.DOF", "Enable")] == "0"
                && !DofSetup.PluginOnEverywhere(settings),
            "DOF setup: the plugin is switched on for every play mode, and Undo switches it back"
        );
        yield return (
            cabinetIni.Keys.Any(k => k.Key == "BGSet"),
            "DOF setup: a new cabinet settings file still gets VPX's cabinet view"
        );
    }
}
