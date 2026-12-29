using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>One channel's tickbox.</summary>
public sealed partial class ChannelTick : ObservableObject
{
    readonly Action _changed;

    public ChannelTick(SoundChannel channel, bool ticked, Action changed)
    {
        Channel = channel;
        IsTicked = ticked;
        _changed = changed; // after the first value, which isn't a change
    }

    public SoundChannel Channel { get; }

    [ObservableProperty]
    public partial bool IsTicked { get; set; }

    partial void OnIsTickedChanged(bool value) => _changed?.Invoke();
}

// Setup → Cabinet feedback: louder exciters and bass shaker through Equalizer APO.
public sealed partial class DofViewModel
{
    public int MaxBoost => ExciterBoost.Max;

    [ObservableProperty]
    public partial double ExciterGain { get; set; }

    [ObservableProperty]
    public partial double FrontGain { get; set; }

    [ObservableProperty]
    public partial double ShakerGain { get; set; }

    [ObservableProperty]
    public partial bool HasEqualizer { get; set; }

    [ObservableProperty]
    public partial string BoostStatus { get; set; } = "";

    bool _boostRead;

    public bool BoostSound
    {
        get => Settings.DofBoostSound;
        set
        {
            SaveSetting(s => s.DofBoostSound = value);
            OnPropertyChanged();
        }
    }

    /// <summary>The sliders are being set by the app, so nothing is saved or played.</summary>
    bool _settingBoost;

    CancellationTokenSource? _boostChange;

    partial void OnExciterGainChanged(double value) => BoostChanged(SsfTone.ExciterTick);

    partial void OnFrontGainChanged(double value) => BoostChanged(SsfTone.BackboxTick);

    partial void OnShakerGainChanged(double value) => BoostChanged(SsfTone.ShakerTick(Picked));

    IReadOnlyList<SoundChannel> Picked => SsfTone.ShakerChannels(Settings.DofShakerChannels);

    IReadOnlyList<ChannelTick>? _shakerChannels;

    /// <summary>A tickbox for each channel: the ones the shaker follows.</summary>
    public IReadOnlyList<ChannelTick> ShakerChannelTicks =>
        _shakerChannels ??= [
            .. SsfTone.AllChannels.Select(c => new ChannelTick(
                c,
                Picked.Contains(c),
                SaveChannels
            )),
        ];

