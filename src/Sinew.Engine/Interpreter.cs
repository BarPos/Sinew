using System.Collections.Immutable;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>An argument after evaluation.</summary>
public readonly record struct ArgumentValue(string? Name, Value Value, TextSpan Span);

/// <summary>
/// The tree-walking interpreter for scalar code: bindings, functions, the pipe and arithmetic.
/// Table verbs arrive in milestone 2 and will build plans instead of running here.
/// </summary>
public sealed class Interpreter
{
    private const int MaxCallDepth = 1000;
    private int _depth;

    public Interpreter(TextWriter output)
    {
        Output = output;
        Root = Builtins.CreateEnvironment();
        Globals = new Environment(Root);
        Preview = ValueText.Repr;
    }

    /// <summary>Built-in functions. User code can shadow them but not change them.</summary>
    public Environment Root { get; }

    /// <summary>Top-level bindings of the program or REPL session.</summary>
    public Environment Globals { get; }

    public TextWriter Output { get; set; }

    /// <summary>Lets top-level names be bound again, as the REPL needs. Programs bind each name once.</summary>
    public bool AllowRebinding { get; set; }

    /// <summary>How <c>show</c> turns a value into text. The renderer replaces this.</summary>
    public Func<Value, string> Preview { get; set; }

    /// <summary>Runs a program and returns the value of its last expression statement.</summary>
    public Value Execute(ProgramSyntax program)
    {
        _depth = 0;
        return ExecuteStatements(program.Statements, Globals);
    }

    private Value ExecuteStatements(IReadOnlyList<Statement> statements, Environment env)
    {
        Value last = NothingValue.Instance;
        foreach (var statement in statements)
        {
            last = ExecuteStatement(statement, env);
        }

        return last;
    }

    private Value ExecuteStatement(Statement statement, Environment env)
    {
        switch (statement)
        {
            case BindingStatement binding:
            {
                var value = Evaluate(binding.Value, env);
                if (binding.Type is not null)
                {
                    var type = TypeResolver.Resolve(binding.Type);
                    value = Coerce(value, type, binding.Value.Span, $"'{binding.Name}'");
                }

                Bind(env, binding.Name, binding.NameSpan, value);
                return NothingValue.Instance;
            }

            case FunctionStatement function:
            {
                var types = function.Parameters
                    .Select(p => p.Type is null ? null : TypeResolver.Resolve(p.Type))
                    .ToList();
                Bind(env, function.Name, function.NameSpan, new UserFunction(function, env, types));
                return NothingValue.Instance;
            }

            case ShowStatement show:
            {
                var value = Evaluate(show.Value, env);
                Output.WriteLine(Preview(value));
                return NothingValue.Instance;
            }

            case ExpressionStatement expression:
                return Evaluate(expression.Expr, env);

            default:
                throw new InvalidOperationException($"Unknown statement {statement.GetType().Name}");
        }
    }

    private void Bind(Environment env, string name, TextSpan span, Value value)
    {
        if (env.ContainsLocal(name) && !(AllowRebinding && env == Globals))
        {
            throw SinewException.Runtime(
                $"'{name}' is already bound",
                span,
                "values are immutable: pick a new name");
        }

        env.Define(name, value);
    }

    // ----- Expressions -----

