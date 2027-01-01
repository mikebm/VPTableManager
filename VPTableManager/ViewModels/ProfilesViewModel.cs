using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>Setup → Profiles, and who is playing (the switcher on My Tables).</summary>
public sealed partial class ProfilesViewModel(MainViewModel app) : ChildViewModel(app)
{
    bool _loading;

    // ---- Who is playing ----

    public ObservableCollection<ProfileChoice> Choices { get; } = [];

    [ObservableProperty]
    public partial ProfileChoice? Selected { get; set; }

    partial void OnSelectedChanged(ProfileChoice? value)
    {
        if (_loading || value == null || value.Id == Settings.CurrentProfile)
        {
            return;
        }

        _ = SwitchAsync(value.Id);
    }

    async Task SwitchAsync(string id)
    {
        // Saved at once: the table started next reads it from the file.
        SaveSetting(s => s.CurrentProfile = id);
        Refresh();
        await ApplyHomeTeamAsync();
    }

    readonly SemaphoreSlim _homeTeamTurn = new(1, 1);

    /// <summary>
    /// Has HomeTeam sign in whoever is current. Off the UI thread, as its files can be busy for a few seconds after a
    /// table, and one at a time, so the latest choice wins.
    /// </summary>
    async Task ApplyHomeTeamAsync()
    {
        await _homeTeamTurn.WaitAsync();
        try
        {
            var settings = Settings;
            if (await Task.Run(() => ProfilePlayer.SelectHomeTeam(settings)) is { } problem)
            {
                Status = App.Status.Text = "HomeTeam's player wasn't changed: " + problem;
            }
        }
        finally
        {
            _homeTeamTurn.Release();
        }

        App.HomeTeam.Refreshed();
    }

    /// <summary>The next profile in the list (couch mode, and the cabinet's second coin button).</summary>
    [RelayCommand]
    internal void Next()
    {
        if (Selected != null)
        {
            Selected = Choices[(Choices.IndexOf(Selected) + 1) % Choices.Count];
        }
    }

    /// <summary>The lobby may have switched it while it ran.</summary>
    internal void Reload()
    {
        if (Settings.ReloadProfiles())
        {
            ShowChoices();
            Refresh();
        }
    }

    void Refresh()
    {
        App.Library.RefreshScores();
        App.HomeTeam.Refreshed();
    }

    void ShowChoices()
    {
        var was = _loading;
        _loading = true;
        Choices.Clear();
        foreach (var p in UserProfiles.All(Settings))
        {
            Choices.Add(new(p.Id, p.Name));
        }

        Choices.Add(new(UserProfiles.GuestId, ProfilePlayer.GuestName));
        var current = UserProfiles.Current(Settings)?.Id ?? UserProfiles.GuestId;
        Selected = Choices.First(c => c.Id == current);
        _loading = was;
    }

    // ---- Setup → Profiles ----

    [ObservableProperty]
    public partial string OwnerName { get; set; } = "";

    [ObservableProperty]
    public partial string OwnerInitials { get; set; } = "";

    [ObservableProperty]
    public partial string OwnerScoreboardName { get; set; } = "";

    [ObservableProperty]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    public partial string NewInitials { get; set; } = "";

    [ObservableProperty]
    public partial bool AddToHomeTeam { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool HasHomeTeam { get; set; }

    public ObservableCollection<ProfileRow> Others { get; } = [];

    partial void OnOwnerNameChanged(string value)
    {
        if (
            !_loading
            && value.Trim().Equals(ProfilePlayer.GuestName, StringComparison.OrdinalIgnoreCase)
        )
        {
            _loading = true;
            OwnerName = Settings.OwnerName;
            _loading = false;
            Status = "Guest is for visitors: use another name.";
            return;
        }

        ChangeOwner(s => s.OwnerName = value.Trim());
    }

    partial void OnOwnerInitialsChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        var shared = UserProfiles
            .InitialsOf(value)
            .Intersect(Settings.AddedProfiles.SelectMany(p => p.InitialsList))
            .Any();
        if (shared)
        {
            _loading = true;
            OwnerInitials = Settings.IScoredInitials;
            _loading = false;
            Status = "Another profile already uses those initials, so yours weren't changed.";
            return;
        }

        ChangeOwner(s => s.IScoredInitials = value.Trim());
    }

