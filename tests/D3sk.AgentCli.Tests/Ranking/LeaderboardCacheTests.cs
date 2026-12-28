using System.Text.Json.Nodes;
using D3sk.AgentCli.Ranking;
using Xunit;

namespace D3sk.AgentCli.Tests.Ranking;

public sealed class LeaderboardCacheTests : IDisposable
{
    private const string LiveJson =
        """[{"slug":"foo-x-high","intelligenceIndex":50.4,"medianOutputTokensPerSecond":100.5}]""";

    private readonly string _dir = Directory.CreateTempSubdirectory("aa-cache").FullName;
    private double _now = 1_000_000;
    private int _fetches;
    private Func<string> _fetch = () => LiveJson;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Path => System.IO.Path.Combine(_dir, "models-metrics.json");

    private LeaderboardCache Cache() => new(Path, fetch: () => { _fetches++; return _fetch(); }, clock: () => _now);

    [Fact]
    public void A_live_page_becomes_the_family_table_the_ui_reads()
    {
        var json = Overlay.Json(Cache().Table());
        Assert.Equal(1, _fetches);
        Assert.Equal("""{"foo-x":{"high":[50,100]}}""", json!.ToJsonString());
        Assert.Equal(json.ToJsonString(), Overlay.Json(Cache().Table())!.ToJsonString());
        Assert.Equal(1, _fetches);
    }

    [Fact]
    public void A_failed_or_empty_fetch_keeps_the_last_good_table()
    {
        var cache = Cache();
        Assert.NotNull(Overlay.Json(cache.Table()));
        _fetch = () => throw new HttpRequestException("down");
        _now += LeaderboardCache.TtlSeconds + 1;
        Assert.Equal("""{"foo-x":{"high":[50,100]}}""", Overlay.Json(cache.Table())!.ToJsonString());
        _fetch = () => "<html>nothing</html>";
        _now += 5 * 60 + 1;
        Assert.Equal("""{"foo-x":{"high":[50,100]}}""", Overlay.Json(cache.Table())!.ToJsonString());
    }

    [Fact]
    public void Force_asks_again_and_a_new_instance_reads_the_disk_cache()
    {
        var cache = Cache();
        cache.Table();
        _fetch = () => """[{"slug":"bar","intelligenceIndex":20}]""";
        Assert.NotNull(Overlay.Json(cache.Table())!["foo-x"]);
        Assert.Equal("""{"bar":{"high":[20]}}""", Overlay.Json(cache.Table(force: true))!.ToJsonString());

        _fetches = 0;
        _fetch = () => throw new HttpRequestException("down");
        var again = new LeaderboardCache(Path, fetch: () => { _fetches++; return _fetch(); }, clock: () => _now);
        Assert.Equal("""{"bar":{"high":[20]}}""", Overlay.Json(again.Table())!.ToJsonString());
        Assert.Equal(0, _fetches);
    }

    [Fact]
    public void Nothing_usable_gives_no_metrics_overlay()
    {
        _fetch = () => "";
        Assert.Empty(Cache().Table());
    }

    [Fact]
    public async Task A_refresh_reads_again_although_the_table_is_fresh()
    {
        var cache = Cache();
        cache.Table();
        _fetch = () => """[{"slug":"bar","intelligenceIndex":20}]""";

        var table = await cache.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal("""{"bar":{"high":[20]}}""", Overlay.Json(table)!.ToJsonString());
        Assert.Equal(2, _fetches);
    }

    [Fact]
    public void The_disk_cache_says_when_and_where_the_table_was_read_and_is_read_again_after_six_hours()
    {
        Cache().Table();
        Assert.Equal("""{"fetched_at":1000000,"source":"page","table":{"foo-x":{"high":[50,100]}}}""", File.ReadAllText(Path));
        Assert.Equal([Path], Directory.GetFiles(_dir));
        _now += LeaderboardCache.TtlSeconds - 1;
        Cache().Table();
        Assert.Equal(1, _fetches);
        _now += 2;
        Cache().Table();
        Assert.Equal(2, _fetches);
    }
}

/// <summary>The overlay of a <see cref="LeaderboardCache.Table"/> as the UI's family table, or null when empty.</summary>
internal static class Overlay
{
    public static System.Text.Json.Nodes.JsonObject? Json(MetricsTable table) => table.Count == 0 ? null : LeaderboardCache.ToJson(table);
}