    public Value Evaluate(Expr expr, Environment env)
    {
        switch (expr)
        {
            case NumberExpr number:
                return new NumberValue(number.Value);
            case BoolExpr boolean:
                return BoolValue.Of(boolean.Value);
            case StringExpr text:
                return EvaluateString(text, env);
            case DateExpr date:
                return new DateValue(date.Value);
            case DateTimeExpr dateTime:
                return new DateTimeValue(dateTime.Value);
            case NameExpr name:
                return Lookup(name.Name, name.Span, env);
            case VariableExpr variable:
                return Lookup(variable.Name, variable.Span, env);
            case ListExpr list:
                return new ListValue([.. list.Items.Select(item => Evaluate(item, env))]);
            case RecordExpr record:
                return new RecordValue([.. record.Fields.Select(f => new KeyValuePair<string, Value>(f.Name, Evaluate(f.Value, env)))]);
            case UnaryExpr unary:
                return EvaluateUnary(unary, env);
            case BinaryExpr binary:
                return EvaluateBinary(binary, env);
            case MemberExpr member:
                return EvaluateMember(member, env);
            case IndexExpr index:
                return EvaluateIndex(index, env);
            case CallExpr call:
            {
                var callee = Evaluate(call.Callee, env);
                if (callee is not FunctionValue function)
                {
                    throw SinewException.Runtime($"a {callee.TypeName} cannot be called like a function", call.Callee.Span);
                }

                var arguments = call.Arguments.Select(a => new ArgumentValue(a.Name, Evaluate(a.Value, env), a.Span)).ToList();
                return Invoke(function, arguments, call.Span);
            }

            case PipeExpr pipe:
                return EvaluatePipe(pipe, env);
            case IfExpr ifExpr:
                return EvaluateIf(ifExpr, env);
            case BlockExpr block:
                return ExecuteStatements(block.Statements, new Environment(env));
            default:
                throw new InvalidOperationException($"Unknown expression {expr.GetType().Name}");
        }
    }

    private static Value Lookup(string name, TextSpan span, Environment env)
    {
        if (env.TryGet(name, out var value))
        {
            return value;
        }

        throw SinewException.Runtime($"unknown name '{name}'", span, Suggestions.DidYouMean(name, env.AllNames()));
    }

    private TextValue EvaluateString(StringExpr text, Environment env)
    {
        if (text.Segments is [TextSegment only])
        {
            return new TextValue(only.Text);
        }

        var sb = new System.Text.StringBuilder();
        foreach (var segment in text.Segments)
        {
            switch (segment)
            {
                case TextSegment literal:
                    sb.Append(literal.Text);
                    break;
                case ExprSegment embedded:
                    sb.Append(ValueText.ToText(Evaluate(embedded.Expr, env)));
                    break;
            }
        }

        return new TextValue(sb.ToString());
    }

    private Value EvaluateUnary(UnaryExpr unary, Environment env)
    {
        var operand = Evaluate(unary.Operand, env);
        return (unary.Op, operand) switch
        {
            (UnaryOp.Negate, NumberValue n) => new NumberValue(-n.Value),
            (UnaryOp.Negate, FloatValue f) => new FloatValue(-f.Value),
            (UnaryOp.Not, BoolValue b) => BoolValue.Of(!b.Value),
            (UnaryOp.Negate, _) => throw SinewException.Runtime($"cannot negate a {operand.TypeName}", unary.Operand.Span),
            _ => throw SinewException.Runtime($"'not' needs a bool, got a {operand.TypeName}", unary.Operand.Span),
        };
    }

    private Value EvaluateBinary(BinaryExpr binary, Environment env)
    {
        if (binary.Op is BinaryOp.And or BinaryOp.Or)
        {
            bool left = RequireBool(Evaluate(binary.Left, env), binary.Left.Span, binary.Op);
            if (binary.Op == BinaryOp.And ? !left : left)
            {
                return BoolValue.Of(left);
            }

            return BoolValue.Of(RequireBool(Evaluate(binary.Right, env), binary.Right.Span, binary.Op));
        }

        var a = Evaluate(binary.Left, env);
        var b = Evaluate(binary.Right, env);
        return Operators.Apply(binary, a, b);
    }

    private static bool RequireBool(Value value, TextSpan span, BinaryOp op)
    {
        if (value is BoolValue b)
        {
            return b.Value;
        }

        string word = op == BinaryOp.And ? "and" : "or";
        throw SinewException.Runtime($"'{word}' needs bool values, got a {value.TypeName}", span);
    }

    private Value EvaluateMember(MemberExpr member, Environment env)
    {
        var target = Evaluate(member.Target, env);
        if (target is RecordValue record)
        {
            if (record.TryGet(member.Name, out var value))
            {
                return value;
            }

            throw SinewException.Runtime(
                $"this record has no field '{member.Name}'",
                member.NameSpan,
                Suggestions.DidYouMean(member.Name, record.Fields.Select(f => f.Key)) ??
                "fields: " + string.Join(", ", record.Fields.Select(f => f.Key)));
        }

        throw SinewException.Runtime($"a {target.TypeName} has no field '{member.Name}'", member.NameSpan);
    }

