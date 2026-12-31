using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VPTableManager.Models;

namespace VPTableManager.Services;

public sealed record IScoredEntry(string Name, long Score, string Date);

/// <summary>A game in a gameroom.</summary>
public sealed record IScoredGame(int Id, string Name)
{
    public IReadOnlyList<string> Tags { get; init; } = [];
    public bool Hidden { get; init; }
    public bool Locked { get; init; }

    /// <summary>A lower score is better.</summary>
    public bool Ascending { get; init; }

    /// <summary>Best first.</summary>
    public IReadOnlyList<IScoredEntry> Scores { get; init; } = [];

    bool Has(string tag) => Tags.Any(t => t.Trim().Equals(tag, StringComparison.OrdinalIgnoreCase));

    // The tags VPin Studio uses, so a gameroom set up for it works the same here.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Disabled => Has("vps:disabled");

    [System.Text.Json.Serialization.JsonIgnore]
    public bool OneScoreEach => Has("vps:singlescore");

    [System.Text.Json.Serialization.JsonIgnore]
    public bool ManyScoresEach => Has("vps:multiscore");

    /// <summary>The owner said which table it's for, with a link to the Virtual Pinball Spreadsheet.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsTagged => Tags.Any(t => IScored.TableOf(t) != null);

    /// <summary>One of its links is to this table, whichever version.</summary>
    public bool IsFor(string gameId) =>
        gameId.Length > 0 && Tags.Any(t => IScored.TableOf(t)?.Game == gameId);

    /// <summary>One of its links is to this table, and to this version of it unless every version counts.</summary>
    public bool Matches(string gameId, string versionId) =>
        gameId.Length > 0
        && Tags.Select(IScored.TableOf)
            .OfType<(string Game, string Version)>()
            .Any(t =>
                t.Game == gameId
                && (t.Version.Length == 0 || t.Version == versionId || Has("vps:allversions"))
            );
}

/// <summary>A gameroom as last read, kept on disk so its boards show without asking again.</summary>
/// <param name="User">The name in its address (iscored.info/User).</param>
public sealed record IScoredRoom(string User, string Name)
{
    public string RoomId { get; init; } = "";

    /// <summary>Full names; else initials only.</summary>
    public bool LongNames { get; init; } = true;

    /// <summary>Anyone can add a score on its web page.</summary>
    public bool PublicEntry { get; init; }

    /// <summary>Programs can send scores through the API.</summary>
    public bool ApiWrite { get; init; }

    /// <summary>The owner looks at scores from the web page before they show.</summary>
    public bool NeedsApproval { get; init; }
    public DateTime Fetched { get; init; }
    public IReadOnlyList<IScoredGame> Games { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool TakesScores => ApiWrite || PublicEntry;
}

/// <summary>What became of one score.</summary>
/// <param name="Sent">iScored has it.</param>
public sealed record IScoredResult(bool Sent, string Message);

/// <summary>
/// iScored (iscored.info) gamerooms: reading their boards, finding the game that is one of your tables, and adding a
/// score. The API is at iscored.info/api; a refusal from it is a line of text with a normal status code, so answers are
/// always read. Which room settings are on, and adding a score to a room open to everyone but not to the API, go
/// through the requests its web page makes.
/// </summary>
public static partial class IScored
{
    public const string Site = "https://www.iscored.info/";
    public const int MaxName = 25;

    static string Dir => Path.Combine(AppSettings.DataDir, "iscored");
    static readonly Lock CacheLock = new();
    static readonly Dictionary<string, (DateTime Stamp, IScoredRoom? Room)> Cache = new(
        StringComparer.OrdinalIgnoreCase
    );

    // ---- Settings ----

    /// <summary>The gameroom's name out of its address, or as it was typed; null when it can't be one.</summary>
    public static string? UserOf(string text)
    {
        text = text.Trim();
        if (QueryUser().Match(text) is { Success: true } q)
        {
            text = Uri.UnescapeDataString(q.Groups[1].Value.Replace('+', ' '));
        }
        else if (Address().Match(text) is { Success: true } a)
        {
            text = Uri.UnescapeDataString(a.Groups[1].Value);
        }

        text = text.Trim();
        return text.Length is > 0 and <= 100 && text.IndexOfAny(['/', '\\', '?', '#', '&', '=']) < 0
            ? text
            : null;
    }

