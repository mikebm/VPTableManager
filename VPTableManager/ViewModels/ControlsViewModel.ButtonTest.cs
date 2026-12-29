using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>One press: what was pressed and what VPX does with it.</summary>
public sealed record ButtonPress(string What, string Does);

// Setup → VPX controls: which button or key was just pressed.
public sealed partial class ControlsViewModel
{
    const int PressesKept = 8;

    /// <summary>The presses seen, newest first.</summary>
    public ObservableCollection<ButtonPress> Presses { get; } = [];

    [ObservableProperty]
    public partial bool HoldNavigationForTest { get; set; }

    /// <summary>The VPX controls section is on screen.</summary>
    public bool ButtonTestShown { get; set; }

    /// <summary>Buttons only show in the test, and don't move around the manager.</summary>
    public bool ButtonsAreForTest => ButtonTestShown && HoldNavigationForTest && !App.Couch.IsOpen;

    /// <summary>Lists a press, as VPX writes it (<c>Key;225</c> or <c>SDLJoy_…_1;4</c>).</summary>
    public void ShowPress(string input, string? controller = null)
    {
        if (!ButtonTestShown)
        {
            return;
        }

        var what = VpxKeyMap.InputName(input, _ => controller);
        string does;
        try
        {
            does = WhatVpxDoes(input);
        }
        catch (Exception e)
        {
            does = "couldn't read VPX's controls: " + e.Message;
        }

        Presses.Insert(0, new(what, does));
        // The way out for someone with no mouse: Exit gives the buttons back.
        if (HoldNavigationForTest && IsExit(input))
        {
            HoldNavigationForTest = false;
        }

        while (Presses.Count > PressesKept)
        {
            Presses.RemoveAt(Presses.Count - 1);
        }
    }

    string WhatVpxDoes(string input)
    {
        var modes = new[]
        {
            ("Desktop", PlayMode.Desktop),
            ("VR", PlayMode.Vr),
            ("Cabinet", PlayMode.Cabinet),
        }
            .Select(m =>
            {
                var ini = VpxIniLayers.Effective(Settings, m.Item2);
                var actions = VpxKeyMap
                    .Controls.Where(c =>
                        VpxKeyMap
                            .EffectiveInputs(VpxKeyMap.Value(ini, c.Mapping), c.DefaultKey)
                            .Contains(input, StringComparer.OrdinalIgnoreCase)
                    )
                    .Select(c => c.Label)
                    .ToList();
                return (
                    Mode: m.Item1,
                    Does: actions.Count == 0 ? "not mapped" : string.Join(" + ", actions)
                );
            })
            .ToList();
        return modes.Select(m => m.Does).Distinct().Count() == 1
            ? modes[0].Does
            : string.Join(", ", modes.Select(m => $"{m.Mode}: {m.Does}"));
    }

    bool IsExit(string input)
    {
        try
        {
            var ini = VpxIniLayers.Effective(Settings, Settings.CurrentPlayMode);
            return VpxKeyMap
                .Controls.Where(c => c.Mapping == "ExitGame")
                .Any(c =>
                    VpxKeyMap
                        .EffectiveInputs(VpxKeyMap.Value(ini, c.Mapping), c.DefaultKey)
                        .Contains(input, StringComparer.OrdinalIgnoreCase)
                );
        }
        catch (Exception)
        {
            return false; // the list already says the controls couldn't be read
        }
    }

    [RelayCommand]
    void ClearPresses() => Presses.Clear();
}
