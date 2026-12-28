using D3sk.AgentCli.Ranking;
using Xunit;

namespace D3sk.AgentCli.Tests.Ranking;

/// <summary>The metrics cache file sits in the state folder: a crafted one is an empty cache and never throws.</summary>
public sealed class LeaderboardCacheKeyTableTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aa-cache-keys-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("{\"fetched_at\":1,\"table\":{\"foo\":{\"high\":[50]}},\"table\":{}}")]
    [InlineData("{\"fetched_at\":1,\"table\":{\"\\ud800\":{\"high\":[50]},\"\\udc00\":{\"high\":[50]}}}")]
    [InlineData("{\"fetched_at\":1,\"table\":{\"\\ud800\":{\"high\":[50]}}}")]
    public void A_crafted_cache_file_is_an_empty_cache_and_never_throws(string json)
    {
        var path = Path.Combine(_dir, "models-metrics.json");
        File.WriteAllText(path, json);
        var cache = new LeaderboardCache(path, fetch: () => throw new HttpRequestException("down"), clock: () => 1_000_000);

        var error = Record.Exception(() => Overlay.Json(cache.Table()));

        Assert.Null(error);
    }
}
