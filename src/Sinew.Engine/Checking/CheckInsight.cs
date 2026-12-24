using Sinew.Syntax;

namespace Sinew.Engine.Checking;

/// <summary>
/// What the checker learned about a program, for an editor: the type of every name it bound and the table
/// each verb works on. It is filled while checking, so it holds what came before an error too.
/// </summary>
public sealed class CheckInsight
{
    /// <summary>The names bound in the program, in order, with the offset where each binding starts.</summary>
    public List<(string Name, int Offset, CType Type)> Bindings { get; } = [];

    /// <summary>For each verb applied to a table whose columns are known: where its name and arguments are, and the table.</summary>
    public List<(int Start, int End, TableT Table)> Verbs { get; } = [];

    /// <summary>The built-in names: functions, verbs and constants.</summary>
    public List<(string Name, CType Type, bool IsVerb)> Builtins { get; } = [];

    /// <summary>
    /// The names the program itself binds (variables, functions, parameters, arguments, watched sources), each with
    /// every place it is bound or used, for find references and rename. Built-in names and table columns are not here.
    /// </summary>
    public List<SymbolInfo> Symbols { get; } = [];

    /// <summary>Names plugins in use add for <c>show … as</c>, with their descriptions.</summary>
    public List<(string Name, string Description)> ShowNames { get; } = [];

    /// <summary>The name the program binds that is written at <paramref name="offset"/>, or null.</summary>
    public SymbolInfo? SymbolAt(int offset)
        => Symbols.FirstOrDefault(s => s.Places.Any(p => p.Start <= offset && offset <= p.Start + p.Length));

    /// <summary>The type of the last binding of <paramref name="name"/> made before <paramref name="offset"/>.</summary>
    public CType? TypeOf(string name, int offset)
        => Bindings.LastOrDefault(b => b.Name == name && b.Offset < offset) is { Name: not null } found ? found.Type : null;

    /// <summary>The table of the innermost verb whose arguments cover <paramref name="offset"/>.</summary>
    public TableT? TableAt(int offset)
        => Verbs.Where(v => v.Start <= offset && offset <= v.End).OrderByDescending(v => v.Start).Select(v => v.Table).FirstOrDefault();
}

/// <summary>What a name the program binds is.</summary>
public enum SymbolKind
{
    Variable,
    Function,
    Parameter,
    Argument,
}

/// <summary>A name the program binds, with every place it is written: where it is bound, and where it is used.</summary>
public sealed class SymbolInfo(string name, SymbolKind kind)
{
    public string Name { get; } = name;

    public SymbolKind Kind { get; } = kind;

    /// <summary>The places, in the order the checker met them; each covers just the name.</summary>
    public List<(int Start, int Length, bool IsDefinition)> Places { get; } = [];
}