    partial void OnOwnerScoreboardNameChanged(string value) =>
        ChangeOwner(s => s.IScoredName = value.Trim());

    void ChangeOwner(Action<AppSettings> change)
    {
        if (_loading)
        {
            return;
        }

        SaveSetting(change);
        Status = "";
        if (OwnerAchievements)
        {
            SyncOwner(); // their HomeTeam player takes the new name or initials
        }

        ShowChoices();
        App.IScored.ShowProblem();
        App.Library.RefreshIScored(); // who sends decides the cards' badges
        App.Library.RefreshScores();
    }

    internal override void LoadSettings(AppSettings s)
    {
        _loading = true;
        if (s != Settings)
        {
            // A restored backup: these are read and saved through the one instance.
            Settings.OwnerName = s.OwnerName;
            Settings.OwnerHomeTeam = s.OwnerHomeTeam;
            Settings.HomeTeamImported = s.HomeTeamImported;
            Settings.IScoredName = s.IScoredName;
            Settings.IScoredInitials = s.IScoredInitials;
            Settings.AddedProfiles = s.AddedProfiles;
            Settings.RemovedProfiles = s.RemovedProfiles;
            Settings.CurrentProfile = s.CurrentProfile;
        }

        _loading = false;
        Import();
        ShowOwner();
        ShowRows();
        ShowChoices();
    }

    /// <summary>HomeTeam's players become profiles, the first time it's there.</summary>
    internal void Import()
    {
        if (ProfilePlayer.Import(Settings))
        {
            SaveSetting(_ => { });
            ShowOwner();
            ShowRows();
            ShowChoices();
        }
    }

    void ShowOwner()
    {
        _loading = true;
        OwnerName = Settings.OwnerName;
        OwnerInitials = Settings.IScoredInitials;
        OwnerScoreboardName = Settings.IScoredName;
        _loading = false;
    }

    /// <summary>The page is being shown: HomeTeam's players may have changed.</summary>
    internal void Shown()
    {
        App.Leaderboards.ReadAccount();
        Import();
        var players = HomeTeamPlayers();
        ShowUnlinked(players);
        // Rows being edited stay as they are.
        if (
            !Others.Select(r => r.Id).SequenceEqual(Settings.AddedProfiles.Select(p => p.Id))
            || HasHomeTeam != players.Count > 0
        )
        {
            ShowRows();
        }
        else
        {
            ShowOwnerPlayer(players);
        }
    }

    IReadOnlyList<HomeTeamPlayer> HomeTeamPlayers()
    {
        try
        {
            return HomeTeam.Data(Settings) is { } data ? data.Players() : [];
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or System.Text.Json.JsonException
            )
        {
            Status = "HomeTeam's players couldn't be read: " + e.Message;
            return [];
        }
    }

    // ---- Stern achievements (HomeTeam) ----

    [ObservableProperty]
    public partial bool OwnerAchievements { get; set; }

    [ObservableProperty]
    public partial string OwnerColor { get; set; } = HomeTeamData.Colors[0];

    [ObservableProperty]
    public partial IReadOnlyList<string> OwnerColors { get; set; } = HomeTeamData.Colors;

    /// <summary>HomeTeam players no profile has, to add as one.</summary>
    public ObservableCollection<HomeTeamPlayer> Unlinked { get; } = [];

    [ObservableProperty]
    public partial bool HasUnlinked { get; set; }

    void ShowOwnerPlayer(IReadOnlyList<HomeTeamPlayer> players)
    {
        var player = players.FirstOrDefault(p =>
            p.Uuid == Settings.OwnerHomeTeam && Settings.OwnerHomeTeam != ""
        );
        var was = _loading;
        _loading = true;
        OwnerAchievements = player != null;
        var color = player?.Color ?? HomeTeamData.Colors[0];
        OwnerColors = ProfileRow.ColorChoices(color);
        OwnerColor = ProfileRow.Known(OwnerColors, color);
        _loading = was;
    }

