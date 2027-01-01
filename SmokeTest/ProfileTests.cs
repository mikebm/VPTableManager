using VPTableManager.Services;

namespace SmokeTest;

public sealed class ProfileTests
{
    static AppSettings Settings() => new() { IScoredName = "Mike", IScoredInitials = "MIK, MM" };

    static HighScores.Snapshot Shot(long last, params HighScore[] board) =>
        new("a.nv", board, last);

    static readonly HighScore Factory = new("Grand Champion", "CRL", 300_000);

    [Fact]
    public void The_owner_is_current_until_another_profile_or_guest_is_picked()
    {
        var s = Settings();
        Assert.True(UserProfiles.Current(s)!.IsOwner);
        s.CurrentProfile = UserProfiles.GuestId; // a guest needs no profile of their own
        Assert.Null(UserProfiles.Current(s));
        s.CurrentProfile = "";
        var ann = UserProfiles.Add(s, new Profile { Name = "Ann", Initials = "ann" });
        s.CurrentProfile = ann.Id;
        Assert.Equal("Ann", UserProfiles.Current(s)!.Name);
        s.CurrentProfile = UserProfiles.GuestId;
        Assert.Null(UserProfiles.Current(s));
        s.CurrentProfile = "gone";
        Assert.True(UserProfiles.Current(s)!.IsOwner);
    }

    [Fact]
    public void A_profile_needs_a_name_and_initials_no_other_profile_has()
    {
        var s = Settings();
        Assert.NotNull(UserProfiles.Check(s, new Profile { Name = "", Initials = "ANN" }));
        Assert.NotNull(UserProfiles.Check(s, new Profile { Name = "Ann", Initials = " " }));
        Assert.NotNull(UserProfiles.Check(s, new Profile { Name = "Ann", Initials = "mm" }));
        Assert.Null(UserProfiles.Check(s, new Profile { Name = "Ann", Initials = "ANN" }));
    }

    [Fact]
    public void A_removed_profile_added_again_gets_its_scores_back()
    {
        var s = Settings();
        var ann = UserProfiles.Add(s, new Profile { Name = "Ann", Initials = "ANN" });
        s.CurrentProfile = ann.Id;
        UserProfiles.Remove(s, ann.Id, keepScores: true);
        Assert.True(UserProfiles.Current(s)!.IsOwner);
        Assert.Equal(
            ann.Id,
            UserProfiles.Add(s, new Profile { Name = "Annie", Initials = "ANN" }).Id
        );
    }

    [Fact]
    public void Dots_and_spaces_in_initials_make_no_difference()
    {
        var s = new AppSettings { IScoredInitials = "Y.J" };
        HighScore[] board = [new("First", "Y J", 3_000), new("Second", "WIL", 2_000)];
        Assert.Equal(3_000, GameScores.Best(UserProfiles.Owner(s), board, new PlayStats(), "t.vpx"));
        Assert.NotNull(UserProfiles.Check(s, new Profile { Name = "Ann", Initials = "yj" }));
        Assert.Equal("YJ", ProfilePlayer.HomeTeamInitials(UserProfiles.Owner(s)));
        Assert.Equal(["..."], UserProfiles.InitialsOf("..."));
    }

    [Fact]
    public void Initials_decide_whose_a_listed_score_is_and_unknown_ones_are_ignored()
    {
        var s = Settings();
        UserProfiles.Add(s, new Profile { Name = "Ann", Initials = "ANN" });
        var got = GameScores.Of(
            [Shot(0, Factory)],
            [Shot(0, Factory, new("1st", "ANN", 200_000), new("2nd", "ZZZ", 100_000))],
            UserProfiles.All(s),
            current: null
        );
        var one = Assert.Single(got);
        Assert.Equal(("Ann", 200_000L), (one.Player.Name, one.Score.Score));
    }

