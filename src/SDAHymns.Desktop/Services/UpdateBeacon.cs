using System.Net.Http.Headers;
using System.Text.Json;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// The Pi's update beacon (tools/update-beacon, D17): it knows the newest version and pushes each new
/// one to every running app over one Server-Sent Events stream, so the app never polls GitHub on a
/// timer. /latest answers the startup check in a few hundred milliseconds.
/// </summary>
public sealed class UpdateBeacon
{
    // Its own client: the stream stays open for hours, past HttpClient's default 100-s timeout; each
    // short call carries its own deadline.
    private readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public UpdateBeacon() => http.DefaultRequestHeaders.UserAgent.ParseAdd("SDAHymns");

    public static readonly Uri Base = new("https://thorsp.net/sdahymns/updates/");

    /// <summary>The channel it listens on ("stable" or "dev", D22); changing it reopens the stream.</summary>
    public string Channel
    {
        get => _channel;
        set
        {
            if (_channel != value)
            {
                _channel = value;
                _connection?.Cancel();
            }
        }
    }

    private string _channel = "stable";
    private CancellationTokenSource? _connection;

    private string Query => Channel == "dev" ? "?channel=dev" : "";

    /// <summary>The newest version, or null when the beacon does not answer within <paramref name="wait"/>.</summary>
    public async Task<string?> LatestAsync(TimeSpan wait)
    {
        try
        {
            using var cts = new CancellationTokenSource(wait);
            using var response = await http.GetAsync(new Uri(Base, "latest" + Query), cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Keeps the stream open and calls <paramref name="onVersion"/> with every version it announces
    /// (the current one first). A dropped stream is opened again after a pause that grows from 5 s to
    /// 5 min while the beacon is unreachable, and resets once a stream has stayed open a minute.
    /// </summary>
    public async Task ListenAsync(Action<string> onVersion, CancellationToken stop)
    {
        var pause = TimeSpan.FromSeconds(5);
        while (!stop.IsCancellationRequested)
        {
            var opened = DateTime.UtcNow;
            try
            {
                using var connection = CancellationTokenSource.CreateLinkedTokenSource(stop);
                _connection = connection;
                var open = connection.Token;
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Base, Query));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, open);
                response.EnsureSuccessStatusCode();
                using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(open));
                while (!open.IsCancellationRequested && await reader.ReadLineAsync(open) is { } line)
                {
                    if (line.StartsWith("data:", StringComparison.Ordinal) && Parse(line[5..]) is { } version)
                    {
                        onVersion(version);
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                // The channel changed: open the other channel's stream at once.
                pause = TimeSpan.FromSeconds(5);
                continue;
            }
            catch (Exception)
            {
                // Offline, the Pi restarting: try again after the pause.
            }

            pause = DateTime.UtcNow - opened > TimeSpan.FromMinutes(1)
                ? TimeSpan.FromSeconds(5)
                : TimeSpan.FromSeconds(Math.Min(pause.TotalSeconds * 2, 300));
            try
            {
                await Task.Delay(pause, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static string? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="candidate"/> is a later version than <paramref name="current"/> ("0.17.1" &gt; "0.17.0").</summary>
    public static bool IsNewer(string? candidate, string? current) =>
        Read(candidate) is { } c && Read(current) is { } n && c > n;

    /// <summary>SemVer, so 0.21.1-dev.10 is newer than 0.21.1-dev.9 and older than 0.21.1 (D22).</summary>
    private static NuGet.Versioning.SemanticVersion? Read(string? v) =>
        v is not null && NuGet.Versioning.SemanticVersion.TryParse(v.Split('+')[0], out var parsed) ? parsed : null;
}
