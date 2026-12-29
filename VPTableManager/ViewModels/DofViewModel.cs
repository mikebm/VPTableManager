using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Lobby;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>A DOF on this PC that effects can be tested through.</summary>
public sealed record DofTarget(string Name, LobbyDof.Install Dof);

// Setup → Cabinet feedback (DOF).
public sealed partial class DofViewModel(MainViewModel app) : ChildViewModel(app)
{
    const string ConfigToolUrl = "https://configtool.vpuniverse.com";

    public IReadOnlyList<string> BoardChoices { get; } = [.. DofBoards.All.Select(b => b.Name)];

    DofBoard? Board => DofBoards.ById(Settings.DofBoard);

    /// <summary>The picked board in <see cref="BoardChoices"/>, or -1 until one is picked.</summary>
    public int BoardIndex
    {
        get => DofBoards.All.ToList().FindIndex(b => b.Id == Settings.DofBoard);
        set
        {
            if (value < 0 || value == BoardIndex)
            {
                return;
            }

            // Another board has other limits to set.
            SaveSetting(s => s.DofBoard = DofBoards.All[value].Id);
            SafetyConfirmed = false;
            ToolStatus = "";
            OnPropertyChanged();
            _ = Refresh();
        }
    }

    public IReadOnlyList<string> KitChoices { get; } = [.. DofKits.All.Select(k => k.Name)];

    /// <summary>The picked kit in <see cref="KitChoices"/>, or -1.</summary>
    public int KitIndex
    {
        get => DofKits.All.ToList().FindIndex(k => k.Id == Settings.DofKit);
        set
        {
            if (value < 0 || value == KitIndex)
            {
                return;
            }

            SaveSetting(s => s.DofKit = DofKits.All[value].Id);
            OnPropertyChanged();
            OnPropertyChanged(nameof(KitSteps));
        }
    }

    public string KitSteps => DofKits.ById(Settings.DofKit)?.Steps ?? "";

    /// <summary>Cleveland's layouts are for its PinOne boards.</summary>
    [ObservableProperty]
    public partial bool ShowKits { get; set; }

    [RelayCommand]
    void OpenGuide() => Ui.OpenExternal(DofKits.GuideUrl);

    [ObservableProperty]
    public partial string BoardNote { get; set; } = "";

    [ObservableProperty]
    public partial string BoardAdvice { get; set; } = "";

    [ObservableProperty]
    public partial bool HasSettingsTool { get; set; }

    [ObservableProperty]
    public partial bool HasDownloadedTool { get; set; }

