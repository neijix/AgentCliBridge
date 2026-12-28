using System.Text.Json;
using D3sk.AgentCli.Ranking;

namespace D3sk.AgentCli.Tests.Ranking;

/// <summary>The public leaderboard page as served since 2026-12: the slug sits in <c>release</c>, the speed is <c>outputSpeed</c>.</summary>
public sealed class LeaderboardPageShapeTests
{
    private const string Models = """
        x:{"initialModels":[
          {"id":"1","release":{"slug":"acme-one","name":"Acme One"},"name":"Acme One (Medium, Default)","shortName":"Acme One (medium)","isReasoning":true,"intelligenceIndex":58.9,"outputSpeed":79.6},
          {"id":"2","release":{"slug":"acme-one","name":"Acme One"},"name":"Acme One (Max, Default)","shortName":"Acme One (max)","isReasoning":true,"intelligenceIndex":65.2,"outputSpeed":121.1},
          {"id":"3","release":{"slug":"acme-one","name":"Acme One"},"name":"Acme One (Non-reasoning)","shortName":"Acme One (Non-reasoning)","isReasoning":false,"intelligenceIndex":40,"outputSpeed":200},
          {"id":"4","release":{"slug":"acme-mini","name":"Acme Mini"},"name":"Acme Mini","shortName":"Acme Mini","intelligenceIndex":20.2,"outputSpeed":null}
        ]} tail
        """;

    [Fact]
    public void Parses_families_efforts_and_speeds()
    {
        var page = $"<html><script>self.__next_f.push([1,{JsonSerializer.Serialize(Models)}])</script></html>";

        var table = ModelRanking.ParseLeaderboard(page);

        Assert.Equal(2, table.Count);
        Assert.Equal(2, table["acme-one"].Count);
        Assert.Equal(new MetricPair(59, 80), table["acme-one"]["medium"]);
        Assert.Equal(new MetricPair(65, 121), table["acme-one"]["max"]);
        Assert.Equal(new MetricPair(20, null), table["acme-mini"]["high"]);
    }

    [Fact]
    public void Release_slug_and_outputSpeed_come_before_the_older_fields()
    {
        const string json = """
            [{"slug":"old-a","release":{"slug":"new-a"},"intelligenceIndex":30,"outputSpeed":50,"medianOutputTokensPerSecond":10},
             {"slug":"old-b","release":{"name":"no slug"},"intelligenceIndex":31,"medianOutputTokensPerSecond":11},
             {"slug":"old-c","release":null,"intelligenceIndex":32}]
            """;

        var table = ModelRanking.ParseLeaderboard(json);

        Assert.Equal(new MetricPair(30, 50), table["new-a"]["high"]);
        Assert.Equal(new MetricPair(31, 11), table["old-b"]["high"]);
        Assert.Equal(new MetricPair(32, null), table["old-c"]["high"]);
        Assert.Equal(3, table.Count);
    }

    [Theory]
    [InlineData("persistent", "high", 57)]
    [InlineData("high", "persistent", 57)]
    [InlineData("High", "Minimal", 57)]
    [InlineData("Minimal", "High", 57)]
    [InlineData("high", "high, Fallback", 57)]
    public void An_effort_the_label_states_replaces_a_defaulted_high(string first, string second, int intelligence)
    {
        // "57" goes to the row that states its effort (the first of two that do), "60" to the other one.
        var isFirstStated = first.StartsWith("high", StringComparison.OrdinalIgnoreCase);
        var (a, b) = isFirstStated ? (57, 60) : (60, 57);
        var json = $$"""
            [{"release":{"slug":"m"},"shortName":"M ({{first}})","intelligenceIndex":{{a}},"outputSpeed":{{a}}},
             {"release":{"slug":"m"},"shortName":"M ({{second}})","intelligenceIndex":{{b}},"outputSpeed":{{b}}}]
            """;

        var table = ModelRanking.ParseLeaderboard(json);

        Assert.Equal(new MetricPair(intelligence, intelligence), Assert.Single(table["m"]).Value);
    }
}
