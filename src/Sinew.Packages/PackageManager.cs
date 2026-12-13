using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Sinew.Packages;

/// <summary>A package unpacked in .sinew/packages, or a project used through a path dependency.</summary>
public sealed record InstalledPackage(string Name, string Kind, string Directory, SemanticVersion? Version)
{
    public string ModuleName => Packages.ModuleName.Of(Name);
}

/// <summary>
/// sinew add, remove, install and upgrade: resolves [dependencies] against the registry, downloads and
/// checks archives, unpacks them into .sinew/packages and keeps sinew.lock in step.
/// </summary>
public sealed class PackageManager(Workspace workspace, IRegistry registry, TextWriter log)
{
    private const string HashMarker = ".sinew-sha256";

    /// <summary>Asked before a plugin version is installed for the first time. Without it, plugins are refused.</summary>
    public Func<IndexEntry, IndexVersion, bool>? ConfirmPlugin { get; set; }

    /// <summary>Type-checks a package after it is unpacked; throws <see cref="PackageException"/> when it fails.</summary>
    public Action<InstalledPackage, IReadOnlyList<InstalledPackage>>? Verify { get; set; }

    /// <summary>The newest plugin contract this sinew understands; plugins built for a newer one are refused.</summary>
    public int SdkContract { get; set; } = 1;

    public Workspace Workspace => workspace;

    /// <summary>
    /// Makes .sinew/packages match the lockfile. When a manifest asks for something the lockfile does not
    /// cover, the missing parts are resolved and the lockfile is updated, unless <paramref name="locked"/>.
    /// </summary>
    public LockFile Install(bool locked = false)
    {
        var current = LockFile.TryLoad(workspace.LockPath);
        var lockFile = Resolve(current, keepAll: true);
        if (locked && (current is null || !SameSet(current, lockFile)))
        {
            throw new PackageException(current is null
                ? $"there is no {LockFile.FileName}; run sinew install without --locked to create it"
                : $"{LockFile.FileName} is out of date with [dependencies]; run sinew install and commit the lockfile");
        }

        return Apply(current, lockFile);
    }

    /// <summary>Adds a dependency to the project's sinew.toml, then installs.</summary>
    public LockFile Add(string name, string? range, string? path)
    {
        var manifest = RequireManifest();
        string value;
        if (path is not null)
        {
            string full = Path.GetFullPath(Path.Combine(manifest.Directory, path));
            if (!File.Exists(Path.Combine(full, ProjectFile.FileName)))
            {
                throw new PackageException($"{path} has no {ProjectFile.FileName}");
            }

            value = $"{{ path = {LockFile.Quote(path.Replace('\\', '/'))} }}";
        }
        else
        {
            var entry = registry.Find(name) ?? throw NotFound(name);
            if (range is null)
            {
                var newest = entry.Versions.Where(v => !v.Yanked && !v.Version.IsPreRelease).Select(v => v.Version).Max()
                    ?? throw new PackageException($"{name} has no released version yet");
                range = "^" + newest;
            }
            else if (!VersionRange.TryParse(range, out _, out string? problem))
            {
                throw new PackageException(problem!);
            }

            value = LockFile.Quote(range);
        }

        string updated = ManifestEditor.SetDependency(manifest.Text, name, value);
        ProjectFile.Parse(updated, manifest.Path); // never write a file sinew cannot read back
        var previous = manifest.Text;
        File.WriteAllText(manifest.Path, updated);
        try
        {
            return Reload().Install();
        }
        catch
        {
            File.WriteAllText(manifest.Path, previous);
            throw;
        }
    }

    /// <summary>Removes a dependency from the project's sinew.toml and from the lockfile.</summary>
    public LockFile Remove(string name)
    {
        var manifest = RequireManifest();
        string updated = ManifestEditor.RemoveDependency(manifest.Text, name)
            ?? throw new PackageException($"{name} is not in [dependencies] of {manifest.Path}");
        File.WriteAllText(manifest.Path, updated);
        var reloaded = Reload();
        var current = LockFile.TryLoad(workspace.LockPath);
        return reloaded.Apply(current, reloaded.Resolve(current, keepAll: true));
    }

