using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>One of HomeTeam's players.</summary>
/// <param name="Uuid">What their progress is kept under. It never changes. Null for a player being added.</param>
/// <param name="Color">A colour's name or "#RRGGBB".</param>
/// <param name="IsDefault">The game signs them in as player 1.</param>
public sealed record HomeTeamPlayer(
    string? Uuid,
    string Name,
    string Initials,
    string Color,
    bool IsDefault
);

/// <summary>A change to a player: only what differs between the two is written.</summary>
/// <param name="Before">As they were read; null for a player being added.</param>
public sealed record HomeTeamEdit(HomeTeamPlayer? Before, HomeTeamPlayer After);

/// <summary>An achievement of a game, and how far one player is with it.</summary>
/// <param name="Icon">The path of its picture in HomeTeam's folder; "" when it has none.</param>
public sealed record HomeTeamAchievement(
    string Title,
    string Description,
    int Points,
    long Progress,
    long Goal,
    bool Completed,
    DateTime? CompletedAt,
    string Icon
);

/// <summary>One player's score in one game, kept by HomeTeam.</summary>
/// <param name="Uuid">Whose it is; "" for a guest.</param>
public sealed record HomeTeamScore(string Uuid, string Name, long Score, DateTime? Time);

/// <summary>
/// HomeTeam's files: players in hometeam.json, progress in players.json, scores in scores.json. HomeTeam reads them when
/// a table starts and writes them from memory while it runs, so they're only changed under its lock (agent.lock), by
/// the same rules as its dashboard: a copy is kept in data\backups first, and a file that can't be read is never
/// written over.
/// </summary>
public sealed partial class HomeTeamData(string pluginDir, string dataDir)
{
    public const string TableRunning = "A table is running. Close it first, then try again.";

    const string Team = "hometeam",
        Progress = "players",
        Saves = "game_data",
        Scores = "scores";

    /// <summary>The colours HomeTeam knows by name.</summary>
    public static readonly string[] Colors =
    [
        "blue",
        "red",
        "green",
        "yellow",
        "orange",
        "purple",
        "pink",
        "cyan",
        "white",
        "grey",
        "black",
    ];

    // ---- The lock ----