    /// <summary>iScored takes letters, numbers, spaces and underscores.</summary>
    public static bool IsName(string name) => ValidName().IsMatch(name.Trim());

    /// <summary>"ANN, ANNIE": every way the player enters their name on a machine.</summary>
    public static IReadOnlyList<string> Initials(AppSettings s) =>
        UserProfiles.InitialsOf(s.IScoredInitials);

    /// <summary>Whether this profile's scores can go to iScored.</summary>
    public static bool Sends(Profile p) =>
        p.SendToIScored && IsName(p.Scoreboard) && p.InitialsList.Count > 0;

    /// <summary>What still has to be filled in before a score can be sent; null when nothing is.</summary>
    public static string? Missing(AppSettings s) =>
        s.IScoredRooms.Count == 0 ? "no gameroom has been added"
        : UserProfiles.All(s).Any(Sends) ? null
        : !IsName(UserProfiles.Owner(s).Scoreboard)
            ? "your player name is missing, or has characters iScored doesn't take"
        : "your initials are missing";

    // ---- Which game is a table's ----

    /// <summary>The table a Virtual Pinball Spreadsheet link is to; the version is "" when it isn't to one.</summary>
    internal static (string Game, string Version)? TableOf(string tag)
    {
        var m = SpreadsheetLink().Match(tag.Trim());
        return m.Success
            ? (Uri.UnescapeDataString(m.Groups[1].Value), Uri.UnescapeDataString(m.Groups[2].Value))
            : null;
    }

    /// <summary>
    /// The room's games for a table: by its spreadsheet links, and the one you picked. A pick counts for a game
    /// without a link, or one linked to another version of this table, never one linked to another table.
    /// </summary>
    public static IReadOnlyList<IScoredGame> GamesFor(IScoredRoom room, TableManifest table)
    {
        int? picked = table.IScoredGames?.FirstOrDefault(p =>
            p.Key.Equals(room.User, StringComparison.OrdinalIgnoreCase)
        )
            is { Key: not null } pick
            ? pick.Value
            : null;
        return
        [
            .. room.Games.Where(g =>
                !g.Hidden
                && !g.Disabled
                && (
                    g.Matches(table.GameId, table.TableFileId)
                    || g.Id == picked && (!g.IsTagged || g.IsFor(table.GameId))
                )
            ),
        ];
    }

    // ---- Boards ----

    /// <summary>The gamerooms in Setup, as last read. No network.</summary>
    public static IReadOnlyList<IScoredRoom> SavedRooms(AppSettings s) =>
        [.. s.IScoredRooms.Select(Saved).OfType<IScoredRoom>()];

    static string FileOf(string user) =>
        Path.Combine(
            Dir,
            Uri.EscapeDataString(user.ToLowerInvariant()).Replace("*", "%2A") + ".json"
        );

    static DateTime Stamp(string user) => File.GetLastWriteTimeUtc(FileOf(user));

    static IScoredRoom? Saved(string user)
    {
        lock (CacheLock)
        {
            // The process that ran the game writes the file too, while the lobby is open.
            var stamp = Stamp(user);
            if (Cache.TryGetValue(user, out var kept) && kept.Stamp == stamp)
            {
                return kept.Room;
            }

            IScoredRoom? room;
            try
            {
                room = File.Exists(FileOf(user))
                    ? JsonSerializer.Deserialize<IScoredRoom>(File.ReadAllText(FileOf(user)))
                    : null;
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                return kept.Room; // tried again next time
            }

            Cache[user] = (stamp, room);
            return room;
        }
    }

    static void Save(IScoredRoom room)
    {
        lock (CacheLock)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                SafeFile.WriteAllText(FileOf(room.User), JsonSerializer.Serialize(room));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { /* kept until the app closes */
            }

            Cache[room.User] = (Stamp(room.User), room);
        }
    }

