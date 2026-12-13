using Sinew.Engine;
using Sinew.Packages;
using Sinew.Syntax;

namespace BarPos.Sinew.Runtime;

/// <summary>
/// Finds the packages <c>use</c> names: the ones in sinew.lock (unpacked in .sinew/packages) and path
/// dependencies. Sinew packages run as source; plugins start as separate programs.
/// </summary>
internal sealed class PackageModules(IReadOnlyList<InstalledPackage> packages, List<PluginProcess> plugins) : IModuleResolver
{
    public IReadOnlyCollection<string> Names => [.. packages.Select(p => p.ModuleName)];

    public ModuleValue? Load(Interpreter interpreter, string name, TextSpan span)
    {
        var package = packages.FirstOrDefault(p => p.ModuleName == name);
        if (package is null)
        {
            return null;
        }

        if (!Directory.Exists(package.Directory))
        {
            throw SinewException.Runtime(
                $"the package {package.Name} {package.Version} is in sinew.lock but not installed",
                span,
                "run sinew install");
        }

        try
        {
            if (package.Kind == PackageKinds.Plugin)
            {
                var process = PluginProcess.Start(PluginProcess.FindProgram(package.Directory, package.Name), package.Name);
                plugins.Add(process);
                return PluginModule.Load(interpreter, process, name, span);
            }

            var files = ModuleFiles.Of(package.Directory);
            if (files.Count == 0)
            {
                throw SinewException.Runtime($"the package {package.Name} has no .snw files in src/", span);
            }

            return SinewModules.Load(interpreter, name, files.Select(f =>
                ($"{package.Name}/{Path.GetRelativePath(package.Directory, f).Replace('\\', '/')}", File.ReadAllText(f))));
        }
        catch (PackageException ex)
        {
            throw SinewException.Runtime(ex.Message, span);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw SinewException.Runtime($"could not start the plugin {package.Name}: {ex.Message}", span);
        }
    }
}