    private Value EvaluateIndex(IndexExpr index, Environment env)
    {
        var target = Evaluate(index.Target, env);
        var key = Evaluate(index.Index, env);
        switch (target, key)
        {
            case (ListValue list, NumberValue n):
            {
                if (n.Value != decimal.Truncate(n.Value))
                {
                    throw SinewException.Runtime("a position must be a whole number", index.Index.Span);
                }

                if (n.Value == 0)
                {
                    throw SinewException.Runtime("positions start at 1", index.Index.Span, "use [1] for the first item and [-1] for the last");
                }

                decimal position = n.Value > 0 ? n.Value - 1 : list.Items.Length + n.Value;
                if (position < 0 || position >= list.Items.Length)
                {
                    throw SinewException.Runtime(
                        $"position {ValueText.FormatNumber(n.Value)} is outside this list of {list.Items.Length} items",
                        index.Index.Span);
                }

                return list.Items[(int)position];
            }

            case (RecordValue record, TextValue name):
                if (record.TryGet(name.Value, out var value))
                {
                    return value;
                }

                throw SinewException.Runtime($"this record has no field '{name.Value}'", index.Index.Span,
                    Suggestions.DidYouMean(name.Value, record.Fields.Select(f => f.Key)));

            default:
                throw SinewException.Runtime($"cannot index a {target.TypeName} with a {key.TypeName}", index.Span);
        }
    }

    private Value EvaluatePipe(PipeExpr pipe, Environment env)
    {
        var input = Evaluate(pipe.Input, env);
        var callee = Lookup(pipe.Function.Name, pipe.Function.Span, env);
        if (callee is not FunctionValue function)
        {
            throw SinewException.Runtime(
                $"'{pipe.Function.Name}' is a {callee.TypeName}, not a function, so it cannot follow |",
                pipe.Function.Span);
        }

        var arguments = new List<ArgumentValue>(pipe.Arguments.Count + 1) { new(null, input, pipe.Input.Span) };
        arguments.AddRange(pipe.Arguments.Select(a => new ArgumentValue(a.Name, Evaluate(a.Value, env), a.Span)));
        return Invoke(function, arguments, pipe.Span);
    }

    private Value EvaluateIf(IfExpr ifExpr, Environment env)
    {
        var condition = Evaluate(ifExpr.Condition, env);
        if (condition is not BoolValue b)
        {
            throw SinewException.Runtime($"'if' needs a bool condition, got a {condition.TypeName}", ifExpr.Condition.Span);
        }

        if (b.Value)
        {
            return Evaluate(ifExpr.Then, env);
        }

        return ifExpr.Else is null ? NothingValue.Instance : Evaluate(ifExpr.Else, env);
    }

    // ----- Calls -----

    public Value Invoke(FunctionValue function, IReadOnlyList<ArgumentValue> arguments, TextSpan span)
    {
        if (++_depth > MaxCallDepth)
        {
            _depth = 0;
            throw SinewException.Runtime($"calls are nested more than {MaxCallDepth} deep", span, "is a function calling itself without stopping?");
        }

        try
        {
            return function switch
            {
                UserFunction user => InvokeUser(user, arguments, span),
                BuiltinFunction builtin => InvokeBuiltin(builtin, arguments, span),
                _ => throw new InvalidOperationException("unknown function kind"),
            };
        }
        finally
        {
            if (_depth > 0)
            {
                _depth--;
            }
        }
    }

    private Value InvokeUser(UserFunction function, IReadOnlyList<ArgumentValue> arguments, TextSpan span)
    {
        var parameters = function.Declaration.Parameters;
        var names = parameters.Select(p => p.Name).ToList();
        var (bound, spans, _) = BindArguments(function.Name, names, arguments, hasRest: false);

        var scope = new Environment(function.Closure);
        for (int i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            Value value;
            TextSpan valueSpan;
            if (bound[i] is { } given)
            {
                value = given;
                valueSpan = spans[i];
            }
            else if (parameter.Default is not null)
            {
                value = Evaluate(parameter.Default, scope);
                valueSpan = parameter.Default.Span;
            }
            else
            {
                throw SinewException.Runtime(
                    $"{function.Name}() is missing its argument '{parameter.Name}'",
                    span,
                    $"{function.Name} takes ({string.Join(", ", names)})");
            }

            if (function.ParameterTypes[i] is { } type)
            {
                value = Coerce(value, type, valueSpan, $"parameter '{parameter.Name}'");
            }

            scope.Define(parameter.Name, value);
        }

        return Evaluate(function.Declaration.Body, scope);
    }

