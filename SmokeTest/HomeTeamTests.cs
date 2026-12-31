using System.IO.Compression;
using System.Text.Json.Nodes;
using VPTableManager.Models;
using VPTableManager.Services;

namespace SmokeTest;

/// <summary>HomeTeam: installing it, its players, and the achievements and scores it keeps.</summary>
public class HomeTeamTests : SmokeBase, IDisposable
{
    const string Ann = "11111111-1111-4111-8111-111111111111",
        Bob = "22222222-2222-4222-8222-222222222222";

    readonly string? _wasPrefs = Environment.GetEnvironmentVariable("VPTM_VPX_PREFS");
    readonly string _root = Smoke.NewRoot();
    readonly AppSettings _settings;
    readonly string _plugin;

    string DataFile(string name) => Path.Combine(_plugin, "data", name);

    public HomeTeamTests()
    {
        var vpx = Path.Combine(_root, "VPX");
        Write(Path.Combine(vpx, "VPinballX_HomeTeamTest.exe"), "");
        var prefs = Path.Combine(_root, "prefs");
        Environment.SetEnvironmentVariable("VPTM_VPX_PREFS", prefs);
        Write(
            Path.Combine(prefs, "10.9", "plugins", "vpmu", "plugin.cfg"),
            "[configuration]\r\nid = \"VPMU\"\r\nversion = \"1.4.6\"\r\n"
                + "[libraries]\r\nwindows.x64 = \"vpmu64.dll\"\r\n"
        );
        Write(Path.Combine(prefs, "10.9", "plugins", "vpmu", "vpmu64.dll"), "");
        _settings = new AppSettings { VpxDir = vpx };
        _plugin = Path.Combine(prefs, "10.9", "plugins", "vpmu-net");
    }

    public void Dispose() => Environment.SetEnvironmentVariable("VPTM_VPX_PREFS", _wasPrefs);

    static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>A download like HomeTeam's, without its programs.</summary>
    string Download(string version, string id = HomeTeam.PluginId, string extra = "extra.txt")
    {
        var from = Path.Combine(_root, "make-" + version);
        var top = Path.Combine(from, "vpmu-net");
        Write(Path.Combine(top, "plugin.cfg"), $"[configuration]\r\nid = \"{id}\"\r\n");
        Write(Path.Combine(top, "vpmu-net64.dll"), version);
        Write(Path.Combine(top, "agent", "service.py"), version);
        Write(Path.Combine(top, "descriptors", "vpmu.json"), version);
        Write(Path.Combine(top, extra), version);
        Write(
            Path.Combine(top, "data-skeleton", "hometeam.json"),
            """{"members":[{"name":"PLAYER ONE","initials":"ONE","uuid":"","color":"blue","default":true}]}"""
        );
        Write(Path.Combine(top, "data-skeleton", "players.json"), "{}");
        Write(
            Path.Combine(top, "agent", "achievements", "DND.json"),
            """
            {"achievement_descriptors":[
              {"key":"A","achievement_title":"Red Cave","description":"Make Red Cave","points":3,"progress_max":1},
              {"key":"B","achievement_title":"Ten Dragons","description":"Beat 10","points":10,"progress_max":10},
              {"key":"C","achievement_title":"Shortcut","description":"Make Shortcut","category":"Skill Shot","points":4,"progress_max":1}]}
            """
        );
        Write(
            Path.Combine(top, "agent", "icons", "DND.json"),
            """{"categories":{"Skill Shot":"Cut.png"}}"""
        );
        var zip = Path.Combine(_root, $"vpmu-net-{version}-win.zip");
        ZipFile.CreateFromDirectory(from, zip);
        return zip;
    }

    static InstalledTable Table(string rom, bool vpmu = true) =>
        new(
            new TableManifest
            {
                GameName = "D&D",
                UsesVpmu = vpmu,
                RomNames = [rom],
            },
            Path.Combine(Path.GetTempPath(), "none", "none.vpx"),
            Path.Combine(Path.GetTempPath(), "none")
        );