    /// <summary>Moves packages (all, or the ones named) to the newest versions their ranges allow.</summary>
    public LockFile Upgrade(IReadOnlyCollection<string> names)
    {
        var current = LockFile.TryLoad(workspace.LockPath);
        foreach (string name in names)
        {
            if (current?.Find(name) is null && !AllRoots().Any(r => r.Spec.Name == name))
            {
                throw new PackageException($"{name} is not a dependency of this project");
            }
        }

        var lockFile = Resolve(current, keepAll: false, unlock: names.Count == 0 ? null : new HashSet<string>(names, StringComparer.Ordinal));
        return Apply(current, lockFile);
    }

    /// <summary>The packages a program here can <c>use</c>: everything in the lockfile, and path dependencies.</summary>
    public IReadOnlyList<InstalledPackage> Available(LockFile? lockFile = null)
    {
        lockFile ??= LockFile.TryLoad(workspace.LockPath);
        var list = new List<InstalledPackage>();
        foreach (var (spec, from) in AllRoots().Where(r => r.Spec.IsPath))
        {
            if (list.All(p => p.Name != spec.Name))
            {
                list.Add(PathPackage(spec, from));
            }
        }

        foreach (var package in lockFile?.Packages ?? [])
        {
            list.Add(new InstalledPackage(package.Name, package.Kind, PackageDirectory(package.Name, package.Version), package.Version));
        }

        return list;
    }

    public string PackageDirectory(string name, SemanticVersion version)
        => Path.Combine(workspace.PackagesDirectory, name, version.ToString());

    // ----- Resolution -----

    /// <summary>
    /// Picks one version of every package the manifests need, directly or through other packages. Locked
    /// versions are kept while they still fit (all of them when <paramref name="keepAll"/>, else those not in
    /// <paramref name="unlock"/>); otherwise the newest version that fits every range is taken.
    /// </summary>
    private LockFile Resolve(LockFile? current, bool keepAll, IReadOnlySet<string>? unlock = null)
    {
        var roots = AllRoots().Where(r => !r.Spec.IsPath).Select(r => (r.Spec, From: r.From.Name ?? r.From.Path)).ToList();
        var chosen = new Dictionary<string, IndexVersion>(StringComparer.Ordinal);
        for (int round = 0; round < 100; round++)
        {
            var constraints = new Dictionary<string, List<(VersionRange Range, string From)>>(StringComparer.Ordinal);
            void Need(DependencySpec spec, string from)
            {
                if (!VersionRange.TryParse(spec.Range!, out var range, out string? problem))
                {
                    throw new PackageException($"{from}: {spec.Name}: {problem}");
                }

                if (!constraints.TryGetValue(spec.Name, out var list))
                {
                    constraints[spec.Name] = list = [];
                }

                list.Add((range, from));
            }

            foreach (var (spec, from) in roots)
            {
                Need(spec, from);
            }

            foreach (var (name, version) in chosen)
            {
                foreach (var dependency in version.Dependencies)
                {
                    Need(dependency, $"{name} {version.Version}");
                }
            }

            var next = new Dictionary<string, IndexVersion>(StringComparer.Ordinal);
            foreach (var (name, ranges) in constraints.OrderBy(c => c.Key, StringComparer.Ordinal))
            {
                var entry = registry.Find(name) ?? throw NotFound(name);
                var fitting = entry.Versions.Where(v => ranges.All(r => r.Range.Contains(v.Version))).ToList();
                bool mayKeep = keepAll || (unlock is not null && !unlock.Contains(name));
                var locked = mayKeep ? current?.Find(name) : null;
                var pick = locked is not null ? fitting.FirstOrDefault(v => v.Version == locked.Version) : null;
                pick ??= fitting.Where(v => !v.Yanked).MaxBy(v => v.Version);
                if (pick is null)
                {
                    string needs = string.Join("; ", ranges.Select(r => $"{r.From} needs {r.Range}"));
                    string has = string.Join(", ", entry.Versions.Where(v => !v.Yanked).Select(v => v.Version));
                    throw new PackageException($"no version of {name} fits: {needs}. The registry has: {(has.Length > 0 ? has : "none")}");
                }

                next[name] = pick;
            }

            if (next.Count == chosen.Count && next.All(n => chosen.TryGetValue(n.Key, out var c) && c.Version == n.Value.Version))
            {
                break;
            }

            chosen = next;
        }

        return new LockFile(chosen.Select(c =>
        {
            var entry = registry.Find(c.Key)!;
            var previous = current?.Find(c.Key);
            return new LockedPackage(c.Key, c.Value.Version, entry.Kind, c.Value.Url, c.Value.Sha256,
                [.. c.Value.Dependencies.Select(d => d.Name)], c.Value.Sdk,
                Approved: previous is { Approved: true } && previous.Version == c.Value.Version);
        }));
    }

