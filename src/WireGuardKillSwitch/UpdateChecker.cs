using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace WireGuardKillSwitch;

internal sealed record UpdateInfo(string Version, string ReleaseUrl);

/// <summary>Проверяет наличие новой стабильной версии программы на GitHub Releases.</summary>
internal static class UpdateChecker
{
    public const string ReleasesUrl = "https://github.com/victorlitvinenko/wireguard-killswitch/releases";

    private const string LatestReleaseRedirectUrl = ReleasesUrl + "/latest";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/victorlitvinenko/wireguard-killswitch/releases/latest";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private static readonly HttpClient RedirectClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = RequestTimeout,
    };

    private static readonly HttpClient ApiClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = RequestTimeout,
    };

    /// <summary>
    /// Возвращает сведения о новой версии или null, если обновление не требуется
    /// либо проверить релизы сейчас не удалось (например, нет сети).
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        if (!AppVersion.TryParse(currentVersion, out var current))
        {
            return null;
        }

        try
        {
            var userAgent = $"WireGuardKillSwitch/{current.Display}";
            var (handled, latestTag) = await TryGetLatestTagFromRedirectAsync(userAgent, cancellationToken)
                .ConfigureAwait(false);
            if (!handled)
            {
                latestTag = await TryGetLatestTagFromApiAsync(userAgent, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!AppVersion.TryParse(latestTag, out var latest) || latest.IsPrerelease)
            {
                return null;
            }

            return latest.IsNewerThan(current)
                ? new UpdateInfo(latest.Display, ReleasesUrl)
                : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    // Перенаправление /releases/latest не тратит лимит GitHub API (важно при общем IP VPN-сервера)
    // и уже исключает черновики и пререлизы.
    private static async Task<(bool Handled, string? Tag)> TryGetLatestTagFromRedirectAsync(
        string userAgent, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, LatestReleaseRedirectUrl);
        request.Headers.UserAgent.ParseAdd(userAgent);

        using var response = await RedirectClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        var statusCode = (int)response.StatusCode;
        if (statusCode is >= 300 and < 400)
        {
            return (true, ExtractTagFromRedirect(response.Headers.Location));
        }
        return (false, null);
    }

    private static async Task<string?> TryGetLatestTagFromApiAsync(
        string userAgent, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        request.Headers.UserAgent.ParseAdd(userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var response = await ApiClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
        {
            return null;
        }
        if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
        {
            return null;
        }
        return root.TryGetProperty("tag_name", out var tagName) && tagName.ValueKind == JsonValueKind.String
            ? tagName.GetString()
            : null;
    }

    internal static string? ExtractTagFromRedirect(Uri? location)
    {
        if (location is null) return null;

        var path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        var query = path.IndexOfAny(['?', '#']);
        if (query >= 0) path = path[..query];

        const string marker = "/releases/tag/";
        var index = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;

        var tag = path[(index + marker.Length)..].Trim('/');
        return tag.Length > 0 ? Uri.UnescapeDataString(tag) : null;
    }

    internal readonly record struct AppVersion(int[] Parts, bool IsPrerelease, string Display)
    {
        public static bool TryParse(string? raw, out AppVersion version)
        {
            version = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            var text = raw.Trim();
            if (text.StartsWith('v') || text.StartsWith('V'))
            {
                text = text[1..];
            }
            var plus = text.IndexOf('+');
            if (plus >= 0) text = text[..plus];

            var dash = text.IndexOf('-');
            var isPrerelease = dash >= 0;
            var core = isPrerelease ? text[..dash] : text;
            if (string.IsNullOrEmpty(core)) return false;

            var segments = core.Split('.');
            if (segments.Length is < 2 or > 4) return false;

            var parts = new int[segments.Length];
            for (var i = 0; i < segments.Length; i++)
            {
                if (segments[i].Length == 0 ||
                    !int.TryParse(segments[i], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    return false;
                }
                parts[i] = number;
            }

            version = new AppVersion(parts, isPrerelease, text);
            return true;
        }

        public bool IsNewerThan(AppVersion other)
        {
            var length = Math.Max(Parts.Length, other.Parts.Length);
            for (var i = 0; i < length; i++)
            {
                var left = i < Parts.Length ? Parts[i] : 0;
                var right = i < other.Parts.Length ? other.Parts[i] : 0;
                if (left != right) return left > right;
            }
            return !IsPrerelease && other.IsPrerelease;
        }
    }
}
