using System.Text;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Input;

/// <summary>
/// Binds a script's command-line arguments to the names declared in its <c>args do … end</c> block.
/// Every argument is converted and checked before the rest of the script runs, so a bad value stops
/// the run before any data is read.
/// </summary>
public sealed class ScriptArgumentParser
{
    private readonly Interpreter _interpreter;
    private readonly ArgsStatement _block;
    private readonly List<(ArgumentDecl Decl, SinewType Type)> _declared = [];

    public ScriptArgumentParser(Interpreter interpreter, ArgsStatement block)
    {
        _interpreter = interpreter;
        _block = block;
        foreach (var decl in block.Arguments)
        {
            var type = _interpreter.ResolveType(decl.Type);
            var inner = type is OptionalType o ? o.Inner : type;
            if (inner is ColumnParameterType or AnyType or SimpleType { TypeName: "list" or "record" or "function" })
            {
                throw new SinewException(ErrorKind.Type, $"an argument cannot be {inner.Name}", decl.Type.Span,
                    "arguments are text, path, int, number, dec(n), float, bool, date or datetime");
            }

            _declared.Add((decl, type));
        }
    }

    /// <summary>The <c>args</c> value a script sees: <c>args.raw</c> is everything after <c>--</c>.</summary>
    public static RecordValue RawRecord(IReadOnlyList<string> arguments, IEnumerable<KeyValuePair<string, Value>>? declared = null)
        => new([new("raw", new ListValue([.. arguments.Select(a => (Value)new TextValue(a))])), .. declared ?? []]);

    private static string OptionName(string name) => "--" + name.Replace('_', '-');

    private static bool IsFlag(SinewType type) => type is SimpleType { TypeName: "bool" } or OptionalType { Inner: SimpleType { TypeName: "bool" } };

    /// <summary>Defines each declared argument as a variable. Returns false when --help was printed instead.</summary>
    public bool Bind(Environment globals)
    {
        var arguments = _interpreter.Arguments;
        if (arguments.Contains("--help") && !_declared.Any(d => d.Decl.Name == "help"))
        {
            _interpreter.Output.Write(Help());
            return false;
        }

        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        var positional = new List<string>();
        for (int i = 0; i < arguments.Count; i++)
        {
            string token = arguments[i];
            if (token == "--")
            {
                positional.AddRange(arguments.Skip(i + 1));
                break;
            }

            if (!token.StartsWith("--", StringComparison.Ordinal) || token.Length == 2)
            {
                positional.Add(token);
                continue;
            }

            int equals = token.IndexOf('=', StringComparison.Ordinal);
            string option = equals < 0 ? token[2..] : token[2..equals];
            string name = option.Replace('-', '_');
            var match = _declared.FirstOrDefault(d => d.Decl.Name == name);
            if (match.Decl is null)
            {
                string? close = Suggestions.Closest(option, _declared.Select(d => d.Decl.Name.Replace('_', '-')));
                throw Problem($"unknown argument --{option}", close is null ? "see --help" : $"did you mean --{close}?");
            }

            if (given.ContainsKey(name))
            {
                throw Problem($"{OptionName(name)} is given twice");
            }

            if (equals >= 0)
            {
                given[name] = token[(equals + 1)..];
            }
            else if (IsFlag(match.Type))
            {
                given[name] = "true";
            }
            else if (i + 1 < arguments.Count)
            {
                given[name] = arguments[++i];
            }
            else
            {
                throw Problem($"{OptionName(name)} needs a value", $"write {OptionName(name)} <{match.Type.Name}>");
            }
        }

        var queue = new Queue<string>(positional);
        foreach (var (decl, type) in _declared)
        {
            if (!given.ContainsKey(decl.Name) && !IsFlag(type) && queue.Count > 0)
            {
                given[decl.Name] = queue.Dequeue();
            }
        }

        if (queue.Count > 0)
        {
            throw Problem($"too many arguments: '{queue.Peek()}' has no place", "see --help");
        }

        var bound = new List<KeyValuePair<string, Value>>();
        foreach (var (decl, type) in _declared)
        {
            var value = Resolve(decl, type, given.TryGetValue(decl.Name, out string? text) ? text : null);
            globals.Define(decl.Name, value);
            bound.Add(new(decl.Name, value));
        }

        globals.Define("args", RawRecord(arguments, bound));
        return true;
    }

