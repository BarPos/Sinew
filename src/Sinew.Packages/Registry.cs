using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tomlyn.Model;

namespace Sinew.Packages;

/// <summary>One published version of a package, as the registry lists it.</summary>
public sealed record IndexVersion(
    SemanticVersion Version,
    string Url,
    string Sha256,
    IReadOnlyList<DependencySpec> Dependencies,
    int? Sdk,
    bool Yanked,
    IReadOnlyDictionary<string, PlatformArchive>? Platforms = null);

/// <summary>A package's entry in the registry: packages/&lt;name&gt;/package.toml in SinewPackages.</summary>
public sealed record IndexEntry(
    string Name,
    string Description,
    string Kind,
    string Licence,
    IReadOnlyList<IndexVersion> Versions)
{
    public static IndexEntry Parse(string text, string source)
    {
        var file = ProjectFile.Parse(text, source);
        var root = file.Root;
        string Text(TomlTable table, string key, string? fallback = null)
            => table.TryGetValue(key, out var value) && value is string s ? s
                : fallback ?? throw new FormatException($"{source}: missing {key}");

        var versions = new List<IndexVersion>();
        if (root.TryGetValue("versions", out var list) && list is TomlTableArray array)
        {
            foreach (var entry in array)
            {
                var dependencies = new List<DependencySpec>();
                if (entry.TryGetValue("dependencies", out var d) && d is TomlTable deps)
                {
                    foreach (var (name, range) in deps)
                    {
                        dependencies.Add(new DependencySpec(name, range as string
                            ?? throw new FormatException($"{source}: dependency {name} must be a version range"), null));
                    }
                }

                versions.Add(new IndexVersion(
                    SemanticVersion.Parse(Text(entry, "version")),
                    Text(entry, "url"),
                    Text(entry, "sha256").ToLowerInvariant(),
                    dependencies,
                    entry.TryGetValue("sdk", out var sdk) && sdk is long s ? (int)s : null,
                    entry.TryGetValue("yanked", out var y) && y is true,
                    PlatformArchives.Parse(entry, source)));
            }
        }

        return new IndexEntry(
            Text(root, "name"),
            Text(root, "description", ""),
            Text(root, "kind", PackageKinds.Sinew),
            Text(root, "licence", ""),
            versions);
    }
}

/// <summary>Where package entries and archives come from.</summary>
public interface IRegistry
{
    /// <summary>A short name for messages and the lockfile.</summary>
    string Location { get; }

    /// <summary>The package's entry, or null when the registry has no package by that name.</summary>
    IndexEntry? Find(string name);

    /// <summary>Downloads a release archive.</summary>
    byte[] Download(string url);
}

/// <summary>
/// The SinewPackages registry, read over HTTPS from GitHub, or from a folder (a local clone, or tests).
/// SINEW_REGISTRY overrides the location.
/// </summary>
public sealed partial class Registry : IRegistry, IDisposable
{
    public const string DefaultLocation = "https://raw.githubusercontent.com/BarPos/SinewPackages/main";

    private readonly Dictionary<string, IndexEntry?> _cache = new(StringComparer.Ordinal);
    private HttpClient? _http;

    public Registry(string location)
    {
        Location = location.TrimEnd('/');
    }

    public string Location { get; }

    /// <summary>The registry from SINEW_REGISTRY, or SinewPackages on GitHub.</summary>
    public static Registry Default()
        => new(System.Environment.GetEnvironmentVariable("SINEW_REGISTRY") is { Length: > 0 } location ? location : DefaultLocation);

    private bool IsRemote => Location.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                             Location.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    private HttpClient Http => _http ??= CreateClient();

    public IndexEntry? Find(string name)
    {
        if (_cache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        string? text;
        string source = $"{Location}/packages/{name}/package.toml";
        if (IsRemote)
        {
            using var response = Send(source);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                text = null;
            }
            else
            {
                Ensure(response, $"the registry entry for {name}");
                text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            }
        }
        else
        {
            string path = Path.Combine(LocalPath(Location), "packages", name, "package.toml");
            text = File.Exists(path) ? File.ReadAllText(path) : null;
            source = path;
        }

        var entry = text is null ? null : IndexEntry.Parse(text, source);
        _cache[name] = entry;
        return entry;
    }

    /// <summary>
    /// The names of every package in the registry, sorted: the folders under packages/ that hold a package.toml. A
    /// registry in a folder is read directly; one on GitHub (raw.githubusercontent.com/owner/repo/branch) through the
    /// GitHub API, which allows 60 requests an hour without GITHUB_TOKEN or GH_TOKEN.
    /// </summary>
    public IReadOnlyList<string> List()
    {
        if (!IsRemote)
        {
            string packages = Path.Combine(LocalPath(Location), "packages");
            return Directory.Exists(packages)
                ? [.. Directory.EnumerateDirectories(packages)
                    .Where(d => File.Exists(Path.Combine(d, "package.toml")))
                    .Select(d => Path.GetFileName(d))
                    .Order(StringComparer.Ordinal)]
                : [];
        }

        var match = RawGitHub().Match(Location);
        if (!match.Success)
        {
            throw new PackageException($"cannot list the packages of {Location}: only a registry in a folder or on GitHub can be listed");
        }

        string url = $"https://api.github.com/repos/{match.Groups["owner"].Value}/{match.Groups["repo"].Value}/contents/packages?ref={Uri.EscapeDataString(match.Groups["ref"].Value)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if ((System.Environment.GetEnvironmentVariable("GITHUB_TOKEN") is { Length: > 0 } t ? t
                : System.Environment.GetEnvironmentVariable("GH_TOKEN")) is { Length: > 0 } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        HttpResponseMessage response;
        try
        {
            response = Http.SendAsync(request, HttpCompletionOption.ResponseContentRead).GetAwaiter().GetResult();
        }
        catch (HttpRequestException ex)
        {
            throw new PackageException($"could not reach api.github.com: {ex.Message}");
        }
        catch (TaskCanceledException)
        {
            throw new PackageException("api.github.com did not answer within 100 seconds");
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                throw new PackageException($"GitHub refused to list the registry ({(int)response.StatusCode}); it allows 60 requests an hour without a token. Set GITHUB_TOKEN and try again");
            }

            Ensure(response, "the list of packages");
            using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            if (json.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return [.. json.RootElement.EnumerateArray()
                .Where(e => e.TryGetProperty("type", out var type) && type.GetString() == "dir")
                .Select(e => e.TryGetProperty("name", out var name) ? name.GetString() : null)
                .OfType<string>()
                .Order(StringComparer.Ordinal)];
        }
    }

    [GeneratedRegex(@"^https://raw\.githubusercontent\.com/(?<owner>[^/]+)/(?<repo>[^/]+)/(?<ref>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex RawGitHub();

    public byte[] Download(string url)
    {
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            using var response = Send(url);
            Ensure(response, url);
            return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        }

        // a file:// URL or a path, relative to a local registry folder
        string path = LocalPath(url);
        if (!Path.IsPathRooted(path) && !IsRemote)
        {
            path = Path.Combine(LocalPath(Location), path);
        }

        return File.ReadAllBytes(path);
    }

    private HttpResponseMessage Send(string url)
    {
        try
        {
            return Http.GetAsync(url, HttpCompletionOption.ResponseContentRead).GetAwaiter().GetResult();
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

    private static string LocalPath(string location)
        => location.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ? new Uri(location).LocalPath : location;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("sinew");
        return client;
    }

    public void Dispose() => _http?.Dispose();
}

/// <summary>A problem with packages that stops the command, with a message for the person running it.</summary>
public sealed class PackageException(string message) : Exception(message);
