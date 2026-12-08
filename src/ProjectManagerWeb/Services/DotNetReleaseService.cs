using System.Text.Json;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Services;

/// <summary>
/// Microsoft's .NET release channels and their end-of-support dates, read from the
/// public release metadata and cached for a few hours. If it can't be reached, the
/// last good copy is used; with none, frameworks show as "unknown" rather than guessed.
/// </summary>
public class DotNetReleaseService(IHttpClientFactory httpClientFactory, TimeProvider timeProvider, ILogger<DotNetReleaseService> logger)
{
    public const string HttpClientName = "DotNetReleases";
    public const string ReleasesIndexUrl = "https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json";

    private static readonly TimeSpan CacheFor = TimeSpan.FromHours(6);
    private static readonly TimeSpan RetryFailedAfter = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private IReadOnlyDictionary<string, DotNetChannel> _channels = new Dictionary<string, DotNetChannel>();
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;
    private DateTimeOffset _failedAt = DateTimeOffset.MinValue;

    public async Task<IReadOnlyDictionary<string, DotNetChannel>> GetChannelsAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        if (now - _loadedAt < CacheFor || now - _failedAt < RetryFailedAfter)
        {
            return _channels;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (now - _loadedAt < CacheFor || now - _failedAt < RetryFailedAfter)
            {
                return _channels;
            }

            var client = httpClientFactory.CreateClient(HttpClientName);
            await using var stream = await client.GetStreamAsync(ReleasesIndexUrl, cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            _channels = Parse(json);
            _loadedAt = now;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Couldn't load .NET release metadata; using the last copy ({Count} channels).", _channels.Count);
            _failedAt = now;
        }
        finally
        {
            _lock.Release();
        }

        return _channels;
    }

    public static IReadOnlyDictionary<string, DotNetChannel> Parse(JsonDocument releasesIndex)
    {
        var channels = new Dictionary<string, DotNetChannel>();
        foreach (var release in releasesIndex.RootElement.GetProperty("releases-index").EnumerateArray())
        {
            var version = release.GetProperty("channel-version").GetString()!;
            var end = release.TryGetProperty("eol-date", out var eol) && eol.ValueKind == JsonValueKind.String
                && DateOnly.TryParse(eol.GetString(), out var date)
                    ? date
                    : (DateOnly?)null;

            channels[version] = new DotNetChannel(
                version,
                release.TryGetProperty("release-type", out var type) ? type.GetString() ?? "" : "",
                release.TryGetProperty("support-phase", out var phase) ? phase.GetString() ?? "" : "",
                end);
        }

        return channels;
    }
}
