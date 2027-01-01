using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// My Tables → VIEW → PANEL: a panel beside the cards with the picked table's scores and details.
public sealed partial class LibraryViewModel
{
    [ObservableProperty]
    public partial bool ShowPanel { get; set; }

    partial void OnShowPanelChanged(bool value)
    {
        if (!value)
        {
            PanelItem = null;
        }
        if (Settings.ShowTablePanel != value)
        {
            SaveSetting(s => s.ShowTablePanel = value);
        }
    }

    [RelayCommand]
    void ClosePanel() => ShowPanel = false;

    /// <summary>The table the panel shows; null until a card is picked.</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(
            nameof(IsPanelEmpty),
            nameof(IsLocalShown),
            nameof(IsWorldShown),
            nameof(IsDetailsShown)
        )
    ]
    public partial InstalledItem? PanelItem { get; set; }

    public bool IsPanelEmpty => PanelItem == null;

    /// <summary>A card was clicked, or the cabinet's buttons are on it.</summary>
    internal void ShowInPanel(InstalledItem item)
    {
        if (ShowPanel)
        {
            PanelItem = item;
        }
    }

    partial void OnPanelItemChanged(InstalledItem? oldValue, InstalledItem? newValue)
    {
        if (oldValue != null)
        {
            oldValue.IsInPanel = false;
            oldValue.PropertyChanged -= PanelItemChanged;
        }

        PanelScores = null;
        PanelBest = null;
        PanelDetails = [];
        if (newValue != null)
        {
            newValue.IsInPanel = true;
            newValue.PropertyChanged += PanelItemChanged;
            ShowPanelDetails();
        }

        _ = ReadPanelScoresAsync();
    }

    /// <summary>The picked table was removed: the panel lets go of it. One that a filter hides stays.</summary>
    void DropRemovedFromPanel()
    {
        if (PanelItem is { } item && !_allInstalled.Contains(item))
        {
            PanelItem = null;
        }
    }

    // ---- Tabs ----

    const string LocalPanelTab = "local";
    const string WorldPanelTab = "world";
    const string DetailsPanelTab = "details";

    /// <summary>The tab that was picked, kept from table to table.</summary>
    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(IsLocalShown), nameof(IsWorldShown), nameof(IsDetailsShown))
    ]
    public partial string PanelTab { get; set; } = LocalPanelTab;

    /// <summary>Only VPX tables have scores to show; the others have their details.</summary>
    string ShownPanelTab => PanelItem is { IsVpx: false } ? DetailsPanelTab : PanelTab;

    public bool IsLocalShown => ShownPanelTab == LocalPanelTab;
    public bool IsWorldShown => ShownPanelTab == WorldPanelTab;
    public bool IsDetailsShown => ShownPanelTab == DetailsPanelTab;

    [RelayCommand]
    void PickPanelTab(string tab)
    {
        PanelTab = tab;
        _ = LookUpPanelWorldAsync();
    }

    // ---- Scores ----

    /// <summary>The picked table's boards; null while they're being read.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoLocalScores))]
    public partial ScoresViewModel? PanelScores { get; set; }

    /// <summary>The best score of whoever is playing, whether or not it made the machine's list.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoLocalScores))]
    public partial PanelBestScore? PanelBest { get; set; }

    public bool HasNoLocalScores => PanelScores is { Local: null } && PanelBest == null;

    int _panelReads;

    /// <summary>The boards <see cref="LookUpPanelWorldAsync"/> has asked for, so each is asked once.</summary>
    ScoresViewModel? _worldAskedFor;

    /// <summary>These tables' scores were read again: after a game, or when another player was picked.</summary>
    void RefreshPanelScores(IReadOnlyList<InstalledItem> items)
    {
        if (PanelItem is { } item && items.Contains(item))
        {
            _ = ReadPanelScoresAsync();
        }
    }

    async Task ReadPanelScoresAsync()
    {
        var read = ++_panelReads;
        if (PanelItem is not { IsVpx: true } item)
        {
            return;
        }

        // The cabinet's buttons go from card to card: only the one they stop on is read.
        await Task.Delay(150);
        if (read != _panelReads)
        {
            return;
        }

        var (settings, table) = (Settings, item.Table);
        var (best, pages) = await Task.Run(() =>
            (Leaderboards.Best(settings, table), Leaderboards.Read(settings, table))
        );
        if (read != _panelReads)
        {
            return;
        }

        PanelBest = best is var (name, score) ? new(name, score) : null;
        PanelScores = ScoresViewModel.From(item.Title, pages, world: true);
        await LookUpPanelWorldAsync();
    }

    /// <summary>Asks pinemhi.com for the picked table's world scores, only while their tab is showing.</summary>
    async Task LookUpPanelWorldAsync()
    {
        if (
            !IsWorldShown
            || PanelItem is not { } item
            || PanelScores is not { } scores
            || scores == _worldAskedFor
        )
        {
            return;
        }

        _worldAskedFor = scores;
        var (settings, table) = (Settings, item.Table);
        scores.SetWorld(await Task.Run(() => WorldScores.LookupAsync(settings, table)));
    }

    // ---- Details ----

    [ObservableProperty]
    public partial IReadOnlyList<TableDetail> PanelDetails { get; set; } = [];

    /// <summary>The version, authors and features under the table's name.</summary>
    [ObservableProperty]
    public partial TableSummary? PanelSummary { get; set; }

    bool _detailsQueued;

    /// <summary>A rescan or the catalog changes many things at once: the details are made again once for all of them.</summary>
    void PanelItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_detailsQueued)
        {
            return;
        }

        _detailsQueued = true;
        Dispatcher.UIThread.Post(
            () =>
            {
                _detailsQueued = false;
                ShowPanelDetails();
            },
            DispatcherPriority.Background
        );
    }

    void ShowPanelDetails()
    {
        if (PanelItem is not { } item)
        {
            return;
        }

        var game = App.Catalog.CatalogGame(item.Table.Manifest.GameId);
        var summary = TableSummary.Of(item, game);
        if (
            PanelSummary is not { } shown
            || (shown.Version, shown.Authors) != (summary.Version, summary.Authors)
            || !shown.Features.SequenceEqual(summary.Features)
        )
        {
            PanelSummary = summary;
        }

        var details = TableDetail.Of(item, game);
        if (!details.SequenceEqual(PanelDetails))
        {
            PanelDetails = details;
        }
    }
}

/// <param name="Name">"YOUR BEST", or "ANNA'S BEST" for another profile.</param>
public sealed record PanelBestScore(string Name, string Score);
