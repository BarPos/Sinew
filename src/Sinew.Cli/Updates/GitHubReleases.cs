using System.Net.Http.Headers;
using System.Text.Json;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli.Updates;

/// <summary>A published GitHub release of Sinew.</summary>
internal sealed record ReleaseInfo(ReleaseVersion Version, string Tag, string PageUrl, IReadOnlyDictionary<string, string> Assets);

/// <summary>Reads the latest release from the GitHub API. Drafts and prereleases are never "latest".</summary>
internal static class GitHubReleases
{
    public const string Repository = "BarPos/Sinew";

    /// <summary>SINEW_RELEASES_API points the check at another server, for testing.</summary>
    public static string ApiUrl =>
        Environment.GetEnvironmentVariable("SINEW_RELEASES_API") is { Length: > 0 } custom
            ? custom.TrimEnd('/')
            : $"https://api.github.com/repos/{Repository}/releases";

    public static HttpClient CreateClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("sinew", SinewEngine.Version));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    /// <summary>The latest release, or null when there is none yet.</summary>
    public static async Task<ReleaseInfo?> GetLatestAsync(HttpClient client, CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync($"{ApiUrl}/latest", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return Parse(json);
    }

    public static ReleaseInfo? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("tag_name", out var tagElement) || tagElement.GetString() is not { } tag
            || !ReleaseVersion.TryParse(tag, out var version))
        {
            return null;
        }

        string page = root.TryGetProperty("html_url", out var html) ? html.GetString() ?? "" : "";
        var assets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in list.EnumerateArray())
            {
                if (asset.TryGetProperty("name", out var name) && name.GetString() is { } assetName
                    && asset.TryGetProperty("browser_download_url", out var url) && url.GetString() is { } assetUrl)
                {
                    assets[assetName] = assetUrl;
                }
            }
        }

        return new ReleaseInfo(version, tag, page, assets);
    }
}
