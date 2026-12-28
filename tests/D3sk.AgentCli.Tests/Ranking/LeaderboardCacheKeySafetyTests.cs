using System.Net;
using System.Net.Sockets;
using System.Text;
using D3sk.AgentCli.Ranking;
using Xunit;

namespace D3sk.AgentCli.Tests.Ranking;

/// <summary>The host's API key goes to the API only: never along a redirect, into an exception text or the cache file.</summary>
public sealed class LeaderboardCacheKeySafetyTests : IDisposable
{
    private const string Key = "test-token";

    private const string LeaderboardPage = """[{"slug":"foo-x-high","intelligenceIndex":50.4}]""";

    private const string ApiPage =
        """{"pagination":{"has_more":false},"data":[{"slug":"bar","name":"Bar","evaluations":{"artificial_analysis_intelligence_index":20}}]}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("aa-key").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string CachePath => Path.Combine(_dir, "models-metrics.json");

    [Fact]
    public async Task The_api_client_follows_no_redirect_so_the_key_goes_nowhere_else()
    {
        var token = TestContext.Current.CancellationToken;
        using var elsewhere = new TcpListener(IPAddress.Loopback, 0);
        using var api = new TcpListener(IPAddress.Loopback, 0);
        elsewhere.Start();
        api.Start();
        var target = $"http://localhost:{((IPEndPoint)elsewhere.LocalEndpoint).Port}/stolen";
        var served = AnswerOnce(api, $"302 Found\r\nLocation: {target}", token);
        var followed = AnswerOnce(elsewhere, "200 OK", token);
        var endpoint = new Uri($"http://127.0.0.1:{((IPEndPoint)api.LocalEndpoint).Port}/models");

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => Task.Run(() => LeaderboardCache.DownloadApiPage(Key, 1, endpoint), token));

        Assert.Equal(HttpStatusCode.Redirect, error.StatusCode);
        Assert.Contains($"x-api-key: {Key}", await served, StringComparison.OrdinalIgnoreCase);
        Assert.False(followed.IsCompleted, "the redirect was followed");
        Assert.False(elsewhere.Pending(), "a second request reached the redirect target");
        Assert.DoesNotContain(Key, error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("test-token-é")]
    [InlineData("test-token-\u007f")]
    [InlineData("test-token-\ud800")]
    [InlineData("test token")]
    [InlineData("test-\r\ntoken")]
    public void A_key_that_is_not_printable_ascii_is_refused_without_naming_it(string key)
    {
        var error = Assert.Throws<ArgumentException>(() => ArtificialAnalysisApi.PageRequest(key, 1));

        Assert.DoesNotContain("token", error.ToString().Split(Environment.NewLine)[0], StringComparison.Ordinal);
        Assert.DoesNotContain(key, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_key_falls_back_to_the_page()
    {
        var cache = new LeaderboardCache(
            CachePath,
            () => "test-token-é",
            () => LeaderboardPage,
            (key, page) =>
            {
                using var request = ArtificialAnalysisApi.PageRequest(key, page);
                return ApiPage;
            });

        Assert.Equal("""{"foo-x":{"high":[50]}}""", Overlay.Json(cache.Table())!.ToJsonString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.OK)]
    public void The_key_is_in_no_exception_text_and_not_in_the_cache_file(HttpStatusCode status)
    {
        using var client = new HttpClient(new Reply(() => new HttpResponseMessage(status) { Content = new ByteArrayContent(new byte[LeaderboardCache.MaxBytes + 1]) }));
        using var request = ArtificialAnalysisApi.PageRequest(Key, 1);
        var errors = new List<string>();
        var cache = new LeaderboardCache(
            CachePath,
            () => Key,
            () => LeaderboardPage,
            (_, _) =>
            {
                var error = Assert.Throws<HttpRequestException>(() => LeaderboardCache.Send(client, request));
                errors.Add(error.ToString());
                return ApiPage;
            });

        cache.Table();

        Assert.DoesNotContain(Key, Assert.Single(errors), StringComparison.Ordinal);
        Assert.DoesNotContain(Key, File.ReadAllText(CachePath), StringComparison.Ordinal);
    }

    /// <summary>Answers one connection with <paramref name="status"/> and returns the request's headers.</summary>
    private static async Task<string> AnswerOnce(TcpListener listener, string status, CancellationToken token)
    {
        using var connection = await listener.AcceptTcpClientAsync(token);
        var stream = connection.GetStream();
        var request = new StringBuilder();
        var buffer = new byte[4096];
        while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var n = await stream.ReadAsync(buffer, token);
            if (n == 0)
            {
                break;
            }

            request.Append(Encoding.ASCII.GetString(buffer, 0, n));
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), token);
        return request.ToString();
    }

    private sealed class Reply(Func<HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => reply();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply());
    }
}
