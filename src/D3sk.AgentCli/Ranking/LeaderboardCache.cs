using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace D3sk.AgentCli.Ranking;

/// <summary>
/// The Artificial Analysis Intelligence Index and median output speed, fetched and cached in a file the host names:
/// from its data API when the host's key callback gives a key (every model it rates), else, or when the API fails,
/// from the public leaderboard page. A failed or empty fetch keeps the last good table (a table read from the API is
/// not replaced by the poorer page when only the API failed); <see cref="ModelRanking"/>'s baseline still applies.
/// The API is read at most once per <see cref="ApiIntervalSeconds"/> (a forced read in between keeps its table),
/// unless the key changed or <see cref="Expire"/> was called: its free tier allows 100 calls a day.
/// The key is never stored or logged, and no exception raised here carries it. Its terms ask that a host showing the
/// figures credits Artificial Analysis. All members may be called from any thread.
/// </summary>
public sealed class LeaderboardCache
{
    /// <summary>The public leaderboard page, read when there is no key or the API fails.</summary>
    public const string Url = "https://artificialanalysis.ai/leaderboards/models";
    /// <summary>How long a fetched table is fresh.</summary>
    public const double TtlSeconds = 6 * 60 * 60;
    /// <summary>The most bytes read of one reply; a reply that fills it is a failed fetch, never a truncated table.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;
    /// <summary>The least time between two API reads with the same key.</summary>
    public const double ApiIntervalSeconds = 30 * 60;
    /// <summary>How long a failed fetch waits before the next one.</summary>
    public const double RetrySeconds = 5 * 60;

    private static readonly HttpClient Http = CreateClient(isFollowingRedirects: true);

    /// <summary>The API client follows no redirect: <c>x-api-key</c> would go along to whatever host it names.</summary>
    private static readonly HttpClient ApiHttp = CreateClient(isFollowingRedirects: false);

    private readonly string _path;
    private readonly Func<string?>? _apiKey;
    private readonly Func<string> _fetch;
    private readonly Func<string, int, string> _fetchApi;
    private readonly Func<double> _clock;
    private readonly object _lock = new();
    private MetricsTable? _live;
    private double _expires;
    private double _apiReadAt = double.NegativeInfinity;
    private bool _isApiTable;
    private bool _isKeySeen;
    private string? _keyHash;
    private int _isExpired;
    private int _isFetching;
    private Shown? _shown;

    /// <summary>A cache kept in the file <paramref name="path"/>; nothing is read until it is asked for.</summary>
    /// <param name="path">The cache file, <c>{fetched_at, source: api|page, table}</c>; its folder is created when needed.</param>
    /// <param name="apiKey">Gives the Artificial Analysis API key, or null or blank when there is none; asked once per fetch, never by <see cref="Latest"/> itself.</param>
    /// <param name="fetch">Reads the public leaderboard page; the default downloads <see cref="Url"/>.</param>
    /// <param name="fetchApi">Reads one API page from a key and a page number; the default sends <see cref="ArtificialAnalysisApi.PageRequest"/> and follows no redirect.</param>
    /// <param name="clock">The time in seconds since the Unix epoch.</param>
    public LeaderboardCache(
        string path,
        Func<string?>? apiKey = null,
        Func<string>? fetch = null,
        Func<string, int, string>? fetchApi = null,
        Func<double>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _apiKey = apiKey;
        _fetch = fetch ?? Download;
        _fetchApi = fetchApi ?? ((key, page) => DownloadApiPage(key, page));
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
    }

    /// <summary>The next read fetches again, from the API too (the host's key changed). Never waits on a fetch under way.</summary>
    public void Expire() => Volatile.Write(ref _isExpired, 1);

    /// <summary>
    /// The table, fetched now (the caller waits) when expired or <paramref name="force"/>; empty when nothing usable
    /// was ever read. It is the cache's own: do not change it. Whatever the key callback throws propagates.
    /// </summary>
    public MetricsTable Table(bool force = false)
    {
        lock (_lock)
        {
            return Publish(Read(force));
        }
    }