    /// <summary>The boards of a table's games, as last read. No network.</summary>
    public static IReadOnlyList<LeaderboardPage> Pages(AppSettings s, InstalledTable table)
    {
        if (!s.IScoredEnabled || !table.IsVpx || table.Manifest.IScoredOff)
        {
            return [];
        }

        List<LeaderboardPage> pages = [];
        foreach (var room in SavedRooms(s))
        {
            var games = GamesFor(room, table.Manifest);
            foreach (var game in games)
            {
                var title = games.Count > 1 ? $"{room.Name}, {game.Name}" : room.Name;
                pages.Add(
                    new("iScored: " + title, Lines(game), room.Fetched)
                    {
                        Id = $"iscored:{room.User}:{game.Id}",
                        Rows = Rows(game),
                        Note = $"{game.Name} in the iScored gameroom {room.Name}.",
                    }
                );
            }
        }

        return pages;
    }

    const string NoScores = "No scores yet.";

    static IReadOnlyList<ScoreRow> Rows(IScoredGame game) =>
        game.Scores.Count == 0
            ? [new("", NoScores, "", "")]
            :
            [
                .. game
                    .Scores.Take(25)
                    .Select(
                        (x, i) =>
                            new ScoreRow(
                                (i + 1).ToString(CultureInfo.InvariantCulture),
                                x.Name,
                                x.Score.ToString("N0", CultureInfo.InvariantCulture),
                                x.Date.Split(' ')[0]
                            )
                    ),
            ];

    static IReadOnlyList<string> Lines(IScoredGame game)
    {
        if (game.Scores.Count == 0)
        {
            return [NoScores];
        }

        var best = game.Scores.Take(10).ToList();
        var wide = best.Max(x => x.Name.Length);
        return
        [
            .. best.Select(
                (x, i) =>
                    $"{i + 1, 2}  {x.Name.PadRight(wide)}  "
                    + x.Score.ToString("N0", CultureInfo.InvariantCulture).PadLeft(15)
            ),
        ];
    }

    /// <summary>Reads every gameroom in Setup again, except those read in the last minute. Never throws.</summary>
    public static async Task RefreshAsync(AppSettings s, WorldScores.Fetch? fetch = null)
    {
        if (!s.IScoredEnabled)
        {
            return;
        }

        foreach (var user in s.IScoredRooms.ToList())
        {
            if (Saved(user) is { } room && DateTime.Now - room.Fetched < TimeSpan.FromMinutes(1))
            {
                continue;
            }

            try
            {
                await ReadAsync(user, fetch);
            }
            catch (Exception e) when (IsNoAnswer(e))
            { /* the saved copy stays */
            }
        }
    }

    /// <summary>The site didn't answer, or not with what was asked for.</summary>
    internal static bool IsNoAnswer(Exception e) =>
        e is HttpRequestException or OperationCanceledException or InvalidDataException;

    /// <summary>
    /// Reads a gameroom from the site and keeps it. An <see cref="InvalidDataException"/> says why there's none.
    /// </summary>
    public static async Task<IScoredRoom> ReadAsync(string user, WorldScores.Fetch? fetch = null)
    {
        fetch ??= WorldScores.Download;
        var name = Uri.EscapeDataString(user);
        var answer = await fetch($"{Site}roomCommands.php?c=getRoomInfo&user={name}", null);
        var info = Parse(answer) as JsonObject;
        if (info == null && !string.IsNullOrWhiteSpace(answer))
        {
            // Nothing at all is its answer for a name it doesn't know; words are a refusal that may pass.
            throw new HttpRequestException("iScored answered: " + Short(answer));
        }

        if (
            info?["settings"] is not JsonObject settings
            || Text(info["roomID"]) is not { Length: > 0 } id
        )
        {
            throw new InvalidDataException($"iScored has no gameroom called {user}.");
        }

        bool On(string key) => IsTrue(settings[key]);
        IReadOnlyList<IScoredGame>? games = null;
        if (On("apiReadAccess"))
        {
            games = Games(
                Parse(await fetch($"{Site}api/{name}", null)),
                (Parse(await fetch($"{Site}api/{name}/getAllScores", null)) as JsonObject)?[
                    "scores"
                ] as JsonArray
                    ?? Refused
            );
        }

        // Without API access (or when its answer can't be read), what the gameroom's own page shows everyone.
        games ??= Games(
            Parse(
                await fetch(
                    $"{Site}roomCommands.php?c=getAllGamesAndScores&roomID={Uri.EscapeDataString(id)}&user={name}",
                    null
                )
            ),
            null
        );
        if (games == null)
        {
            throw new InvalidDataException(
                $"The gameroom {user} can't be read. Its owner can turn on API read access in iScored's settings."
            );
        }

        var room = new IScoredRoom(
            user,
            Text(settings["roomName"])?.Trim() is { Length: > 0 } title ? title : user
        )
        {
            RoomId = id,
            LongNames = On("longNamesEnabled"),
            PublicEntry = On("publicScoreEntryEnabled"),
            ApiWrite = On("apiWriteAccess"),
            NeedsApproval = On("adminApproval"),
            Fetched = DateTime.Now,
            Games = games,
        };
        Save(room);
        return room;
    }

