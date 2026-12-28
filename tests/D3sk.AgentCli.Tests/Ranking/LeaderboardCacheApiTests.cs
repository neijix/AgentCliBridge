using D3sk.AgentCli.Ranking;
using Xunit;

namespace D3sk.AgentCli.Tests.Ranking;

/// <summary>The scores read from Artificial Analysis's data API once the host's callback gives a key, within its 100 calls a day.</summary>
public sealed class LeaderboardCacheApiTests : IDisposable
{
    private const string LeaderboardPage =
        """[{"slug":"foo-x-high","intelligenceIndex":50.4,"medianOutputTokensPerSecond":100.5}]""";

    private const string Beam = "{\"pagination\":{\"has_more\":false},\"data\":[" + BeamRow + "]}";

    private const string BeamRow =
        """{"slug":"reflection-beam","name":"Beam 1.0","evaluations":{"artificial_analysis_intelligence_index":17.7},"performance":{"median_output_tokens_per_second":283.54}}""";

    private const string GlmRow =
        """{"slug":"glm-5-3-flash","name":"GLM-5.3-Flash","evaluations":{"artificial_analysis_intelligence_index":30.2},"performance":{"median_output_tokens_per_second":120}}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("aa-api").FullName;
    private readonly List<(string Key, int Page)> _sent = [];
    private double _now = 1_000_000;
    private Func<int, string> _api = _ => Beam;
    private string? _key = "aa_secret123";

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string CachePath => Path.Combine(_dir, "models-metrics.json");

    private LeaderboardCache Cache() => new(
        CachePath,
        () => _key,
        () => LeaderboardPage,
        (key, page) =>
        {
            lock (_sent)
            {
                _sent.Add((key, page));
            }

            return _api(page);
        },
        () => _now);

    [Fact]
    public void With_a_key_the_cache_reads_every_api_page_and_falls_back_to_the_page_when_the_api_fails()
    {
        _api = page => page == 1
            ? "{\"pagination\":{\"has_more\":true},\"data\":[" + BeamRow + "]}"
            : "{\"pagination\":{\"has_more\":false},\"data\":[" + GlmRow + "]}";
        Assert.Equal(
            """{"reflection-beam":{"high":[18,284]},"glm-5-3-flash":{"high":[30,120]}}""",
            Overlay.Json(Cache().Table())!.ToJsonString());
        Assert.Equal([("aa_secret123", 1), ("aa_secret123", 2)], _sent);

        _api = _ => throw new HttpRequestException("429");
        File.Delete(CachePath);
        Assert.Equal("""{"foo-x":{"high":[50,100]}}""", Overlay.Json(Cache().Table(force: true))!.ToJsonString());
    }

    [Fact]
    public void A_forced_refresh_reads_the_api_at_most_once_per_interval()
    {
        var cache = Cache();
        cache.Table();
        cache.Table(force: true);
        _now += LeaderboardCache.ApiIntervalSeconds - 1;
        cache.Table(force: true);
        Assert.Single(_sent);
        _now += 2;
        cache.Table(force: true);
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public void A_failed_api_read_keeps_the_api_table_and_waits_the_interval_before_the_next_call()
    {
        var cache = Cache();
        cache.Table();
        _api = _ => throw new HttpRequestException("429");
        _now += LeaderboardCache.TtlSeconds + 1;
        Assert.Equal("""{"reflection-beam":{"high":[18,284]}}""", Overlay.Json(cache.Table())!.ToJsonString());
        Assert.Equal(2, _sent.Count);
        _now += LeaderboardCache.ApiIntervalSeconds - 1;
        cache.Table();
        Assert.Equal(2, _sent.Count);

        // A restarted host knows the table on disk came from the API: the page still does not replace it.
        _now += 2;
        Assert.Equal("""{"reflection-beam":{"high":[18,284]}}""", Overlay.Json(Cache().Table())!.ToJsonString());
    }

    [Fact]
    public async Task A_changed_key_makes_the_next_latest_read_the_api_again_in_the_background()
    {
        var token = TestContext.Current.CancellationToken;
        var cache = Cache();
        cache.Table();
        cache.Expire();

        Assert.Equal("""{"reflection-beam":{"high":[18,284]}}""", cache.Latest()!.ToJsonString());
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), token);

        Assert.Equal(2, _sent.Count);
        cache.Latest();
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), token);
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public async Task Expire_never_waits_on_a_fetch_and_the_next_table_reads_the_api_again()
    {
        var token = TestContext.Current.CancellationToken;
        using var started = new SemaphoreSlim(0);
        using var release = new SemaphoreSlim(0);
        _api = _ =>
        {
            started.Release();
            release.Wait(TimeSpan.FromSeconds(10), token);
            return Beam;
        };
        var cache = Cache();
        var fetch = Task.Run(() => cache.Table(), token);
        Assert.True(await started.WaitAsync(TimeSpan.FromSeconds(10), token));
        await Task.Run(cache.Expire, token).WaitAsync(TimeSpan.FromSeconds(2), token);
        release.Release();
        await fetch.WaitAsync(TimeSpan.FromSeconds(10), token);
        _api = _ => Beam;
        cache.Table();
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public void A_key_that_changed_is_read_from_the_api_within_the_interval_without_an_expire()
    {
        var cache = Cache();
        cache.Table();
        _key = "aa_other456";
        cache.Table(force: true);
        cache.Table(force: true);
        Assert.Equal([("aa_secret123", 1), ("aa_other456", 1)], _sent);
    }

    [Fact]
    public void A_removed_key_reads_the_page_and_the_same_key_saved_again_reads_the_api_at_once()
    {
        var cache = Cache();
        cache.Table();
        _key = null;
        Assert.Equal("""{"foo-x":{"high":[50,100]}}""", Overlay.Json(cache.Table(force: true))!.ToJsonString());
        _key = "aa_secret123";
        Assert.Equal("""{"reflection-beam":{"high":[18,284]}}""", Overlay.Json(cache.Table(force: true))!.ToJsonString());
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public void Expire_reads_the_api_again_within_the_interval()
    {
        var cache = Cache();
        cache.Table();
        cache.Expire();
        cache.Table();
        Assert.Equal(2, _sent.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n")]
    public void A_blank_key_is_no_key(string? key)
    {
        _key = key;
        Assert.Equal("""{"foo-x":{"high":[50,100]}}""", Overlay.Json(Cache().Table())!.ToJsonString());
        Assert.Empty(_sent);
    }

    [Fact]
    public void The_key_is_trimmed_and_never_written_to_the_cache_file()
    {
        _key = " aa_secret123\n";
        Cache().Table();
        Assert.Equal([("aa_secret123", 1)], _sent);
        Assert.Contains("\"source\":\"api\"", File.ReadAllText(CachePath), StringComparison.Ordinal);
        Assert.DoesNotContain("aa_secret123", File.ReadAllText(CachePath), StringComparison.Ordinal);
    }
}
