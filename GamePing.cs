using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace ArpShaper;

/// <summary>A game-hosting region and a stable HTTPS endpoint near it.</summary>
internal sealed record GameRegion(string Id, string Label, string Area, Uri Endpoint);

internal sealed record GamePreset(string Id, string Name, IReadOnlyList<GameRegion> Regions)
{
    public override string ToString() => Name;
}

/// <summary>
/// A small, honest set of game-ping estimates. The endpoints are stable AWS
/// regional hostnames in the same areas where the games host servers; a warm
/// HTTPS round trip is a proxy for in-game latency, not a raw game ping.
/// </summary>
internal static class GamePresets
{
    private static GameRegion Region(string id, string label, string area, string endpoint) =>
        new(id, label, area, new Uri(endpoint, UriKind.Absolute));

    public static GamePreset Pubg { get; } = new(
        "pubg",
        "PUBG",
        new[]
        {
            Region("eu-central", "Frankfurt", "Europe", "https://dynamodb.eu-central-1.amazonaws.com/"),
            Region("us-east", "Virginia", "North America", "https://dynamodb.us-east-1.amazonaws.com/"),
            Region("us-west", "Oregon", "North America", "https://dynamodb.us-west-2.amazonaws.com/"),
            Region("sa-east", "São Paulo", "South America", "https://dynamodb.sa-east-1.amazonaws.com/"),
            Region("ap-south", "Mumbai", "Asia", "https://dynamodb.ap-south-1.amazonaws.com/"),
            Region("ap-southeast", "Singapore", "Asia", "https://dynamodb.ap-southeast-1.amazonaws.com/"),
            Region("ap-northeast", "Tokyo", "Asia", "https://dynamodb.ap-northeast-1.amazonaws.com/"),
        });

    public static GamePreset Steam { get; } = new(
        "steam",
        "Steam / CS2",
        new[]
        {
            Region("eu-central", "Frankfurt", "Europe", "https://dynamodb.eu-central-1.amazonaws.com/"),
            Region("eu-west", "Ireland", "Europe", "https://dynamodb.eu-west-1.amazonaws.com/"),
            Region("us-east", "Virginia", "North America", "https://dynamodb.us-east-1.amazonaws.com/"),
            Region("us-west", "Oregon", "North America", "https://dynamodb.us-west-2.amazonaws.com/"),
            Region("sa-east", "São Paulo", "South America", "https://dynamodb.sa-east-1.amazonaws.com/"),
            Region("ap-south", "Mumbai", "Asia", "https://dynamodb.ap-south-1.amazonaws.com/"),
            Region("ap-southeast", "Singapore", "Asia", "https://dynamodb.ap-southeast-1.amazonaws.com/"),
            Region("ap-northeast", "Tokyo", "Asia", "https://dynamodb.ap-northeast-1.amazonaws.com/"),
            Region("ap-northeast-2", "Seoul", "Asia", "https://dynamodb.ap-northeast-2.amazonaws.com/"),
            Region("ap-southeast-2", "Sydney", "Oceania", "https://dynamodb.ap-southeast-2.amazonaws.com/"),
        });

    public static IReadOnlyList<GamePreset> All { get; } = new[] { Pubg, Steam };
}

internal sealed record GamePingResult(
    GameRegion Region,
    double? MinMs,
    double? AvgMs,
    double? MaxMs,
    double JitterMs,
    int Samples,
    int Lost)
{
    public bool HasReply => MinMs is not null;

    public string Quality => MinMs is double ms
        ? GamePingService.QualityFor(ms)
        : "No reply";
}

/// <summary>
/// Measures warm HTTPS round trips to each region. It deliberately keeps a
/// pooled connection, takes the best of several samples and reports jitter so a
/// noisy line is distinguishable from a consistently distant one.
/// </summary>
internal sealed class GamePingService : IDisposable
{
    private const int SamplesPerRegion = 5;
    private const int MaxParallelRegions = 3;

    private readonly HttpClient _http;

    public GamePingService()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
        };

        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(6),
        };
    }

    public async Task<IReadOnlyList<GamePingResult>> TestAsync(
        GamePreset preset,
        IProgress<GamePingResult>? progress = null,
        CancellationToken token = default)
    {
        if (preset.Regions.Count == 0) return Array.Empty<GamePingResult>();

        var results = new GamePingResult[preset.Regions.Count];
        int next = -1;

        async Task WorkerAsync()
        {
            while (!token.IsCancellationRequested)
            {
                int index = Interlocked.Increment(ref next);
                if (index >= preset.Regions.Count) return;

                GamePingResult result = await MeasureRegionAsync(preset.Regions[index], token)
                    .ConfigureAwait(false);
                results[index] = result;
                progress?.Report(result);
            }
        }

        int workers = Math.Min(MaxParallelRegions, preset.Regions.Count);
        var tasks = new Task[workers];
        for (int i = 0; i < workers; i++)
            tasks[i] = Task.Run(WorkerAsync, token);

        await Task.WhenAll(tasks).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return results;
    }

    internal static string QualityFor(double milliseconds) => milliseconds switch
    {
        < 60 => "Excellent",
        < 110 => "Good",
        < 180 => "Fair",
        _ => "Poor",
    };

    private async Task<GamePingResult> MeasureRegionAsync(GameRegion region, CancellationToken token)
    {
        var values = new List<double>(SamplesPerRegion);
        int lost = 0;

        // Warm the TCP/TLS connection so handshakes are not counted as samples.
        try
        {
            await FetchAsync(region.Endpoint, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A failed warm-up is fine; the timed samples may still succeed.
        }

        for (int i = 0; i < SamplesPerRegion; i++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                double milliseconds = await FetchAsync(region.Endpoint, token).ConfigureAwait(false);
                if (double.IsFinite(milliseconds) && milliseconds >= 0)
                    values.Add(milliseconds);
                else
                    lost++;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                lost++;
            }
        }

        if (values.Count == 0)
            return new GamePingResult(region, null, null, null, 0, 0, lost + SamplesPerRegion);

        double min = values.Min();
        double max = values.Max();
        double average = values.Average();
        double jitter = 0;
        if (values.Count > 1)
        {
            double total = 0;
            for (int i = 1; i < values.Count; i++)
                total += Math.Abs(values[i] - values[i - 1]);
            jitter = total / (values.Count - 1);
        }

        return new GamePingResult(
            region,
            Math.Round(min, 1),
            Math.Round(average, 1),
            Math.Round(max, 1),
            Math.Round(jitter, 1),
            values.Count,
            lost);
    }

    private async Task<double> FetchAsync(Uri endpoint, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));

        var uri = new Uri(endpoint, $"?t={DateTime.UtcNow.Ticks}_{Random.Shared.Next()}");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.ConnectionClose = false;
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
        {
            NoStore = true,
            NoCache = true,
        };

        long started = Stopwatch.GetTimestamp();
        using HttpResponseMessage response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        double elapsed = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;

        // Drain a little of the body so the pooled connection can be reused,
        // but never include the body transfer in the measured latency.
        try
        {
            await using Stream stream = await response.Content
                .ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);
            var buffer = new byte[4096];
            await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            // A missing body does not invalidate the round-trip measurement.
        }

        return elapsed;
    }

    public void Dispose() => _http.Dispose();
}