    /// <summary>The API gave no list of scores: not the same as there being none.</summary>
    static readonly JsonArray Refused = [];

    /// <summary>The games in either form of the list; their scores are in it, or in the API's list of all scores.</summary>
    static IReadOnlyList<IScoredGame>? Games(JsonNode? list, JsonArray? allScores)
    {
        if (list is not JsonArray array || ReferenceEquals(allScores, Refused))
        {
            return null;
        }

        var byGame = allScores?.OfType<JsonObject>().ToLookup(x => Number(x["game"]) ?? 0);
        List<IScoredGame> games = [];
        foreach (var g in array.OfType<JsonObject>())
        {
            if (Number(g["gameID"]) is not { } id || id is <= 0 or > int.MaxValue)
            {
                continue;
            }

            var ascending = IsTrue(g["SortAscending"]);
            var scores = (byGame?[id] ?? (g["scores"] as JsonArray)?.OfType<JsonObject>() ?? [])
                .Select(x =>
                    (Name: Text(x["name"]), Score: Number(x["score"]), Date: Text(x["date"]))
                )
                .Where(x => x.Score != null)
                .Select(x => new IScoredEntry(x.Name ?? "", x.Score!.Value, x.Date ?? ""));
            games.Add(
                new((int)id, Text(g["gameName"]) ?? "")
                {
                    Tags = TagsOf(g["tags"]),
                    Hidden = IsTrue(g["Hidden"]),
                    Locked = IsTrue(g["Locked"]),
                    Ascending = ascending,
                    Scores =
                    [
                        .. ascending
                            ? scores.OrderBy(x => x.Score)
                            : scores.OrderByDescending(x => x.Score),
                    ],
                }
            );
        }

        return games;
    }

    /// <summary>A list, or (from the web page) a list written as text.</summary>
    static IReadOnlyList<string> TagsOf(JsonNode? tags) =>
        (tags as JsonArray ?? Parse(Text(tags) ?? "") as JsonArray)
            ?.Select(Text)
            .OfType<string>()
            .ToList()
        ?? [];

    // ---- Adding a score ----

