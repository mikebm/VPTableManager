using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VPTableManager.ViewModels;

// Setup's section rail: which section shows, remembered in settings so Setup opens where you left it.
public sealed partial class MainViewModel
{
    /// <summary>The rail's sections, in order (the keys the view's buttons and pages use).</summary>
    public static readonly string[] SetupSections =
    [
        "profiles",
        "vpx",
        "controls",
        "graphics",
        "headset",
        "fit",
        "lobby",
        "cabinet",
        "dof",
        "downloads",
        "updates",
        "maintenance",
        "games",
        "fp-controls",
        "uevr",
        "leaderboards",
        "hometeam",
    ];

    [ObservableProperty]
    public partial string SetupSection { get; set; } = DefaultSection;

    /// <summary>A new install opens on installing VPX, the step everything else needs.</summary>
    const string DefaultSection = "vpx";

    partial void OnSetupSectionChanged(string value)
    {
        // An unknown key (an older or hand-edited settings file) would leave Setup blank: show VPX instead.
        if (!SetupSections.Contains(value))
        {
            SetupSection = DefaultSection;
            return;
        }
        if (value == "dof")
        {
            _ = Dof.Refresh();
        }
        else
        {
            _ = Dof.EndTestAsync(); // its Stop button is out of sight
        }

        if (value == "hometeam")
        {
            _ = HomeTeam.RefreshAsync();
        }

        if (value == "profiles")
        {
            Profiles.Shown();
        }

        if (value == "downloads")
        {
            Downloads.RefreshDownloadsFolderText();
        }

        if (Settings.SetupSection == value)
        {
            return;
        }
        Settings.SetupSection = value;
        Settings.Save();
    }

    /// <summary>The top tab showing: 0 My Tables, 1 Get Tables, 2 Setup.</summary>
    [ObservableProperty]
    public partial int MainTab { get; set; }

    partial void OnMainTabChanged(int value)
    {
        if (value != 2)
        {
            _ = Dof.EndTestAsync();
        }
        else if (SetupSection == "dof")
        {
            _ = Dof.Refresh();
        }
        else if (SetupSection == "profiles")
        {
            Profiles.Shown();
        }
        else if (SetupSection == "downloads")
        {
            Downloads.RefreshDownloadsFolderText();
        }
    }

    static readonly int[] ScreenTurns = [0, 90, 270];

    public IReadOnlyList<string> ScreenTurnChoices { get; } =
    ["Not turned", "90° clockwise", "90° counterclockwise"];

    /// <summary>How the table manager is turned: a place in <see cref="ScreenTurnChoices"/>.</summary>
    [ObservableProperty]
    public partial int ScreenTurnIndex { get; set; }

    partial void OnScreenTurnIndexChanged(int value)
    {
        if (value < 0 || value >= ScreenTurns.Length || Settings.ScreenTurn == ScreenTurns[value])
        {
            return;
        }
        Settings.ScreenTurn = ScreenTurns[value];
        Settings.Save();
    }

    /// <summary>How couch mode is turned: a place in <see cref="ScreenTurnChoices"/>.</summary>
    [ObservableProperty]
    public partial int CouchScreenTurnIndex { get; set; }

    partial void OnCouchScreenTurnIndexChanged(int value)
    {
        if (
            value < 0
            || value >= ScreenTurns.Length
            || Settings.CouchScreenTurn == ScreenTurns[value]
        )
        {
            return;
        }
        Settings.CouchScreenTurn = ScreenTurns[value];
        Settings.Save();
    }

    /// <summary>The NEXT button at the foot of each Setup section.</summary>
    [RelayCommand]
    void ShowSetupSection(string section) => SetupSection = section;

    /// <summary>From a table's menu to a page of Setup.</summary>
    [RelayCommand]
    void OpenSetup(string section)
    {
        // Two services share the Leaderboards page, a tab each.
        if (section is "leaderboards" or "iscored")
        {
            Leaderboards.TabIndex = section == "iscored" ? 1 : 0;
            section = "leaderboards";
        }

        SetupSection = section;
        MainTab = 2;
    }
}
