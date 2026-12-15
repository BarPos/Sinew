namespace Sinew.Syntax;

/// <summary>Base of every syntax tree node. Each node keeps its span so errors can point at it.</summary>
public abstract record Node(TextSpan Span);

// ----- Expressions -----

public abstract record Expr(TextSpan Span) : Node(Span);

/// <summary>A number literal, with its unit when one is written: <c>12.5 zl</c>.</summary>
public sealed record NumberExpr(TextSpan Span, decimal Value, UnitSyntax? Unit = null) : Expr(Span);

/// <summary>A unit as written: <c>zl</c> after a number, or <c>zl/kg</c> in a type.</summary>
public sealed record UnitSyntax(TextSpan Span, IReadOnlyList<UnitFactor> Factors)
{
    public override string ToString() => Span.Text;
}

/// <summary>One named unit in a <see cref="UnitSyntax"/>, with its power (-1 after '/').</summary>
public sealed record UnitFactor(string Name, int Power, TextSpan Span);

public sealed record BoolExpr(TextSpan Span, bool Value) : Expr(Span);

public sealed record StringExpr(TextSpan Span, IReadOnlyList<StringSegment> Segments) : Expr(Span);

public abstract record StringSegment;

public sealed record TextSegment(string Text) : StringSegment;

public sealed record ExprSegment(Expr Expr) : StringSegment;

public sealed record DateExpr(TextSpan Span, DateOnly Value) : Expr(Span);

public sealed record DateTimeExpr(TextSpan Span, DateTime Value) : Expr(Span);

/// <summary>A bare name. Inside table verbs (milestone 2) it is looked up as a column first.</summary>
public sealed record NameExpr(TextSpan Span, string Name) : Expr(Span);

/// <summary><c>$name</c>: always a variable, never a column.</summary>
public sealed record VariableExpr(TextSpan Span, string Name) : Expr(Span);

public sealed record ListExpr(TextSpan Span, IReadOnlyList<Expr> Items) : Expr(Span);

public sealed record RecordExpr(TextSpan Span, IReadOnlyList<RecordField> Fields) : Expr(Span);

public sealed record RecordField(string Name, TextSpan NameSpan, Expr Value);

public enum UnaryOp
{
    Negate,
    Not,
}

public sealed record UnaryExpr(TextSpan Span, UnaryOp Op, Expr Operand) : Expr(Span);

public enum BinaryOp
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,
    Equal,
    NotEqual,
    Less,
    LessEqual,
    Greater,
    GreaterEqual,
    In,
    And,
    Or,

    /// <summary><c>12.0 ± 0.4</c> (or <c>+/-</c>): a value with an error margin.</summary>
    PlusMinus,
}

public sealed record BinaryExpr(TextSpan Span, BinaryOp Op, Expr Left, Expr Right, TextSpan OperatorSpan) : Expr(Span);

public sealed record MemberExpr(TextSpan Span, Expr Target, string Name, TextSpan NameSpan) : Expr(Span);

public sealed record IndexExpr(TextSpan Span, Expr Target, Expr Index) : Expr(Span);

public enum ArgumentKind
{
    /// <summary><c>f(x)</c></summary>
    Positional,

    /// <summary><c>f(name: x)</c>, or a verb word such as <c>by x</c> or <c>on x</c>.</summary>
    Named,

    /// <summary><c>total = sum(amount)</c> or <c>pct: dec(1) = …</c>: a new column, for table verbs.</summary>
    Assign,
}

/// <summary>
/// An argument. For <see cref="ArgumentKind.Assign"/>, <see cref="Name"/> is the new column's name and
/// <see cref="Type"/> its optional declared type.
/// </summary>
public sealed record Argument(TextSpan Span, string? Name, Expr Value, ArgumentKind Kind = ArgumentKind.Positional, TypeExpr? Type = null)
{
    public bool IsPositional => Kind == ArgumentKind.Positional;
}

/// <summary>
/// <c>… | show [as representation]</c>: shows the value at the end of a pipeline, like a show statement.
/// <see cref="As"/> is a name such as <c>bars</c>, a call such as <c>chart(x: month, y: total)</c>, or null.
/// </summary>
public sealed record ShowExpr(TextSpan Span, Expr Value, Expr? As = null) : Expr(Span);

/// <summary><c>x desc</c> or <c>x asc</c>: a sort order, allowed in sort, top and rank.</summary>
public sealed record OrderExpr(TextSpan Span, Expr Value, bool Descending) : Expr(Span);

