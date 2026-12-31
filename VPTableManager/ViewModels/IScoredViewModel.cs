using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

/// <summary>Setup → Leaderboards → iScored, and each table's iScored choice.</summary>
public sealed partial class IScoredViewModel(MainViewModel app) : ChildViewModel(app)
{
    bool _loading;

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    /// <summary>What's typed in the box for another gameroom.</summary>
    [ObservableProperty]
    public partial string NewRoom { get; set; } = "";

    [ObservableProperty]
    public partial bool IsReading { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    /// <summary>What's still to fill in, once it's switched on.</summary>
    [ObservableProperty]
    public partial string Problem { get; set; } = "";

    public ObservableCollection<IScoredRoomItem> Rooms { get; } = [];

    partial void OnEnabledChanged(bool value) => Changed(s => s.IScoredEnabled = value);

    void Changed(Action<AppSettings> change)
    {
        if (_loading)
        {
            return;
        }

        SaveSetting(change);
        ShowProblem();
        App.Library.RefreshIScored();
    }

    internal override void LoadSettings(AppSettings s)
    {
        _loading = true;
        if (s != Settings)
        {
            // A restored backup.
            Settings.IScoredEnabled = s.IScoredEnabled;
            Settings.IScoredRooms = s.IScoredRooms;
        }

        Enabled = s.IScoredEnabled;
        _loading = false;
        ShowRooms();
        ShowProblem();
    }

    internal void ShowProblem() =>
        Problem =
            Settings.IScoredEnabled && IScored.Missing(Settings) is { } missing
                ? $"Scores aren't sent yet: {missing}."
                : "";

    void ShowRooms()
    {
        var saved = IScored.SavedRooms(Settings);
        var open = Rooms.Where(r => r.IsOpen).Select(r => r.User).ToHashSet();
        Rooms.Clear();
        foreach (var user in Settings.IScoredRooms)
        {
            var item = new IScoredRoomItem(
                user,
                saved.FirstOrDefault(r => r.User.Equals(user, StringComparison.OrdinalIgnoreCase))
            );
            Rooms.Add(item);
            if (open.Contains(user))
            {
                ShowGames(item);
            }
        }
    }

    [RelayCommand]
    void ToggleGames(IScoredRoomItem item)
    {
        if (item.IsOpen)
        {
            item.IsOpen = false;
        }
        else
        {
            ShowGames(item);
        }
    }

    /// <summary>Each of a room's games with your tables for it: those that count first.</summary>
    void ShowGames(IScoredRoomItem item)
    {
        if (item.Room is not { } room)
        {
            return;
        }

        // A loose table has no vptm.json, so no scores of its are sent.
        var mine = App
            .Library.AllInstalled.Where(i => i.Table is { IsVpx: true, SharedFolder: false })
            .Select(i => (Item: i, Counted: IScored.GamesFor(room, i.Table.Manifest)))
            .ToList();
        List<(int Rank, IScoredGameRow Row)> rows = [];
        foreach (var game in room.Games.Where(g => !g.Hidden && !g.Disabled))
        {
            var rank = 2;
            List<IScoredTableLine> lines = [];
            foreach (var (table, counted) in mine)
            {
                var m = table.Table.Manifest;
                var counts = counted.Any(g => g.Id == game.Id);
                if (!counts && !game.IsFor(m.GameId))
                {
                    continue;
                }

                var byTag = game.Matches(m.GameId, m.TableFileId);
                var choice = new IScoredChoice(table, game.Name, counts)
                {
                    Room = room.User,
                    GameId = game.Id,
                };
                rank = Math.Min(rank, counts && !m.IScoredOff ? 0 : 1);
                lines.Add(
                    new(
                        m.IScoredOff ? $"{table.Title}: iScored is off for this table"
                            : !counts ? $"Different version: {table.Title}"
                            : byTag || !game.IsTagged ? $"Your table: {table.Title}"
                            : $"Your table: {table.Title} (a different version, by your choice)",
                        m.IScoredOff || byTag ? ""
                            : counts ? "STOP USING"
                            : "USE MY VERSION",
                        choice
                    )
                );
            }

            var note =
                lines.Count > 0 ? (game.Locked ? "Locked: it takes no scores" : "")
                : game.IsTagged ? "Not installed"
                : "No link to a table: pick it in the table's ⋯ menu";
            rows.Add((rank, new(game.Name, note, lines)));
        }

        item.Games =
        [
            .. rows.OrderBy(r => r.Rank)
                .ThenBy(r => r.Row.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(r => r.Row),
        ];
        item.Summary =
            $"{rows.Count(r => r.Rank == 0)} of its games count for your tables, "
            + $"{rows.Count(r => r.Rank == 1)} more you have but don't count, "
            + $"{rows.Count(r => r.Rank == 2)} without a table here.";
        item.IsOpen = true;
    }

    [RelayCommand]
    async Task AddRoom()
    {
        if (IsReading || string.IsNullOrWhiteSpace(NewRoom))
        {
            return;
        }

        if (IScored.UserOf(NewRoom) is not { } user)
        {
            Status = "Enter the gameroom's address (https://www.iscored.info/Name) or its name.";
            return;
        }

        if (Settings.IScoredRooms.Contains(user, StringComparer.OrdinalIgnoreCase))
        {
            Status = $"{user} is in the list already.";
            return;
        }

        if (await ReadAsync(user) is not { } room)
        {
            return;
        }

        SaveSetting(s => s.IScoredRooms = [.. s.IScoredRooms, user]); // a new list: others read it meanwhile
        NewRoom = "";
        ShowRooms();
        ShowProblem();
        App.Library.RefreshIScored();
        Status = Describe(room);
    }

    [RelayCommand]
    async Task CheckRoom(IScoredRoomItem item)
    {
        if (!IsReading && await ReadAsync(item.User) is { } room)
        {
            ShowRooms();
            App.Library.RefreshIScored();
            Status = Describe(room);
        }
    }

    async Task<IScoredRoom?> ReadAsync(string user)
    {
        IsReading = true;
        Status = $"Reading {user}…";
        try
        {
            return await Task.Run(() => IScored.ReadAsync(user));
        }
        catch (Exception e)
        {
            Status = e is InvalidDataException ? e.Message : "Couldn't reach iScored: " + e.Message;
            return null;
        }
        finally
        {
            IsReading = false;
        }
    }

    string Describe(IScoredRoom room)
    {
        var mine = App.Library.AllInstalled.Count(i =>
            i.IsVpx && IScored.GamesFor(room, i.Table.Manifest).Count > 0
        );
        var tables = mine == 1 ? "1 of your tables is" : $"{mine} of your tables are";
        return $"{room.Name}: {tables} in it."
            + (
                room.TakesScores
                    ? ""
                    : " Scores can't be sent to it: its owner has to turn on API write access in iScored's settings."
            );
    }

    [RelayCommand]
    void RemoveRoom(IScoredRoomItem item)
    {
        SaveSetting(s =>
            s.IScoredRooms = [
                .. s.IScoredRooms.Where(u =>
                    !u.Equals(item.User, StringComparison.OrdinalIgnoreCase)
                ),
            ]
        );
        Status = "";
        ShowRooms();
        ShowProblem();
        App.Library.RefreshIScored();
    }

    // ---- One table ----

    [RelayCommand]
    void SetTable(IScoredChoice choice)
    {
        var item = choice.Item;
        var m = item.Table.Manifest;
        if (item.IsBusy)
        {
            return;
        }

        var (off, games) = (m.IScoredOff, m.IScoredGames);
        if (choice.Room is not { } room)
        {
            m.IScoredOff = choice.Off;
        }
        else
        {
            var picks = new Dictionary<string, int>(games ?? [], StringComparer.OrdinalIgnoreCase);
            if (choice.Picked)
            {
                picks.Remove(room);
            }
            else
            {
                picks[room] = choice.GameId;
                m.IScoredOff = false;
            }

            m.IScoredGames = picks.Count > 0 ? picks : null;
        }

        try
        {
            TableInstaller.SaveManifest(item.Table);
        }
        catch (Exception e)
        {
            (m.IScoredOff, m.IScoredGames) = (off, games);
            App.Status.Text = "Couldn't save the iScored choice: " + e.Message;
        }

        item.RefreshIScored(Settings);
        foreach (var listed in Rooms.Where(r => r.IsOpen))
        {
            ShowGames(listed);
        }
    }
}

/// <summary>A gameroom in Setup's list.</summary>
/// <param name="Room">Null when it hasn't been read on this PC.</param>
public sealed partial class IScoredRoomItem(string user, IScoredRoom? room) : ObservableObject
{
    public string User => user;
    public IScoredRoom? Room => room;
    public bool HasGames => room != null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(GamesLabel))]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<IScoredGameRow> Games { get; set; } = [];

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    public string GamesLabel => IsOpen ? "HIDE GAMES" : "GAMES";

