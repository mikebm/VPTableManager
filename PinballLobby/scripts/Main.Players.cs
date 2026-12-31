using Godot;
using VPTableManager.Lobby;
using VPTableManager.Services;

namespace PinballLobby;

// "Who is playing?": before a table that HomeTeam covers starts, when it has more than one player. It uses the table
// list's panel, so everything that moves through that list moves through the players, and playing picks one.
public partial class Main
{
    IReadOnlyList<HomeTeamPlayer> _players = []; // empty: not asking
    int _player;
    string _playersFor = ""; // the table that's about to start
    string _playNowAsIs = ""; // the player couldn't be changed for this table: the next press plays it without asking

    /// <summary>The players are up.</summary>
    public bool PickingPlayer => _players.Count > 0;
    bool _pickingProfile; // the list is the profiles: picking one starts nothing

    /// <summary>Shows the profiles, and Guest, the current one first.</summary>
    public void AskProfile()
    {
        CheckProfiles();
        var s = Settings;
        if (PickingPlayer || Shown.Count == 0)
        {
            return;
        }

        var current = UserProfiles.Current(s)?.Id ?? UserProfiles.GuestId;
        _players =
        [
            .. UserProfiles
                .All(s)
                .Select(p => (p.Id, p.Name))
                .Append((Id: UserProfiles.GuestId, Name: ProfilePlayer.GuestName))
                .OrderBy(p => p.Id == current ? 0 : 1)
                .Select(p => new HomeTeamPlayer(p.Id, p.Name, "", "", IsDefault: false)),
        ];
        _pickingProfile = true;
        _player = 0;
        _playersFor = Shown[Selected].Id;
        PlayersChanged();
    }

    /// <summary>The manager may have switched who is playing, or changed the profiles, while the lobby is open.</summary>
    void CheckProfiles()
    {
        if (!Settings.ReloadProfiles())
        {
            return;
        }

        if (PickingPlayer && _pickingProfile)
        {
            ClosePlayers();
        }

        _scores.ForgetAll();
        if (Shown.Count > 0)
        {
            _scores.Show(Shown[Selected]);
        }

        ShowHint();
    }

    async Task UseProfileAsync()
    {
        var id = _players[_player].Uuid ?? "";
        ClosePlayers();
        _launching = true; // nothing else until it's saved
        try
        {
            var path = Settings.SourcePath ?? AppSettings.DefaultPath;
            var (problem, owners) = await Task.Run(() =>
            {
                // Read afresh: the manager saves this file too.
                var saved = AppSettings.LoadFrom(path);
                var wrong = ProfilePlayer.Select(saved, id);
                saved.Save();
                return (wrong, saved.OwnerHomeTeam);
            });
            Settings.CurrentProfile = id;
            Settings.OwnerHomeTeam = owners;
            _scores.ForgetAll(); // the best score and achievements shown are theirs
            if (Shown.Count > 0)
            {
                _scores.Show(Shown[Selected]);
            }

            if (problem != null)
            {
                ShowError("HomeTeam's player wasn't changed: " + problem);
            }
        }
        catch (Exception e)
        {
            ShowError("Couldn't change who is playing: " + e.Message);
        }

        _launching = false;
        ShowHint();
    }

    /// <summary>Shows the players for this table. False when there's nothing to ask.</summary>
    public bool AskPlayer(LobbyTable t)
    {
        if (_playNowAsIs == t.Id)
        {
            _playNowAsIs = "";
            return false;
        }

        _pickingProfile = false;
        _players = HomeTeam.PlayersToAsk(Settings, t.Source.Manifest);
        if (!PickingPlayer)
        {
            return false;
        }

        _player = 0; // the one who played last
        _playersFor = t.Id;
        PlayersChanged();
        return true;
    }

    public void ClosePlayers()
    {
        _players = [];
        // A laser resting on a side cabinet as the panel goes mustn't pick it: it has to move first.
        if (_ray != null)
        {
            _aimAtSelect = -_ray.GlobalBasis.Z;
        }

        PlayersChanged();
    }

    void PlayersChanged()
    {
        _flashTime = 0; // a flash still fading would sit on the panel
        _flash.Visible = false;
        // A button held across the change would keep scrolling under its old meaning.
        _cabinetHeld.RemoveWhere(a => a != CabinetAction.Leave);
        UpdateList();
    }

    void MovePlayer(int steps)
    {
        var n = _players.Count;
        _player = ((_player + steps) % n + n) % n;
        UpdateList();
    }

    /// <summary>Another table is selected (the list was rebuilt): it isn't the one that was about to start.</summary>
    void PlayersFollowSelection()
    {
        var id = Shown.Count > 0 ? Shown[Selected].Id : "";
        if (PickingPlayer && id != _playersFor)
        {
            _players = [];
        }

        if (_playNowAsIs != id)
        {
            _playNowAsIs = "";
        }
    }

    /// <summary>Has HomeTeam sign in the picked player. False, with the reason shown, when that didn't work.</summary>
    public async Task<bool> UsePlayerAsync(LobbyTable t)
    {
        var player = _players[_player];
        var settings = Settings;
        string? problem = null;
        if (!player.IsDefault)
        {
            _launching = true; // nothing else until it's saved
            try
            {
                await Task.Run(() => HomeTeam.Data(settings)?.SetDefault(player.Uuid!));
                _scores.ForgetAll(); // the achievements shown are the player's
            }
            catch (Exception e)
            {
                GD.PushWarning($"Home Team player: {e.Message}");
                problem = e.Message;
            }

            _launching = false;
            if (_closing)
            {
                return false;
            }
        }

        ClosePlayers();
        if (problem == null)
        {
            return true;
        }

        _playNowAsIs = t.Id;
        ShowError(
            $"Couldn't change the player to {player.Name}: {problem} Play again to start without changing it."
        );
        return false;
    }

    /// <summary>The players in the panel's rows, the picked one in the middle.</summary>
    void ShowPlayers()
    {
        for (var row = 0; row < ListRows; row++)
        {
            var i = _player + row - ListRows / 2;
            Fit(_listRows[row], i >= 0 && i < _players.Count ? _players[i].Name : "", 40);
        }

        Fit(_listTitle, "WHO IS PLAYING?", 42);
        var pick = _pickingProfile ? "pick" : "play";
        _listHelp.Text =
            _vr ? $"Stick ↑ ↓ move · Trigger {pick} · Menu back"
            : _onCabinet ? $"Flippers move · Start {pick} · Exit back"
            : $"↑ ↓ move · Enter {pick} · Esc back";
    }
}
