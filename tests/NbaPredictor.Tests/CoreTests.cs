using NbaPredictor.Core;
using NbaPredictor.Core.Injuries;

namespace NbaPredictor.Tests;

public class NameTests
{
    [Theory]
    [InlineData("Nikola Jokić", "nikola jokic")]
    [InlineData("Jokic, Nikola", "nikola jokic")]
    [InlineData("Porter Jr., Michael", "michael porter")]
    [InlineData("Shai Gilgeous-Alexander", "shai gilgeous alexander")]
    [InlineData("De'Aaron Fox", "deaaron fox")]
    public void Normalises_every_spelling(string input, string expected) => Assert.Equal(expected, Settings.NormName(input));

    [Fact]
    public void CleanText_strips_control_chars_and_caps_length()
    {
        var s = Settings.CleanText("a\u0000b" + new string('x', 1000), 50);
        Assert.Equal(50, s.Length);
        Assert.DoesNotContain('\u0000', s);
    }
}

public class StatusParserTests
{
    [Theory]
    [InlineData("Embiid has been ruled out for Friday's game", "out")]
    [InlineData("Curry (ankle) is questionable vs. LAL", "questionable")]
    [InlineData("Tatum upgraded to probable", "probable")]
    [InlineData("Morant downgraded to out", "out")]
    [InlineData("Butler will play tonight", "available")]
    [InlineData("Brunson is a game-time decision", "questionable")]
    [InlineData("Great dunk by Edwards", null)]
    public void Reads_status_from_blurbs(string text, string? expected) => Assert.Equal(expected, StatusParser.Parse(text));
}

public class NbaReportTests
{
    static readonly DateTimeOffset When = new(2026, 12, 10, 17, 0, 0, TimeSpan.FromHours(-5));

    [Theory]
    [InlineData("08:00 (ET)   POR@DAL   Portland Trail Blazers   Holiday, Jrue   Out   Injury/Illness - Right Calf", "Jrue Holiday", "out")]
    [InlineData("   Lillard,Damian   Questionable   Injury/Illness - Right Calf Injury", "Damian Lillard", "questionable")]
    [InlineData("   Porter Jr., Michael   Available   ", "Michael Porter Jr.", "available")]
    public void Parses_report_rows(string line, string name, string status)
    {
        var item = Assert.Single(NbaReportSource.ParseLine(line, When));
        Assert.Equal(name, item.PlayerName);
        Assert.Equal(status, item.Status);
    }

    [Fact]
    public void Ignores_header_rows() =>
        Assert.Empty(NbaReportSource.ParseLine("Game Date   Game Time   Matchup   Team   Player Name   Current Status", When));

    [Fact]
    public void Builds_report_urls_in_eastern_12h_format() =>
        Assert.EndsWith("Injury-Report_2026-12-10_05_15PM.pdf", NbaReportSource.UrlFor(new DateTime(2026, 12, 10, 17, 15, 0)));
}

public class XParsingTests
{
    static Roster MakeRoster() => new(new[]
    {
        new Player(1, "Joel Embiid", "joel embiid", "PHI", 34, 6, 4, 1, 100),
        new Player(2, "Tyrese Maxey", "tyrese maxey", "PHI", 37, 4, 3, 1, 80),
        new Player(3, "Jalen Williams", "jalen williams", "OKC", 33, 3, 2, 1, 50),
        new Player(4, "Jaylin Williams", "jaylin williams", "OKC", 15, 1, 0.3, 1, 8),
    });

    [Fact]
    public void Splits_one_post_into_one_item_per_player()
    {
        var items = XSource.ParseTweet(MakeRoster(), "Joel Embiid has been ruled out. Tyrese Maxey is questionable.", DateTimeOffset.UtcNow);
        Assert.Collection(items,
            a => { Assert.Equal("Joel Embiid", a.PlayerName); Assert.Equal("out", a.Status); },
            b => { Assert.Equal("Tyrese Maxey", b.PlayerName); Assert.Equal("questionable", b.Status); });
    }

    [Fact]
    public void Never_guesses_from_a_last_name_alone() =>
        Assert.Empty(XSource.ParseTweet(MakeRoster(), "Williams is out tonight", DateTimeOffset.UtcNow));

    [Fact]
    public void Ignores_posts_without_a_status() =>
        Assert.Empty(XSource.ParseTweet(MakeRoster(), "Joel Embiid with 40 points tonight", DateTimeOffset.UtcNow));
}

public class ModelTests
{
    [Fact]
    public void Elo_prob_is_symmetric_and_sane()
    {
        Assert.Equal(0.5, Elo.Prob(0), 6);
        Assert.Equal(1.0, Elo.Prob(100) + Elo.Prob(-100), 6);
        Assert.InRange(Elo.Prob(100), 0.63, 0.65);
    }

    [Fact]
    public void Logistic_recovers_known_coefficients()
    {
        var rng = new Random(7);
        var xs = new List<double[]>();
        var ys = new List<int>();
        for (var i = 0; i < 20000; i++)
        {
            double a = rng.NextDouble() * 4 - 2, b = rng.NextDouble() * 4 - 2;
            xs.Add([a, b]);
            ys.Add(rng.NextDouble() < Logistic.Sigmoid(0.3 + 1.2 * a - 0.7 * b) ? 1 : 0);
        }
        var lr = new Logistic().Fit(xs, ys, l2: 0.0);
        Assert.Equal(1.2, lr.W[0], 1);
        Assert.Equal(-0.7, lr.W[1], 1);
        Assert.Equal(0.3, lr.B, 1);
    }

    [Fact]
    public void Metrics_match_hand_calculation()
    {
        var s = Metrics.Score([1, 0], [0.8, 0.4]);
        Assert.Equal(1.0, s.Accuracy);
        Assert.Equal((0.04 + 0.16) / 2, s.Brier, 4);
    }

    [Fact]
    public void Elo_winner_gains_what_loser_loses()
    {
        var games = new[] { new Game("1", new DateOnly(2024, 11, 1), 2024, "BOS", "NYK", 110, 100) };
        var (_, ratings, _) = Elo.Run(games);
        Assert.True(ratings["BOS"] > Settings.EloMean);
        Assert.Equal(2 * Settings.EloMean, ratings["BOS"] + ratings["NYK"], 6);
    }
}

public class CsvTests
{
    [Fact]
    public void Round_trips_quotes_and_commas()
    {
        var path = Path.GetTempFileName();
        Csv.Write(path, ["a", "b"], [new object[] { "x, \"y\"", 1.5 }]);
        var row = Assert.Single(Csv.Read(path));
        Assert.Equal("x, \"y\"", row["a"]);
        Assert.Equal(1.5, row.D("b"));
        File.Delete(path);
    }
}