    /// <summary><see cref="Table"/> forced, off the caller's thread. Cancelling stops the wait, not the fetch.</summary>
    public Task<MetricsTable> RefreshAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Table(force: true), cancellationToken).WaitAsync(cancellationToken);

    /// <summary>
    /// The table in memory or on disk as <c>{family: {effort: [intelligence, speed?]}}</c>, null before there is one,
    /// never waiting on the network: a stale or missing table, or one <see cref="Expire"/> marked, is fetched in the
    /// background, one fetch at a time, and a later call shows it.
    /// </summary>
    public JsonObject? Latest()
    {
        var shown = Volatile.Read(ref _shown) ?? ShowDisk();
        if (shown is null || _clock() >= shown.Expires || Volatile.Read(ref _isExpired) == 1)
        {
            FetchInBackground();
        }

        return shown is null || shown.Table.Count == 0 ? null : ToJson(shown.Table);
    }

    /// <summary>The last background fetch (a completed task when none ran yet).</summary>
    internal Task Fetching { get; private set; } = Task.CompletedTask;

    /// <summary>The first <see cref="Latest"/> shows the disk cache; null when a fetch holds the lock, so nothing waits.</summary>
    private Shown? ShowDisk()
    {
        if (!Monitor.TryEnter(_lock))
        {
            return null;
        }

        try
        {
            if (_shown is null)
            {
                var disk = ReadDisk();
                _live = disk.Table;
                _expires = disk.Expires ?? _expires;
                Publish(_live ?? []);
            }

            return _shown;
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    private MetricsTable Read(bool force)
    {
        var isExpired = Interlocked.Exchange(ref _isExpired, 0) == 1;
        force |= isExpired;
        if (!force && _live is not null && _clock() < _expires)
        {
            return _live;
        }

        if (!force)
        {
            var disk = ReadDisk();
            _expires = disk.Expires ?? _expires;
            if (disk.Table is not null)
            {
                _live = disk.Table; // even expired: an API table there outlives a failed API read
                if (_clock() < _expires)
                {
                    return disk.Table;
                }
            }
        }

        var fetched = FetchLive(isExpired);
        _live = fetched ?? _live ?? ReadDisk().Table ?? []; // the fallback's expiry is dropped: a failed fetch set the retry wait
        return _live;
    }

    private MetricsTable Publish(MetricsTable table)
    {
        Volatile.Write(ref _shown, new Shown(table, _expires));
        return table;
    }

    private void FetchInBackground()
    {
        if (Interlocked.CompareExchange(ref _isFetching, 1, 0) != 0)
        {
            return;
        }

        var fetch = new Task(() =>
        {
            try
            {
                Table();
            }
            catch (Exception)
            {
                lock (_lock)
                {
                    _expires = _clock() + RetrySeconds; // any error is a failed fetch: no faulted task left unobserved
                    Publish(_live ?? []);
                }
            }
            finally
            {
                Volatile.Write(ref _isFetching, 0);
            }
        });
        Fetching = fetch;
        fetch.Start(TaskScheduler.Default);
    }

    internal static JsonObject ToJson(MetricsTable table)
    {
        var root = new JsonObject();
        foreach (var (family, variants) in table)
        {
            var bucket = new JsonObject();
            foreach (var (effort, pair) in variants)
            {
                var row = new JsonArray((JsonNode)pair.Intelligence);
                if (pair.Speed is { } speed)
                {
                    row.Add((JsonNode)speed);
                }

                bucket[effort] = row;
            }

            root[family] = bucket;
        }

        return root;
    }

    private MetricsTable? FetchLive(bool isExpired)
    {
        var now = _clock();
        var key = _apiKey?.Invoke()?.Trim();
        key = string.IsNullOrEmpty(key) ? null : key;
        var isKeyChanged = NoteKey(key) || isExpired;
        if (key is not null)
        {
            var isApiTableKept = _isApiTable && _live is not null && !isKeyChanged;
            if (isKeyChanged || now - _apiReadAt >= ApiIntervalSeconds)
            {
                _apiReadAt = now;
                if (FetchApi(key) is { } api)
                {
                    return Keep(api, isFromApi: true);
                }

                if (isApiTableKept)
                {
                    _expires = now + ApiIntervalSeconds; // the API is down or out of calls: its last table beats the page's
                    return _live;
                }
            }
            else if (isApiTableKept)
            {
                return _live;
            }
        }

        if (FetchPage() is { Count: > 0 } page)
        {
            return Keep(page, isFromApi: false);
        }

        _expires = now + RetrySeconds;
        return null;
    }

    /// <summary>Whether the key differs from the one the last fetch saw. Only its hash is kept.</summary>
    private bool NoteKey(string? key)
    {
        var hash = key is null ? null : Convert.ToHexString(SHA384.HashData(Encoding.UTF8.GetBytes(key)));
        var isChanged = _isKeySeen && hash != _keyHash;
        _isKeySeen = true;
        _keyHash = hash;
        return isChanged;
    }

    private MetricsTable Keep(MetricsTable table, bool isFromApi)
    {
        _isApiTable = isFromApi;
        _expires = _clock() + TtlSeconds;
        WriteDisk(table);
        return table;
    }

    private MetricsTable? FetchApi(string key)
    {
        try
        {
            var table = ArtificialAnalysisApi.ReadAll(page => _fetchApi(key, page));
            return table.Count == 0 ? null : table;
        }
        catch (Exception ex) when (IsFetchFailure(ex) || ex is ArgumentException)
        {
            return null;
        }
    }

    private MetricsTable? FetchPage()
    {
        try
        {
            return ModelRanking.ParseLeaderboard(_fetch() ?? "");
        }
        catch (Exception ex) when (IsFetchFailure(ex))
        {
            return null;
        }
    }

    private static bool IsFetchFailure(Exception ex) =>
        ex is HttpRequestException or OperationCanceledException or TimeoutException or IOException or InvalidOperationException;

    /// <summary>The saved table (null when unusable) and the expiry its <c>fetched_at</c> gives; sets no state but <c>_isApiTable</c>.</summary>
    private (MetricsTable? Table, double? Expires) ReadDisk()
    {
        double? expires = null; // kept when the table then fails: a broken file must not fetch on every read
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(_path), new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("table", out var table))
            {
                return (null, null);
            }

            expires = root.TryGetProperty("fetched_at", out var at) && at.TryGetDouble(out var fetched) ? fetched + TtlSeconds : null;
            var parsed = MetricsTable.Sanitize(table);
            if (parsed.Count == 0)
            {
                return (null, expires);
            }

            _isApiTable = root.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.String && source.GetString() == "api";
            return (parsed, expires);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return (null, expires);
        }
    }

    private void WriteDisk(MetricsTable table)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (dir is not null)
            {
                Directory.CreateDirectory(dir);
            }

            var body = new JsonObject { ["fetched_at"] = _clock(), ["source"] = _isApiTable ? "api" : "page", ["table"] = ToJson(table) };
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, body.ToJsonString());
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Download()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        return Send(Http, request);
    }

    /// <summary>One API page through the real API client; <c>endpoint</c>, the tests' seam, replaces the API's address.</summary>
    internal static string DownloadApiPage(string key, int page, Uri? endpoint = null)
    {
        using var request = ArtificialAnalysisApi.PageRequest(key, page);
        request.RequestUri = endpoint ?? request.RequestUri;
        return Send(ApiHttp, request);
    }

    /// <summary>The whole exchange, body included, ends within <c>client.Timeout</c>: it only covers the headers once they are read as a stream.</summary>
    internal static string Send(HttpClient client, HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd("D3sk.AgentCli");
        using var deadline = new CancellationTokenSource(client.Timeout);
        HttpResponseMessage? response = null;
        try
        {
            response = client.Send(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token); // not buffered: only MaxBytes is read
            using var abort = deadline.Token.Register(response.Dispose);
            response.EnsureSuccessStatusCode();
            using var stream = response.Content.ReadAsStream(deadline.Token);
            using var limited = new LimitedStream(stream, MaxBytes);
            using var reader = new StreamReader(limited);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (deadline.IsCancellationRequested && ex is not HttpRequestException)
        {
            throw new TimeoutException("the ratings host stopped sending", ex); // headers or body: HttpClient may rethrow our token as a plain OperationCanceledException
        }
        finally
        {
            response?.Dispose();
        }
    }

    private static HttpClient CreateClient(bool isFollowingRedirects) =>
        new(new SocketsHttpHandler { AllowAutoRedirect = isFollowingRedirects }) { Timeout = TimeSpan.FromSeconds(20) };

    private sealed record Shown(MetricsTable Table, double Expires);

    /// <summary>Stops a reply that never ends from filling memory: reaching <paramref name="max"/> bytes throws, with nothing read past it.</summary>
    private sealed class LimitedStream(Stream inner, int max) : Stream
    {
        private int _left = max;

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
            if (_left <= 0)
            {
                throw new HttpRequestException("the ratings reply is too large");
            }

            var n = inner.Read(buffer, offset, Math.Min(count, _left));
            _left -= n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
