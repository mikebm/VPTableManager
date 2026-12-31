using VPTableManager.Models;
using VPTableManager.Services;

/// <summary>iScored: gameroom addresses, which game is a table's, which scores are yours, and sending. No network.</summary>
public class IScoredTests
{
    const string Refusal = "Sorry, this user does not have API access enabled.";

    readonly List<(string Url, IReadOnlyDictionary<string, string>? Form)> _asked = [];

    // A gameroom as the site gives it: ids and switches as text, scores in a list of their own.
    WorldScores.Fetch Site(
        string read = "TRUE",
        string write = "TRUE",
        string open = "TRUE",
        string? answer = null
    ) =>
        (url, form) =>
        {
            _asked.Add((url, form));
            const string games = """
                [{"gameName":"Attack from Mars","gameID":"10","Hidden":"FALSE","Locked":"","tags":["https://virtualpinballspreadsheet.github.io/?game=9Paf7-CL&fileType=table#GU7EA7ls"]},
                 {"gameName":"Addams","gameID":"11","Hidden":"","Locked":"","tags":["https://virtualpinballspreadsheet.github.io/games?game=aT_GONvw#Wq40ng8f","vps:allVersions"]},
                 {"gameName":"Old one","gameID":"12","Hidden":"","Locked":"TRUE","tags":[]},
                 {"gameName":"Off","gameID":"13","Hidden":"","Locked":"","tags":["https://virtualpinballspreadsheet.github.io/?game=off","vps:disabled"]}]
                """;
            return Task.FromResult(
                url.Contains("getRoomInfo")
                    ? url.EndsWith("user=nobody")
                        ? ""
                        : $$"""{"roomID":"7","settings":{"roomName":"My Arcade","apiReadAccess":"{{read}}","apiWriteAccess":"{{write}}","publicScoreEntryEnabled":"{{open}}","longNamesEnabled":"TRUE","adminApproval":"FALSE"} }"""
                    : url.EndsWith("/submitScore")
                        ? answer
                            ?? """{"gameName":"x","scores":[],"submittedScore":{"name":"Mike","rank":"2","score":"900"}}"""
                        : url.EndsWith("/getAllScores")
                            ? """{"scores":[{"name":"Mike","game":10,"score":500,"date":"2026-01-02 03:04:05"},{"name":"ANN","game":10,"score":1000,"date":""}]}"""
                            : url.Contains("getAllGamesAndScores")
                                ? """[{"gameID":10,"gameName":"Attack from Mars","tags":"[\"https://virtualpinballspreadsheet.github.io/?game=9Paf7-CL\"]","scores":[{"name":"ANN","score":1000}]}]"""
                                : url.EndsWith("/api/Room")
                                    ? games
                                    : ""
            );
        };

    static IScoredRoom Read(string user, WorldScores.Fetch site) =>
        IScored.ReadAsync(user, site).GetAwaiter().GetResult();

    static TableManifest Table(string game, string version = "") =>
        new() { GameId = game, TableFileId = version };

    [Theory]
    [InlineData("https://www.iScored.info/Syd", "Syd")]
    [InlineData("iscored.info/My%20Room/", "My Room")]
    [InlineData("https://www.iScored.info?mode=public&user=Syd", "Syd")]
    [InlineData(" Syd ", "Syd")]
    [InlineData("https://example.com/Syd", null)]
    [InlineData("", null)]
    public void Address(string typed, string? user) => Assert.Equal(user, IScored.UserOf(typed));

