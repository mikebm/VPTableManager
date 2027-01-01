namespace VPTableManager.Services;

/// <summary>Switching who is playing, HomeTeam's player with it.</summary>
public static class ProfilePlayer
{
    public const string GuestName = "Guest";

    /// <summary>
    /// Makes this profile (or <see cref="UserProfiles.GuestId"/>, or "" for the owner) the current one. The caller
    /// saves the settings. What's wrong when HomeTeam couldn't follow, else null.
    /// </summary>
    public static string? Select(AppSettings s, string id)
    {
        s.CurrentProfile = id;
        return SelectHomeTeam(s);
    }

    /// <summary>VP Table Manager or the lobby was started by hand: the owner is playing again.</summary>
    public static void BackToOwner()
    {
        try
        {
            var s = AppSettings.Load();
            if (s.CurrentProfile == "" || s.Unreadable)
            {
                return;
            }

            if (Select(s, "") is { } problem)
            {
                PlaySession.Log("Profiles: HomeTeam's player wasn't changed: " + problem);
            }

            s.Save();
        }
        catch (Exception e)
        {
            PlaySession.Log("Profiles: couldn't go back to the owner: " + e.Message);
        }
    }

    /// <summary>
    /// Has HomeTeam sign in the current profile's player. A guest, and a profile without a player, get a "Guest"
    /// player: with no default HomeTeam signs in the first one.
    /// </summary>
    public static string? SelectHomeTeam(AppSettings s)
    {
        if (!HomeTeam.IsOn(s) || HomeTeam.Data(s) is not { } data)
        {
            return null;
        }

        try
        {
            var current = UserProfiles.Current(s);
            var players = data.Players();
            bool Known(string id) => id != "" && players.Any(p => p.Uuid == id);
            var uuid = current?.HomeTeam ?? "";
            if (!Known(uuid))
            {
                // Until HomeTeam's players have become profiles, the owner keeps whoever is signed in.
                if (current is { IsOwner: true } && !s.HomeTeamImported)
                {
                    return null;
                }

                uuid = GuestPlayer(data);
            }

            data.SetDefault(uuid);
            return null;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or InvalidOperationException
                        or ArgumentException
                        or System.Text.Json.JsonException
            )
        {
            return e.Message;
        }
    }

    /// <summary>The player HomeTeam starts with, that nobody has named yet.</summary>
    public static bool IsStarter(HomeTeamPlayer p) =>
        p.Name.Equals("PLAYER ONE", StringComparison.OrdinalIgnoreCase)
        && p.Initials.Equals("ONE", StringComparison.OrdinalIgnoreCase);

    /// <summary>HomeTeam players that no profile has yet.</summary>
    public static IReadOnlyList<HomeTeamPlayer> Unlinked(
        AppSettings s,
        IReadOnlyList<HomeTeamPlayer> players
    ) =>
        [
            .. players.Where(p =>
                p.Uuid is { Length: > 0 }
                && p.Name != GuestName
                && !IsStarter(p)
                && UserProfiles.All(s).All(x => x.HomeTeam != p.Uuid)
            ),
        ];

    /// <summary>
    /// The first time HomeTeam is there: its players become the profiles. Player 1 is the owner, filling in what the
    /// owner hasn't given; the others are added when there are no profiles yet. True when the settings changed; the
    /// caller saves them.
    /// </summary>
    public static bool Import(AppSettings s)
    {
        if (s.HomeTeamImported || HomeTeam.Data(s) is not { } data)
        {
            return false;
        }

        try
        {
            data.AddMissingFiles();
            var players = data.Players();
            if (players.Count == 0)
            {
                return false;
            }

            Import(s, players);
            return true;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or System.Text.Json.JsonException
            )
        {
            PlaySession.Log("Profiles: HomeTeam's players couldn't be read: " + e.Message);
            return false;
        }
    }

    public static void Import(AppSettings s, IReadOnlyList<HomeTeamPlayer> players)
    {
        var mine = UserProfiles.InitialsOf(s.IScoredInitials);
        var owners =
            players.FirstOrDefault(p => mine.Contains(UserProfiles.InitialsKey(p.Initials)))
            ?? HomeTeamData.DefaultOf(players);
        if (
            owners is { Uuid.Length: > 0 } first
            && s.OwnerHomeTeam == ""
            && first.Name != GuestName
            && s.AddedProfiles.All(p => p.HomeTeam != first.Uuid)
        )
        {
            s.OwnerHomeTeam = first.Uuid;
            if (!IsStarter(first))
            {
                if (s.OwnerName == "" && s.IScoredName == "")
                {
                    s.OwnerName = first.Name;
                }

                var taken = s.AddedProfiles.SelectMany(p => p.InitialsList);
                if (s.IScoredInitials == "" && !taken.Contains(UserProfiles.InitialsKey(first.Initials)))
                {
                    s.IScoredInitials = first.Initials;
                }
            }
        }

        if (!UserProfiles.Any(s))
        {
            foreach (var p in Unlinked(s, players))
            {
                var profile = new Profile
                {
                    Name = p.Name,
                    Initials = p.Initials,
                    HomeTeam = p.Uuid!,
                };
                // One sharing initials with another stays listed, to be added by hand.
                if (UserProfiles.Check(s, profile) == null)
                {
                    UserProfiles.Add(s, profile);
                }
            }
        }

        s.HomeTeamImported = true;
    }

    /// <summary>The first of a profile's initials that HomeTeam takes (one to three letters), or null.</summary>
    public static string? HomeTeamInitials(Profile p) =>
        p.InitialsList.FirstOrDefault(i => i.Length <= 3 && i.All(char.IsAsciiLetter));

    /// <summary>
    /// Creates a profile's HomeTeam player, or brings theirs up to date, and returns its uuid. Throws with what's
    /// wrong: initials HomeTeam doesn't take, a table running.
    /// </summary>
    /// <param name="name">Null keeps the player's own name.</param>
    /// <param name="adoptFrom">
    /// With no player yet, one with these initials that no profile has is taken up again, with its achievements.
    /// </param>
    public static string Sync(
        HomeTeamData data,
        string uuid,
        string? name,
        string initials,
        string color,
        AppSettings? adoptFrom = null
    )
    {
        var players = data.Players();
        var before = players.FirstOrDefault(p => p.Uuid == uuid && uuid != "");
        if (before == null && adoptFrom != null)
        {
            before = Unlinked(adoptFrom, players)
                .Where(p => p.Initials.Equals(initials, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p =>
                    string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
                )
                .FirstOrDefault();
        }

        var after = new HomeTeamPlayer(
            before?.Uuid,
            (name ?? before?.Name ?? "Me").Trim(),
            initials.Trim().ToUpperInvariant(),
            color,
            before?.IsDefault ?? false
        );
        if (before != after)
        {
            data.Save([new(before, after)], []);
        }

        return before?.Uuid ?? data.Players().First(p => players.All(o => o.Uuid != p.Uuid)).Uuid!;
    }

    static string GuestPlayer(HomeTeamData data)
    {
        string? Find() => data.Players().FirstOrDefault(p => p.Name == GuestName)?.Uuid;
        if (Find() is { Length: > 0 } uuid)
        {
            return uuid;
        }

        Sync(data, "", GuestName, "GST", HomeTeamData.Colors[0]);
        return Find() ?? throw new InvalidOperationException("HomeTeam has no Guest player.");
    }
}
