using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>Setup → Stern Achievements: installs HomeTeam and opens its dashboard. Its players are the profiles.</summary>
public sealed partial class HomeTeamViewModel(MainViewModel app) : ChildViewModel(app)
{
    [ObservableProperty]
    public partial bool Installed { get; set; }

    [ObservableProperty]
    public partial bool NeedsVpmu { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>HomeTeam switched itself off, or its files can't be read.</summary>
    [ObservableProperty]
    public partial string Problem { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(InstallText))]
    public partial bool IsInstalling { get; set; }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    partial void OnEnabledChanged(bool value)
    {
        if (Settings.HomeTeamEnabled != value)
        {
            SaveSetting(s => s.HomeTeamEnabled = value);
            App.Library.HomeTeamChanged();
        }
    }

    public string InstallText =>
        IsInstalling ? "INSTALLING…"
        : Installed ? "DOWNLOAD AGAIN"
        : "GET HOMETEAM";

    partial void OnInstalledChanged(bool value) => OnPropertyChanged(nameof(InstallText));

    /// <summary>Achievements are turned on in each game without asking.</summary>
    [ObservableProperty]
    public partial bool TurnOnInGames { get; set; }

    partial void OnTurnOnInGamesChanged(bool value)
    {
        // Not asked yet counts as off, and stays that way until it's ticked.
        if ((Settings.HomeTeamTurnOn ?? false) != value)
        {
            SaveSetting(s => s.HomeTeamTurnOn = value);
        }
    }

    internal override void LoadSettings(AppSettings s)
    {
        Enabled = s.HomeTeamEnabled;
        TurnOnInGames = s.HomeTeamTurnOn ?? false;
    }

    /// <summary>What <see cref="RefreshAsync"/> reads, off the UI thread.</summary>
    sealed record Found(
        string? Version,
        bool HasVpmu,
        string? Problem,
        IReadOnlyList<HomeTeamPlayer> Players,
        bool Running,
        bool Dashboard = false
    );

    static Found Look(AppSettings s)
    {
        var version = HomeTeam.InstalledVersion(s);
        var hasVpmu = VpmuSetup.InstalledVersion(s) != null;
        if (HomeTeam.Data(s) is not { } data)
        {
            return new(version, hasVpmu, null, [], false);
        }
        try
        {
            data.AddMissingFiles(); // one installed by hand has none until a table has run
            var players = data.Players();
            var first = HomeTeamData.DefaultOf(players); // the first one when none is picked
            return new(
                version,
                hasVpmu,
                HomeTeam.Problem(s) is { } why
                    ? $"HomeTeam didn't work the last time a table ran: {why}. This can happen after a VPMU update. The table still plays, but no achievements are saved. A newer HomeTeam may work with this VPMU."
                    : null,
                [.. players.Select(p => p with { IsDefault = p == first })],
                data.IsTableRunning()
            );
        }
        catch (Exception e)
        {
            return new(version, hasVpmu, e.Message, [], false);
        }
    }

    int _looks;

    /// <summary>Looks at what's installed: Setup shows this section, or something changed.</summary>
    public async Task RefreshAsync()
    {
        var look = ++_looks;
        var settings = Settings;
        var found = await Task.Run(() =>
            Look(settings) with
            {
                Dashboard = HomeTeam.IsDashboardRunning(),
            }
        );
        if (look != _looks)
        {
            return; // a later one is on its way
        }

        Installed = found.Version != null;
        NeedsVpmu = !found.HasVpmu;
        Status = found.Version switch
        {
            null => NeedsVpmu
                ? "HomeTeam isn't installed. It needs VPMU, which isn't installed either."
                : "HomeTeam isn't installed.",
            "" => "HomeTeam is installed.",
            _ => $"HomeTeam {found.Version} is installed.",
        };
        Problem =
            found.Problem
            ?? (
                Installed && !Settings.ApplyVpxSettings
                    ? "HomeTeam isn't turned on when a table starts, because the app's VPX settings are off. Turn them on in Setup → Visual Pinball X."
                    : ""
            );
        if (!OpenDashboardCommand.IsRunning && !StopDashboardCommand.IsRunning)
        {
            ShowDashboard(found.Dashboard);
        }
    }

    /// <summary>The window is back: a table may have run, or the lobby picked another player.</summary>
    public void WindowActivated()
    {
        _ = App.Library.CheckHomeTeamAsync();
        if (App.SetupSection == "hometeam")
        {
            _ = RefreshAsync();
        }
    }

    // ---- Installing ----

    [RelayCommand]
    async Task InstallVpmuAsync()
    {
        if (VpmuSetup.WhyNot(Settings) is { } why)
        {
            await Ui.ChoiceAsync("VPMU can't be installed now", why, ["OK"]);
        }
        else if (
            await Ui.ConfirmAsync(
                "Install VPMU?",
                "HomeTeam works together with VPMU, a free plugin for Visual Pinball X that plays Stern SPIKE 2 machines and others.\n\n"
                    + "It's downloaded from github.com/VPMUnleashed/vpmu and set up for the VPX this app uses. "
                    + "You can remove it in Windows Settings → Apps.",
                "Install"
            )
        )
        {
            await App.Updates.InstallVpmuAsync();
            await RefreshAsync();
        }
    }