    [Fact]
    public void InstallsAndUpdatesWithoutTouchingTheData()
    {
        HomeTeam.Install(_settings, Download("1.2.0", extra: "old.txt"), _ => { });
        Check(HomeTeam.InstalledVersion(_settings) == "1.2.0", "installed, with its version");
        var first = HomeTeam.Data(_settings)!.Players();
        Check(
            first is [{ Name: "PLAYER ONE", IsDefault: true, Uuid.Length: 36 }],
            "players can be edited before a table has run"
        );

        Write(Path.Combine(_plugin, "descriptors", "made-here.json"), "{}");
        Write(Path.Combine(_plugin, "vpmu-net.log"), "the plugin stays off");
        HomeTeam.Install(_settings, Download("1.3.0"), _ => { });
        Check(
            HomeTeam.InstalledVersion(_settings) == "1.3.0"
                && File.ReadAllText(Path.Combine(_plugin, "vpmu-net64.dll")) == "1.3.0"
                && File.Exists(Path.Combine(_plugin, "old.txt"))
                && File.Exists(Path.Combine(_plugin, "descriptors", "made-here.json"))
                && !File.Exists(Path.Combine(_plugin, "vpmu-net.log"))
                && !Directory.Exists(Path.Combine(_root, "prefs", "10.9", "vpmu-net.old"))
                && HomeTeam.Data(_settings)!.Players()[0].Uuid == first[0].Uuid,
            "an update replaces the program and keeps the players, and files that were added"
        );

        // An update that was cut off after it moved the old copy away.
        var old = Path.Combine(_root, "prefs", "10.9", "vpmu-net.old");
        Directory.CreateDirectory(old);
        Directory.Move(Path.Combine(_plugin, "old.txt"), Path.Combine(old, "old.txt"));
        File.WriteAllText(DataFile("hometeam.json"), "broken");
        HomeTeam.Install(_settings, Download("1.3.1"), _ => { });
        Check(
            HomeTeam.InstalledVersion(_settings) == "1.3.1"
                && File.Exists(Path.Combine(_plugin, "old.txt"))
                && File.ReadAllText(DataFile("hometeam.json")) == "broken",
            "the next one puts back what was left, and a broken player file doesn't fail it"
        );

        Throws(
            () => HomeTeam.Install(_settings, Download("9.9.9", id: "Other"), _ => { }),
            "isn't HomeTeam",
            "another download isn't installed"
        );
        using (var inUse = File.OpenRead(Path.Combine(_plugin, "vpmu-net64.dll")))
        {
            Throws(
                () => HomeTeam.Install(_settings, Download("1.4.0"), _ => { }),
                "nothing was changed",
                "an update with a file in use stops"
            );
        }
        Check(
            HomeTeam.InstalledVersion(_settings) == "1.3.1"
                && File.Exists(Path.Combine(_plugin, "agent", "service.py"))
                && File.Exists(Path.Combine(_plugin, "extra.txt")),
            "and the copy that was there is put back"
        );
    }

    static void Throws(Action act, string message, string what)
    {
        string? said = null;
        try
        {
            act();
        }
        catch (Exception e)
        {
            said = e.Message;
        }
        Check(said?.Contains(message) == true, $"{what} ({said ?? "no error"})");
    }

    HomeTeamData Installed()
    {
        HomeTeam.Install(_settings, Download("1.2.0"), _ => { });
        File.WriteAllText(
            DataFile("hometeam.json"),
            "\uFEFF"
                + $$"""{"members":[{"name":"Ann","initials":"ANN","uuid":"{{Ann}}","color":[1,2,255],"mine":7},{"name":"Bob","initials":"BO","uuid":"{{Bob}}","color":"red","default":true}],"machine_uuid":"m"}"""
        );
        File.WriteAllText(
            DataFile("players.json"),
            $$"""
            {"{{Ann}}":{"DND":{"achievements":{
              "B":{"completed":false,"progress":4},
              "C":{"completed":true,"progress":1,"completed_at":"2026-12-01T10:00:00Z"} } } },
             "{{Bob}}":{"DND":{"achievements":{ } } } }
            """
        );
        File.WriteAllText(
            DataFile("game_data.json"),
            $$"""{"DND-{{Ann.Replace("-", "")}}-GS00":"x","DND-{{Bob.Replace("-", "")}}-GS00":"y"}"""
        );
        File.WriteAllText(
            DataFile("scores.json"),
            """
            {"scores":[
              {"game_title":"DND","user_uuid":"11111111-1111-4111-8111-111111111111","name":"Ann","score":1000,"complete":true,"time":"2026-12-01T10:00:00Z"},
              {"game_title":"DND","name":null,"score":5000000,"complete":true},
              {"game_title":"DND","name":"Bob","score":9000000,"complete":false},
              {"game_title":"JWS","name":"Bob","score":7,"complete":true}]}
            """
        );
        return HomeTeam.Data(_settings)!;
    }