    [Fact]
    public void A_score_off_the_list_is_the_current_players_and_a_guests_is_nobodys()
    {
        var s = Settings();
        var all = UserProfiles.All(s);
        var got = GameScores.Of([Shot(0, Factory)], [Shot(5_000, Factory)], all, all[0]);
        var one = Assert.Single(got);
        Assert.Equal(("MIK", 5_000L), (one.Score.Initials, one.Score.Score));
        Assert.Empty(GameScores.Of([Shot(0, Factory)], [Shot(5_000, Factory)], all, null));
    }

    [Fact]
    public void Best_scores_are_kept_apart_for_each_profile()
    {
        var stats = new PlayStats();
        stats.RecordScore("t.vpx", 100);
        stats.RecordScore("t.vpx", 900, "ann");
        stats.RecordScore("t.vpx", 50, "ann");
        Assert.Equal(100, stats.BestScoreOf("t.vpx"));
        Assert.Equal(900, stats.BestScoreOf("t.vpx", "ann"));
        stats.RemoveScores("ann");
        Assert.Equal(0, stats.BestScoreOf("t.vpx", "ann"));
    }

    [Fact]
    public void An_owner_without_initials_keeps_a_score_that_made_the_list()
    {
        var all = UserProfiles.All(new AppSettings());
        var got = GameScores.Of(
            [Shot(0, Factory)],
            [Shot(400_000, Factory, new("1st", "BOB", 400_000))],
            all,
            all[0]
        );
        Assert.Equal(400_000, Assert.Single(got).Score.Score);
    }

    [Fact]
    public void HomeTeams_players_become_the_profiles_the_first_time()
    {
        var s = new AppSettings();
        ProfilePlayer.Import(
            s,
            [
                new("a", "Ann", "ANN", "blue", IsDefault: false),
                new("m", "Mike", "MM", "red", IsDefault: true),
                new("p", "PLAYER ONE", "ONE", "blue", IsDefault: false),
                new("g", ProfilePlayer.GuestName, "GST", "blue", IsDefault: false),
            ]
        );
        Assert.Equal(("Mike", "MM", "m"), (s.OwnerName, s.IScoredInitials, s.OwnerHomeTeam));
        var ann = Assert.Single(s.AddedProfiles);
        Assert.Equal(("Ann", "ANN", "a"), (ann.Name, ann.Initials, ann.HomeTeam));
    }

    [Fact]
    public void HomeTeams_starter_player_is_you_without_taking_its_name()
    {
        var s = Settings();
        ProfilePlayer.Import(s, [new("p", "PLAYER ONE", "ONE", "blue", IsDefault: true)]);
        Assert.Equal(("p", "", "MIK, MM"), (s.OwnerHomeTeam, s.OwnerName, s.IScoredInitials));
        Assert.Empty(s.AddedProfiles);
    }

    [Fact]
    public void A_last_game_from_before_can_be_pulled_in_until_someone_has_it()
    {
        var s = Settings();
        UserProfiles.Add(s, new Profile { Name = "Ann", Initials = "ANN" });
        var all = UserProfiles.All(s);
        var (owner, ann) = (all[0], all[1]);
        var stats = new PlayStats();
        Assert.Equal(500, GameScores.PastScore(Shot(500, Factory), all, owner, stats, "t.vpx"));
        Assert.Null(GameScores.PastScore(Shot(0, Factory), all, owner, stats, "t.vpx"));
        // On the list under Ann's initials: hers already.
        var hers = Shot(400_000, Factory, new HighScore("First", "ANN", 400_000));
        Assert.Null(GameScores.PastScore(hers, all, owner, stats, "t.vpx"));
        stats.RecordScore("t.vpx", 500, ann.Id);
        Assert.Null(GameScores.PastScore(Shot(500, Factory), all, owner, stats, "t.vpx"));
        // Lower than a best they have: nothing to gain.
        stats.RecordScore("t.vpx", 900);
        Assert.Null(GameScores.PastScore(Shot(600, Factory), all, owner, stats, "t.vpx"));
    }