    /// <param name="initials">Goes in place of the name in a gameroom that takes initials only.</param>
    public static async Task<IScoredResult> SubmitAsync(
        IScoredRoom room,
        IScoredGame game,
        string player,
        string initials,
        long score,
        WorldScores.Fetch? fetch = null
    )
    {
        fetch ??= WorldScores.Download;
        var name = (room.LongNames ? player : initials).Trim();
        if (!IsName(name))
        {
            return new(false, $"iScored doesn't take \"{name}\" as a name");
        }

        if (game.Locked)
        {
            return new(false, "the game is locked");
        }

        var mine = game
            .Scores.Where(x => x.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (mine.Any(x => x.Score == score))
        {
            return new(false, "the score is there already");
        }

        if (game.OneScoreEach && mine.Count > 0)
        {
            return new(false, $"the game takes one score from each player, and {name} has one");
        }

        if (
            !game.ManyScoresEach
            && mine.Any(x => game.Ascending ? x.Score < score : x.Score > score)
        )
        {
            return new(false, $"{name} has a better score there");
        }

        if (!room.TakesScores)
        {
            return new(false, "the gameroom's owner hasn't turned on API write access");
        }

        var value = score.ToString(CultureInfo.InvariantCulture);
        // The API keeps one score for each player, so a game that takes more goes the web page's way when it can.
        if (room.ApiWrite && !(game.ManyScoresEach && room.PublicEntry))
        {
            var answer = await fetch(
                $"{Site}api/{Uri.EscapeDataString(room.User)}/{game.Id}/submitScore",
                new Dictionary<string, string> { ["playerName"] = name, ["score"] = value }
            );
            if ((Parse(answer) as JsonObject)?["submittedScore"] is JsonObject sent)
            {
                return new(
                    true,
                    $"sent as {name}"
                        + (Text(sent["rank"]) is { Length: > 0 } r ? $", rank {r}" : "")
                );
            }

            return TooMany().IsMatch(answer)
                ? throw new HttpRequestException("iScored answered: " + Short(answer))
                : new(false, "iScored refused it: " + Short(answer));
        }

        try
        {
            await fetch(
                $"{Site}roomCommands.php?c=addScore&name={Uri.EscapeDataString(name)}&game={game.Id}&score={value}"
                    + $"&wins=undefined&losses=undefined&roomID={Uri.EscapeDataString(room.RoomId)}"
                    + $"&user={Uri.EscapeDataString(room.User)}",
                new Dictionary<string, string>()
            );
        }
        catch (Exception e) when (room.NeedsApproval && IsNoAnswer(e))
        {
            // It isn't on the board until it's approved, so sending it again could add it twice.
            return new(
                false,
                "iScored didn't answer, so it may or may not have arrived: " + e.Message
            );
        }

        if (room.NeedsApproval)
        {
            return new(true, $"sent as {name}; it shows once the gameroom's owner approves it");
        }

        // The page's request doesn't say whether it worked: the board does.
        try
        {
            var after = await ReadAsync(room.User, fetch);
            return
                after.Games.FirstOrDefault(g => g.Id == game.Id) is { } now
                && now.Scores.Any(x =>
                    x.Score == score
                    && x.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)
                )
                ? new(true, $"sent as {name}")
                : new(false, "it was sent, but isn't on the gameroom's board");
        }
        catch (Exception e) when (IsNoAnswer(e))
        {
            return new(true, $"sent as {name}, but the board couldn't be read to check");
        }
    }

    static string Short(string answer)
    {
        var text = Whitespace().Replace(HtmlTag().Replace(answer, " "), " ").Trim();
        return text.Length == 0 ? "(no reason given)"
            : text.Length > 200 ? text[..200] + "…"
            : text;
    }

    // ---- JSON: numbers and switches come as text as often as not ----

    static JsonNode? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text, new JsonNodeOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            return null; // a refusal, in words
        }
    }

    static string? Text(JsonNode? n) => n is JsonValue v ? v.ToString() : null;

    static long? Number(JsonNode? n) =>
        long.TryParse(
            Text(n),
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out var x
        )
            ? x
            : null;

    static bool IsTrue(JsonNode? n) =>
        string.Equals(Text(n), "true", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"[?&]user=([^&#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex QueryUser();

    [GeneratedRegex(
        @"^(?:https?://)?(?:www\.)?iscored\.info/(?:api/)?([^/?#]+)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex Address();

    [GeneratedRegex(@"^[\p{L}\p{Nd} _]{1,25}$")]
    private static partial Regex ValidName();

    // https://virtualpinballspreadsheet.github.io/?game=9Paf7-CL&fileType=table#GU7EA7ls
    [GeneratedRegex(
        @"^https?://virtualpinballspreadsheet\.[^?]*\?(?:[^#]*&)?game=([^&#]+)[^#]*(?:#(.*))?$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex SpreadsheetLink();

    [GeneratedRegex(@"\brate\b|limit|too many", RegexOptions.IgnoreCase)]
    private static partial Regex TooMany();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