    /// <summary>Downloads and unpacks what the new lockfile lists, reports the changes and writes it.</summary>
    private LockFile Apply(LockFile? current, LockFile lockFile)
    {
        var approved = new List<LockedPackage>();
        foreach (var package in lockFile.Packages)
        {
            var result = package;
            if (package.IsPlugin)
            {
                if (package.Sdk is int sdk && sdk > SdkContract)
                {
                    throw new PackageException(
                        $"{package.Name} {package.Version} is a plugin built for a newer sinew (plugin contract {sdk}, this sinew has {SdkContract}); run sinew update");
                }

                if (!package.Approved)
                {
                    var entry = registry.Find(package.Name)!;
                    var version = entry.Versions.First(v => v.Version == package.Version);
                    if (ConfirmPlugin is null || !ConfirmPlugin(entry, version))
                    {
                        throw new PackageException($"{package.Name} {package.Version} is a plugin and runs native code; it was not installed");
                    }

                    result = package with { Approved = true };
                }
            }

            EnsureUnpacked(result);
            approved.Add(result);
        }

        var final = new LockFile(approved);
        var available = Available(final);
        if (Verify is not null)
        {
            foreach (var package in final.Packages.Where(p => !p.IsPlugin && current?.Find(p.Name)?.Version != p.Version))
            {
                Verify(available.First(a => a.Name == package.Name), available);
            }
        }

        Report(current, final);
        if (final.Packages.Count > 0 || File.Exists(workspace.LockPath))
        {
            string text = final.ToToml();
            if (!File.Exists(workspace.LockPath) || File.ReadAllText(workspace.LockPath) != text)
            {
                File.WriteAllText(workspace.LockPath, text);
            }
        }

        return final;
    }

