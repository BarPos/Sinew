using System.Collections.Immutable;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine.Charts;

/// <summary>
/// A function that receives its arguments as written, like a verb, but does not need a table on its
/// left. Charts and marks use it so that <c>x: month</c> names a column instead of evaluating it.
/// </summary>
public sealed record SyntaxFunction(string FunctionName, string Usage, Func<SyntaxCall, Value> Body) : FunctionValue(FunctionName)
{
    public override IReadOnlyList<string> ParameterNames => ["..."];
}

/// <summary>A call of a <see cref="SyntaxFunction"/>: the value piped in (if any) and the arguments as written.</summary>
public sealed class SyntaxCall
{
    public SyntaxCall(Interpreter interpreter, Environment env, SyntaxFunction function, Value? input, TextSpan inputSpan, IReadOnlyList<Argument> arguments, TextSpan span)
    {
        Interpreter = interpreter;
        Env = env;
        Function = function;
        Input = input;
        InputSpan = inputSpan;
        Arguments = arguments;
        Span = span;
    }

    public Interpreter Interpreter { get; }

    public Environment Env { get; }

    public SyntaxFunction Function { get; }

    /// <summary>The value on the left of |, or null when called directly.</summary>
    public Value? Input { get; }

    public TextSpan InputSpan { get; }

    public IReadOnlyList<Argument> Arguments { get; }

    public TextSpan Span { get; }

    public SinewException Error(string message, TextSpan? span = null, string? hint = null)
        => SinewException.Runtime(message, span ?? Span, hint ?? $"usage: {Function.Usage}");

    public Value Evaluate(Expr expr) => Interpreter.Evaluate(expr, Env);
}

/// <summary>chart(), the marks, and the functions that change or save a chart.</summary>
public static class Charts
{
    /// <summary>Encodings a chart() call may set for all its layers.</summary>
    public static readonly string[] ChartChannels = ["x", "y", "color", "size", "label", "fill", "ymin", "ymax"];

    public static readonly string[] Themes = ["light", "dark"];

    private static readonly Dictionary<Mark, string[]> MarkChannels = new()
    {
        [Mark.Line] = ["x", "y", "color"],
        [Mark.Points] = ["x", "y", "color", "size"],
        [Mark.Area] = ["x", "y", "color", "stack"],
        [Mark.Bars] = ["x", "y", "color", "stack"],
        [Mark.Rule] = ["x", "y", "label"],
        [Mark.Text] = ["x", "y", "label"],
        [Mark.ErrorBar] = ["x", "ymin", "ymax", "color"],
        [Mark.Heat] = ["x", "y", "fill"],
    };

    private static readonly Dictionary<Mark, string> MarkUsage = new()
    {
        [Mark.Line] = "line(color: region)",
        [Mark.Points] = "points(size: orders)",
        [Mark.Area] = "area(color: region, stack: true)",
        [Mark.Bars] = "bars(color: region, stack: true)",
        [Mark.Rule] = "rule(y: 1500, label: \"target\")",
        [Mark.Text] = "text(label: total)",
        [Mark.ErrorBar] = "errorbar(ymin: low, ymax: high)",
        [Mark.Heat] = "heat(fill: total)",
    };

    public static string MarkName(Mark mark) => mark switch
    {
        Mark.ErrorBar => "errorbar",
        Mark.Arc => "pie",
        Mark.Hex => "hexbin",
        _ => mark.ToString().ToLowerInvariant(),
    };