    private Value InvokeBuiltin(BuiltinFunction function, IReadOnlyList<ArgumentValue> arguments, TextSpan span)
    {
        bool hasRest = function.Parameters.Count > 0 && function.Parameters[^1].StartsWith("...", StringComparison.Ordinal);
        var names = function.Parameters.Select(p => p.TrimStart('.').TrimEnd('?')).ToList();
        if (hasRest)
        {
            names.RemoveAt(names.Count - 1);
        }

        var (bound, spans, rest) = BindArguments(function.Name, names, arguments, hasRest);
        for (int i = 0; i < names.Count; i++)
        {
            if (bound[i] is null && !function.Parameters[i].EndsWith('?'))
            {
                throw SinewException.Runtime(
                    $"{function.Name}() is missing its argument '{names[i]}'",
                    span,
                    $"{function.Name} takes ({string.Join(", ", function.Parameters)})");
            }
        }

        try
        {
            return function.Body(new CallContext(this, span, bound, spans, rest));
        }
        catch (OverflowException)
        {
            throw SinewException.Runtime("number overflow: the result is beyond about ±7.9 × 10^28", span);
        }
    }

    private static (Value?[] Bound, TextSpan[] Spans, ImmutableArray<Value> Extra) BindArguments(
        string functionName, IReadOnlyList<string> names, IReadOnlyList<ArgumentValue> arguments, bool hasRest)
    {
        var bound = new Value?[names.Count];
        var spans = new TextSpan[names.Count];
        var rest = ImmutableArray.CreateBuilder<Value>();
        int position = 0;
        bool seenNamed = false;

        foreach (var argument in arguments)
        {
            if (argument.Name is null)
            {
                if (seenNamed)
                {
                    throw SinewException.Runtime("positional arguments must come before named ones", argument.Span);
                }

                if (position < names.Count)
                {
                    bound[position] = argument.Value;
                    spans[position] = argument.Span;
                    position++;
                }
                else if (hasRest)
                {
                    rest.Add(argument.Value);
                }
                else
                {
                    throw SinewException.Runtime(
                        $"{functionName}() takes {names.Count} argument{(names.Count == 1 ? "" : "s")} but got more",
                        argument.Span,
                        $"{functionName} takes ({string.Join(", ", names)})");
                }

                continue;
            }

            seenNamed = true;
            int index = -1;
            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] == argument.Name)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                throw SinewException.Runtime(
                    $"{functionName}() has no parameter '{argument.Name}'",
                    argument.Span,
                    Suggestions.DidYouMean(argument.Name, names) ?? $"{functionName} takes ({string.Join(", ", names)})");
            }

            if (bound[index] is not null)
            {
                throw SinewException.Runtime($"'{argument.Name}' is given twice", argument.Span);
            }

            bound[index] = argument.Value;
            spans[index] = argument.Span;
        }

        return (bound, spans, rest.ToImmutable());
    }

    /// <summary>Checks a value against a declared type and applies dec() rounding.</summary>
    public static Value Coerce(Value value, SinewType type, TextSpan span, string what)
    {
        switch (type)
        {
            case AnyType:
                return value;
            case DecimalType dec when value is NumberValue n:
                return new NumberValue(dec.Apply(n.Value));
            case DecimalType when value is FloatValue:
                throw SinewException.Runtime(
                    $"{what} is {type.Name} but this is a float",
                    span,
                    "convert explicitly with decimal(x)");
            case FloatType when value is NumberValue n:
                return new FloatValue((double)n.Value);
            case FloatType when value is FloatValue:
                return value;
            case SimpleType simple when simple.TypeName == value.TypeName:
                return value;
            default:
                throw SinewException.Runtime($"{what} is {type.Name} but this is a {value.TypeName}", span);
        }
    }
}
