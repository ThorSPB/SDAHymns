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

    /// <summary>The newest version, or null when the beacon does not answer within <paramref name="wait"/>.</summary>
    public async Task<string?> LatestAsync(TimeSpan wait)
    {
        try
        {
            using var cts = new CancellationTokenSource(wait);
            using var response = await http.GetAsync(new Uri(Base, "latest"), cts.Token);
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
                using var request = new HttpRequestMessage(HttpMethod.Get, Base);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop);
                response.EnsureSuccessStatusCode();
                using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(stop));
                while (!stop.IsCancellationRequested && await reader.ReadLineAsync(stop) is { } line)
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
    public static bool IsNewer(string? candidate, string? current)
    {
        static Version? Read(string? v) =>
            v is null ? null : Version.TryParse(v.Split('-', '+')[0], out var parsed) ? parsed : null;

        return Read(candidate) is { } c && Read(current) is { } n && c > n;
    }
}