    void SaveChannels()
    {
        SaveSetting(s =>
            s.DofShakerChannels = string.Join(
                " ",
                ShakerChannelTicks.Where(t => t.IsTicked).Select(t => t.Channel.ApoName)
            )
        );
        // A boost in place moves with the ticks.
        if (HasEqualizer && ShakerGain > 0)
        {
            BoostChanged(SsfTone.ShakerTick(Picked));
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    Task FindShaker()
    {
        if (Picked.Count == 0)
        {
            SpeakerStatus = "Tick a channel first.";
            return Task.CompletedTask;
        }

        return TestSpeaker(SsfTone.ShakerFind(Picked));
    }

    /// <summary>
    /// Once a slider comes to rest, saves the boost and, with <see cref="BoostSound"/>, plays a tick on what it
    /// changed.
    /// </summary>
    async void BoostChanged(SsfTest tick)
    {
        if (_settingBoost)
        {
            return;
        }

        _boostChange?.Cancel();
        var change = _boostChange = new CancellationTokenSource();
        try
        {
            await Task.Delay(400, change.Token);
            if (!SaveBoost() || !BoostSound)
            {
                return;
            }

            // Equalizer APO reads the file again by itself; give it a moment.
            await Task.Delay(300, change.Token);
            if (Speaker is { } device)
            {
                await Task.Run(() => SpeakerTest.PlayAsync(device, tick, change.Token));
            }
        }
        catch (OperationCanceledException)
        {
            // the slider moved again
        }
        catch (Exception e)
        {
            BoostStatus = "Couldn't play the tick: " + e.Message;
        }
    }

    /// <summary>Looks for Equalizer APO, and shows the boost in place the first time it's found.</summary>
    void RefreshBoost()
    {
        try
        {
            var folder = ExciterBoost.ConfigFolder();
            HasEqualizer = folder != null;
            NoteEqualizerDevice(); // APO may have been put on the output since the last look
            if (folder == null || _boostRead)
            {
                return;
            }

            _boostRead = true;
            SetSliders(ExciterBoost.Read(folder));
            NoteBoostDevice();
        }
        catch (Exception e)
        {
            BoostStatus = "Couldn't read Equalizer APO's settings: " + e.Message;
        }
    }

    /// <summary>Says so when the saved boost is on another output than the one picked.</summary>
    void NoteBoostDevice()
    {
        NoteEqualizerDevice();
        try
        {
            if (
                Speaker is { } device
                && ExciterBoost.ConfigFolder() is { } folder
                && ExciterBoost.SavedDevice(folder) is { } saved
            )
            {
                BoostStatus =
                    saved == ExciterBoost.DevicePattern(device.Name)
                        ? ""
                        : $"The boost is saved for {saved}. Move a slider to put it on this output instead.";
            }
        }
        catch (Exception e)
        {
            BoostStatus = "Couldn't read Equalizer APO's settings: " + e.Message;
        }
    }

    /// <summary>Set when APO isn't on the output picked under Test, so the boost does nothing there.</summary>
    [ObservableProperty]
    public partial string EqualizerWarning { get; set; } = "";

    void NoteEqualizerDevice()
    {
        try
        {
            EqualizerWarning =
                Speaker is { } device
                && ExciterBoost.ConfigFolder() != null
                && !ExciterBoost.IsInstalledOn(device.Id)
                    ? $"Equalizer APO isn't installed on {device.Name}, so the boost does nothing there. Open Device Selector, tick that output, restart the PC, then press CHECK AGAIN."
                    : "";
        }
        catch (Exception e)
        {
            EqualizerWarning = "Couldn't check where Equalizer APO is installed: " + e.Message;
        }
    }

    [RelayCommand]
    void OpenDeviceSelector()
    {
        if (ExciterBoost.DeviceSelector() is { } exe)
        {
            Ui.OpenExternal(exe);
        }
        else
        {
            BoostStatus =
                "Couldn't find Equalizer APO's Device Selector. Run it from the Start menu.";
        }
    }

    /// <summary>
    /// Picks the output just saved for the exciters under Test, and moves a saved boost there. The boost is on one
    /// output, so it stays where it is when it also boosts the backbox speakers or the bass shaker.
    /// </summary>
    void BoostFollows(string deviceName)
    {
        var folder = HasEqualizer ? ExciterBoost.ConfigFolder() : null;
        var saved = folder == null ? null : ExciterBoost.SavedDevice(folder);
        if (SpeakerDevices.FirstOrDefault(d => d.Name == deviceName) is not { } device)
        {
            if (saved != null)
            {
                BoostStatus =
                    $"The boost is still on {saved}. Pick a named sound device and save to move it.";
            }

            return;
        }

        if (Speaker is { } before && before.Id != device.Id)
        {
            SaveSetting(s => s.DofSpeakerBeforeSound ??= before.Id);
        }

        Speaker = device;
        if (saved == null || saved == ExciterBoost.DevicePattern(device.Name))
        {
            return;
        }

        if (FrontGain > 0 || ShakerGain > 0)
        {
            BoostStatus =
                $"The boost stays on {saved}, because it also boosts the backbox speakers or the bass shaker. Moving a slider puts all of it on {device.Name}.";
            return;
        }

        SaveSetting(s => s.DofBoostDeviceBeforeSound ??= saved);
        SaveBoost();
    }

    /// <summary>Puts the Test pick and the boost back where they were before <see cref="BoostFollows"/>.</summary>
    void UndoBoostFollows()
    {
        if (
            SpeakerDevices.FirstOrDefault(d => d.Id == Settings.DofSpeakerBeforeSound) is
            { } speaker
        )
        {
            Speaker = speaker;
        }

        if (
            Settings.DofBoostDeviceBeforeSound is { } device
            && !ChangeBoost(
                folder =>
                {
                    if (ExciterBoost.Read(folder) is var boost && boost != Boost.None)
                    {
                        ExciterBoost.Apply(folder, device, boost, Settings.DofShakerChannels);
                    }
                },
                _ => ""
            )
        )
        {
            return; // kept, to try again
        }

        NoteBoostDevice();
        SaveSetting(s =>
        {
            s.DofSpeakerBeforeSound = null;
            s.DofBoostDeviceBeforeSound = null;
        });
    }

    void SetSliders(Boost boost)
    {
        _settingBoost = true;
        ExciterGain = boost.Exciters;
        FrontGain = boost.Front;
        ShakerGain = boost.Shaker;
        _settingBoost = false;
    }

    [RelayCommand]
    void GetEqualizer() => Ui.OpenExternal(ExciterBoost.DownloadUrl);

    bool SaveBoost()
    {
        if (Speaker is not { } device)
        {
            BoostStatus = "Pick the amplifier's output under Test first.";
            return false;
        }

        var boost = new Boost(
            (int)Math.Round(ExciterGain),
            (int)Math.Round(FrontGain),
            (int)Math.Round(ShakerGain)
        );
        return ChangeBoost(
            folder => ExciterBoost.Apply(folder, device.Name, boost, Settings.DofShakerChannels),
            folder =>
                boost == Boost.None ? "✓ No boost."
                : ExciterBoost.OtherPreamps(folder) is { Count: > 0 } others
                    ? $"✓ Saved. Equalizer APO's config.txt also has {string.Join(", ", others)}, which changes every output it's on."
                : EqualizerWarning != "" ? "✓ Saved."
                : "✓ Saved. It should take effect at once."
        );
    }

    [RelayCommand]
    void RemoveBoost() =>
        ChangeBoost(
            folder =>
            {
                ExciterBoost.Remove(folder);
                _boostChange?.Cancel();
                SetSliders(Boost.None);
            },
            _ => "✓ Boost removed."
        );

    bool ChangeBoost(Action<string> change, Func<string, string> done)
    {
        try
        {
            if (ExciterBoost.ConfigFolder() is not { } folder)
            {
                BoostStatus = "Equalizer APO isn't installed.";
                return false;
            }

            change(folder);
            BoostStatus = done(folder);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            BoostStatus =
                "Windows wouldn't let the app write Equalizer APO's config folder. Give your account write access to it, then try again.";
        }
        catch (Exception e)
        {
            BoostStatus = "Couldn't save the boost: " + e.Message;
        }

        return false;
    }
}