    [Fact]
    public void EditsPlayers()
    {
        var data = Installed();
        var players = data.Players();
        Check(
            players is [{ Name: "Ann", Color: "#0102FF" }, { Name: "Bob", IsDefault: true }],
            "reads the players, with a file that has a byte order mark"
        );

        data.Save(
            [
                new(players[0], players[0] with { Name = "Anna", Initials = "an", IsDefault = true }),
                new(players[1], players[1] with { IsDefault = false }),
                new(null, new(null, "Cy", "CY", "#00ff00", false)),
            ],
            []
        );
        var json = JsonNode.Parse(File.ReadAllText(DataFile("hometeam.json")))!;
        var members = json["members"]!.AsArray();
        Check(
            members.Count == 3
                && (string?)members[0]!["name"] == "Anna"
                && (string?)members[0]!["initials"] == "AN"
                && (string?)members[0]!["uuid"] == Ann
                && (int?)members[0]!["mine"] == 7
                && members[0]!["color"] is JsonArray
                && (bool?)members[0]!["default"] == true
                && members[1]!["default"] == null
                && Guid.Parse((string)members[2]!["uuid"]!).Version == 4
                && (string?)json["machine_uuid"] == "m",
            "changes players, keeps their ids and everything else in the file, and has one player 1"
        );
        Check(
            Directory.GetFiles(DataFile("backups"), "hometeam.json", SearchOption.AllDirectories)
                .Length > 0,
            "a copy was kept first"
        );

        // The lobby makes Bob player 1 while Setup still has Ann there: other edits leave that alone.
        var stale = data.Players();
        data.SetDefault(Bob);
        File.WriteAllText(DataFile("players.json") + ".keep", File.ReadAllText(DataFile("players.json")));
        File.WriteAllText(DataFile("players.json"), "broken");
        data.Save([new(stale[0], stale[0] with { Initials = "AA" })], []);
        File.Move(DataFile("players.json") + ".keep", DataFile("players.json"), overwrite: true);
        Check(
            data.Players()[0] is { Initials: "AA", IsDefault: false } && data.Players()[1].IsDefault,
            "only what was changed is written, and a broken progress file doesn't stop it"
        );

        data.Save([], [Ann]);
        Check(
            data.Players().Select(p => p.Name).SequenceEqual(["Bob", "Cy"])
                && !File.ReadAllText(DataFile("players.json")).Contains(Ann)
                && File.ReadAllText(DataFile("players.json")).Contains(Bob)
                && !File.ReadAllText(DataFile("game_data.json")).Contains(Ann.Replace("-", ""))
                && data.ScoresFor("DND").Any(s => s.Name == "Ann"),
            "removing a player removes their progress and saved games, not their scores or the others"
        );

        Throws(
            () => data.Save([new(players[1], players[1] with { Initials = "B1" })], []),
            "initials",
            "initials the game doesn't take are refused"
        );
        Throws(
            () => data.Save([], [.. data.Players().Select(p => p.Uuid!)]),
            "at least one",
            "the last player can't be removed"
        );
    }