    void ShowUnlinked(IReadOnlyList<HomeTeamPlayer> players)
    {
        Unlinked.Clear();
        foreach (var p in ProfilePlayer.Unlinked(Settings, players))
        {
            Unlinked.Add(p);
        }

        HasUnlinked = Unlinked.Count > 0;
    }

    partial void OnOwnerAchievementsChanged(bool value) => SyncOwner();

    partial void OnOwnerColorChanged(string value) => SyncOwner();

    /// <summary>Brings the owner's HomeTeam player up to date, or lets go of it (it stays in HomeTeam).</summary>
    void SyncOwner()
    {
        if (_loading)
        {
            return;
        }

        var uuid = "";
        if (OwnerAchievements)
        {
            var owner = UserProfiles.Owner(Settings);
            if (ProfilePlayer.HomeTeamInitials(owner) is not { } initials)
            {
                Status = NoInitials;
                ShowOwnerPlayer(HomeTeamPlayers());
                return;
            }

            // With no name given here, their HomeTeam player keeps the one it has.
            var name = Settings.OwnerName == "" && Settings.IScoredName == "" ? null : owner.Name;
            if (SyncPlayer(owner.HomeTeam, name, initials, OwnerColor) is not { } synced)
            {
                ShowOwnerPlayer(HomeTeamPlayers());
                return;
            }

            uuid = synced;
        }

        Status = "";
        SaveSetting(s => s.OwnerHomeTeam = uuid);
        _ = ApplyHomeTeamAsync();
        ShowUnlinked(HomeTeamPlayers());
        Refresh();
    }

    const string NoInitials = "HomeTeam needs initials of one to three letters.";

    /// <summary>The player's uuid, or null with the reason in <see cref="Status"/>.</summary>
    string? SyncPlayer(string uuid, string? name, string initials, string color)
    {
        try
        {
            return HomeTeam.Data(Settings) is { } data
                ? ProfilePlayer.Sync(data, uuid, name, initials, color, Settings)
                : uuid;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or InvalidOperationException
                        or ArgumentException
            )
        {
            Status = "HomeTeam: " + e.Message;
            return null;
        }
    }

    [RelayCommand]
    void AddFromHomeTeam(HomeTeamPlayer player)
    {
        var profile = new Profile
        {
            Name = player.Name,
            Initials = player.Initials,
            HomeTeam = player.Uuid ?? "",
        };
        if (UserProfiles.Check(Settings, profile) is { } problem)
        {
            Status = $"{player.Name} can't be added: {problem}";
            return;
        }

        Profile? added = null;
        SaveSetting(s => added = UserProfiles.Add(s, profile));
        var players = HomeTeamPlayers();
        Others.Add(new(added!, players)); // the other rows keep what's being typed
        ShowUnlinked(players);
        Status = $"Added {profile.Name}.";
        Changed();
    }

    /// <summary>A HomeTeam player is the owner's: the one they had is left without a profile.</summary>
    [RelayCommand]
    void ThisIsMe(HomeTeamPlayer player)
    {
        var had = HomeTeamPlayers().FirstOrDefault(p => p.Uuid == Settings.OwnerHomeTeam);
        SaveSetting(s =>
        {
            s.OwnerHomeTeam = player.Uuid ?? "";
            // What came from the other player goes with it.
            if (s.OwnerName == "" || s.OwnerName == had?.Name)
            {
                s.OwnerName = player.Name;
            }

            if (s.IScoredInitials == "" || s.IScoredInitials == had?.Initials)
            {
                s.IScoredInitials = player.Initials;
            }
        });
        ShowOwner();
        ShowRows();
        SyncOwner();
        Changed();
    }

    void ShowRows()
    {
        var players = HomeTeamPlayers();
        HasHomeTeam = players.Count > 0;
        Others.Clear();
        foreach (var p in Settings.AddedProfiles)
        {
            Others.Add(new(p, players));
        }

        ShowOwnerPlayer(players);
        ShowUnlinked(players);
    }

