using CommunityToolkit.Mvvm.ComponentModel;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// My Tables → SIZE: large cards (the original), wide (the picture beside the details), medium, small, or text only (no pictures), remembered in settings.
public sealed partial class LibraryViewModel
{
    public string[] CardSizes { get; } = ["Large", "Wide", "Medium", "Small", "Text"];

    [
        ObservableProperty,
        NotifyPropertyChangedFor(
            nameof(CardWidth),
            nameof(CardArtHeight),
            nameof(ShowCardArt),
            nameof(ShowCardDetails),
            nameof(ShowCardAddons),
            nameof(IsWideCards),
            nameof(IsLargeCards),
            nameof(BadgesOnArt),
            nameof(BadgesInText),
            nameof(PlayLabel)
        )
    ]
    public partial string CardSize { get; set; } = "Large";

    partial void OnCardSizeChanged(string value)
    {
        if (!CardSizes.Contains(value))
        {
            CardSize = "Large";
            return;
        }
        if (Settings.CardSize == value)
            return;
        Settings.CardSize = value;
        Settings.Save();
    }

    public string[] CardArts { get; } = ["Game", "Playfield"];

    [ObservableProperty]
    public partial string CardArt { get; set; } = "Game";

    partial void OnCardArtChanged(string value)
    {
        if (!CardArts.Contains(value))
        {
            CardArt = "Game";
            return;
        }
        foreach (var item in _allInstalled)
        {
            item.PictureChanged();
        }
        if (Settings.CardArt == value)
            return;
        Settings.CardArt = value;
        Settings.Save();
    }

    internal override void LoadSettings(AppSettings s)
    {
        CardSize = s.CardSize;
        CardArt = s.CardArt;
        ShowPanel = s.ShowTablePanel;
        ShowTableUpdateNotices = s.ShowTableUpdateNotices;
        // Put back when the Collection filter's lines are next filled (at startup they aren't yet).
        _rememberedCollection = (s.LibraryCollectionKind, s.LibraryCollection);
        // No refilter here: the tables haven't been read yet, and the list is filtered when they are.
        _refillingChoices = true;
        // Earlier versions had one choice for Favourites, the status and the two play orders.
        var saved = s.LibraryFilter == "Updates" ? UpdatesFilter : s.LibraryFilter;
        InstalledFavourites = s.LibraryFavourites || saved == "Favourites";
        InstalledStatus = InstalledStatuses.Contains(saved) ? saved : AnyStatus;
        var sort = saved is "Most played" or "Recently played" ? saved : s.LibrarySort;
        InstalledSort = InstalledSorts.Contains(sort) ? sort : InstalledSorts[0];
        _refillingChoices = false;
    }

    /// <summary>Large cards have buttons for the ⋯ menu's most used items.</summary>
    public bool IsLargeCards => CardSize == "Large";

    /// <summary>Landscape cards: the picture on the left, the details beside it.</summary>
    public bool IsWideCards => CardSize == "Wide";

    /// <summary>Card width in px. Text-only cards keep the large width: without the picture, the name is what you read.</summary>
    public double CardWidth =>
        CardSize switch
        {
            "Wide" => 430,
            "Medium" => 220,
            "Small" => 184,
            _ => 264,
        };
    public double CardArtHeight =>
        CardSize switch
        {
            "Wide" => 170,
            "Medium" => 250,
            "Small" => 200,
            _ => 300,
        };
    public bool ShowCardArt => CardSize != "Text";

    /// <summary>Large cards keep their badges on the picture; the others show them under the title.</summary>
    public bool BadgesOnArt => CardSize == "Large";
    public bool BadgesInText => CardSize != "Large";

    /// <summary>Small and wide cards leave out the longer lines (disk use, add-on versions, why a ROM can't be downloaded); the badges still say what's installed.</summary>
    public bool ShowCardDetails => CardSize is not ("Small" or "Wide");

    /// <summary>The add-on lines; wide cards show only the ones with an update.</summary>
    public bool ShowCardAddons => CardSize != "Small";

    /// <summary>Small cards are too narrow for the full label beside the ⋯ button.</summary>
    public string PlayLabel =>
        CardSize == "Small"
            ? "▶  PLAY"
            : App.Play?.Mode switch
            {
                // Narrower cards don't fit the longer two beside the ⋯ button.
                PlayMode.Desktop => CardSize == "Medium" ? "▶  DESKTOP" : "▶  PLAY ON DESKTOP",
                PlayMode.Cabinet => CardSize == "Medium" ? "▶  CABINET" : "▶  PLAY ON CABINET",
                _ => "▶  PLAY IN VR",
            };

    internal void PlayModeChanged() => OnPropertyChanged(nameof(PlayLabel));
}