    /// <summary>
    /// The lock on the data folder, held until it's disposed; null while a table runs, which has it. Waits up to
    /// <paramref name="wait"/> for it: HomeTeam lets go a moment after VPX closes.
    /// </summary>
    internal static IDisposable? TryLock(string dataDir, TimeSpan wait = default)
    {
        Directory.CreateDirectory(dataDir);
        var until = DateTime.UtcNow + wait;
        var file = new FileStream(
            Path.Combine(dataDir, "agent.lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.ReadWrite | FileShare.Delete
        );
        while (true)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    file.Lock(0, 1);
                }
                return file;
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                Thread.Sleep(100);
            }
            catch (IOException)
            {
                file.Dispose();
                return null;
            }
        }
    }

    public bool IsTableRunning()
    {
        if (!Directory.Exists(dataDir))
        {
            return false;
        }
        using var got = TryLock(dataDir, Moment);
        return got == null;
    }

    /// <summary>The dashboard has the lock for a moment now and then.</summary>
    static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(500);

    IDisposable Lock(TimeSpan? wait = null) =>
        TryLock(dataDir, wait ?? Moment) ?? throw new InvalidOperationException(TableRunning);

    // ---- Reading and writing the files ----

    string PathOf(string name) => Path.Combine(dataDir, name + ".json");

    /// <summary>A file's contents; empty when there is none.</summary>
    JsonObject Read(string name)
    {
        if (!File.Exists(PathOf(name)))
        {
            return [];
        }
        try
        {
            return JsonNode.Parse(
                    PlayStats.ReadShared(PathOf(name)) ?? "",
                    documentOptions: new() { AllowDuplicateProperties = false }
                ) as JsonObject
                ?? throw new JsonException("it doesn't hold an object");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"HomeTeam's {name}.json can't be read: {e.Message}", e);
        }
    }

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Copies the files to data\backups, then replaces each one, in order.</summary>
    void Write(params (string Name, JsonObject Data)[] files)
    {
        var there = files.Select(f => PathOf(f.Name)).Where(File.Exists).ToList();
        if (there.Count > 0)
        {
            var folder = Path.Combine(
                dataDir,
                "backups",
                DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
            );
            var free = folder;
            for (var n = 2; Directory.Exists(free); n++)
            {
                free = $"{folder}-{n}";
            }
            Directory.CreateDirectory(free);
            foreach (var file in there)
            {
                File.Copy(file, Path.Combine(free, Path.GetFileName(file)));
            }
        }
        foreach (var (name, data) in files)
        {
            var path = PathOf(name);
            File.WriteAllText(path + ".tmp", data.ToJsonString(Indented));
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(path + ".tmp", path, overwrite: true);
                    break;
                }
                catch (Exception e)
                    when (attempt < 20 && e is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(50); // the dashboard is reading it
                }
            }
        }
    }

    /// <summary>
    /// The data files HomeTeam makes the first time a table starts, so players can be set up before that. Nothing is
    /// changed while a table runs.
    /// </summary>
    public void AddMissingFiles()
    {
        using var got = TryLock(dataDir);
        if (got == null)
        {
            return;
        }
        var skeleton = Path.Combine(pluginDir, "data-skeleton");
        foreach (var file in Directory.EnumerateFiles(skeleton, "*.json"))
        {
            var dest = Path.Combine(dataDir, Path.GetFileName(file));
            if (!File.Exists(dest))
            {
                File.Copy(file, dest);
            }
        }
        var team = Read(Team);
        var unnumbered = MembersOf(team).Where(m => Text(m, "uuid") == "").ToList();
        if (unnumbered.Count > 0)
        {
            unnumbered.ForEach(m => m["uuid"] = NewUuid());
            Write((Team, team));
        }
    }

    // ---- Players ----

    /// <summary>The players, in the file's order.</summary>
    public IReadOnlyList<HomeTeamPlayer> Players() =>
        [
            .. MembersOf(Read(Team))
                .Select(m => new HomeTeamPlayer(
                    Text(m, "uuid"),
                    Text(m, "name"),
                    Text(m, "initials").Trim(),
                    ColorText(m["color"]),
                    Flag(m, "default")
                )),
        ];

    /// <summary>The one the game signs in: the default, else the first.</summary>
    public static HomeTeamPlayer? DefaultOf(IReadOnlyList<HomeTeamPlayer> players) =>
        players.FirstOrDefault(p => p.IsDefault) ?? players.FirstOrDefault();

    /// <summary>What's wrong with a player's details, or null.</summary>
    public static string? Check(HomeTeamPlayer p) =>
        p.Name.Trim() is not { Length: > 0 and <= 30 } name || name.Any(char.IsControl)
            ? "Enter a name of up to 30 characters."
        : !InitialsRegex().IsMatch(p.Initials.Trim())
            ? $"{name}'s initials have to be 1 to 3 letters, A to Z."
        : !IsColor(p.Color) ? $"{name}'s colour has to be a name such as blue, or #RRGGBB."
        : null;

    /// <summary>
    /// Adds, changes and removes players. Everything else in the file stays: the dashboard or the lobby may have changed
    /// it meanwhile. Removing a player also removes their progress and saved games. Their scores stay.
    /// </summary>
    public void Save(IReadOnlyList<HomeTeamEdit> edits, IReadOnlyCollection<string> remove)
    {
        var players = edits.Select(e => e.After).ToList();
        if (players.Select(Check).FirstOrDefault(x => x != null) is { } problem)
        {
            throw new ArgumentException(problem);
        }
        if (players.Count(p => p.IsDefault) > 1)
        {
            throw new ArgumentException("Only one player can be player 1.");
        }

        using var _ = Lock();
        var team = Read(Team);
        var members = MemberArray(team);
        foreach (var (before, p) in edits)
        {
            JsonObject? member;
            if (before == null)
            {
                members.Add(member = new JsonObject { ["uuid"] = NewUuid() });
            }
            else if ((member = Find(members, before.Uuid ?? "")) == null)
            {
                continue; // removed in the dashboard meanwhile
            }
            if (p.Name != before?.Name)
            {
                member["name"] = p.Name.Trim();
            }
            if (p.Initials != before?.Initials)
            {
                member["initials"] = p.Initials.Trim().ToUpperInvariant();
            }
            if (p.Color != before?.Color)
            {
                member["color"] = p.Color.Trim();
            }
            if (p.IsDefault && before?.IsDefault != true)
            {
                MakeDefault(members, member);
            }
        }

        // Only needed to remove someone: one that can't be read mustn't stop other changes.
        var progress = remove.Count > 0 ? Read(Progress) : [];
        var saves = remove.Count > 0 ? Read(Saves) : [];
        var (progressChanged, savesChanged) = (false, false);
        foreach (var uuid in remove)
        {
            if (Find(members, uuid) is not { } member)
            {
                continue;
            }
            members.Remove(member);
            progressChanged |= progress.Remove(uuid);
            var id = uuid.Replace("-", "").ToLowerInvariant();
            foreach (
                var key in saves.Select(e => e.Key).Where(k => k.Split('-').Contains(id)).ToList()
            )
            {
                savesChanged |= saves.Remove(key);
            }
        }
        if (members.Count == 0)
        {
            throw new ArgumentException("There has to be at least one player.");
        }

        List<(string, JsonObject)> files = [];
        if (progressChanged)
        {
            files.Add((Progress, progress));
        }
        if (savesChanged)
        {
            files.Add((Saves, saves));
        }
        // Last: if one of the others fails, the player is still there to remove again.
        files.Add((Team, team));
        Write([.. files]);
    }

    /// <summary>
    /// Makes a player the one the next game signs in. Waits a few seconds for a table that is just closing.
    /// </summary>
    public void SetDefault(string uuid)
    {
        // Nothing to change: don't wait for the lock.
        if (Players().Any(p => p.Uuid == uuid && p.IsDefault))
        {
            return;
        }

        using var _ = Lock(TimeSpan.FromSeconds(3));
        var team = Read(Team);
        var members = MemberArray(team);
        var member =
            Find(members, uuid)
            ?? throw new InvalidOperationException("That player isn't in HomeTeam any more.");
        if (Flag(member, "default"))
        {
            return;
        }
        MakeDefault(members, member);
        Write((Team, team));
    }

    /// <summary>HomeTeam doesn't start with two default players, so the others lose it.</summary>
    static void MakeDefault(JsonArray members, JsonObject member)
    {
        foreach (var other in members.OfType<JsonObject>())
        {
            other.Remove("default");
        }
        member["default"] = true;
    }

    static JsonArray MemberArray(JsonObject team)
    {
        if (team["members"] == null)
        {
            team["members"] = new JsonArray();
        }
        return team["members"] is JsonArray members && members.All(m => m is JsonObject)
            ? members
            : throw new InvalidDataException("HomeTeam's hometeam.json has no list of players.");
    }

    static IEnumerable<JsonObject> MembersOf(JsonObject team) =>
        MemberArray(team).OfType<JsonObject>();

    static JsonObject? Find(JsonArray members, string uuid) =>
        members
            .OfType<JsonObject>()
            .FirstOrDefault(m =>
                uuid != "" && Text(m, "uuid").Equals(uuid, StringComparison.OrdinalIgnoreCase)
            );

    /// <summary>A random (version 4) one: the game ignores others.</summary>
    static string NewUuid() => Guid.NewGuid().ToString("D");

    static bool IsColor(string color) =>
        Colors.Contains(color.Trim(), StringComparer.OrdinalIgnoreCase)
        || color.Trim().Equals("gray", StringComparison.OrdinalIgnoreCase)
        || HexRegex().IsMatch(color.Trim());

    /// <summary>A colour as text: HomeTeam also takes three numbers.</summary>
    static string ColorText(JsonNode? color) =>
        color is JsonArray { Count: 3 } rgb
        && rgb.All(c => c is JsonValue v && v.TryGetValue<byte>(out _))
            ? "#" + string.Concat(rgb.Select(c => ((byte)c!).ToString("X2")))
        : color is JsonValue value && value.TryGetValue<string>(out var text) && text != "" ? text
        : Colors[0];

    // ---- Achievements and scores ----

    /// <summary>
    /// A game's achievements with one player's progress, or an empty list when HomeTeam has none for it. The ones they
    /// have come first, newest first, then the ones they've started, then the rest.
    /// </summary>
    public IReadOnlyList<HomeTeamAchievement> Achievements(string title, string uuid) =>
        Achievements(title, uuid, Read(Progress));

    /// <summary>
    /// The default player's achievements in each of these games, reading the progress once for all of them.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<HomeTeamAchievement>> DefaultPlayers(
        IEnumerable<string> titles
    )
    {
        if (DefaultOf(Players()) is not { Uuid: { } uuid })
        {
            return new Dictionary<string, IReadOnlyList<HomeTeamAchievement>>();
        }
        var progress = Read(Progress);
        return titles.Distinct().ToDictionary(t => t, t => Achievements(t, uuid, progress));
    }

    IReadOnlyList<HomeTeamAchievement> Achievements(string title, string uuid, JsonObject progress)
    {
        var file = Path.Combine(pluginDir, "agent", "achievements", title + ".json");
        if (!File.Exists(file))
        {
            return [];
        }
        var descriptors =
            (JsonNode.Parse(File.ReadAllText(file)) as JsonObject)?["achievement_descriptors"]
            as JsonArray;
        // Player ids are written in lower case, but a file edited by hand may have another.
        var mine =
            progress
                .FirstOrDefault(e => e.Key.Equals(uuid, StringComparison.OrdinalIgnoreCase))
                .Value as JsonObject;
        var icons = Icons(title);
        var done = (mine?[title] as JsonObject)?["achievements"] as JsonObject;
        return
        [
            .. (descriptors ?? [])
                .OfType<JsonObject>()
                .Select(d =>
                {
                    var p = done?[Text(d, "key")] as JsonObject;
                    return new HomeTeamAchievement(
                        Text(d, "achievement_title"),
                        Text(d, "description"),
                        (int)Number(d, "points"),
                        p == null ? 0 : Number(p, "progress"),
                        Number(d, "progress_max"),
                        p != null && Flag(p, "completed"),
                        p == null ? null : Time(p, "completed_at"),
                        icons.GetValueOrDefault(Text(d, "category"), "")
                    );
                })
                .OrderBy(a =>
                    a.Completed ? 0
                    : a.Progress > 0 ? 1
                    : 2
                )
                .ThenByDescending(a => a.CompletedAt)
                .ThenByDescending(a =>
                    a.Completed || a.Goal <= 0 ? 0 : (double)a.Progress / a.Goal
                ),
        ];
    }

    /// <summary>The picture of each kind of achievement in a game. HomeTeam has none for a few games.</summary>
    Dictionary<string, string> Icons(string title)
    {
        var folder = Path.Combine(pluginDir, "agent", "icons");
        try
        {
            var index = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, title + ".json")));
            return (index as JsonObject)?["categories"] is JsonObject all
                ? all.Where(e => e.Value is JsonValue v && v.TryGetValue<string>(out _))
                    .ToDictionary(
                        e => e.Key,
                        e => Path.Combine(folder, title, Path.GetFileName((string)e.Value!))
                    )
                : [];
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or ArgumentException
            )
        {
            return []; // the list is shown without pictures
        }
    }

    /// <summary>A game's scores, best first, without the games that were given up. Guests have no name.</summary>
    public IReadOnlyList<HomeTeamScore> ScoresFor(string title) =>
        [
            .. (Read(Scores)["scores"] as JsonArray ?? [])
                .OfType<JsonObject>()
                .Where(r => Text(r, "game_title") == title && Flag(r, "complete"))
                .Select(r => new HomeTeamScore(
                    Text(r, "user_uuid"),
                    Text(r, "name").Trim(),
                    Number(r, "score"),
                    Time(r, "time")
                ))
                .OrderByDescending(r => r.Score),
        ];

    /// <summary>When the players or their progress were last written: the cards show both.</summary>
    public (DateTime Team, DateTime Progress) Stamp() =>
        (File.GetLastWriteTimeUtc(PathOf(Team)), File.GetLastWriteTimeUtc(PathOf(Progress)));

    /// <summary>When progress or scores were last written, or null.</summary>
    public DateTime? Changed() =>
        new[] { Progress, Scores }
            .Select(PathOf)
            .Where(File.Exists)
            .Select(f => (DateTime?)File.GetLastWriteTime(f))
            .Max();

    static string Text(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";

    static bool Flag(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    static long Number(JsonObject o, string key) =>
        o[key] is not JsonValue v ? 0
        : v.TryGetValue<long>(out var whole) ? whole
        : v.TryGetValue<double>(out var real) ? (long)real
        : 0;

    static DateTime? Time(JsonObject o, string key) =>
        DateTime.TryParse(
            Text(o, key),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out var at
        )
            ? at.ToLocalTime()
            : null;

    [GeneratedRegex("^[A-Za-z]{1,3}$")]
    private static partial Regex InitialsRegex();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexRegex();
}