    public static void Register(Environment env)
    {
        void Syntax(string name, string usage, Func<SyntaxCall, Value> body) => env.Define(name, new SyntaxFunction(name, usage, body));
        void Add(string name, string[] parameters, Func<CallContext, Value> body) => env.Define(name, new BuiltinFunction(name, parameters, body));

        Syntax("chart", "chart(monthly, x: month, y: total) + line()", MakeChart);

        foreach (var (mark, usage) in MarkUsage)
        {
            string name = MarkName(mark);
            FunctionValue? existing = env.TryGet(name, out var e) ? e as FunctionValue : null;
            Syntax(name, usage, call => MakeLayer(call, mark, existing));
        }

        Add("title", ["chart", "title", "subtitle?"], ctx =>
        {
            var chart = RequireChart(ctx, "title \"Paid revenue by region\"");
            return chart with { Title = RequireText(ctx, 1), Subtitle = ctx[2] is null ? chart.Subtitle : RequireText(ctx, 2) };
        });

        Add("size", ["chart", "width", "by"], ctx =>
        {
            var chart = RequireChart(ctx, "size 800 by 400");
            return chart with { Width = Pixels(ctx, 1, 160, 4000), Height = Pixels(ctx, 2, 120, 4000) };
        });

        Add("theme", ["chart", "name"], ctx =>
        {
            var chart = RequireChart(ctx, "theme \"dark\"");
            string name = RequireText(ctx, 1);
            if (!Themes.Contains(name))
            {
                throw ctx.Error($"unknown theme \"{name}\"", 1, Suggestions.DidYouMean(name, Themes) ?? "themes: " + string.Join(", ", Themes));
            }

            return chart with { Theme = name };
        });

        Add("labels", ["chart", "x?", "y?"], ctx =>
        {
            var chart = RequireChart(ctx, "labels(x: \"Month\", y: \"Revenue\")");
            return chart with
            {
                XLabel = ctx[1] is null ? chart.XLabel : RequireText(ctx, 1),
                YLabel = ctx[2] is null ? chart.YLabel : RequireText(ctx, 2),
            };
        });

        Syntax("scale", "scale(y: log)", Scale);
        Syntax("facet", "facet by region, columns: 3", Facet);

        Add("save", ["value", "path", "with?"], ctx =>
        {
            string path = RequireText(ctx, 1);
            RecordValue? options = ctx[2] switch
            {
                null => null,
                RecordValue record => record,
                var other => throw SinewException.Runtime(
                    $"the options after 'with' must be a record, not a {other.TypeName}", ctx.SpanOf(2), "write: save \"out/report.pdf\" with { paper: \"A4\" }"),
            };
            string extension = Path.GetExtension(path).TrimStart('.');
            // a plugin's own value keeps its own picture of a format it can make, such as a styled table's html,
            // even when another plugin writes every file of that format
            string format = extension.ToLowerInvariant() switch { "md" => "markdown", var other => other };
            bool ownPicture = ctx[0] is PluginObjectValue own && (own.CanPresent(format) || own.CanWrite(format))
                && extension.ToLowerInvariant() is "html" or "md" or "svg" or "png" or "csv" or "xlsx";
            if (!ownPicture && ctx.Interpreter.Renderers.TryGetValue(extension, out var renderer))
            {
                string target = Path.GetFullPath(Path.Combine(ctx.Interpreter.Tables.OutputDirectory ?? ctx.Interpreter.Tables.BaseDirectory, path));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                renderer(ctx[0]!, target, options, ctx.Span);
                ctx.Interpreter.Tables.Notes.WriteLine($"note: saved {path}");
                return NothingValue.Instance;
            }

            if (ctx.Interpreter.Pictures is not { } pictures)
            {
                throw ctx.Error("this engine cannot save pictures");
            }

            string full = Path.GetFullPath(Path.Combine(ctx.Interpreter.Tables.OutputDirectory ?? ctx.Interpreter.Tables.BaseDirectory, path));
            string note = pictures.Save(ctx[0]!, full, path, ctx.Span, ctx.SpanOf(1), options, options is null ? null : ctx.SpanOf(2));
            ctx.Interpreter.Tables.Notes.WriteLine("note: " + note);
            return NothingValue.Instance;
        });
    }

    private static Value MakeChart(SyntaxCall call)
    {
        var arguments = call.Arguments.ToList();
        Value? input = call.Input;
        TextSpan inputSpan = call.InputSpan;
        if (input is null)
        {
            if (arguments.Count == 0 || !arguments[0].IsPositional)
            {
                throw call.Error("chart needs a table first");
            }

            input = call.Evaluate(arguments[0].Value);
            inputSpan = arguments[0].Span;
            arguments.RemoveAt(0);
        }

        if (input is not TableValue table)
        {
            throw call.Error($"chart needs a table, got a {input.TypeName}", inputSpan);
        }

        var encodings = Encodings(call, arguments, [.. ChartChannels, .. call.Interpreter.PluginChannels.Except(ChartChannels).Order(StringComparer.Ordinal)], "chart");
        foreach (var encoding in encodings)
        {
            Check(table, encoding);
        }

        string? source = call.Input is null ? (call.Arguments[0].Value as NameExpr)?.Name : null;
        return new ChartValue(table, encodings, []) { Source = source };
    }

