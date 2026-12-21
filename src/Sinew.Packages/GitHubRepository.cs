using System.Collections;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sinew.Packages;

/// <summary>A package published as releases of its own GitHub repository, outside the registry.</summary>
public interface IGitHubRepository : IRegistry
{
    /// <summary>owner/repo.</summary>
    string Repository { get; }

    /// <summary>The package's releases, named as its newest release's sinew.toml names it.</summary>
    IndexEntry Load();
}

/// <summary>
/// Reads a package from the releases of a GitHub repository: every release whose tag is a version
/// (1.2.0 or v1.2.0) and which has a .zip made by <c>sinew pack</c> attached is a version of the package.
/// The package's name, kind and dependencies come from the sinew.toml at the release's tag, and the
/// archive's SHA-256 from the digest GitHub keeps for every release asset. GITHUB_TOKEN or GH_TOKEN, when
/// set, is sent to the GitHub API for a higher rate limit.
/// </summary>
public sealed partial class GitHubRepository(string repository) : IGitHubRepository, IDisposable
{
    public const string SourcePrefix = "github:";

    private const string Api = "https://api.github.com";
    private const string Raw = "https://raw.githubusercontent.com";

    private readonly Dictionary<string, ProjectFile> _manifests = new(StringComparer.Ordinal);
    private IndexEntry? _entry;
    private HttpClient? _http;

    public string Repository { get; } = repository;

    public string Location => "github.com/" + Repository;

    /// <summary>owner/repo, as GitHub allows them.</summary>
    public static bool IsValidName(string text) => NamePattern().IsMatch(text);

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex NamePattern();

    private HttpClient Http => _http ??= CreateClient();

    public IndexEntry? Find(string name)
    {
        var entry = Load();
        return entry.Name == name ? entry : throw new PackageException(
            $"{Location} publishes a package named '{entry.Name}', not '{name}'; name the dependency {entry.Name} in sinew.toml");
    }

    public IndexEntry Load()
    {
        if (_entry is not null)
        {
            return _entry;
        }

        using var response = Send($"{Api}/repos/{Repository}/releases?per_page=100", api: true);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new PackageException($"there is no public repository {Location}");
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            throw new PackageException(
                $"GitHub refused to list the releases of {Location} ({(int)response.StatusCode}); it allows 60 requests an hour without a token. Set GITHUB_TOKEN and try again");
        }

        Ensure(response, $"the releases of {Location}");
        using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        var releases = new List<(string Tag, SemanticVersion Version, string Url, string Sha256, IReadOnlyDictionary<string, PlatformArchive>? Platforms)>();
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            {
                continue;
            }

            string tag = release.GetProperty("tag_name").GetString() ?? "";
            if (VersionOfTag(tag) is not { } version)
            {
                continue;
            }

            var zips = release.GetProperty("assets").EnumerateArray()
                .Where(a => a.GetProperty("name").GetString()!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var asset = zips.FirstOrDefault(a => a.GetProperty("name").GetString()!.EndsWith($"-{version}.zip", StringComparison.OrdinalIgnoreCase));
            if (asset.ValueKind == JsonValueKind.Undefined)
            {
                if (zips.Count != 1)
                {
                    continue;
                }

                asset = zips[0];
            }

            // a plugin's per-platform archives (name-1.2.0-osx-arm64.zip); only those GitHub keeps a digest for
            var platforms = new SortedDictionary<string, PlatformArchive>(StringComparer.Ordinal);
            foreach (var zip in zips)
            {
                string zipName = zip.GetProperty("name").GetString()!;
                string? platform = PlatformArchives.Known.FirstOrDefault(p => zipName.EndsWith($"-{version}-{p}.zip", StringComparison.OrdinalIgnoreCase));
                if (platform is not null && Digest(zip) is { Length: > 0 } platformSha)
                {
                    platforms[platform] = new PlatformArchive(zip.GetProperty("browser_download_url").GetString()!, platformSha);
                }
            }

            releases.Add((tag, version, asset.GetProperty("browser_download_url").GetString()!, Digest(asset), platforms.Count > 0 ? platforms : null));
        }

        if (releases.Count == 0)
        {
            throw new PackageException(
                $"{Location} has no releases with a package archive: publish one with a version tag (such as v0.1.0) and the .zip from sinew pack attached");
        }