    [RelayCommand]
    void Add()
    {
        var profile = new Profile { Name = NewName.Trim(), Initials = NewInitials.Trim() };
        if (UserProfiles.Check(Settings, profile) is { } problem)
        {
            Status = problem;
            return;
        }

        if (HasHomeTeam && AddToHomeTeam)
        {
            if (ProfilePlayer.HomeTeamInitials(profile) is not { } initials)
            {
                Status = NoInitials;
                return;
            }

            if (SyncPlayer("", profile.Name, initials, HomeTeamData.Colors[0]) is not { } uuid)
            {
                return;
            }

            profile = profile with { HomeTeam = uuid };
        }

        Profile? added = null;
        SaveSetting(s => added = UserProfiles.Add(s, profile));
        Others.Add(new(added!, HomeTeamPlayers()));
        (NewName, NewInitials, AddToHomeTeam) = ("", "", false);
        Status = $"Added {profile.Name}.";
        Changed();
    }

    [RelayCommand]
    void Save(ProfileRow row)
    {
        var profile = row.ToProfile();
        if (UserProfiles.Check(Settings, profile) is { } problem)
        {
            Status = problem;
            return;
        }

        if (profile.PinemhiName.Length > 0 != profile.PinemhiCode.Length > 0)
        {
            Status = "Enter both the PINemHi name and code, or neither.";
            return;
        }

        if (HasHomeTeam && row.Achievements)
        {
            if (ProfilePlayer.HomeTeamInitials(profile) is not { } initials)
            {
                Status = NoInitials;
                return;
            }

            if (SyncPlayer(profile.HomeTeam, profile.Name, initials, row.Color) is not { } uuid)
            {
                return;
            }

            profile = profile with { HomeTeam = uuid };
            row.HomeTeam = uuid;
        }
        else if (HasHomeTeam)
        {
            profile = profile with { HomeTeam = "" };
            row.HomeTeam = "";
        }

        SaveSetting(s => UserProfiles.Update(s, profile));
        Status = $"Saved {profile.Name}.";
        ShowUnlinked(HomeTeamPlayers());
        Changed();
        if (Settings.CurrentProfile == profile.Id)
        {
            _ = ApplyHomeTeamAsync();
        }
    }

