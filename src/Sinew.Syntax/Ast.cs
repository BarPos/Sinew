namespace Sinew.Syntax;

/// <summary>Base of every syntax tree node. Each node keeps its span so errors can point at it.</summary>
public abstract record Node(TextSpan Span);

// ----- Expressions -----

public abstract record Expr(TextSpan Span) : Node(Span);

public sealed record NumberExpr(TextSpan Span, decimal Value) : Expr(Span);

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
}

public sealed record BinaryExpr(TextSpan Span, BinaryOp Op, Expr Left, Expr Right, TextSpan OperatorSpan) : Expr(Span);

public sealed record MemberExpr(TextSpan Span, Expr Target, string Name, TextSpan NameSpan) : Expr(Span);

public sealed record IndexExpr(TextSpan Span, Expr Target, Expr Index) : Expr(Span);

public sealed record Argument(TextSpan Span, string? Name, Expr Value);

public sealed record CallExpr(TextSpan Span, Expr Callee, IReadOnlyList<Argument> Arguments) : Expr(Span);

/// <summary><c>input | function(args)</c>, which means <c>function(input, args)</c>.</summary>
public sealed record PipeExpr(TextSpan Span, Expr Input, NameExpr Function, IReadOnlyList<Argument> Arguments) : Expr(Span);

/// <summary><c>if cond do … else … end</c>. <see cref="Else"/> is a block, another if, or null.</summary>
public sealed record IfExpr(TextSpan Span, Expr Condition, BlockExpr Then, Expr? Else) : Expr(Span);

/// <summary><c>do … end</c>: runs its statements in a new scope; its value is the last expression's.</summary>
public sealed record BlockExpr(TextSpan Span, IReadOnlyList<Statement> Statements) : Expr(Span);

// ----- Statements -----

public abstract record Statement(TextSpan Span) : Node(Span);

/// <summary><c>name = expr</c> or <c>name: type = expr</c>.</summary>
public sealed record BindingStatement(TextSpan Span, string Name, TextSpan NameSpan, TypeExpr? Type, Expr Value) : Statement(Span);

public sealed record Parameter(TextSpan Span, string Name, TypeExpr? Type, Expr? Default);

/// <summary><c>fn name(params) = expr</c> or <c>fn name(params) do … end</c>.</summary>
public sealed record FunctionStatement(TextSpan Span, string Name, TextSpan NameSpan, IReadOnlyList<Parameter> Parameters, Expr Body) : Statement(Span);

public sealed record ShowStatement(TextSpan Span, Expr Value) : Statement(Span);

public sealed record ExpressionStatement(TextSpan Span, Expr Expr) : Statement(Span);

/// <summary>A type annotation such as <c>text</c>, <c>float</c> or <c>dec(2, round: even)</c>.</summary>
public sealed record TypeExpr(TextSpan Span, string Name, IReadOnlyList<Argument> Arguments);

public sealed record ProgramSyntax(SourceText Source, IReadOnlyList<Statement> Statements);
