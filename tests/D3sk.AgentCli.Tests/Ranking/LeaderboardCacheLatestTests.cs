using D3sk.AgentCli.Ranking;
using System.Text.Json.Nodes;
using Xunit;

namespace D3sk.AgentCli.Tests.Ranking;

/// <summary><see cref="LeaderboardCache.Latest"/>: the table in memory or on disk at once, a stale or missing one fetched in the background.</summary>
public sealed class LeaderboardCacheLatestTests : IDisposable
{
    private const string Old = """[{"slug":"foo-x-high","intelligenceIndex":50.4,"medianOutputTokensPerSecond":100.5}]""";
    private const string New = """[{"slug":"bar","intelligenceIndex":20}]""";
    private const string OldJson = """{"foo-x":{"high":[50,100]}}""";
    private const string NewJson = """{"bar":{"high":[20]}}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("aa-latest").FullName;
    private readonly SemaphoreSlim _started = new(0);
    private readonly SemaphoreSlim _release = new(0);
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private double _now = 1_000_000;
    private int _fetches;
    private Func<string> _fetch = () => Old;

    public void Dispose()
    {
        _release.Release(100);
        Directory.Delete(_dir, recursive: true);
    }

    private LeaderboardCache Cache() => new(System.IO.Path.Combine(_dir, "models-metrics.json"), fetch: () =>
    {
        Interlocked.Increment(ref _fetches);
        return _fetch();
    }, clock: () => _now);

    /// <summary>A ratings site that answers <paramref name="answer"/> only once the test releases it.</summary>
    private Func<string> Hung(string answer) => () =>
    {
        _started.Release();
        Assert.True(_release.Wait(TimeSpan.FromSeconds(30), _token));
        return answer;
    };

    private async Task<string?> LatestAtOnce(LeaderboardCache cache) =>
        (await Task.Run(cache.Latest, _token).WaitAsync(TimeSpan.FromSeconds(10), _token))?.ToJsonString();

    [Fact]
    public async Task A_read_while_the_fetch_hangs_returns_at_once_with_the_cached_table_and_the_next_read_uses_the_new_one()
    {
        var cache = Cache();
        cache.Table();
        _now += LeaderboardCache.TtlSeconds + 1;
        _fetch = Hung(New);

        Assert.Equal(OldJson, await LatestAtOnce(cache));
        Assert.True(await _started.WaitAsync(TimeSpan.FromSeconds(10), _token));
        Assert.Equal(OldJson, await LatestAtOnce(cache));
        _release.Release();
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);

        Assert.Equal(NewJson, await LatestAtOnce(cache));
        Assert.Equal(2, _fetches);
    }

    [Fact]
    public async Task With_no_table_anywhere_a_read_returns_nothing_at_once_and_a_later_read_has_the_fetched_table()
    {
        var cache = Cache();
        _fetch = Hung(Old);

        Assert.Null(await LatestAtOnce(cache));
        Assert.True(await _started.WaitAsync(TimeSpan.FromSeconds(10), _token));
        Assert.Null(await LatestAtOnce(cache));
        _release.Release();
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);

        Assert.Equal(OldJson, await LatestAtOnce(cache));
        Assert.Equal(1, _fetches);
    }

    [Fact]
    public async Task A_fresh_table_on_disk_is_read_without_a_fetch()
    {
        Cache().Table();
        _fetch = () => throw new HttpRequestException("down");

        var cache = Cache();

        Assert.Equal(OldJson, await LatestAtOnce(cache));
        Assert.True(cache.Fetching.IsCompleted);
        Assert.Equal(1, _fetches);
    }

    [Fact]
    public async Task A_failed_background_fetch_keeps_the_last_table_and_waits_the_retry_delay()
    {
        var cache = Cache();
        cache.Table();
        _now += LeaderboardCache.TtlSeconds + 1;
        _fetch = () => throw new HttpRequestException("down");

        Assert.Equal(OldJson, await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);
        Assert.Equal(OldJson, await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);
        Assert.Equal(2, _fetches);

        _now += LeaderboardCache.RetrySeconds - 1;
        Assert.Equal(OldJson, await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);
        Assert.Equal(2, _fetches);

        _now += 2;
        Assert.Equal(OldJson, await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);
        Assert.Equal(3, _fetches);
    }

    [Fact]
    public async Task An_unexpected_error_in_a_background_fetch_leaves_no_faulted_task_and_waits_the_retry_delay()
    {
        var cache = Cache();
        cache.Table();
        _now += LeaderboardCache.TtlSeconds + 1;
        _fetch = () => throw new NotSupportedException("a parser bug");

        Assert.Equal(OldJson, await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);
        Assert.False(cache.Fetching.IsFaulted);
        Assert.Equal(OldJson, await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);
        Assert.Equal(2, _fetches);
    }

    [Fact]
    public async Task A_failed_forced_table_with_only_a_stale_disk_table_still_waits_the_retry_delay()
    {
        Cache().Table();
        _now += LeaderboardCache.TtlSeconds + 1;
        _fetch = () => throw new HttpRequestException("down");
        var cache = Cache();
        cache.Table(force: true);
        Assert.Equal(2, _fetches);

        Assert.Equal(OldJson, await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);

        Assert.Equal(2, _fetches);
    }

    [Fact]
    public async Task A_forced_table_still_fetches_and_waits_for_its_answer()
    {
        var cache = Cache();
        cache.Table();
        _fetch = Hung(New);

        var forced = Task.Run(() => cache.Table(force: true), _token);
        Assert.True(await _started.WaitAsync(TimeSpan.FromSeconds(10), _token));
        Assert.False(forced.IsCompleted);
        Assert.Equal(OldJson, await LatestAtOnce(cache));
        _release.Release();
        await forced.WaitAsync(TimeSpan.FromSeconds(10), _token);

        Assert.Equal(NewJson, await LatestAtOnce(cache));
        Assert.Equal(2, _fetches);
    }

    [Fact]
    public async Task An_empty_table_on_disk_shows_nothing()
    {
        var disk = "{\"fetched_at\":" + _now + ",\"source\":\"page\",\"table\":{}}";
        await File.WriteAllTextAsync(System.IO.Path.Combine(_dir, "models-metrics.json"), disk, _token);
        var cache = Cache();

        Assert.Null(await LatestAtOnce(cache));
        await cache.Fetching.WaitAsync(TimeSpan.FromSeconds(10), _token);
        Assert.Equal(0, _fetches);
    }
}