/// <summary><c>x is missing</c> or <c>x is not missing</c>.</summary>
public sealed record IsMissingExpr(TextSpan Span, Expr Value, bool Negated) : Expr(Span);

/// <summary><c>x is unique</c>: no value of the list or column appears twice.</summary>
public sealed record IsUniqueExpr(TextSpan Span, Expr Value) : Expr(Span);

/// <summary><c>no missing in x</c>, written after expect or warn.</summary>
public sealed record NoMissingExpr(TextSpan Span, Expr Value) : Expr(Span);

/// <summary><c>date within last 31 days</c>: true when the date is in the period that ends today.</summary>
public sealed record WithinExpr(TextSpan Span, Expr Value, Expr Amount, string Period) : Expr(Span);

/// <summary><c>explain x</c> (where a value came from) or <c>why t[1]</c> (which input rows made a row).</summary>
public sealed record ExplainExpr(TextSpan Span, bool Why, Expr Target) : Expr(Span);

/// <summary>A type written where a value is expected, as in <c>ask("Rows?", type: int)</c>.</summary>
public sealed record TypeLiteralExpr(TextSpan Span, TypeExpr Type) : Expr(Span);

/// <summary>
/// <c>read csv "file" [as { col: type, … }] [with { option: value, … }]</c>, or <c>read csv stdin</c>.
/// <see cref="Source"/> is null for stdin.
/// </summary>
public sealed record ReadExpr(
    TextSpan Span,
    string Format,
    TextSpan FormatSpan,
    Expr? Source,
    IReadOnlyList<ColumnTypeDecl> Types,
    Expr? Options) : Expr(Span)
{
    /// <summary><c>read sql db "select …"</c>: the query after the connection, which is <see cref="Source"/>.</summary>
    public Expr? Query { get; init; }

    /// <summary><c>read xlsx "x.xlsx" sheet "March"</c>: the sheet name.</summary>
    public Expr? Sheet { get; init; }

    /// <summary><c>read xlsx "x.xlsx" range "B3:F40"</c>: the cells to read.</summary>
    public Expr? Range { get; init; }

    /// <summary>
    /// <c>read csv "x.csv" as Sale</c>: a named schema (a name, or <c>package.Sale</c>) whose column types
    /// apply; types written in <c>as { … }</c> win over it.
    /// </summary>
    public Expr? Schema { get; init; }
    /// <summary><c>read sql db "select …" cache 1 h</c>: how long the query's rows may be reused.</summary>
    public Expr? Cache { get; init; }
}

/// <summary>
/// <c>report "Title" do … end</c>: a document of text, pictures and sections. Inside it, <c>show</c>
/// adds a picture instead of printing it.
/// </summary>
public sealed record ReportExpr(TextSpan Span, Expr Title, BlockExpr Body) : Expr(Span);

public sealed record ColumnTypeDecl(TextSpan Span, string Name, TypeExpr Type);

public sealed record CallExpr(TextSpan Span, Expr Callee, IReadOnlyList<Argument> Arguments) : Expr(Span);

/// <summary><c>input | function(args)</c>, which means <c>function(input, args)</c>.</summary>
public sealed record PipeExpr(TextSpan Span, Expr Input, NameExpr Function, IReadOnlyList<Argument> Arguments) : Expr(Span);

/// <summary><c>if cond do … else … end</c>. <see cref="Else"/> is a block, another if, or null.</summary>
public sealed record IfExpr(TextSpan Span, Expr Condition, BlockExpr Then, Expr? Else) : Expr(Span)
{
    /// <summary>The word before the condition, for errors: "if", or "when" for a branch of a case expression.</summary>
    public string Keyword { get; init; } = "if";
}

/// <summary><c>x => x * 2</c> or <c>(a, b) => a + b</c>: a function without a name, as a value.</summary>
public sealed record LambdaExpr(TextSpan Span, IReadOnlyList<Parameter> Parameters, Expr Body) : Expr(Span)
{
    private FunctionStatement? _declaration;

    /// <summary>The lambda as a function declaration named "lambda", so it runs like any function.</summary>
    public FunctionStatement Declaration => _declaration ??= new FunctionStatement(Span, "lambda", Span, Parameters, Body);
}

/// <summary><c>do … end</c>: runs its statements in a new scope; its value is the last expression's.</summary>
public sealed record BlockExpr(TextSpan Span, IReadOnlyList<Statement> Statements) : Expr(Span);

// ----- Statements -----

public abstract record Statement(TextSpan Span) : Node(Span);