    public string Title => Room?.Name ?? User;

    public string Info =>
        Room == null
            ? "Not read yet"
            : $"iscored.info/{User} · {Room.Games.Count(g => !g.Hidden)} games"
                + (Room.TakesScores ? "" : " · doesn't take scores from apps");
}

/// <summary>A gameroom's game in Setup's list.</summary>
public sealed record IScoredGameRow(
    string Name,
    string Note,
    IReadOnlyList<IScoredTableLine> Tables
);

/// <summary>One of your tables under a game; <paramref name="Action"/> is "" when there's nothing to choose.</summary>
public sealed record IScoredTableLine(string Text, string Action, IScoredChoice Choice);

/// <summary>A line in a table's iScored menu: on, off, or (with a room) one of its games.</summary>
public sealed record IScoredChoice(InstalledItem Item, string Name, bool Picked)
{
    public bool Off { get; init; }
    public string? Room { get; init; }
    public int GameId { get; init; }
    public string Label => Picked ? "✓ " + Name : Name;
}

public sealed partial class InstalledItem
{
    [ObservableProperty]
    public partial bool IScoredAvailable { get; set; }

    [ObservableProperty]
    public partial string IScoredMenuHeader { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<IScoredChoice> IScoredChoices { get; set; } = [];

    /// <summary>The card's iScored badge: "" when no gameroom gets this table's scores.</summary>
    [ObservableProperty]
    public partial string IScoredBadge { get; set; } = "";

    [ObservableProperty]
    public partial string IScoredTip { get; set; } = "";

    void ShowIScoredBadge(AppSettings s, IReadOnlyList<IScoredRoom> rooms)
    {
        var m = Table.Manifest;
        // SPIKE 2 (VPMU) high scores can't be read, so nothing of theirs is sent.
        var to =
            m.IScoredOff || m.UsesVpmu || IScored.Missing(s) != null
                ? []
                : rooms
                    .Where(r => r.TakesScores)
                    .Select(r =>
                        (r.Name, Games: IScored.GamesFor(r, m).Where(g => !g.Locked).ToList())
                    )
                    .Where(r => r.Games.Count > 0)
                    .ToList();
        IScoredBadge = to.Count switch
        {
            0 => "",
            1 => "ISCORED: " + to[0].Name.ToUpper(),
            _ => $"ISCORED: {to.Count} ROOMS",
        };
        IScoredTip =
            to.Count == 0
                ? ""
                : "New high scores here go to iScored:\n"
                    + string.Join(
                        "\n",
                        to.Select(r =>
                            $"{r.Name}: {string.Join(", ", r.Games.Select(g => g.Name))}"
                        )
                    );
    }

    /// <summary>The iScored badge, and the choice in the ⋯ menu.</summary>
    public void RefreshIScored(AppSettings s)
    {
        // A loose table has no vptm.json to keep a choice in, or to say which table it is.
        IScoredAvailable = s.IScoredEnabled && Table is { IsVpx: true, SharedFolder: false };
        if (!IScoredAvailable)
        {
            IScoredChoices = [];
            IScoredBadge = IScoredTip = "";
            return;
        }

        var m = Table.Manifest;
        var rooms = IScored.SavedRooms(s);
        ShowIScoredBadge(s, rooms);
        var found = rooms.Where(r => IScored.GamesFor(r, m).Count > 0).Select(r => r.Name).ToList();
        IScoredMenuHeader =
            m.IScoredOff ? "iScored: off"
            : found.Count > 0 ? "iScored: " + string.Join(", ", found)
            : "iScored: not in your gamerooms";
        IScoredChoices =
        [
            new(this, "On", !m.IScoredOff),
            new(this, "Off", m.IScoredOff) { Off = true },
            // In rooms that don't have this table already: games linked to another version of it, and games whose
            // owner hasn't said which table they're for.
            .. rooms
                .Where(r => !r.Games.Any(g => !g.Hidden && g.Matches(m.GameId, m.TableFileId)))
                .SelectMany(r =>
                    r.Games.Where(g =>
                            !g.Hidden && !g.Disabled && (!g.IsTagged || g.IsFor(m.GameId))
                        )
                        .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(g => new IScoredChoice(
                            this,
                            $"{r.Name}: {g.Name}" + (g.IsTagged ? " (use my version)" : ""),
                            IScored.GamesFor(r, m).Any(x => x.Id == g.Id)
                        )
                        {
                            Room = r.User,
                            GameId = g.Id,
                        })
                ),
        ];
    }
}
