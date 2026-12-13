using System.Collections.Immutable;
using Sinew.Syntax;

namespace Sinew.Engine;

/// <summary>Finds and loads the packages that <c>use</c> names.</summary>
public interface IModuleResolver
{
    /// <summary>The names <c>use</c> can take here, for suggestions.</summary>
    IReadOnlyCollection<string> Names { get; }

    /// <summary>Loads a package's public names, or returns null when no package has that name.</summary>
    ModuleValue? Load(Interpreter interpreter, string name, TextSpan span);
}

/// <summary>A Sinew package as source files: everything defined at top level is public, except names starting with _.</summary>
public static class SinewModules
{
    /// <summary>Runs <paramref name="files"/> (path, text) in one scope of their own and collects their public names.</summary>
    public static ModuleValue Load(Interpreter interpreter, string name, IEnumerable<(string Path, string Text)> files)
    {
        var programs = files.Select(f => Parser.ParseProgram(new SourceText(f.Text, f.Path))).ToList();
        if (programs.Count > 0)
        {
            // the files are checked together, as one program, before any of them runs
            Checking.TypeChecker.Check(interpreter, new ProgramSyntax(programs[0].Source, [.. programs.SelectMany(p => p.Statements)]), includeGlobals: false);
        }

        var scope = new Environment(interpreter.Root);
        foreach (var program in programs)
        {
            interpreter.ExecuteModule(program, scope);
        }

        return new ModuleValue(name, [.. scope.LocalNames
            .Where(n => !n.StartsWith('_') && n != "args")
            .Select(n => new KeyValuePair<string, Value>(n, scope.TryGet(n, out var v) ? v : NothingValue.Instance))]);
    }
}

/// <summary>Packages loaded by an interpreter, each once; also refuses packages that use each other in a circle.</summary>
internal sealed class ModuleCache
{
    private readonly Dictionary<string, ModuleValue> _loaded = new(StringComparer.Ordinal);
    private readonly List<string> _loading = [];

    public ModuleValue Load(Interpreter interpreter, string name, TextSpan span)
    {
        if (_loaded.TryGetValue(name, out var cached))
        {
            return cached;
        }

        if (_loading.Contains(name))
        {
            throw SinewException.Runtime(
                $"packages use each other in a circle: {string.Join(" → ", _loading.SkipWhile(n => n != name).Append(name))}",
                span);
        }

        if (interpreter.Modules is not { } resolver)
        {
            throw SinewException.Runtime(
                $"there is no package named '{name}' here",
                span,
                "packages belong to a project: run sinew new project, then sinew add <package>");
        }

        _loading.Add(name);
        try
        {
            var module = resolver.Load(interpreter, name, span) ?? throw SinewException.Runtime(
                $"there is no package named '{name}' in this project",
                span,
                Suggestions.DidYouMean(name, resolver.Names) ?? (resolver.Names.Count == 0
                    ? $"add it with sinew add {name.Replace('_', '-')}"
                    : $"add it with sinew add {name.Replace('_', '-')}; installed: {string.Join(", ", resolver.Names)}"));
            _loaded[name] = module;
            return module;
        }
        finally
        {
            _loading.Remove(name);
        }
    }
}

public static class ModuleMembers
{
    /// <summary>A member of a package, or an error that names the package's public names.</summary>
    public static Value Get(ModuleValue module, string name, TextSpan span)
    {
        if (module.TryGet(name, out var value))
        {
            return value;
        }

        string hint = name.StartsWith('_')
            ? "names starting with _ are private to the package"
            : Suggestions.DidYouMean(name, module.Members.Select(m => m.Key)) ??
              (module.Members.Length == 0 ? "it has no public names" : "it has: " + string.Join(", ", module.Members.Select(m => m.Key)));
        throw SinewException.Runtime($"package {module.Name} has no '{name}'", span, hint);
    }

    public static ImmutableArray<KeyValuePair<string, Value>> Empty => [];
}