    private void EnsureUnpacked(LockedPackage package)
    {
        string target = PackageDirectory(package.Name, package.Version);
        string marker = Path.Combine(target, HashMarker);
        if (File.Exists(marker) && File.ReadAllText(marker).Trim() == package.Sha256)
        {
            return;
        }

        log.WriteLine($"  downloading {package.Name} {package.Version}");
        byte[] archive = registry.Download(package.Url);
        string actual = Convert.ToHexStringLower(SHA256.HashData(archive));
        if (actual != package.Sha256.ToLowerInvariant())
        {
            throw new PackageException(
                $"{package.Name} {package.Version}: the download's SHA-256 is {actual}, but the registry and lockfile say {package.Sha256}. Nothing was installed.");
        }

        string staging = target + ".partial-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            Extract(archive, staging);
            File.WriteAllText(Path.Combine(staging, HashMarker), package.Sha256 + "\n");
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    /// <summary>Unzips an archive, refusing entries that would land outside <paramref name="directory"/>.</summary>
    internal static void Extract(byte[] archive, string directory)
    {
        string root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            string destination = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!destination.StartsWith(root, StringComparison.Ordinal))
            {
                throw new PackageException($"the archive has an entry outside its folder: {entry.FullName}");
            }

            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: true);
        }
    }

    private void Report(LockFile? before, LockFile after)
    {
        foreach (var package in after.Packages)
        {
            var old = before?.Find(package.Name);
            if (old is null)
            {
                log.WriteLine($"  + {package.Name} {package.Version}");
            }
            else if (old.Version != package.Version)
            {
                log.WriteLine($"  {(package.Version > old.Version ? "↑" : "↓")} {package.Name} {old.Version} → {package.Version}");
            }
        }

        foreach (var package in before?.Packages ?? [])
        {
            if (after.Find(package.Name) is null)
            {
                log.WriteLine($"  - {package.Name} {package.Version}");
            }
        }
    }

    private static bool SameSet(LockFile a, LockFile b)
        => a.Packages.Count == b.Packages.Count && a.Packages.All(p => b.Find(p.Name) is { } q && q.Version == p.Version && q.Sha256 == p.Sha256);

    // ----- Manifests -----

    /// <summary>The dependencies of every project in the workspace, and of the projects they reach by path.</summary>
    private List<(DependencySpec Spec, ProjectFile From)> AllRoots()
    {
        var roots = new List<(DependencySpec, ProjectFile)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<ProjectFile>(workspace.Projects);
        while (queue.Count > 0)
        {
            var project = queue.Dequeue();
            if (!seen.Add(Path.GetFullPath(project.Path)))
            {
                continue;
            }

            foreach (var dependency in project.Dependencies)
            {
                roots.Add((dependency, project));
                if (dependency.Path is { } path)
                {
                    string file = Path.Combine(project.Directory, path, ProjectFile.FileName);
                    if (!File.Exists(file))
                    {
                        throw new PackageException($"{project.Path}: dependency {dependency.Name} points to {path}, which has no {ProjectFile.FileName}");
                    }

                    queue.Enqueue(ProjectFile.Load(file));
                }
            }
        }

        return roots;
    }

    private static InstalledPackage PathPackage(DependencySpec spec, ProjectFile from)
    {
        string directory = Path.GetFullPath(Path.Combine(from.Directory, spec.Path!));
        var file = ProjectFile.Load(Path.Combine(directory, ProjectFile.FileName));
        SemanticVersion.TryParse(file.Version, out var version);
        return new InstalledPackage(spec.Name, file.Kind == "plugin" ? PackageKinds.Plugin : PackageKinds.Sinew, directory, version);
    }

    private ProjectFile RequireManifest()
        => workspace.Manifest ?? throw new PackageException(
            "dependencies belong to a project: run this in a project folder (one whose sinew.toml has [project] or [package])");

    private PackageManager Reload()
    {
        var reloaded = Workspace.Find(workspace.Project?.Directory ?? workspace.RootDirectory)!;
        return new PackageManager(reloaded, registry, log) { ConfirmPlugin = ConfirmPlugin, Verify = Verify, SdkContract = SdkContract };
    }

    private PackageException NotFound(string name)
        => new($"there is no package named '{name}' in the registry ({registry.Location})");

    internal static string Sha256Of(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Which .snw files make up a Sinew package or a library project.</summary>
public static class ModuleFiles
{
    /// <summary>
    /// The package's <c>entry</c> when its sinew.toml names one, else src/lib.snw, else every .snw file under src/
    /// except the project's own entry program, in name order.
    /// </summary>
    public static IReadOnlyList<string> Of(string directory)
    {
        string manifestPath = Path.Combine(directory, ProjectFile.FileName);
        var manifest = File.Exists(manifestPath) ? ProjectFile.Load(manifestPath) : null;
        if (manifest?.Kind == "package" && manifest.Get("package", "entry") is { } entry)
        {
            return [Path.GetFullPath(Path.Combine(directory, entry))];
        }

        string lib = Path.Combine(directory, "src", "lib.snw");
        if (File.Exists(lib))
        {
            return [lib];
        }

        string src = Path.Combine(directory, "src");
        if (!Directory.Exists(src))
        {
            return [];
        }

        string? program = manifest?.Get("project", "entry") is { } main ? Path.GetFullPath(Path.Combine(directory, main)) : null;
        return [.. Directory.EnumerateFiles(src, "*.snw", SearchOption.AllDirectories)
            .Select(Path.GetFullPath)
            .Where(f => program is null || !Workspace.SamePath(f, program))
            .Order(StringComparer.Ordinal)];
    }
}