    [Fact]
    public void LeavesTheFilesAloneWhileATableRuns()
    {
        var data = Installed();
        var before = File.ReadAllText(DataFile("hometeam.json"));
        using (
            var agent = new FileStream(
                DataFile("agent.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.ReadWrite
            )
        )
        {
            if (OperatingSystem.IsWindows())
            {
                agent.Lock(0, 1);
            }
            Check(data.IsTableRunning(), "sees that a table runs");
            Throws(() => data.Save([], []), "A table is running", "no edits then");
            Throws(
                () => HomeTeam.Install(_settings, Download("1.5.0"), _ => { }),
                "A table is running",
                "no update either"
            );
        }
        Check(
            !data.IsTableRunning() && File.ReadAllText(DataFile("hometeam.json")) == before,
            "nothing was changed"
        );

        data.SetDefault(Ann);
        Check(
            data.Players().Single(p => p.IsDefault).Name == "Ann",
            "the lobby can pick the player once it has closed"
        );
        File.WriteAllText(DataFile("hometeam.json"), """{"members":[{"name":"A","name":"B"}]}""");
        Throws(() => data.Players(), "can't be read", "a repeated name is reported, not a crash");
        File.WriteAllText(DataFile("hometeam.json"), "broken");
        Throws(() => data.SetDefault(Bob), "can't be read", "a file it can't read stops it");
        Check(
            File.ReadAllText(DataFile("hometeam.json")) == "broken",
            "and isn't written over"
        );
    }

    [Fact]
    public void ShowsAchievementsAndScores()
    {
        var data = Installed();
        data.SetDefault(Ann);
        var table = Table("dnd_111h");
        var pages = Leaderboards.HomeTeamPages(_settings, table);
        Check(
            pages.Select(p => p.Title).SequenceEqual(["Achievements", "Player scores"])
                && Leaderboards
                    .AchievementCounts(_settings, [table.Manifest, Table("mm_109c", vpmu: false).Manifest])
                    .Select(c => c.Count)
                    .SequenceEqual(["1 of 3", ""]),
            "a page of each, and the count for the card"
        );
        Check(
            pages[0].Rows.Select(r => r.Name).Skip(1).SequenceEqual(["Shortcut", "Ten Dragons", "Red Cave"])
                && pages[0].Rows[1].IsChampion
                && pages[0].Rows[2].Value == "4 / 10",
            "the ones they have come first, then the started ones"
        );
        Check(
            pages[0].Parts.Select(p => p.Name).SequenceEqual(["Ann", "Bob"])
                && pages[0].Parts[1].Rows[0].Name == "Bob: 0 of 3 achievements, 0 of 17 points"
                && pages[0].Rows[1].Icon.EndsWith("Cut.png")
                && pages[0].Rows[2].Icon == ""
                && pages[1].Parts.Select(p => (p.Name, p.Rows.Count))
                    .SequenceEqual([("Everyone", 2), ("Ann", 1)]),
            "a tab for each player, the most points there are, and HomeTeam's pictures"
        );
        Check(
            pages[1].Rows.Select(r => (r.Name, r.Value))
                .SequenceEqual([("Guest", "5,000,000"), ("Ann", "1,000")]),
            "finished games of this title, best first"
        );
        Check(
            Leaderboards.HomeTeamPages(_settings, Table("mm_109c", vpmu: false)).Count == 0
                && HomeTeam.TitleFor(Table("jpark_116e").Manifest) == "JPP"
                && HomeTeam.TitleFor(Table("jpark_116h").Manifest) == "JRP"
                && HomeTeam.TitleFor(Table("stp_100").Manifest) == "STR",
            "only for tables it covers, with the right game"
        );
    }

    [Fact]
    public void TurnsOnForItsTables()
    {
        var table = Table("dnd_111h").Manifest;
        Check(
            HomeTeam.LaunchSettings(_settings, table).Count == 0,
            "nothing is set while it isn't installed"
        );
        Installed();
        Check(
            HomeTeam.LaunchSettings(_settings, table)
                is [("Plugin.VPMUNet", "Enable", "1")]
                && HomeTeam.LaunchSettings(_settings, Table("tank_260727b").Manifest).Count == 0,
            "on for a table it covers, and left alone for others"
        );
        Check(
            HomeTeam.PlayersToAsk(_settings, table).Select(p => p.Name).SequenceEqual(["Bob", "Ann"]),
            "the lobby asks who plays, player 1 first"
        );
        _settings.ApplyVpxSettings = false;
        Check(
            HomeTeam.PlayersToAsk(_settings, table).Count == 0,
            "no question when the app can't turn HomeTeam on"
        );
        _settings.ApplyVpxSettings = true;
        _settings.HomeTeamEnabled = false;
        Check(
            HomeTeam.LaunchSettings(_settings, table) is [(_, _, "0")]
                && HomeTeam.PlayersToAsk(_settings, table).Count == 0,
            "off when the player turned it off"
        );

        var log = Path.Combine(_plugin, "vpmu-net.log");
        Check(HomeTeam.Problem(_settings) == null, "no problem before it has run");
        File.WriteAllText(
            log,
            "12:00 hooked VPMU 1.4.6\r\n12:05 could not read x\r\n12:05 the plugin stays off, VPMU runs as usual: unknown VPMU\r\n"
        );
        Check(
            HomeTeam.Problem(_settings)?.EndsWith("unknown VPMU") == true,
            "says why it switched itself off"
        );
        File.AppendAllText(log, "13:00 hooked VPMU 1.4.7\r\n");
        Check(HomeTeam.Problem(_settings) == null, "until it works again");
    }

    [Fact]
    public void OpensTheDashboardWithoutAWindow()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        Installed();
        // As HomeTeam's does: starts something that keeps running, and says the addresses.
        Write(
            Path.Combine(_plugin, "web", "dashboard.ps1"),
            """
            param($Action)
            if ($Action -eq 'stop') { Write-Host 'The dashboard could not be stopped.'; exit 1 }
            Start-Process powershell.exe -ArgumentList '-NoProfile -Command Start-Sleep 8' -WindowStyle Hidden
            Write-Host 'On this PC:                http://localhost:7462'
            Write-Host 'On a phone (same network): http://192.168.1.2:7462'
            exit 0
            """
        );
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (opened, said) = HomeTeam.OpenDashboard(_settings);
        Check(
            opened
                && HomeTeam.PhoneAddress(said) == "http://192.168.1.2:7462"
                && clock.Elapsed.TotalSeconds < 7,
            $"says it's open, with a phone's address, without waiting for it to end ({clock.Elapsed.TotalSeconds:0.0} s: {said})"
        );
        Check(!HomeTeam.StopDashboard(_settings), "and says when it couldn't be stopped");
    }