    [ObservableProperty]
    public partial string ToolStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTest))]
    public partial bool SafetyConfirmed { get; set; }

    partial void OnSafetyConfirmedChanged(bool value)
    {
        if (!value)
        {
            _test?.Cancel(); // taking the tick away stops what's firing
        }

        if (Settings.DofSafetyConfirmed != value)
        {
            SaveSetting(s => s.DofSafetyConfirmed = value);
        }
    }

    [ObservableProperty]
    public partial string VpxStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool CanEnablePlugin { get; set; }

    [ObservableProperty]
    public partial bool CanUndoPlugin { get; set; }

    [ObservableProperty]
    public partial string DirectOutputStatus { get; set; } = "";

    [ObservableProperty]
    public partial string ConfigStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool CanUndoConfig { get; set; }

    [ObservableProperty]
    public partial bool WaitingForZip { get; set; }

    public ObservableCollection<DofTarget> Targets { get; } = [];

    public ObservableCollection<DofEffect> Effects { get; } = [];

    [ObservableProperty]
    public partial DofTarget? Target { get; set; }

    partial void OnTargetChanged(DofTarget? value) => ShowEffects();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTest))]
    public partial bool Testing { get; set; }

    public bool CanTest => SafetyConfirmed && !Testing;

    [ObservableProperty]
    public partial string TestStatus { get; set; } = "";

    /// <summary>Set when a test may have left an output on; only another test clears it.</summary>
    [ObservableProperty]
    public partial string PowerWarning { get; set; } = "";

    public ObservableCollection<SpeakerDevice> SpeakerDevices { get; } = [];

    public ObservableCollection<SsfTest> SpeakerTests { get; } = [];

    [ObservableProperty]
    public partial SpeakerDevice? Speaker { get; set; }

    [ObservableProperty]
    public partial string SpeakerStatus { get; set; } = "";

    public IReadOnlyList<string> SoundModes => VpxSensors.SoundModes;

    public IReadOnlyList<string> BackglassModes => VpxSensors.BackglassModes;

    const string DefaultDevice = "Windows default",
        HapticOff = "Off";

    /// <summary>"Windows default", then every output.</summary>
    public ObservableCollection<string> DeviceChoices { get; } = [DefaultDevice];

    /// <summary>"Off", then every output.</summary>
    public ObservableCollection<string> HapticChoices { get; } = [HapticOff];

    [ObservableProperty]
    public partial string PlayfieldDevice { get; set; } = DefaultDevice;

    [ObservableProperty]
    public partial int SoundModeIndex { get; set; } = VpxSensors.SsfMode;

    [ObservableProperty]
    public partial string BackglassDevice { get; set; } = DefaultDevice;

    [ObservableProperty]
    public partial int BackglassModeIndex { get; set; }

    [ObservableProperty]
    public partial string Haptic { get; set; } = HapticOff;

    [ObservableProperty]
    public partial int HapticModeIndex { get; set; }

    /// <summary>Set once VPX or the player has picked the haptic mode. Until then it follows the devices.</summary>
    bool _hapticModeSet,
        _followingHaptic;

    partial void OnHapticModeIndexChanged(int value)
    {
        if (!_followingHaptic)
        {
            _hapticModeSet = true;
        }
    }

    partial void OnHapticChanged(string value) => FollowHapticMode();

    partial void OnPlayfieldDeviceChanged(string value) => FollowHapticMode();

    partial void OnSoundModeIndexChanged(int value) => FollowHapticMode();

    /// <summary>VPX's default is the front channels. Haptics on the playfield's device start with its mode.</summary>
    void FollowHapticMode()
    {
        if (_hapticModeSet)
        {
            return;
        }

        _followingHaptic = true;
        HapticModeIndex = Haptic == PlayfieldDevice ? SoundModeIndex : 0;
        _followingHaptic = false;
    }

    [ObservableProperty]
    public partial bool SoundForVr { get; set; }

    [ObservableProperty]
    public partial bool SoundForCabinet { get; set; } = true;

    [ObservableProperty]
    public partial string SoundStatus { get; set; } = "";

    [RelayCommand]
    void SaveSound()
    {
        try
        {
            var modes = new List<PlayMode>();
            if (SoundForVr)
            {
                modes.Add(PlayMode.Vr);
            }

            if (SoundForCabinet)
            {
                modes.Add(PlayMode.Cabinet);
            }

            var entries = VpxSensors.Sound(
                PlayfieldDevice == DefaultDevice ? null : PlayfieldDevice,
                SoundModeIndex,
                BackglassDevice == DefaultDevice ? null : BackglassDevice,
                BackglassModeIndex,
                Haptic == HapticOff ? null : Haptic,
                HapticModeIndex
            );
            VpxSensors.Apply(Settings, modes, entries, Settings.Save);
            SoundStatus = "✓ Saved. VPX uses it from the next table you start.";
            // The exciters are on the haptic output, or on the playfield's when haptics are off.
            BoostFollows(Haptic == HapticOff ? PlayfieldDevice : Haptic);
        }
        catch (Exception e)
        {
            SoundStatus = "Couldn't save: " + e.Message;
        }
    }

    [RelayCommand]
    void UndoSound()
    {
        try
        {
            SoundStatus =
                VpxSensors.CanUndo(Settings, VpxSensors.SoundSection)
                || Settings.DofSpeakerBeforeSound != null
                || Settings.DofBoostDeviceBeforeSound != null
                    ? "✓ Put back the sound settings from before."
                    : "Nothing to undo.";
            VpxSensors.Undo(Settings, VpxSensors.SoundSection);
            Settings.Save();
            UndoBoostFollows();
            ReloadSound();
        }
        catch (Exception e)
        {
            SoundStatus = "Couldn't undo: " + e.Message;
        }
    }

    CancellationTokenSource? _speaker;
    bool _pickingSpeaker;

    partial void OnSpeakerChanged(SpeakerDevice? value)
    {
        _speaker?.Cancel();
        SpeakerTests.Clear();
        if (value == null)
        {
            return;
        }

        if (!_pickingSpeaker && Settings.DofSpeakerDevice != value.Id)
        {
            SaveSetting(s => s.DofSpeakerDevice = value.Id);
        }

        foreach (var test in SsfTone.Tests(value.Channels))
        {
            SpeakerTests.Add(test);
        }

        SpeakerStatus =
            value.Channels < 6
                ? $"Windows has this output set to {value.Channels} channels. For exciters, set it to 5.1 or 7.1 under Sound, Configure."
                : "";
        NoteBoostDevice();
    }

    bool _soundRead;

    /// <summary>Shows what VPX has again, after it was changed back.</summary>
    void ReloadSound()
    {
        _soundRead = false;
        _hapticModeSet = false;
        (PlayfieldDevice, BackglassDevice, Haptic) = (DefaultDevice, DefaultDevice, HapticOff);
        (SoundModeIndex, BackglassModeIndex) = (VpxSensors.SsfMode, 0);
        FollowHapticMode();
        ReadSound();
    }

    /// <summary>Starts the sound form from what VPX has, so SAVE doesn't replace it with the form's defaults.</summary>
    void ReadSound()
    {
        if (_soundRead)
        {
            return;
        }

        try
        {
            var ini = VpxIniLayers.Effective(Settings, PlayMode.Cabinet);
            var vr = VpxIniLayers.Effective(Settings, PlayMode.Vr);

            // A cabinet played only in VR has its sound set there.
            string[] deviceKeys = ["SoundDevice", "SoundDeviceBG", "SoundDeviceHaptic"];
            if (
                deviceKeys.All(k => string.IsNullOrEmpty(ini.GetValueOrDefault(("Player", k))))
                && deviceKeys.Any(k => !string.IsNullOrEmpty(vr.GetValueOrDefault(("Player", k))))
            )
            {
                ini = vr;
                SoundForVr = true;
                SoundForCabinet = false;
            }

            string? Value(string key) => ini.GetValueOrDefault(("Player", key));
            int Mode(string key, int count, int otherwise) =>
                int.TryParse(Value(key), out var mode) && mode >= 0 && mode < count
                    ? mode
                    : otherwise;

            SoundModeIndex = Mode("Sound3D", SoundModes.Count, SoundModeIndex);
            BackglassModeIndex = Mode("Sound3DBackglass", BackglassModes.Count, BackglassModeIndex);
            PlayfieldDevice = Choice(DeviceChoices, Value("SoundDevice")) ?? PlayfieldDevice;
            BackglassDevice = Choice(DeviceChoices, Value("SoundDeviceBG")) ?? BackglassDevice;
            Haptic = Choice(HapticChoices, Value("SoundDeviceHaptic")) ?? Haptic;
            if (Mode("Sound3DHaptic", SoundModes.Count, -1) is >= 0 and var hapticMode)
            {
                HapticModeIndex = hapticMode;
                _hapticModeSet = true;
            }

            _soundRead = true;
        }
        catch (Exception e)
        {
            SoundStatus = "Couldn't read VPX's sound settings: " + e.Message;
        }
    }

    /// <summary>The device VPX has set, listed even when it's unplugged now. Null when none is set.</summary>
    static string? Choice(ObservableCollection<string> choices, string? device)
    {
        if (string.IsNullOrEmpty(device))
        {
            return null;
        }

        if (!choices.Contains(device))
        {
            choices.Add(device);
        }

        return device;
    }

    static void Relist(
        ObservableCollection<string> choices,
        string none,
        IReadOnlyList<SpeakerDevice> devices
    )
    {
        choices.Clear();
        choices.Add(none);
        foreach (var device in devices)
        {
            choices.Add(device.Name);
        }
    }

    /// <summary>Lists the sound outputs Windows has now.</summary>
    internal void RefreshSpeakers()
    {
        try
        {
            _listing++;
            ShowSpeakers(SpeakerTest.Devices());
        }
        catch (Exception e)
        {
            SoundStatus = "Couldn't list the sound outputs: " + e.Message;
        }
    }

    void ShowSpeakers(IReadOnlyList<SpeakerDevice> devices)
    {
        var saved = Settings.DofSpeakerDevice;
        var pick =
            devices.FirstOrDefault(d => d.Id == saved)
            ?? devices.FirstOrDefault(d => d.Channels >= 6)
            ?? devices.FirstOrDefault();
        // Unchanged devices are left alone: clearing the list would drop the choice.
        if (devices.SequenceEqual(SpeakerDevices))
        {
            return;
        }

        // Read first: clearing a list also clears what its boxes have picked.
        var (playfield, backglass, haptic) = (PlayfieldDevice, BackglassDevice, Haptic);
        Relist(DeviceChoices, DefaultDevice, devices);
        Relist(HapticChoices, HapticOff, devices);
        PlayfieldDevice = Choice(DeviceChoices, playfield) ?? DefaultDevice;
        BackglassDevice = Choice(DeviceChoices, backglass) ?? DefaultDevice;
        Haptic = Choice(HapticChoices, haptic) ?? HapticOff;
        Speaker = null;
        SpeakerDevices.Clear();
        foreach (var device in devices)
        {
            SpeakerDevices.Add(device);
        }

        _pickingSpeaker = true; // picking one by itself isn't a choice to remember
        Speaker = pick;
        _pickingSpeaker = false;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task TestSpeaker(SsfTest test)
    {
        if (Speaker is not { } device)
        {
            return;
        }

        _speaker?.Cancel(); // one tone at a time
        var playing = _speaker = new CancellationTokenSource();
        try
        {
            SpeakerStatus = $"Playing: {test.Name}";
            await Task.Run(() => SpeakerTest.PlayAsync(device, test, playing.Token));
            SpeakerStatus = $"Played: {test.Name}";
        }
        catch (OperationCanceledException)
        {
            // another test, or Stop
        }
        catch (Exception e)
        {
            SpeakerStatus = "Couldn't play it: " + e.Message;
        }
    }

    /// <summary>The Sound window with the Configure button, which Windows' Settings app doesn't have.</summary>
    [RelayCommand]
    void OpenSoundSetup() => Ui.OpenExternal("mmsys.cpl");

    [RelayCommand]
    void StopSpeaker()
    {
        _speaker?.Cancel();
        SpeakerStatus = "";
    }

    CancellationTokenSource? _zipWait;
    CancellationTokenSource? _test;
    Task _testRun = Task.CompletedTask;
    int _refresh;

    /// <summary>Counts the dropdowns' listings, so an older look at the PC doesn't put an older list back.</summary>
    int _listing;

    public bool NoRumbleWithBoard
    {
        get => Settings.NoRumbleWithBoard;
        set
        {
            SaveSetting(s => s.NoRumbleWithBoard = value);
            OnPropertyChanged();
        }
    }

    internal override void LoadSettings(AppSettings s)
    {
        // A restored backup: take its board and undo values, and ask about the limits again.
        if (!ReferenceEquals(s, Settings))
        {
            Settings.DofBoard = s.DofBoard;
            Settings.DofKit = s.DofKit;
            Settings.DofBoostSound = s.DofBoostSound;
            Settings.DofShakerChannels = s.DofShakerChannels;
            _shakerChannels = null;
            OnPropertyChanged(nameof(ShakerChannelTicks));
            Settings.NoRumbleWithBoard = s.NoRumbleWithBoard;
            OnPropertyChanged(nameof(NoRumbleWithBoard));
            OnPropertyChanged(nameof(BoostSound));
            OnPropertyChanged(nameof(KitIndex));
            OnPropertyChanged(nameof(KitSteps));
            Settings.DofPluginBefore = s.DofPluginBefore;
            Settings.VpxSensorsBefore = s.VpxSensorsBefore;
            Settings.DofSpeakerDevice = s.DofSpeakerDevice;
            Settings.DofSpeakerBeforeSound = s.DofSpeakerBeforeSound;
            Settings.DofBoostDeviceBeforeSound = s.DofBoostDeviceBeforeSound;
            _soundRead = false;
            Settings.DofSafetyConfirmed = false;
            OnPropertyChanged(nameof(BoardIndex));
        }

        SafetyConfirmed = Settings.DofSafetyConfirmed;
    }

    /// <summary>Stops a running test and waits until DOF has let go of the board, before something else uses it.</summary>
    internal Task EndTestAsync()
    {
        _test?.Cancel();
        _speaker?.Cancel();
        return _testRun;
    }

    /// <summary>What a look at the PC found. Gathered off the UI thread.</summary>
    sealed record Found(
        DofBoard? Suggested,
        LobbyDof.Install? Plugin,
        LobbyDof.Install? DotNet,
        LobbyDof.Install? DotNet32,
        bool PluginOn,
        string Config,
        bool CanUndoConfig,
        IReadOnlyList<SpeakerDevice> Speakers,
        IReadOnlyDictionary<string, IReadOnlyList<DofEffect>> Effects
    );

    const string PluginName = "VPX's DOF plugin",
        DotNetName = "DirectOutput 32-bit (Future Pinball)";

    IReadOnlyList<string> Folders(LobbyDof.Install? plugin) =>
        DofSetup.ConfigFolders(plugin, LobbyDof.FindDotNet(), LobbyDof.FindDotNet32());

    Found Look()
    {
        var plugin = DofSetup.VpxPlugin(Settings);
        var dotNet32 = LobbyDof.FindDotNet32();
        var folders = Folders(plugin);
        var effects = new Dictionary<string, IReadOnlyList<DofEffect>>();
        foreach (var (name, dof) in new[] { (PluginName, plugin), (DotNetName, dotNet32) })
        {
            if (dof != null)
            {
                effects[name] = DofTest.Effects(
                    LobbyDof.ConfigLine(DofSetup.ConfigFiles(dof), LobbyDof.BasicRom)
                );
            }
        }

        return new(
            DofBoards.Suggest(DofBoards.ConnectedDevices()),
            plugin,
            LobbyDof.FindDotNet(),
            dotNet32,
            DofSetup.PluginOnEverywhere(Settings),
            DescribeConfig(folders),
            DofConfigZip.CanUndo(folders),
            SpeakerTest.Devices(),
            effects
        );
    }

    /// <summary>
    /// Looks at the PC again. Done each time the section is shown, so nothing here is remembered. The task ends once
    /// the page shows what was found.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    internal async Task Refresh()
    {
        var refresh = ++_refresh;
        var listing = _listing;
        try
        {
            var found = await Task.Run(Look);
            if (refresh == _refresh)
            {
                Show(found, listing == _listing);
            }
        }
        catch (Exception e)
        {
            VpxStatus = "Couldn't check this PC: " + e.Message;
        }
    }

    void Show(Found found, bool speakersCurrent)
    {
        ShowBoard(found.Suggested);
        VpxStatus =
            found.Plugin == null ? "This VPX has no DOF plugin, or VPX isn't set up yet."
            : found.PluginOn ? "VPX's DOF plugin is on."
            : "VPX's DOF plugin is off for at least one play mode.";
        CanEnablePlugin = found.Plugin != null && !found.PluginOn;
        CanUndoPlugin = Settings.DofPluginBefore != null;
        DirectOutputStatus =
            found.DotNet == null
                ? "Not installed. VPX doesn't need it. Future Pinball and Pinball FX / M do."
                : $"Installed: {found.DotNet.Folder}"
                    + (
                        found.DotNet32 == null
                            ? "\nThe 32-bit version is missing. Future Pinball needs it."
                            : ""
                    );
        ConfigStatus = found.Config;
        if (speakersCurrent)
        {
            ShowSpeakers(found.Speakers);
        }

        ReadSound();
        RefreshBoost();
        CanUndoConfig = found.CanUndoConfig;

        // A running test keeps its target and message.
        if (Testing)
        {
            return;
        }

        _effects = found.Effects;
        var picked = Target?.Name;
        Targets.Clear();
        if (found.Plugin != null)
        {
            Targets.Add(new(PluginName, found.Plugin));
        }

        if (found.DotNet32 != null)
        {
            Targets.Add(new(DotNetName, found.DotNet32));
        }

        Target = Targets.FirstOrDefault(t => t.Name == picked) ?? Targets.FirstOrDefault();
        ShowEffects();
    }

    IReadOnlyDictionary<string, IReadOnlyList<DofEffect>> _effects =
        new Dictionary<string, IReadOnlyList<DofEffect>>();

    /// <summary>Current firmware gives every PinOne the same USB ID, so USB can't say which one it is.</summary>
    static string SuggestedName(DofBoard board) =>
        board.Id.StartsWith("pinone", StringComparison.Ordinal) ? "PinOne" : board.Name;

    void ShowBoard(DofBoard? suggested)
    {
        var board = Board;
        BoardNote =
            suggested == null ? "No board recognised on USB. Pick yours from the list."
            : board == null
                ? $"USB suggests a {SuggestedName(suggested)} or one like it. Pick yours: USB can't tell every board apart."
            : $"A board that looks like a {SuggestedName(suggested)} is plugged in.";
        ShowKits = board?.Id.StartsWith("pinone", StringComparison.Ordinal) == true;
        BoardAdvice = board == null ? "" : string.Join("\n\n", board.Advice);
        HasSettingsTool = board?.ToolRepo != null;
        HasDownloadedTool = board != null && DofBoardTool.Installed(board) != null;
    }

    string DescribeConfig(IReadOnlyList<string> folders)
    {
        var lines = new List<string>();
        foreach (var folder in folders)
        {
            var numbers = DofSetup.InstalledNumbers(folder);
            lines.Add(
                numbers.Count == 0
                    ? $"{folder}: no config yet."
                    : $"{folder}: config from {Directory.EnumerateFiles(folder, "directoutputconfig*.ini").Max(File.GetLastWriteTime):d}."
            );
            if (DofSetup.WrongBoard(Board, numbers) is { } wrong)
            {
                lines.Add(wrong);
            }

            if (Board?.Id == "pinone-ultra" && DofSetup.PinOneSerialPort(folder) is { } port)
            {
                lines.Add(
                    $"Cabinet.xml there names {port} for the PinOne. Change it to HID: opening that port can put the board into firmware update mode."
                );
            }
        }

        return folders.Count == 0
            ? "There's nowhere to put a config until VPX or DirectOutput is set up."
            : string.Join("\n", lines);
    }

    [RelayCommand]
    async Task DownloadTool()
    {
        if (Board is not { ToolRepo: not null } board)
        {
            return;
        }

        try
        {
            ToolStatus = "Downloading…";
            var progress = new Progress<double>(p => ToolStatus = $"Downloading… {p:P0}");
            var exe = await DofBoardTool.DownloadAsync(board, progress, CancellationToken.None);
            ToolStatus = $"Latest version: {Path.GetFileName(Path.GetDirectoryName(exe))}";
            HasDownloadedTool = true;
        }
        catch (Exception e)
        {
            ToolStatus = "Couldn't download it: " + e.Message;
        }
    }

    [RelayCommand]
    void OpenTool()
    {
        if (Board is { } board && DofBoardTool.Installed(board) is { } exe)
        {
            Ui.OpenExternal(exe);
        }
    }

    [RelayCommand]
    void OpenSettingsTool()
    {
        if (Board?.SettingsUrl is { } url)
        {
            Ui.OpenExternal(url);
        }
    }

    [RelayCommand]
    Task EnablePlugin() => ChangePlugin(s => DofSetup.EnablePlugin(s, s.Save));

    [RelayCommand]
    Task UndoPlugin() => ChangePlugin(DofSetup.UndoPlugin);

    async Task ChangePlugin(Action<AppSettings> change)
    {
        string? problem = null;
        try
        {
            change(Settings);
            Settings.Save();
        }
        catch (Exception e)
        {
            problem = e.Message;
        }

        await Refresh();
        VpxStatus = problem ?? VpxStatus;
    }

    /// <summary>
    /// Opens the Config Tool in the player's browser, then waits for the zip from its Generate Config button to
    /// land in the downloads folder.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)] // pressed again, it reopens the site
    async Task OpenConfigTool()
    {
        Ui.OpenExternal(ConfigToolUrl);
        _zipWait?.Cancel();
        var wait = _zipWait = new CancellationTokenSource();
        var downloads = App.Downloads.Assisted.DownloadsDir;
        WaitingForZip = true;
        try
        {
            var zip = await DofConfigZip.WaitForDownloadAsync(
                downloads,
                DateTime.UtcNow,
                wait.Token
            );
            var wrong = DofSetup.WrongBoard(Board, DofConfigZip.Numbers(zip) ?? []);
            if (
                await Ui.ConfirmAsync(
                    "Install DOF config",
                    $"Install {Path.GetFileName(zip)}? The config it replaces is backed up."
                        + (wrong == null ? "" : "\n\n" + wrong),
                    "Install"
                )
            )
            {
                await Install(zip);
            }
        }
        catch (OperationCanceledException)
        {
            // stopped, or a zip was picked by hand
        }
        catch (Exception e)
        {
            ConfigStatus = "Couldn't pick up the config: " + e.Message;
        }
        finally
        {
            if (_zipWait == wait)
            {
                WaitingForZip = false;
            }
        }
    }

    [RelayCommand]
    void StopWaiting() => _zipWait?.Cancel();

    [RelayCommand]
    async Task ChooseZip()
    {
        _zipWait?.Cancel(); // first, so a download landing while the picker is open isn't installed too
        if (
            await Ui.PickFileAsync("Pick the zip or .ini from the DOF Config Tool", "*.zip;*.ini")
            is not { } file
        )
        {
            return;
        }

        if (!file.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
        {
            await Install(file);
            return;
        }

        try
        {
            var zip = DofConfigZip.ZipOf(file);
            try
            {
                await Install(zip);
            }
            finally
            {
                File.Delete(zip);
            }
        }
        catch (Exception e)
        {
            ConfigStatus = "Couldn't install the config: " + e.Message;
        }
    }

    Task Install(string zip) =>
        ChangeConfig(
            folders => DofConfigZip.Install(zip, folders),
            "Couldn't install the config: "
        );

    [RelayCommand]
    Task UndoConfig() => ChangeConfig(DofConfigZip.Undo, "Couldn't put the old config back: ");

    async Task ChangeConfig(Action<IReadOnlyList<string>> change, string failed)
    {
        await EndTestAsync();
        string? problem = null;
        try
        {
            var folders = Folders(DofSetup.VpxPlugin(Settings));
            if (folders.Count > 0)
            {
                await Task.Run(() => change(folders));
            }
        }
        catch (Exception e)
        {
            problem = failed + e.Message;
        }

        await Refresh();
        ConfigStatus = problem ?? ConfigStatus;
    }

    void ShowEffects()
    {
        Effects.Clear();
        if (Target is not { } target)
        {
            TestStatus = "There's no DOF to test yet.";
            return;
        }

        foreach (var effect in _effects.GetValueOrDefault(target.Name) ?? [])
        {
            Effects.Add(effect);
        }
        TestStatus =
            Effects.Count == 0
                ? "No test effects. Install a config first: its dof_test table has them."
                : "";
    }

    [RelayCommand]
    Task TestEffect(DofEffect effect) => StartTests([effect]);

    [RelayCommand]
    Task TestAll() => StartTests([.. Effects]);

    [RelayCommand]
    void StopTest() => _test?.Cancel();

    Task StartTests(IReadOnlyList<DofEffect> effects)
    {
        if (!CanTest || Target is not { } target || effects.Count == 0)
        {
            return Task.CompletedTask;
        }

        return _testRun = RunTests(target, effects);
    }

    async Task RunTests(DofTarget target, IReadOnlyList<DofEffect> effects)
    {
        var exe = DofTest.BridgeExe(
            target.Dof.Is64,
            LobbyRunner.FindExported() is { } lobby ? Path.GetDirectoryName(lobby) : null,
            LobbyRunner.FindLobbyDir()
        );
        if (exe == null)
        {
            TestStatus =
                "The test needs the Pinball Lobby, which isn't here or hasn't been built. Start the lobby once, then try again.";
            return;
        }

        var test = _test = new CancellationTokenSource();
        Testing = true;
        PowerWarning = "";
        try
        {
            foreach (var effect in effects)
            {
                test.Token.ThrowIfCancellationRequested();
                if (!SafetyConfirmed)
                {
                    return;
                }

                if (DofSetup.BoardInUseBy() is { } user)
                {
                    TestStatus = $"Close {user} first: it may be using the board.";
                    return;
                }

                TestStatus = $"{effect.Name}…";
                var result = await DofTest.RunAsync(
                    DofTest.StartInfo(exe, target.Dof),
                    effect,
                    test.Token
                );
                if (result.Problem != null)
                {
                    TestStatus = "DOF didn't run: " + result.Problem;
                    return;
                }

                TestStatus = $"Sent {effect.Name}. " + Verdict(target, result);
            }
        }
        catch (OperationCanceledException)
        {
            TestStatus = "Stopped.";
        }
        catch (InvalidOperationException e) when (e.Message.EndsWith(DofTest.OutputMayBeOn))
        {
            TestStatus = "";
            PowerWarning = e.Message;
        }
        catch (Exception e)
        {
            TestStatus = e.Message;
        }
        finally
        {
            Testing = false;
        }
    }

    static string Verdict(DofTarget target, DofTestResult result) =>
        !target.Dof.IsLibDof ? "If nothing moved, check DirectOutput's log for the board."
        : result.BoardFound
            ? "DOF found a board. If nothing moved, check that output's wiring and assignment."
        : "DOF didn't report finding a board. Check it's plugged in and powered.";
}