    private static Value MakeLayer(SyntaxCall call, Mark mark, FunctionValue? existing)
    {
        // text(x) with one plain value is still the conversion to text.
        if (existing is not null && (call.Input is not null || call.Arguments.Any(a => a.IsPositional)))
        {
            var values = new List<ArgumentValue>();
            if (call.Input is { } piped)
            {
                values.Add(new ArgumentValue(null, piped, call.InputSpan));
            }

            values.AddRange(call.Arguments.Select(a => new ArgumentValue(a.Name, call.Evaluate(a.Value), a.Span)));
            return call.Interpreter.Invoke(existing, values, call.Span);
        }

        string name = MarkName(mark);
        if (call.Input is not null)
        {
            throw call.Error($"{name}() is a chart layer; add it with +", call.Span, $"write: chart(t, x: …, y: …) + {name}()");
        }

        var encodings = Encodings(call, call.Arguments, MarkChannels[mark], name);
        if (mark == Mark.Text && !encodings.Any(e => e.Channel == "label"))
        {
            throw call.Error("text() needs label: the column or text to write");
        }

        if (mark == Mark.Rule && !encodings.Any(e => e.Channel is "x" or "y"))
        {
            throw call.Error("rule() needs x: or y: where the line goes");
        }

        return new LayerValue(mark, encodings, call.Span);
    }

    private static ImmutableArray<Encoding> Encodings(SyntaxCall call, IEnumerable<Argument> arguments, string[] allowed, string what)
    {
        var result = ImmutableArray.CreateBuilder<Encoding>();
        foreach (var argument in arguments)
        {
            if (argument.Kind != ArgumentKind.Named || argument.Name is null)
            {
                throw call.Error($"{what}() takes named encodings such as x: month", argument.Span);
            }

            if (!allowed.Contains(argument.Name))
            {
                throw call.Error($"{what}() has no encoding '{argument.Name}'", argument.Span,
                    Suggestions.DidYouMean(argument.Name, allowed) ?? $"{what}() takes " + string.Join(", ", allowed.Select(a => a + ":")));
            }

            if (result.Any(e => e.Channel == argument.Name))
            {
                throw call.Error($"'{argument.Name}' is given twice", argument.Span);
            }

            result.Add(new Encoding(argument.Name, argument.Value, call.Env));
        }

        return result.ToImmutable();
    }

    /// <summary>
    /// The function a plugin mark is called by, such as <c>charts.box(width: 0.5)</c>: named arguments that are its
    /// channels are encodings, as in any mark; the others are options, evaluated now.
    /// </summary>
    public static SyntaxFunction PluginMarkFunction(IPluginMark mark, string qualifiedName)
    {
        var channels = mark.Channels.Select(c => c.TrimEnd('?')).ToArray();
        string usage = $"chart(t, …) + {qualifiedName}({string.Join(", ", channels.Select(c => c + ": …"))})";
        return new SyntaxFunction(qualifiedName, usage, call =>
        {
            if (call.Input is not null)
            {
                throw call.Error($"{qualifiedName}() is a chart layer; add it with +", call.Span, $"write: chart(t, x: …, y: …) + {qualifiedName}()");
            }

            var encodings = ImmutableArray.CreateBuilder<Encoding>();
            var options = ImmutableArray.CreateBuilder<KeyValuePair<string, Value>>();
            foreach (var argument in call.Arguments)
            {
                if (argument.Kind != ArgumentKind.Named || argument.Name is null)
                {
                    throw call.Error($"{qualifiedName}() takes named encodings such as x: month", argument.Span);
                }

                if (encodings.Any(e => e.Channel == argument.Name) || options.Any(o => o.Key == argument.Name))
                {
                    throw call.Error($"'{argument.Name}' is given twice", argument.Span);
                }

                if (channels.Contains(argument.Name))
                {
                    encodings.Add(new Encoding(argument.Name, argument.Value, call.Env));
                }
                else if (argument.Value is NameExpr bare && !call.Env.TryGet(bare.Name, out _))
                {
                    // colour: region reads as a misspelt channel, not as an option set to an unknown variable
                    throw call.Error(
                        $"{qualifiedName}() has no channel '{argument.Name}'",
                        argument.Span,
                        Suggestions.DidYouMean(argument.Name, channels) ?? $"its channels are {string.Join(", ", channels)}");
                }
                else
                {
                    options.Add(new(argument.Name, call.Evaluate(argument.Value)));
                }
            }

            return new LayerValue(Mark.Plugin, encodings.ToImmutable(), call.Span) { Plugin = mark, Options = new RecordValue(options.ToImmutable()) };
        });
    }