    /// <summary>A game's program with a table of 72 settings. Home Team is number 51.</summary>
    static byte[] GameProgram(bool hasHomeTeam = true)
    {
        const int Names = 0x100, Table = 0x2000, Base = 0x8000;
        var d = new byte[0x4000];
        void Put(int at, int value) => BitConverter.TryWriteBytes(d.AsSpan(at), value);
        "\u007fELF\u0001"u8.CopyTo(d);
        Put(28, 52);
        d[42] = 32;
        d[44] = 1;
        Put(52, 1);
        Put(60, Base);
        Put(68, d.Length);
        var name = Names;
        for (var i = 0; i < 72; i++)
        {
            var text =
                i == 0 ? "INVALID"
                : i == 51 && hasHomeTeam ? "ENABLE HOME TEAM"
                : i == 52 && hasHomeTeam ? "HOME TEAM MENU LOGS IN USER #1"
                : "SETTING " + i;
            System.Text.Encoding.ASCII.GetBytes(text).CopyTo(d, name);
            var at = Table + i * 44;
            Put(at, Base + name);
            var (min, max) = i switch
            {
                0 => (0, 0),
                51 => (0, 2),
                52 => (0, 1),
                _ => (i, i + 5),
            };
            Put(at - 20, min);
            Put(at - 16, min);
            Put(at - 12, max);
            name += text.Length + 1;
        }
        return d;
    }

    /// <summary>A .nv file with two copies of the settings; the first is older.</summary>
    static byte[] GameSettings()
    {
        var all = new MemoryStream();
        foreach (var copy in (int[])[3, 4])
        {
            var d = new byte[0x40 + 28 + 71 * 8];
            void Put(int at, uint value) => BitConverter.TryWriteBytes(d.AsSpan(at), value);
            "NFI2"u8.CopyTo(d);
            Put(4, (uint)d.Length - 8);
            Put(0x30, (uint)d.Length - 0x40 + 0xc);
            "NMEM"u8.CopyTo(d.AsSpan(0x40));
            Put(0x40 + 12, 8);
            Put(0x40 + 16, 71);
            for (var i = 1; i < 72; i++)
            {
                var at = 0x40 + 28 + 8 * (i - 1);
                Put(at, i is 51 or 52 ? 0 : (uint)i + 1);
                d[at + 4] = (byte)~(d[at] + d[at + 1]);
            }
            Put(0x38, Crc(d[0x40..]));
            var path = $"/data/nv/test/LKRAM/0000000{copy}";
            all.Write([1, (byte)path.Length, 0]);
            all.Write(System.Text.Encoding.ASCII.GetBytes(path));
            all.Write(BitConverter.GetBytes(d.Length));
            all.Write(d);
            all.Write([1, (byte)(path.Length + 6), 0]);
            all.Write(System.Text.Encoding.ASCII.GetBytes(path + ".crc32"));
            all.Write(BitConverter.GetBytes(4));
            all.Write(BitConverter.GetBytes(Crc(d)));
        }
        return all.ToArray();
    }

    /// <summary>A zip file has the CRC-32 of what's in it.</summary>
    static uint Crc(byte[] data)
    {
        var file = new MemoryStream();
        using (var made = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = made.CreateEntry("x").Open();
            stream.Write(data);
        }
        using var read = new ZipArchive(file);
        return read.Entries[0].Crc32;
    }