/// <summary><c>name = expr</c> or <c>name: type = expr</c>; <c>live name = expr</c> when <see cref="Live"/>.</summary>
public sealed record BindingStatement(TextSpan Span, string Name, TextSpan NameSpan, TypeExpr? Type, Expr Value) : Statement(Span)
{
    /// <summary>A live binding is a formula: it is computed again when a watched source it uses changes.</summary>
    public bool Live { get; init; }
}

/// <summary>
/// <c>watch "logs/*.csv" as logs</c> or <c>watch sql db "select …" as visits every 5 min</c>: binds a table
/// that is read again when its source changes. <see cref="Source"/> is a path (or glob) or a
/// <see cref="ReadExpr"/>; <see cref="Every"/> the polling interval, such as <c>5 min</c>.
/// </summary>
public sealed record WatchStatement(TextSpan Span, Expr Source, string Name, TextSpan NameSpan, Expr? Every) : Statement(Span);

/// <summary><c>text "…"</c> or <c>text describe(…)</c> inside a report: a paragraph.</summary>
public sealed record TextStatement(TextSpan Span, Expr Value) : Statement(Span);

/// <summary><c>section "Title" do … end</c> inside a report: a heading and what follows it.</summary>
public sealed record SectionStatement(TextSpan Span, Expr Title, BlockExpr Body) : Statement(Span);

public sealed record Parameter(TextSpan Span, string Name, TypeExpr? Type, Expr? Default);

/// <summary><c>fn name(params) = expr</c> or <c>fn name(params) do … end</c>.</summary>
public sealed record FunctionStatement(TextSpan Span, string Name, TextSpan NameSpan, IReadOnlyList<Parameter> Parameters, Expr Body) : Statement(Span);

/// <summary><c>show value [as representation]</c>.</summary>
public sealed record ShowStatement(TextSpan Span, Expr Value, Expr? As = null) : Statement(Span);

public sealed record ExpressionStatement(TextSpan Span, Expr Expr) : Statement(Span);

/// <summary>
/// <c>unit kg</c>, <c>unit g = kg / 1000</c> or <c>unit zl = currency "PLN"</c>. <see cref="Definition"/> is
/// the expression after '=' for a derived unit; <see cref="Currency"/> the code for a currency.
/// </summary>
public sealed record UnitStatement(TextSpan Span, string Name, TextSpan NameSpan, Expr? Definition, string? Currency) : Statement(Span);

/// <summary>
/// <c>type Sale = { amount: zl dec(2), date: date }</c>: a named schema, used as <c>read csv "x.csv" as Sale</c>.
/// </summary>
public sealed record SchemaStatement(TextSpan Span, string Name, TextSpan NameSpan, IReadOnlyList<ColumnTypeDecl> Columns) : Statement(Span);

/// <summary><c>expect condition</c> stops the run when the data breaks it; <c>warn condition</c> reports and continues.</summary>
public sealed record CheckStatement(TextSpan Span, bool IsWarning, Expr Condition) : Statement(Span);

/// <summary>
/// A type annotation such as <c>text</c>, <c>float</c>, <c>text?</c>, <c>dec(2, round: even)</c> or
/// <c>zl dec(2)</c>. With a unit, <see cref="Name"/> is the number type after it (number when none is written).
/// </summary>
public sealed record TypeExpr(TextSpan Span, string Name, IReadOnlyList<Argument> Arguments, bool Optional = false, UnitSyntax? Unit = null)
{
    public override string ToString() => Span.Text;
}

/// <summary>One line of an <c>args do … end</c> block: <c>name: type [= default] [ask "question"]  # help</c>.</summary>
public sealed record ArgumentDecl(
    TextSpan Span,
    string Name,
    TextSpan NameSpan,
    TypeExpr Type,
    Expr? Default,
    Expr? Question,
    string? Help);

/// <summary>The <c>args do … end</c> block that declares a script's command-line arguments.</summary>
public sealed record ArgsStatement(TextSpan Span, IReadOnlyList<ArgumentDecl> Arguments) : Statement(Span);

/// <summary><c>use name [as alias] [(a, b as c)]</c>: a package's public names.</summary>
public sealed record UseStatement(TextSpan Span, string Module, TextSpan ModuleSpan, string? Alias, IReadOnlyList<UseImport>? Imports) : Statement(Span);

public sealed record UseImport(string Name, string? Alias, TextSpan Span)
{
    public string BoundName => Alias ?? Name;
}

public sealed record ProgramSyntax(SourceText Source, IReadOnlyList<Statement> Statements);
