namespace Sinew.Syntax;

/// <summary>Visits and rewrites expression trees.</summary>
public static class AstWalker
{
    /// <summary>The expressions directly inside <paramref name="expr"/>. Blocks are not entered.</summary>
    public static IEnumerable<Expr> Children(Expr expr)
    {
        switch (expr)
        {
            case StringExpr text:
                foreach (var segment in text.Segments.OfType<ExprSegment>())
                {
                    yield return segment.Expr;
                }

                break;
            case ListExpr list:
                foreach (var item in list.Items)
                {
                    yield return item;
                }

                break;
            case RecordExpr record:
                foreach (var field in record.Fields)
                {
                    yield return field.Value;
                }

                break;
            case UnaryExpr unary:
                yield return unary.Operand;
                break;
            case BinaryExpr binary:
                yield return binary.Left;
                yield return binary.Right;
                break;
            case MemberExpr member:
                yield return member.Target;
                break;
            case IndexExpr index:
                yield return index.Target;
                yield return index.Index;
                break;
            case ShowExpr show:
                yield return show.Value;
                break;
            case OrderExpr order:
                yield return order.Value;
                break;
            case IsMissingExpr missing:
                yield return missing.Value;
                break;
            case IsUniqueExpr unique:
                yield return unique.Value;
                break;
            case NoMissingExpr noMissing:
                yield return noMissing.Value;
                break;
            case WithinExpr within:
                yield return within.Value;
                yield return within.Amount;
                break;
            case ExplainExpr explain:
                yield return explain.Target;
                break;
            case CallExpr call:
                yield return call.Callee;
                foreach (var argument in call.Arguments)
                {
                    yield return argument.Value;
                }

                break;
            case PipeExpr pipe:
                yield return pipe.Input;
                foreach (var argument in pipe.Arguments)
                {
                    yield return argument.Value;
                }

                break;
            case IfExpr ifExpr:
                yield return ifExpr.Condition;
                break;
            case ReadExpr read:
                foreach (var part in new[] { read.Source, read.Query, read.Sheet, read.Range, read.Options, read.Schema, read.Cache })
                {
                    if (part is not null)
                    {
                        yield return part;
                    }
                }

                break;
            case ReportExpr report:
                yield return report.Title;
                break;
        }
    }

    /// <summary>Every expression in the tree, outermost first.</summary>
    public static IEnumerable<Expr> Descendants(Expr expr)
    {
        yield return expr;
        foreach (var child in Children(expr))
        {
            foreach (var inner in Descendants(child))
            {
                yield return inner;
            }
        }
    }

    /// <summary>
    /// Every expression in a program, entering blocks, if branches, function bodies, defaults and the args block.
    /// </summary>
    public static IEnumerable<Expr> AllExpressions(IEnumerable<Statement> statements)
    {
        foreach (var statement in statements)
        {
            IEnumerable<Expr> roots = statement switch
            {
                BindingStatement binding => [binding.Value],
                FunctionStatement function => [function.Body, .. function.Parameters.Where(p => p.Default is not null).Select(p => p.Default!)],
                ShowStatement show => show.As is null ? [show.Value] : [show.Value, show.As],
                ExpressionStatement expression => [expression.Expr],
                CheckStatement check => [check.Condition],
                ArgsStatement args => args.Arguments.Where(a => a.Default is not null).Select(a => a.Default!),
                WatchStatement watch => watch.Every is null ? [watch.Source] : [watch.Source, watch.Every],
                TextStatement text => [text.Value],
                SectionStatement section => [section.Title, section.Body],
                _ => [],
            };
            foreach (var root in roots)
            {
                foreach (var expr in DeepDescendants(root))
                {
                    yield return expr;
                }
            }
        }
    }

    private static IEnumerable<Expr> DeepDescendants(Expr expr)
    {
        foreach (var inner in Descendants(expr))
        {
            yield return inner;
            switch (inner)
            {
                case BlockExpr block:
                    foreach (var e in AllExpressions(block.Statements))
                    {
                        yield return e;
                    }

                    break;
                case ReportExpr report:
                    foreach (var e in AllExpressions(report.Body.Statements))
                    {
                        yield return e;
                    }

                    break;
                case LambdaExpr lambda:
                    foreach (var e in DeepDescendants(lambda.Body))
                    {
                        yield return e;
                    }

                    break;
                case IfExpr ifExpr:
                    foreach (var e in DeepDescendants(ifExpr.Then))
                    {
                        yield return e;
                    }

                    if (ifExpr.Else is not null)
                    {
                        foreach (var e in DeepDescendants(ifExpr.Else))
                        {
                            yield return e;
                        }
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Rebuilds the tree bottom-up, replacing each expression for which <paramref name="replace"/>
    /// returns a new one. Blocks and if branches are left as they are.
    /// </summary>
    public static Expr Rewrite(Expr expr, Func<Expr, Expr?> replace)
    {
        if (replace(expr) is { } replaced)
        {
            return replaced;
        }

        Expr R(Expr e) => Rewrite(e, replace);
        Argument A(Argument a) => a with { Value = R(a.Value) };
        return expr switch
        {
            StringExpr text => text with
            {
                Segments = [.. text.Segments.Select(s => s is ExprSegment e ? new ExprSegment(R(e.Expr)) : s)],
            },
            ListExpr list => list with { Items = [.. list.Items.Select(R)] },
            RecordExpr record => record with { Fields = [.. record.Fields.Select(f => f with { Value = R(f.Value) })] },
            UnaryExpr unary => unary with { Operand = R(unary.Operand) },
            BinaryExpr binary => binary with { Left = R(binary.Left), Right = R(binary.Right) },
            MemberExpr member => member with { Target = R(member.Target) },
            IndexExpr index => index with { Target = R(index.Target), Index = R(index.Index) },
            OrderExpr order => order with { Value = R(order.Value) },
            IsMissingExpr missing => missing with { Value = R(missing.Value) },
            IsUniqueExpr unique => unique with { Value = R(unique.Value) },
            NoMissingExpr noMissing => noMissing with { Value = R(noMissing.Value) },
            WithinExpr within => within with { Value = R(within.Value), Amount = R(within.Amount) },
            CallExpr call => call with { Callee = R(call.Callee), Arguments = [.. call.Arguments.Select(A)] },
            PipeExpr pipe => pipe with { Input = R(pipe.Input), Arguments = [.. pipe.Arguments.Select(A)] },
            _ => expr,
        };
    }
}