    private Value Resolve(ArgumentDecl decl, SinewType type, string? text)
    {
        if (text is not null)
        {
            var value = TextConversion.Convert(text, type, out string? problem);
            return value ?? throw new SinewException(
                ErrorKind.Runtime,
                $"argument {OptionName(decl.Name)}: {problem}",
                decl.NameSpan,
                $"{OptionName(decl.Name)} is {type.Name}");
        }

        Value? fallback = decl.Default is null
            ? null
            : Interpreter.Coerce(_interpreter.Evaluate(decl.Default, _interpreter.Globals), type, decl.Default.Span, $"the default of {decl.Name}");

        if (decl.Question is not null && (_interpreter.Input.IsInteractive || fallback is null))
        {
            var question = _interpreter.Evaluate(decl.Question, _interpreter.Globals);
            if (question is not TextValue q)
            {
                throw SinewException.Runtime("the question after ask must be text", decl.Question.Span);
            }

            if (type is OptionalType && fallback is null && !_interpreter.Input.IsInteractive)
            {
                return MissingValue.Instance;
            }

            return Questions.Ask(_interpreter, q.Value, type, fallback, decl.Question.Span);
        }

        if (fallback is not null)
        {
            return fallback;
        }

        if (type is OptionalType)
        {
            return MissingValue.Instance;
        }

        throw new SinewException(
            ErrorKind.Runtime,
            $"missing argument {OptionName(decl.Name)}",
            decl.NameSpan,
            $"usage: {Usage()}");
    }

    private SinewException Problem(string message, string? hint = null)
        => new(ErrorKind.Runtime, message, null, hint ?? $"usage: {Usage()}");

    private string Usage()
    {
        var parts = new List<string>();
        foreach (var (decl, type) in _declared)
        {
            bool required = decl.Default is null && decl.Question is null && type is not OptionalType && !IsFlag(type);
            string inner = IsFlag(type) ? OptionName(decl.Name) : $"{OptionName(decl.Name)} <{Bare(type)}>";
            parts.Add(required ? $"<{decl.Name}>" : $"[{inner}]");
        }

        return $"sinew run {_interpreter.ScriptName} -- {string.Join(" ", parts)}".TrimEnd();
    }

    private static string Bare(SinewType type) => type is OptionalType o ? o.Inner.Name : type.Name;

    /// <summary>Generated from the args block: names, types, defaults and the comment at the end of each line.</summary>
    public string Help()
    {
        var rows = new List<(string Name, string Detail, string Comment)>();
        foreach (var (decl, type) in _declared)
        {
            string name = IsFlag(type) ? OptionName(decl.Name) : $"{OptionName(decl.Name)} <{Bare(type)}>";
            var details = new List<string>();
            if (decl.Default is not null)
            {
                details.Add("default " + decl.Default.Span.Text.Trim());
            }
            else if (type is OptionalType || IsFlag(type))
            {
                details.Add(IsFlag(type) ? "default false" : "may be left out");
            }
            else if (decl.Question is null)
            {
                details.Add("required");
            }

            if (decl.Question is not null)
            {
                details.Add("asks " + decl.Question.Span.Text.Trim());
            }

            rows.Add((name, string.Join(", ", details), decl.Help ?? ""));
        }

        int nameWidth = rows.Count == 0 ? 0 : rows.Max(r => r.Name.Length);
        int detailWidth = rows.Count == 0 ? 0 : rows.Max(r => r.Detail.Length);
        var sb = new StringBuilder();
        sb.Append("Usage: ").AppendLine(Usage());
        sb.AppendLine();
        sb.AppendLine("Arguments:");
        foreach (var (name, detail, comment) in rows)
        {
            sb.Append("  ").Append(name.PadRight(nameWidth)).Append("  ").Append(detail.PadRight(detailWidth));
            if (comment.Length > 0)
            {
                sb.Append("  ").Append(comment);
            }

            sb.Length = sb.ToString().TrimEnd().Length;
            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine("Give arguments by name in any order, or without names in the order above (flags only by name).");
        return sb.ToString();
    }
}