    [Fact]
    public void TurnsHomeTeamOnInTheGame()
    {
        var folder = Path.Combine(_root, "switch");
        var table = new InstalledTable(
            new TableManifest { GameName = "D&D", UsesVpmu = true, RomNames = ["dnd_111h"] },
            Path.Combine(folder, "t.vpx"),
            folder
        );
        var rom = Path.Combine(folder, "pinmame", "roms", "dnd_111h.zip");
        var nv = Path.Combine(folder, "pinmame", "nvram", "dnd_111h.nv");
        void MakeRom(byte[] program)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(rom)!);
            File.Delete(rom);
            using var zip = ZipFile.Open(rom, ZipArchiveMode.Create);
            using var stream = zip.CreateEntry("game").Open();
            stream.Write(program);
        }

        MakeRom(GameProgram());
        Throws(() => HomeTeamSwitch.Read(table), "Play the table once", "a game that never ran");

        Directory.CreateDirectory(Path.GetDirectoryName(nv)!);
        var before = GameSettings();
        File.WriteAllBytes(nv, before);
        Check(HomeTeamSwitch.Read(table) == new HomeTeamSwitch.State(false, false), "it's off");

        HomeTeamSwitch.Set(_settings, table, on: true);
        var after = File.ReadAllBytes(nv);
        Check(
            HomeTeamSwitch.Read(table) == new HomeTeamSwitch.State(true, true)
                && File.ReadAllBytes(nv + ".bak").SequenceEqual(before),
            "it's on, and the file from before is kept"
        );
        // In both copies: two values with their checksums, and the two checksums of the file.
        Check(
            before.Length == after.Length
                && before.Zip(after).Count(x => x.First != x.Second) is > 8 and <= 2 * 12,
            "nothing else changed"
        );

        HomeTeamSwitch.Set(_settings, table, on: false);
        Check(
            HomeTeamSwitch.Read(table) == new HomeTeamSwitch.State(false, true)
                && !HomeTeamSwitch.IsOn(table),
            "and off again"
        );

        // Turned on once for every game: only when asked for, and not again after it was turned off.
        Installed();
        List<string> log = [];
        void Once() => HomeTeamSwitch.TurnOnOnce(_settings, table, log.Add);
        File.WriteAllBytes(nv, before);
        File.Delete(nv + ".vptm-achievements");
        Once();
        Check(!HomeTeamSwitch.IsOn(table), "not before the player said yes");
        _settings.HomeTeamTurnOn = true;
        Once();
        Check(HomeTeamSwitch.IsOn(table) && log.Count == 1, "turned on before a launch");
        HomeTeamSwitch.Set(_settings, table, on: false);
        Once();
        Check(!HomeTeamSwitch.IsOn(table) && log.Count == 1, "and left off when it was turned off");
        Check(File.ReadAllBytes(nv + ".bak").SequenceEqual(before), "the first copy is never replaced");

        // Another version of the ROM, played later, isn't the one the table runs.
        var other = Path.Combine(Path.GetDirectoryName(rom)!, "dnd_110h.zip");
        File.Copy(rom, other);
        HomeTeamSwitch.Set(_settings, table, on: true);
        var otherNv = Path.Combine(Path.GetDirectoryName(nv)!, "dnd_110h.nv");
        File.WriteAllBytes(otherNv, before);
        File.SetLastWriteTimeUtc(otherNv, DateTime.UtcNow.AddMinutes(5));
        Check(HomeTeamSwitch.IsOn(table), "the ROM the table runs is the one that counts");

        var broken = (byte[])before.Clone();
        broken[^200] ^= 1;
        File.WriteAllBytes(nv, broken);
        Throws(
            () => HomeTeamSwitch.Set(_settings, table, on: true),
            "nothing was changed",
            "a settings file with a wrong checksum"
        );
        Check(File.ReadAllBytes(nv).SequenceEqual(broken), "the file is left as it was");

        File.WriteAllBytes(nv, before);
        MakeRom(GameProgram(hasHomeTeam: false));
        Throws(() => HomeTeamSwitch.Read(table), "no Home Team setting", "software without Home Team");
    }

    [Fact]
    public void KnowsItsDownload() =>
        Check(
            HomeTeam.IsDownload(@"C:\d\vpmu-net-1.2.0-win.rar")
                && HomeTeam.IsDownload("vpmu-net-1.2.0-win (1).rar")
                && !HomeTeam.IsDownload("VPMU-1.4.6-windows-x64-setup.exe")
                && HomeTeam.VersionOf("vpmu-net-1.2.0-win (1).rar") == "1.2.0"
                && HomeTeam.VersionOf("vpmu-net.rar") == "",
            "by its name, with the version in it"
        );
}