    [Fact]
    public void GamesAreFoundByTheirLinks()
    {
        var room = Read("Room", Site());
        string[] For(TableManifest t) => [.. IScored.GamesFor(room, t).Select(g => g.Name)];

        Assert.Equal("My Arcade", room.Name);
        Assert.Equal(["Attack from Mars"], For(Table("9Paf7-CL", "GU7EA7ls")));
        Assert.Empty(For(Table("9Paf7-CL", "another"))); // the link is to one version
        Assert.Equal(["Addams"], For(Table("aT_GONvw", "another"))); // every version counts
        Assert.Empty(For(Table("off")));
        Assert.Empty(For(Table("")));

        var picked = Table("x");
        picked.IScoredGames = new() { ["room"] = 12 };
        Assert.Equal(["Old one"], For(picked));
        picked.IScoredGames = new() { ["room"] = 10 }; // its link says it's another table
        Assert.Empty(For(picked));

        var other = Table("9Paf7-CL", "another");
        other.IScoredGames = new() { ["room"] = 10 }; // your version, by your choice
        Assert.Equal(["Attack from Mars"], For(other));
    }

    [Fact]
    public void ScoresAreReadBestFirst()
    {
        var game = Read("Room", Site()).Games[0];
        Assert.Equal(["ANN", "Mike"], game.Scores.Select(x => x.Name));

        // Without API access, from what the gameroom's page shows.
        game = Read("Room", Site(read: "FALSE")).Games.Single();
        Assert.Equal(1000, game.Scores.Single().Score);
        Assert.True(game.Matches("9Paf7-CL", "any"));

        Assert.Throws<InvalidDataException>(() => Read("nobody", Site()));
    }

    IScoredResult Send(WorldScores.Fetch site, long score, int game = 0, string name = "Mike")
    {
        var room = Read("Room", site);
        _asked.Clear();
        return IScored
            .SubmitAsync(room, room.Games[game], name, "MIK", score, site)
            .GetAwaiter()
            .GetResult();
    }

    [Fact]
    public void ABetterScoreIsSent()
    {
        var result = Send(Site(), 900);
        Assert.True(result.Sent, result.Message);
        var (url, form) = Assert.Single(_asked);
        Assert.Equal("https://www.iscored.info/api/Room/10/submitScore", url);
        Assert.Equal("Mike", form!["playerName"]);
        Assert.Equal("900", form["score"]);
    }

    [Fact]
    public void WhatShouldNotGoIsNotSent()
    {
        Assert.False(Send(Site(), 400).Sent); // a better one is there
        Assert.False(Send(Site(), 500).Sent); // that one is there
        Assert.False(Send(Site(), 900, game: 2).Sent); // locked
        Assert.False(Send(Site(), 900, name: "M&M").Sent);
        Assert.False(Send(Site(write: "FALSE", open: "FALSE"), 900).Sent);
        Assert.Empty(_asked);
    }

    [Fact]
    public void ARefusalIsNotTakenForSuccess()
    {
        var result = Send(Site(answer: Refusal), 900);
        Assert.False(result.Sent);
        Assert.Contains(Refusal, result.Message);

        // The page's own request gives no answer: a score that isn't on the board afterwards wasn't taken.
        Assert.False(Send(Site(write: "FALSE"), 900).Sent);
        Assert.Contains("c=addScore&name=Mike&game=10&score=900", _asked[0].Url);
    }

    [Fact]
    public void AMissingListOfScoresIsNotAnEmptyBoard()
    {
        var site = Site();
        var room = Read(
            "Room",
            (url, form) =>
                url.EndsWith("/getAllScores") ? Task.FromResult(Refusal) : site(url, form)
        );
        Assert.Equal(1000, room.Games.Single().Scores.Single().Score); // from the gameroom's page
    }

    [Fact]
    public void AnAnswerThatNeverCameIsNotSentAgainWhereItNeedsApproval()
    {
        var room = Read("Room", Site(write: "FALSE")) with { NeedsApproval = true };
        WorldScores.Fetch dead = (_, _) => throw new HttpRequestException("no answer");
        IScoredResult Try(IScoredRoom r) =>
            IScored.SubmitAsync(r, r.Games[0], "Mike", "MIK", 900, dead).GetAwaiter().GetResult();

        Assert.False(Try(room).Sent);
        // Without approval the board shows whether it arrived, so it can be tried again.
        Assert.Throws<HttpRequestException>(() => Try(room with { NeedsApproval = false }));
    }

