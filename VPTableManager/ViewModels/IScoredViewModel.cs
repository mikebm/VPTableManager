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
        Rooms.Clear();
        foreach (var user in Settings.IScoredRooms)
        {
            Rooms.Add(
                new(
                    user,
                    saved.FirstOrDefault(r =>
                        r.User.Equals(user, StringComparison.OrdinalIgnoreCase)
                    )
                )
            );
        }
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
    }
}

/// <summary>A gameroom in Setup's list.</summary>
/// <param name="Room">Null when it hasn't been read on this PC.</param>
public sealed record IScoredRoomItem(string User, IScoredRoom? Room)
{
    public string Title => Room?.Name ?? User;

    public string Info =>
        Room == null
            ? "Not read yet"
            : $"iscored.info/{User} · {Room.Games.Count(g => !g.Hidden)} games"
                + (Room.TakesScores ? "" : " · doesn't take scores from apps");
}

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

    /// <summary>The iScored choice in the ⋯ menu.</summary>
    public void RefreshIScored(AppSettings s)
    {
        // A loose table has no vptm.json to keep a choice in, or to say which table it is.
        IScoredAvailable = s.IScoredEnabled && Table is { IsVpx: true, SharedFolder: false };
        if (!IScoredAvailable)
        {
            IScoredChoices = [];
            return;
        }

        var m = Table.Manifest;
        var rooms = IScored.SavedRooms(s);
        var found = rooms.Where(r => IScored.GamesFor(r, m).Count > 0).Select(r => r.Name).ToList();
        IScoredMenuHeader =
            m.IScoredOff ? "iScored: off"
            : found.Count > 0 ? "iScored: " + string.Join(", ", found)
            : "iScored: not in your gamerooms";
        IScoredChoices =
        [
            new(this, "On", !m.IScoredOff),
            new(this, "Off", m.IScoredOff) { Off = true },
            // Games whose owner hasn't said which table they're for, in rooms that don't have this table already.
            .. rooms
                .Where(r => !r.Games.Any(g => !g.Hidden && g.Matches(m.GameId, m.TableFileId)))
                .SelectMany(r =>
                    r.Games.Where(g => !g.Hidden && !g.Disabled && !g.IsTagged)
                        .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(g => new IScoredChoice(
                            this,
                            $"{r.Name}: {g.Name}",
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