    /// <summary>Binds an encoding against the table, so a misspelt column fails when the chart is built.</summary>
    public static void Check(TableValue table, Encoding encoding)
        => _ = new Binder(table.Engine.Interpreter, encoding.Env, table.Schema).Bind(encoding.Expr);

    /// <summary><c>chart + layer</c>.</summary>
    public static ChartValue AddLayer(ChartValue chart, LayerValue layer)
    {
        foreach (var encoding in layer.Encodings)
        {
            Check(layer.Data ?? chart.Table, encoding);
        }

        return chart.WithLayer(layer);
    }

    private static Value Scale(SyntaxCall call)
    {
        if (call.Input is not ChartValue chart)
        {
            throw call.Error("scale needs a chart on the left of |", call.InputSpan);
        }

        foreach (var argument in call.Arguments)
        {
            if (argument.Name is not ("x" or "y"))
            {
                throw call.Error("scale takes x: or y:", argument.Span);
            }

            string kind = argument.Value switch
            {
                NameExpr name => name.Name,
                StringExpr => call.Evaluate(argument.Value) is TextValue t ? t.Value : "",
                _ => "",
            };
            if (kind is not ("log" or "linear"))
            {
                throw call.Error($"unknown scale '{argument.Value.Span.Text}'", argument.Value.Span, "scales: linear, log");
            }

            chart = argument.Name == "x" ? chart with { XScale = kind } : chart with { YScale = kind };
        }

        return chart;
    }

    private static Value Facet(SyntaxCall call)
    {
        if (call.Input is not ChartValue chart)
        {
            throw call.Error("facet needs a chart on the left of |", call.InputSpan);
        }

        Encoding? by = null;
        int columns = 0;
        foreach (var argument in call.Arguments)
        {
            switch (argument.Name)
            {
                case "by":
                    by = new Encoding("facet", argument.Value, call.Env);
                    Check(chart.Table, by);
                    break;
                case "columns":
                    columns = call.Evaluate(argument.Value) is NumberValue { Value: >= 1 and <= 12 } n && n.Value == decimal.Truncate(n.Value)
                        ? (int)n.Value
                        : throw call.Error("columns must be a whole number from 1 to 12", argument.Value.Span);
                    break;
                default:
                    throw call.Error("facet takes by and columns:", argument.Span);
            }
        }

        return by is null ? throw call.Error("facet needs by: the column to split on") : chart with { Facet = by, FacetColumns = columns };
    }

    private static ChartValue RequireChart(CallContext ctx, string usage) => ctx[0] as ChartValue
        ?? throw ctx.Error($"{usage.Split(' ', '(')[0]} needs a chart, got a {ctx[0]!.TypeName}", 0, $"write: chart(t, x: …, y: …) + line() | {usage}");

    private static string RequireText(CallContext ctx, int index) => ctx[index] is TextValue t
        ? t.Value
        : throw ctx.Error($"expected text, got a {ctx[index]!.TypeName}", index);

    private static int Pixels(CallContext ctx, int index, int min, int max)
        => ctx[index] is NumberValue n && n.Value == decimal.Truncate(n.Value) && n.Value >= min && n.Value <= max
            ? (int)n.Value
            : throw ctx.Error($"a size must be a whole number of pixels from {min} to {max}", index);
}
