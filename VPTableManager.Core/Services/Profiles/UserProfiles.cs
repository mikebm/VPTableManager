namespace VPTableManager.Services;

/// <summary>Someone who plays here: whose scores are whose, and what they're sent as.</summary>
public sealed record Profile
{
    /// <summary>"" for the owner, whose details are the settings' own (see <see cref="UserProfiles.Owner"/>).</summary>
    public string Id { get; init; } = "new"; // until UserProfiles.Add gives it one
    public string Name { get; init; } = "";

    /// <summary>Every way they enter their name on a machine, with commas between.</summary>
    public string Initials { get; init; } = "";

    /// <summary>The name on iScored; empty for <see cref="Name"/>.</summary>
    public string ScoreboardName { get; init; } = "";
    public bool SendToIScored { get; init; }

    /// <summary>Their own pinemhi.com account; without one their games aren't sent there.</summary>
    public string PinemhiName { get; init; } = "";
    public string PinemhiCode { get; init; } = "";

    /// <summary>Their HomeTeam player's uuid, or "".</summary>
    public string HomeTeam { get; init; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsOwner => Id == "";

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> InitialsList => UserProfiles.InitialsOf(Initials);

    [System.Text.Json.Serialization.JsonIgnore]
    public string Scoreboard => ScoreboardName.Trim() is { Length: > 0 } s ? s : Name.Trim();
}

/// <summary>
/// The owner and the profiles they added, and who is playing. Changes go into the settings; the caller saves them.
/// </summary>
public static class UserProfiles
{
    public const string GuestId = "guest";

    /// <summary>
    /// Initials as they're compared: in capitals, without dots and spaces, as machines save "Y.J" as "Y J" too.
    /// Ones with nothing else in them are kept as they are.
    /// </summary>
    public static string InitialsKey(string initials)
    {
        var text = initials.Trim().ToUpperInvariant();
        var key = text.Replace(".", "").Replace(" ", "");
        return key == "" ? text : key;
    }

    /// <summary>Every set of initials in a list with commas between, as <see cref="InitialsKey"/> has them.</summary>
    public static IReadOnlyList<string> InitialsOf(string text) =>
        [
            .. text.Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
                .Select(InitialsKey)
                .Distinct(),
        ];

    public static Profile Owner(AppSettings s)
    {
        var name = new[] { s.OwnerName, s.IScoredName }.FirstOrDefault(n => n.Trim() != "") ?? "";
        return new()
        {
            Id = "",
            Name = name.Trim() is { Length: > 0 } n ? n : "Me",
            Initials = s.IScoredInitials,
            // Never the placeholder name: nothing goes to iScored until the player has given one.
            ScoreboardName = s.IScoredName.Trim() is { Length: > 0 } board ? board : name,
            SendToIScored = true,
            HomeTeam = s.OwnerHomeTeam,
        };
    }

    public static IReadOnlyList<Profile> All(AppSettings s) => [Owner(s), .. s.AddedProfiles];

    /// <summary>There's someone besides the owner.</summary>
    public static bool Any(AppSettings s) => s.AddedProfiles.Count > 0;

    /// <summary>Who is playing; null for a guest.</summary>
    public static Profile? Current(AppSettings s) =>
        s.CurrentProfile == GuestId
            ? null
            : s.AddedProfiles.FirstOrDefault(p => p.Id == s.CurrentProfile) ?? Owner(s);

    /// <summary>What's wrong with a profile's details, or null.</summary>
    public static string? Check(AppSettings s, Profile p)
    {
        if (p.Name.Trim() is not { Length: > 0 and <= 30 })
        {
            return "Enter a name of up to 30 characters.";
        }

        if (p.Name.Trim().Equals(ProfilePlayer.GuestName, StringComparison.OrdinalIgnoreCase))
        {
            return "Guest is for visitors: use another name.";
        }

        // The owner may leave theirs empty, as before there were profiles.
        if (!p.IsOwner && p.InitialsList.Count == 0)
        {
            return "Enter the initials they use on the machines.";
        }

        var other = All(s)
            .FirstOrDefault(o => o.Id != p.Id && o.InitialsList.Intersect(p.InitialsList).Any());
        return other != null ? $"{other.Name} already uses those initials."
            : p.SendToIScored && !IScored.IsName(p.Scoreboard)
                ? "iScored takes letters, numbers, spaces and underscores in a name, up to 25."
            : null;
    }

    /// <summary>Adds a checked profile. One removed with its scores kept comes back under its old id.</summary>
    public static Profile Add(AppSettings s, Profile p)
    {
        var old = s.RemovedProfiles.FirstOrDefault(o =>
            o.InitialsList.Intersect(p.InitialsList).Any()
        );
        var added = p with { Id = old?.Id ?? Guid.NewGuid().ToString("N") };
        // New lists: others read them meanwhile.
        s.AddedProfiles = [.. s.AddedProfiles, added];
        s.RemovedProfiles = [.. s.RemovedProfiles.Where(o => o.Id != added.Id)];
        return added;
    }

    public static void Update(AppSettings s, Profile p) =>
        s.AddedProfiles = [.. s.AddedProfiles.Select(o => o.Id == p.Id ? p : o)];

    /// <summary>The caller removes the scores too when they aren't kept (<see cref="PlayStats.RemoveScores"/>).</summary>
    public static void Remove(AppSettings s, string id, bool keepScores)
    {
        if (s.AddedProfiles.FirstOrDefault(p => p.Id == id) is not { } gone)
        {
            return;
        }

        s.AddedProfiles = [.. s.AddedProfiles.Where(p => p.Id != id)];
        if (keepScores)
        {
            // Only what brings the scores back: not their PINemHi code.
            s.RemovedProfiles =
            [
                .. s.RemovedProfiles,
                new()
                {
                    Id = gone.Id,
                    Name = gone.Name,
                    Initials = gone.Initials,
                },
            ];
        }

        if (s.CurrentProfile == id)
        {
            s.CurrentProfile = "";
        }
    }
}