    /// <summary>
    /// Offers scores the app didn't record as this profile's: their best kept by HomeTeam, and each table's last game,
    /// read from its saved scores. A last game isn't ticked: the file doesn't say who played. What's pulled in stays
    /// on this PC.
    /// </summary>
    /// <param name="row">Null for the owner.</param>
    [RelayCommand]
    async Task PullScores(ProfileRow? row)
    {
        var profiles = UserProfiles.All(Settings);
        if (profiles.FirstOrDefault(p => p.Id == (row?.Id ?? "")) is not { } player)
        {
            return;
        }

        var tables = App
            .Library.AllInstalled.Where(i => i.Table.IsVpx)
            .Select(i => (i.Title, i.Table))
            .ToList();
        var found = await Task.Run(() =>
        {
            var stats = PlayStats.Load();
            var homeTeam = HomeTeam.Data(Settings);
            List<(string Title, string Path, long Score, DateTime? When, bool Theirs)> found = [];
            var ordered = tables.OrderBy(x => x.Title).ToList();
            var kept = HomeTeamScores(homeTeam, ordered, player, stats);
            foreach (var (title, table) in ordered)
            {
                var theirs = kept.GetValueOrDefault(table.TablePath);
                if (theirs != null)
                {
                    var when = theirs.Time?.ToLocalTime();
                    found.Add((title, table.TablePath, theirs.Score, when, true));
                }

                if (
                    HighScores.TakeSnapshots(table) is [var latest, ..]
                    && GameScores.PastScore(latest, profiles, player, stats, table.TablePath)
                        is { } score
                    && score != theirs?.Score
                    && !IsAnothers(homeTeam, table, player, score)
                )
                {
                    var saved = File.GetLastWriteTime(latest.Path);
                    found.Add((title, table.TablePath, score, saved, false));
                }
            }

            return found;
        });
        // Said in a popup: a line at the foot of the page is easy to miss.
        Status = "";
        Task Tell(string message) => Ui.ChoiceAsync("Pull in scores", message, ["OK"]);
        if (found.Count == 0)
        {
            await Tell($"There are no new scores to pull in for {player.Name}.");
            return;
        }

        var (button, ticked) = await Ui.CheckListAsync(
            "Pull in scores",
            found.Any(x => x.Theirs)
                ? $"Ticked scores are ones HomeTeam kept for {player.Name}. The others are last games with no initials: tick the ones they played. Scores under their initials already count."
                : $"These are last games with no initials. Tick the ones {player.Name} played; the date is when the table's scores were last saved. Scores under their initials already count.",
            [
                .. found.Select(x => new CheckRow(
                    x.Title,
                    x.Score.ToString("N0", CultureInfo.InvariantCulture)
                        + x.When?.ToString("  ·  d MMM yyyy", CultureInfo.InvariantCulture),
                    Ticked: x.Theirs
                )),
            ],
            ["PULL IN", "CANCEL"],
            selectAll: true
        );
        if (button != 0)
        {
            return;
        }

        try
        {
            foreach (var i in ticked)
            {
                var score = new HighScore("Last game", "", found[i].Score);
                GameScores.Record(found[i].Path, [new(player, score)]);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Tell("The scores couldn't be saved: " + e.Message);
            return;
        }

        App.Library.RefreshScores();
        await Tell(
            $"Pulled in {ticked.Count} score{(ticked.Count == 1 ? "" : "s")} for {player.Name}."
        );
    }

    /// <summary>
    /// HomeTeam's best for this profile's player that isn't counted yet, by table. It keeps scores by game, which
    /// several tables can be: the one played last gets it.
    /// </summary>
    static Dictionary<string, HomeTeamScore> HomeTeamScores(
        HomeTeamData? data,
        IReadOnlyList<(string Title, InstalledTable Table)> tables,
        Profile player,
        PlayStats stats
    )
    {
        Dictionary<string, HomeTeamScore> result = [];
        foreach (var game in tables.GroupBy(x => HomeTeam.TitleFor(x.Table.Manifest)))
        {
            var best = KeptFor(data, game.Key)
                .FirstOrDefault(x =>
                    x.Uuid.Equals(player.HomeTeam, StringComparison.OrdinalIgnoreCase)
                );
            if (
                player.HomeTeam == ""
                || best == null
                || game.Any(x =>
                    GameScores.Best(player, HighScores.Read(x.Table), stats, x.Table.TablePath)
                    >= best.Score
                )
            )
            {
                continue;
            }

            var played = game.MaxBy(x => stats.LastPlayedOf(x.Table.TablePath));
            result[played.Table.TablePath] = best;
        }

        return result;
    }

    /// <summary>HomeTeam kept this score for someone else.</summary>
    static bool IsAnothers(HomeTeamData? data, InstalledTable table, Profile player, long score) =>
        KeptFor(data, HomeTeam.TitleFor(table.Manifest))
            .Any(x =>
                x.Score == score
                && x.Uuid != ""
                && !x.Uuid.Equals(player.HomeTeam, StringComparison.OrdinalIgnoreCase)
            );

    /// <summary>The finished games HomeTeam kept for a game, best first; none when they can't be read.</summary>
    static IReadOnlyList<HomeTeamScore> KeptFor(HomeTeamData? data, string? title)
    {
        if (data == null || title == null)
        {
            return [];
        }

        try
        {
            return data.ScoresFor(title);
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or System.Text.Json.JsonException
            )
        {
            return [];
        }
    }

    [RelayCommand]
    async Task Remove(ProfileRow row)
    {
        var linked = HasHomeTeam && row.HomeTeam != "";
        List<CheckRow> rows =
        [
            new(
                "Also delete their scores",
                "Kept scores come back if you add the same initials again.",
                Ticked: false
            ),
        ];
        if (linked)
        {
            rows.Add(
                new(
                    "Also delete their achievements",
                    "Removes their HomeTeam player, with its progress and saved games in every game.",
                    Ticked: false
                )
            );
        }

        var (button, ticked) = await Ui.CheckListAsync(
            "Remove profile",
            $"Remove {row.Name}? Anything on iScored or PINemHi stays.",
            rows,
            ["REMOVE PROFILE", "CANCEL"],
            needsTick: false
        );
        if (button != 0)
        {
            return;
        }

        var keep = !ticked.Contains(0);
        if (!keep)
        {
            try
            {
                PlayStats.Mutate(st => st.RemoveScores(row.Id));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Status = "Couldn't delete their scores: " + e.Message;
                return;
            }
        }

        var playing = Settings.CurrentProfile == row.Id;
        SaveSetting(s => UserProfiles.Remove(s, row.Id, keep)); // back to the owner, if they were playing
        if (playing)
        {
            await ApplyHomeTeamAsync(); // before their player goes
        }

        Others.Remove(row);
        var kept = ""; // why their HomeTeam player is still there
        if (ticked.Contains(1) && HomeTeam.Data(Settings) is { } data)
        {
            try
            {
                data.Save([], [row.HomeTeam]);
            }
            catch (Exception e)
                when (e
                        is IOException
                            or UnauthorizedAccessException
                            or InvalidDataException
                            or InvalidOperationException
                            or ArgumentException
                )
            {
                kept = " Their achievements weren't deleted: " + e.Message;
            }
        }

        ShowUnlinked(HomeTeamPlayers());
        Status = $"Removed {row.Name}." + kept;
        Changed();
    }

    void Changed()
    {
        ShowChoices();
        App.IScored.ShowProblem();
        App.Library.RefreshIScored(); // who sends decides the cards' badges
        Refresh();
    }
}

public sealed record ProfileChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One added profile as it's being edited.</summary>
public sealed partial class ProfileRow : ObservableObject
{
    public ProfileRow(Profile p, IReadOnlyList<HomeTeamPlayer> players)
    {
        Id = p.Id;
        Name = p.Name;
        Initials = p.Initials;
        ScoreboardName = p.ScoreboardName;
        SendToIScored = p.SendToIScored;
        PinemhiName = p.PinemhiName;
        PinemhiCode = p.PinemhiCode;
        HomeTeam = p.HomeTeam;
        var player = players.FirstOrDefault(x => x.Uuid == p.HomeTeam && p.HomeTeam != "");
        Achievements = player != null;
        var color = player?.Color ?? HomeTeamData.Colors[0];
        Colors = ColorChoices(color);
        Color = Known(Colors, color);
    }