        var newest = releases.MaxBy(r => r.Version);
        var manifest = Manifest(newest.Tag);
        string kind = manifest.Kind == "plugin" ? PackageKinds.Plugin : PackageKinds.Sinew;
        string name = manifest.Name ?? throw new PackageException($"{Location}: the sinew.toml at {newest.Tag} has no name");
        var versions = releases.Select(r => new IndexVersion(
            r.Version,
            r.Url,
            r.Sha256,
            new LazyList<DependencySpec>(() => DependenciesAt(r.Tag, name)),
            kind == PackageKinds.Plugin ? 1 : null,
            Yanked: false,
            r.Platforms)).ToList();
        string Field(string key) => manifest.Get(manifest.Kind!, key) ?? "";
        return _entry = new IndexEntry(name, Field("description"), kind, Field("licence"), versions);
    }

    /// <summary>The SHA-256 GitHub keeps for a release asset, or empty for assets uploaded before mid-2025.</summary>
    private static string Digest(JsonElement asset)
        => asset.TryGetProperty("digest", out var digest) && digest.GetString() is { } d && d.StartsWith("sha256:", StringComparison.Ordinal)
            ? d["sha256:".Length..].ToLowerInvariant()
            : "";

    public byte[] Download(string url)
    {
        using var response = Send(url, api: false);
        Ensure(response, url);
        return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    }

    /// <summary>The version a release tag names: 1.2.0, v1.2.0 or name-1.2.0.</summary>
    public static SemanticVersion? VersionOfTag(string tag)
    {
        for (int i = 0; i < tag.Length; i++)
        {
            if (char.IsAsciiDigit(tag[i]) && (i == 0 || tag[i - 1] is 'v' or 'V' or '-' or '_' or '/') &&
                SemanticVersion.TryParse(tag[i..], out var version))
            {
                return version;
            }
        }

        return null;
    }

    private IReadOnlyList<DependencySpec> DependenciesAt(string tag, string name)
    {
        var manifest = Manifest(tag);
        if (manifest.Name != name)
        {
            throw new PackageException($"{Location}: the sinew.toml at {tag} names the package '{manifest.Name}', not '{name}'");
        }

        if (manifest.Dependencies.FirstOrDefault(d => d.IsPath) is { } path)
        {
            throw new PackageException($"{Location} {tag} depends on {path.Name} by path, which cannot be installed from GitHub");
        }

        return manifest.Dependencies;
    }

    private ProjectFile Manifest(string tag)
    {
        if (_manifests.TryGetValue(tag, out var cached))
        {
            return cached;
        }

        string url = $"{Raw}/{Repository}/{Uri.EscapeDataString(tag)}/{ProjectFile.FileName}";
        using var response = Send(url, api: false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new PackageException($"{Location} has no {ProjectFile.FileName} at its release {tag}; a package keeps it at the top of the repository");
        }

        Ensure(response, url);
        var manifest = ProjectFile.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult(), $"{Location}@{tag}/{ProjectFile.FileName}");
        if (manifest.Kind is not ("package" or "plugin"))
        {
            throw new PackageException($"{Location}: the {ProjectFile.FileName} at {tag} has no [package] or [plugin] table");
        }

        return _manifests[tag] = manifest;
    }

    private HttpResponseMessage Send(string url, bool api)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (api)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            string? token = System.Environment.GetEnvironmentVariable("GITHUB_TOKEN") is { Length: > 0 } t ? t
                : System.Environment.GetEnvironmentVariable("GH_TOKEN") is { Length: > 0 } g ? g : null;
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        }

        try
        {
            return Http.SendAsync(request, HttpCompletionOption.ResponseContentRead).GetAwaiter().GetResult();
        }
        catch (HttpRequestException ex)
        {
            throw new PackageException($"could not reach {new Uri(url).Host}: {ex.Message}");
        }
        catch (TaskCanceledException)
        {
            throw new PackageException($"{new Uri(url).Host} did not answer within 100 seconds");
        }
    }

    private static void Ensure(HttpResponseMessage response, string what)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new PackageException($"could not download {what}: {(int)response.StatusCode} {response.ReasonPhrase}");
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("sinew");
        return client;
    }

    public void Dispose() => _http?.Dispose();
}

/// <summary>A list worked out the first time it is read.</summary>
internal sealed class LazyList<T>(Func<IReadOnlyList<T>> load) : IReadOnlyList<T>
{
    private IReadOnlyList<T>? _items;

    private IReadOnlyList<T> Items => _items ??= load();

    public int Count => Items.Count;

    public T this[int index] => Items[index];

    public IEnumerator<T> GetEnumerator() => Items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
