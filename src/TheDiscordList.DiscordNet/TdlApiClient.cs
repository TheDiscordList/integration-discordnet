using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TheDiscordList.DiscordNet;

internal enum OutcomeKind
{
    Ok,
    Payload,
    Auth,
    Plan,
    Config,
    Throttled,
    Transient,
    Dropped,
}

internal readonly record struct Outcome(OutcomeKind Kind, int? Status, string? Body = null, string? Error = null, TimeSpan? RetryAfter = null);

/// <summary>
/// The one HTTP client every publisher shares. The server counts stats and commands against
/// one per-bot budget, so a 429 on either suspends them together. Heartbeats have a limiter of
/// their own, so they neither start nor honour the suspension: a dropped stats post is a stale
/// number, a dropped heartbeat is a false "down".
/// </summary>
internal sealed class TdlApiClient(HttpClient http, string baseUrl, string token, string userAgent, TimeProvider time, CancellationToken stopping)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan RetryJitter = TimeSpan.FromSeconds(2);

    /// <summary>A broken or hostile rate-limit header must not park the client for days.</summary>
    public static readonly TimeSpan MaxSuspension = TimeSpan.FromHours(1);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _baseUrl = baseUrl.TrimEnd('/');
    private long _suspendedUntilTicks;

    public async Task<Outcome> PostAsync(string path, object body, bool heartbeat, bool waited = false)
    {
        // A request that just waited out the window goes through it, even if its timer fired a tick early.
        if (!heartbeat && !waited && time.GetElapsedTime(0).Ticks < Interlocked.Read(ref _suspendedUntilTicks))
        {
            return new(OutcomeKind.Dropped, null);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path);
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), Json));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        timeout.CancelAfter(Timeout);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (!stopping.IsCancellationRequested)
        {
            var message = exception is OperationCanceledException ? "Request timed out after 10 seconds." : exception.Message;
            return new(OutcomeKind.Transient, null, Error: message);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            string text;
            try
            {
                text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (!stopping.IsCancellationRequested)
            {
                return new(OutcomeKind.Transient, status, Error: exception.Message);
            }

            var outcome = Classify(status, text);
            if (outcome.Kind == OutcomeKind.Throttled)
            {
                var wait = RetryWindow(response);
                if (!heartbeat)
                {
                    Interlocked.Exchange(ref _suspendedUntilTicks, (time.GetElapsedTime(0) + wait).Ticks);
                }

                return outcome with { RetryAfter = wait };
            }

            return outcome;
        }
    }

    /// <summary>Server precedence is 404, 429, 401, 422, 403/409, 200.</summary>
    private static Outcome Classify(int status, string body) => status switch
    {
        >= 200 and < 300 => new(OutcomeKind.Ok, status, body),
        401 => new(OutcomeKind.Auth, 401),
        403 => new(OutcomeKind.Plan, 403),
        // 404 is "unknown id, or the id belongs to a server listing". It never means a bad token.
        404 or 409 => new(OutcomeKind.Config, status),
        429 => new(OutcomeKind.Throttled, 429),
        // 408 and 425 are worth a retry; any other 4xx answers the same request the same way again.
        >= 400 and < 500 and not (408 or 425) => new(OutcomeKind.Payload, status, body),
        _ => new(OutcomeKind.Transient, status, Error: $"TheDiscordList responded {status}."),
    };

    /// <summary>
    /// The wait runs on the monotonic clock. X-RateLimit-Reset is wall-clock, and a host clock that
    /// runs behind stretches it, so it only counts without a Retry-After.
    /// </summary>
    private TimeSpan RetryWindow(HttpResponseMessage response)
    {
        var now = time.GetUtcNow();
        var retryAfter = response.Headers.RetryAfter?.Delta ?? response.Headers.RetryAfter?.Date - now;
        var wait = retryAfter > TimeSpan.Zero ? retryAfter.Value : DefaultRetryAfter;

        if (!(retryAfter > TimeSpan.Zero)
            && response.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var reset)
            && reset is > 0 and < 253_402_300_800)
        {
            var untilReset = DateTimeOffset.FromUnixTimeSeconds(reset) - now;
            if (untilReset > wait)
            {
                wait = untilReset;
            }
        }

        return (wait < MaxSuspension ? wait : MaxSuspension) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, (int)RetryJitter.TotalMilliseconds + 1));
    }

    /// <summary>A top-level field of a JSON object body.</summary>
    public static JsonElement? Field(string? body, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(body ?? string.Empty);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(name, out var value)
                ? value.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