    [Fact]
    public void AScoreThatCouldNotGoIsSentLater()
    {
        var dir = Path.Combine(AppSettings.DataDir, "iscored", "unsent");
        int Kept() => Directory.Exists(dir) ? Directory.GetFiles(dir).Length : 0;
        Assert.Equal(0, Kept());
        var s = new AppSettings { IScoredEnabled = true, IScoredRooms = ["Room"] };
        var parcel = new IScoredParcel(
            "Room",
            "Mike",
            "afm.vpx",
            DateTime.UtcNow,
            [new("First Place", "MIK", 700), new("Grand Champion", "MIK", 900)]
        )
        {
            GameId = "9Paf7-CL",
            TableFileId = "GU7EA7ls",
        };
        List<string> log = [];
        List<double> waits = [];
        WorldScores.Fetch dead = (_, _) => throw new HttpRequestException("no answer");
        int Posts() => _asked.Count(a => a.Url.EndsWith("/submitScore"));

        var sent = IScoredOutbox
            .SendAsync(
                [parcel],
                log.Add,
                dead,
                t =>
                {
                    Assert.Equal(1, Kept()); // on disk while it's tried
                    waits.Add(t.TotalSeconds);
                    return Task.CompletedTask;
                }
            )
            .GetAwaiter()
            .GetResult();
        Assert.False(sent);
        Assert.Equal([5, 65], waits);
        Assert.Equal(1, Kept());

        void Resend(WorldScores.Fetch site) =>
            IScoredOutbox.ResendAsync(s, log.Add, site).GetAwaiter().GetResult();
        Resend(dead);
        Assert.Equal(1, Kept());
        s.IScoredEnabled = false;
        Resend(Site());
        Assert.Equal((0, 1), (Posts(), Kept())); // switched off: nothing goes, nothing's lost
        s.IScoredEnabled = true;
        Resend(Site());
        Assert.Equal((1, 0), (Posts(), Kept()));
        Assert.Equal("900", _asked.Single(a => a.Form != null).Form!["score"]);
        Resend(Site());
        Assert.Equal(1, Posts());

        // A gameroom you've removed gets nothing.
        IScoredOutbox
            .SendAsync([parcel], log.Add, dead, _ => Task.CompletedTask)
            .GetAwaiter()
            .GetResult();
        s.IScoredRooms = [];
        Resend(Site());
        Assert.Equal((1, 0), (Posts(), Kept()));
    }

    [Fact]
    public void OnlyYourNewScoresCount()
    {
        List<HighScore> before =
        [
            new("Grand Champion", "SLL", 3000),
            new("First Place", "MIK", 1000),
        ];
        List<HighScore> after =
        [
            new("Grand Champion", "SLL", 3000),
            new("First Place", "mik", 2000),
            new("Second Place", "ANN", 1500),
            new("Third Place", "MIK", 1000), // moved down, not new
            new("Buy-In #1", "MIK", 9000),
        ];
        var added = IScoredSession.Added(before, after);
        Assert.Equal([1500, 2000], added.Select(x => x.Score));
        Assert.Equal([2000], IScoredSession.Mine(added, ["MIK"]).Select(x => x.Score));
        Assert.Empty(IScoredSession.Added(after, after));
    }

    [Fact]
    public void LastScore_is_the_one_player_games_score()
    {
        const string map = """
            {"_metadata":{},"game_state":{"player_count":{"start":0,"encoding":"int"},
            "scores":[{"start":1,"encoding":"bcd","length":2},{"start":3,"encoding":"bcd","length":2}]}}
            """;
        Assert.Equal(1234, HighScores.DecodeLastScore(map, null, [1, 0x12, 0x34, 0, 0]));
        Assert.Equal(0, HighScores.DecodeLastScore(map, null, [2, 0x12, 0x34, 0x56, 0x78]));
    }
}