    /// <summary>HomeTeam's colours, with the player's when it's another one.</summary>
    public static IReadOnlyList<string> ColorChoices(string color) =>
        HomeTeamData.Colors.Contains(color, StringComparer.OrdinalIgnoreCase)
            ? HomeTeamData.Colors
            : [.. HomeTeamData.Colors, color];

    public static string Known(IReadOnlyList<string> colors, string color) =>
        colors.First(c => c.Equals(color, StringComparison.OrdinalIgnoreCase));

    public string Id { get; }
    public string Name { get; set; }
    public string Initials { get; set; }
    public string ScoreboardName { get; set; }
    public bool SendToIScored { get; set; }
    public string PinemhiName { get; set; }
    public string PinemhiCode { get; set; }

    /// <summary>Their HomeTeam player's uuid, or "".</summary>
    public string HomeTeam { get; set; }
    public bool Achievements { get; set; }
    public IReadOnlyList<string> Colors { get; }
    public string Color { get; set; }

    public Profile ToProfile() =>
        new()
        {
            Id = Id,
            Name = Name.Trim(),
            Initials = Initials.Trim(),
            ScoreboardName = ScoreboardName.Trim(),
            SendToIScored = SendToIScored,
            PinemhiName = PinemhiName.Trim(),
            PinemhiCode = PinemhiCode.Trim(),
            HomeTeam = HomeTeam,
        };
}
