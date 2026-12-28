using System.Net;
using D3sk.AgentCli.Ranking;
using Xunit;

namespace D3sk.AgentCli.Tests.Ranking;

/// <summary>The ratings host is untrusted: a reply holds no more than <see cref="LeaderboardCache.MaxBytes"/> in memory.</summary>
public sealed class LeaderboardCacheDownloadTests
{
    [Fact]
    public void A_reply_far_over_the_cap_is_a_failure_never_read_past_it_and_is_disposed()
    {
        var body = new CountingStream(64 * 1024 * 1024);
        using var client = new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://ratings.invalid/");

        Assert.Throws<HttpRequestException>(() => LeaderboardCache.Send(client, request));

        Assert.True(body.Total <= LeaderboardCache.MaxBytes, $"read {body.Total} bytes");
        Assert.True(body.IsDisposed);
    }

    [Fact]
    public void A_page_over_the_cap_keeps_the_last_good_table()
    {
        // A whole row first, so a truncated body would parse as a (wrong) table.
        var oversize = """[{"slug":"bar","intelligenceIndex":20}]""" + new string(' ', LeaderboardCache.MaxBytes);
        using var client = new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(oversize) }));
        var isOversize = false;
        var dir = Directory.CreateTempSubdirectory("aa-big");
        try
        {
            var cache = new LeaderboardCache(Path.Combine(dir.FullName, "m.json"), fetch: () =>
            {
                if (!isOversize)
                {
                    return """[{"slug":"foo-x-high","intelligenceIndex":50.4}]""";
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, "https://ratings.invalid/");
                return LeaderboardCache.Send(client, request);
            });
            cache.Table();
            isOversize = true;

            Assert.Equal("""{"foo-x":{"high":[50]}}""", Overlay.Json(cache.Table(force: true))!.ToJsonString());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void An_error_reply_is_disposed_without_reading_its_body()
    {
        var body = new CountingStream(64 * 1024 * 1024);
        using var client = new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StreamContent(body) }));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://ratings.invalid/");

        Assert.Throws<HttpRequestException>(() => LeaderboardCache.Send(client, request));

        Assert.Equal(0, body.Total);
        Assert.True(body.IsDisposed);
    }

    [Fact]
    public async Task A_body_that_never_arrives_ends_at_the_client_timeout_as_a_fetch_failure()
    {
        using var body = new BlockingStream();
        using var client = new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }))
        {
            Timeout = TimeSpan.FromMilliseconds(300),
        };
        await AssertTimeoutIsFetchFailure(client);
    }

    [Fact]
    public async Task A_host_that_sends_no_headers_ends_at_the_client_timeout_as_a_fetch_failure()
    {
        using var client = new HttpClient(new Handler(token =>
        {
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)); // returns when the caller deadline cancels
            token.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }))
        {
            Timeout = TimeSpan.FromMilliseconds(300),
        };

        await AssertTimeoutIsFetchFailure(client);
    }

    [Fact]
    public void A_request_names_the_library_and_no_host()
    {
        using var client = new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.OK)));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://ratings.invalid/");

        LeaderboardCache.Send(client, request);

        Assert.Equal("D3sk.AgentCli", request.Headers.UserAgent.ToString());
    }

    private static async Task AssertTimeoutIsFetchFailure(HttpClient client)
    {
        var fetches = 0;
        var now = 1_000_000.0;
        var dir = Directory.CreateTempSubdirectory("aa-slow");
        try
        {
            var cache = new LeaderboardCache(
                Path.Combine(dir.FullName, "m.json"),
                fetch: () =>
                {
                    fetches++;
                    using var request = new HttpRequestMessage(HttpMethod.Get, "https://ratings.invalid/");
                    return LeaderboardCache.Send(client, request);
                },
                clock: () => now);

            var read = Task.Run(() => cache.Table(force: true), TestContext.Current.CancellationToken);

            Assert.Same(read, await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)));
            Assert.Empty(await read);
            Assert.Equal(1, fetches);
            cache.Table();
            Assert.Equal(1, fetches);
            now += LeaderboardCache.RetrySeconds + 1;
            Assert.Empty(cache.Table());
            Assert.Equal(2, fetches);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private sealed class Handler(Func<CancellationToken, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public Handler(Func<HttpResponseMessage> fixedReply)
            : this(_ => fixedReply())
        {
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => reply(cancellationToken);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(cancellationToken));
    }

    /// <summary>A body whose read blocks until the stream is disposed.</summary>
    private sealed class BlockingStream : Stream
    {
        private readonly ManualResetEventSlim _released = new();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _released.Wait(TimeSpan.FromSeconds(30));
            throw new ObjectDisposedException(nameof(BlockingStream));
        }

        protected override void Dispose(bool disposing)
        {
            _released.Set();
            base.Dispose(disposing);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A body of <paramref name="length"/> bytes that counts what is read from it.</summary>
    private sealed class CountingStream(long length) : Stream
    {
        public long Total { get; private set; }

        public bool IsDisposed { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => Total;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - Total);
            Array.Fill(buffer, (byte)'a', offset, n);
            Total += n;
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