    [Fact]
    public void The_owner_is_the_player_with_their_initials_whoever_played_last()
    {
        var s = Settings();
        ProfilePlayer.Import(
            s,
            [
                new("a", "Ann", "ANN", "blue", IsDefault: true),
                new("m", "Mike", "MM", "red", IsDefault: false),
            ]
        );
        Assert.Equal("m", s.OwnerHomeTeam);
        Assert.Equal("a", Assert.Single(s.AddedProfiles).HomeTeam);
    }

    [Fact]
    public void Guest_is_not_a_profile_name()
    {
        var p = new Profile { Name = "guest", Initials = "GGG" };
        Assert.NotNull(UserProfiles.Check(Settings(), p));
    }

    [Fact]
    public void Each_games_score_is_kept_as_it_holds_still()
    {
        var games = new GameFinals(before: 900);
        void Show(params long[] scores)
        {
            foreach (var score in scores)
            {
                games.Read(score);
                games.Read(score);
                games.Read(score);
            }
        }

        Show(900, 0, 200, 800, 0, 300, 500);
        games.Read(7_000_000); // a reading caught halfway through
        games.Read(500);
        Assert.Equal([800, 500], games.Done());
    }

    [Fact]
    public void A_better_game_than_the_last_is_the_one_recorded()
    {
        var s = Settings();
        var owner = UserProfiles.Current(s)!;
        var scores = GameScores.Of(
            [Shot(0, Factory)],
            [Shot(400, Factory)],
            UserProfiles.All(s),
            owner,
            new LiveSession([900, 400], [])
        );
        Assert.Equal(900, Assert.Single(scores).Score.Score);
    }

    [Fact]
    public void A_scripts_high_score_list_is_read_best_first()
    {
        var scores = HighScores.ScriptScores([
            "[slimer]",
            "Credits=0",
            "HighScore1=100",
            "HighScore1Name=AAA",
            "HighScore2=6670200",
            "HighScore2Name=MBM",
            "HighScore3=0",
            "WaffleScore1=999999999",
            "[other]",
            "Credits=1",
        ]);
        Assert.Equal(
            [("MBM", 6_670_200L), ("AAA", 100L)],
            scores.Select(x => (x.Initials, x.Score))
        );
    }

    [Fact]
    public void Player_ones_part_of_a_game_with_others_is_not_their_game()
    {
        var games = new GameFinals(before: 0);
        foreach (var score in new long[] { 0, 500, -501, 0, 300 })
        {
            games.Read(score);
            games.Read(score);
            games.Read(score);
        }

        Assert.Equal([300], games.Done());
        Assert.True(games.Ends(300));
        Assert.False(games.Ends(999));
    }

    [Fact]
    public void An_entry_pushed_off_the_list_stays_with_whoever_entered_it()
    {
        var s = Settings();
        var owner = UserProfiles.Current(s)!;
        var scores = GameScores.Of(
            [Shot(0, Factory)],
            [Shot(400_000, Factory, new HighScore("First", "BOB", 400_000))],
            UserProfiles.All(s),
            owner,
            new LiveSession([350_000], [new("Second", "BOB", 350_000)])
        );
        Assert.Empty(scores);
    }

    [Fact]
    public void Two_saved_lists_in_one_file_are_neither_tables()
    {
        Assert.Empty(HighScores.ScriptScores(["[a]", "HighScore1=5", "[b]", "HighScore1=9"]));
    }

    [Fact]
    public void A_game_that_ended_is_kept_when_a_two_player_game_follows()
    {
        var games = new GameFinals(before: 0);
        // Start pressed twice at once: player 1's new game at 0 is never seen on its own.
        foreach (
            var score in new long[] { 8_000_000, 8_000_000, 8_000_000, -1, -1, -5_001, -9_001 }
        )
        {
            games.Read(score);
        }

        Assert.Equal([8_000_000], games.Done());
        Assert.True(games.Ends(-9_001));
    }
}