    [RelayCommand]
    Task InstallAsync() => InstallFromAsync(null);

    [RelayCommand]
    async Task ChooseFileAsync()
    {
        var file = await Ui.PickFileAsync(
            "Choose the HomeTeam download (vpmu-net-….rar)",
            "*.rar;*.zip;*.7z",
            startFolder: App.Downloads.Assisted.DownloadsDir
        );
        if (file != null)
        {
            await InstallFromAsync(file);
        }
    }

    /// <summary>Installs HomeTeam from <paramref name="file"/>, or from what the player downloads in the browser.</summary>
    async Task InstallFromAsync(string? file)
    {
        if (IsInstalling)
        {
            return;
        }
        if (HomeTeam.WhyNot(Settings) is { } why)
        {
            await Ui.ChoiceAsync("HomeTeam can't be installed now", why, ["OK"]);
            return;
        }

        IsInstalling = true;
        var job = new JobItem("HomeTeam")
        {
            FileNames = ["vpmu-net"],
            FileTypes = [".rar", ".zip", ".7z"],
            TakesFile = HomeTeam.IsDownload,
        };
        App.Downloads.Jobs.Insert(0, job);
        try
        {
            var archive =
                file
                ?? await App.Downloads.WithBrowserPageSlotAsync(
                    job,
                    () => App.Downloads.Assisted.WaitForFileAsync(HomeTeam.PageUrl, job, "HomeTeam")
                );
            await Task.Run(() => HomeTeam.Install(Settings, archive, job.Report));
            var version = HomeTeam.InstalledVersion(Settings);
            job.Finish($"✓ HomeTeam {version} installed.".Replace("  ", " "));
        }
        catch (OperationCanceledException)
        {
            job.Finish("Cancelled", error: true);
        }
        catch (Exception e)
        {
            job.Finish("Failed: " + e.Message, error: true);
        }
        finally
        {
            IsInstalling = false;
            await RefreshAsync();
            App.Profiles.Import(); // the players it came with
            App.Library.HomeTeamChanged();
        }
    }

    /// <summary>A profile switch changed player 1.</summary>
    internal void Refreshed()
    {
        App.Library.HomeTeamChanged();
        if (App.SetupSection == "hometeam")
        {
            _ = RefreshAsync();
        }
    }

    // ---- The dashboard ----

    /// <summary>The address for a phone, once the dashboard is open.</summary>
    [ObservableProperty]
    public partial string DashboardText { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(OpenDashboardText))]
    public partial bool DashboardRunning { get; set; }

    public string OpenDashboardText => DashboardRunning ? "OPEN DASHBOARD" : "START DASHBOARD";

    /// <summary>It may have been started or stopped outside the app.</summary>
    void ShowDashboard(bool running)
    {
        if (running != DashboardRunning || DashboardText == "")
        {
            DashboardText = running ? "The dashboard is running." : "The dashboard is stopped.";
        }
        DashboardRunning = running;
    }

    [RelayCommand]
    async Task OpenDashboardAsync()
    {
        // Asked once.
        if (
            !Settings.HomeTeamDashboardAccepted
            && !await Ui.ConfirmAsync(
                "Start HomeTeam's dashboard?",
                "This starts the HomeTeam service and opens its dashboard in your browser. It runs until you click STOP DASHBOARD or restart the PC.\n\n"
                    + "Windows will ask if other devices can connect. Say yes to use the dashboard on your phone, or no to use it on this PC only.\n\n"
                    + "The dashboard has no password. If you say yes, anyone on your network can change the players or shut down this PC from it.",
                "Start"
            )
        )
        {
            return;
        }
        try
        {
            SaveSetting(s => s.HomeTeamDashboardAccepted = true);
            DashboardText = DashboardRunning ? "Opening the dashboard…" : "Starting the dashboard…";
            var (opened, said) = await Task.Run(() => HomeTeam.OpenDashboard(Settings));
            DashboardRunning = opened;
            DashboardText =
                !opened ? "The dashboard is stopped."
                : HomeTeam.PhoneAddress(said) is { } phone
                    ? $"The dashboard is running. On a phone on the same network, open {phone}"
                : "The dashboard is running, on this PC only.";
            if (!opened)
            {
                await Ui.ChoiceAsync(
                    "HomeTeam's dashboard didn't open",
                    said.Length > 0 ? said : "It didn't say why.",
                    ["OK"]
                );
            }
        }
        catch (Exception e)
        {
            DashboardText = "The dashboard didn't open.";
            App.Status.Text = "Couldn't open HomeTeam's dashboard: " + e.Message;
        }
    }

    [RelayCommand]
    async Task StopDashboardAsync()
    {
        try
        {
            var stopped = await Task.Run(() => HomeTeam.StopDashboard(Settings));
            DashboardRunning = !stopped;
            DashboardText = stopped
                ? "The dashboard is stopped."
                : "The dashboard couldn't be stopped.";
        }
        catch (Exception e)
        {
            App.Status.Text = "Couldn't stop HomeTeam's dashboard: " + e.Message;
        }
    }
}
