using System.Globalization;
using System.Text;

namespace Sinew.Engine;

/// <summary>Turns values into text: plain for print and interpolation, and a source-like form for previews.</summary>
public static class ValueText
{
    /// <summary>The text that print() writes and "{x}" interpolates: text values appear without quotes.</summary>
    public static string ToText(Value value) => value switch
    {
        TextValue text => text.Value,
        _ => Repr(value),
    };

    /// <summary>The form the REPL echoes: text is quoted, so "1" and 1 look different.</summary>
    public static string Repr(Value value)
    {
        var sb = new StringBuilder();
        Write(sb, value);
        return sb.ToString();
    }

    public static string FormatNumber(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static string FormatFloat(double value)
    {
        if (double.IsNaN(value))
        {
            return "nan";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "inf" : "-inf";
        }

        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal) ? text : text + ".0";
    }

    private static void Write(StringBuilder sb, Value value)
    {
        switch (value)
        {
            case NumberValue n:
                sb.Append(FormatNumber(n.Value));
                if (n.Unit is not null)
                {
                    sb.Append(' ').Append(n.Unit.Name);
                }

                break;
            case UncertainValue uncertain:
            {
                var (center, error) = Uncertainty.Rounded(uncertain);
                sb.Append(FormatNumber(center)).Append(" ± ").Append(FormatNumber(error));
                if (uncertain.Center.Unit is not null)
                {
                    sb.Append(' ').Append(uncertain.Center.Unit.Name);
                }

                break;
            }

            case MixedMoneyValue mixed:
                for (int i = 0; i < mixed.Amounts.Length; i++)
                {
                    var amount = mixed.Amounts[i];
                    if (i > 0)
                    {
                        sb.Append(amount.Value < 0 ? " - " : " + ");
                    }

                    Write(sb, i > 0 && amount.Value < 0 ? amount.With(-amount.Value) : amount);
                }

                break;
            case Tables.ExplainValue explain:
                sb.Append(explain.Text);
                break;
            case UnitValue unit:
                sb.Append(unit.Unit.Name);
                break;
            case SecretValue:
                sb.Append(SecretValue.Mask);
                break;
            case PictureValue picture:
                sb.Append(picture.Describe());
                break;
            case PluginObjectValue plugin:
                sb.Append('<').Append(plugin.TypeName).Append(" from ").Append(plugin.Object.Plugin).Append('>');
                break;
            case SchemaValue schema:
                sb.Append(schema);
                break;
            case ModuleValue module:
                sb.Append("<package ").Append(module.Name).Append(": ")
                    .Append(string.Join(", ", module.Members.Select(m => m.Key))).Append('>');
                break;
            case FloatValue f:
                sb.Append(FormatFloat(f.Value));
                break;
            case TextValue t:
                sb.Append('"');
                foreach (char c in t.Value)
                {
                    sb.Append(c switch
                    {
                        '"' => "\\\"",
                        '\\' => "\\\\",
                        '\n' => "\\n",
                        '\t' => "\\t",
                        '{' => "\\{",
                        '}' => "\\}",
                        _ => c.ToString(),
                    });
                }

                sb.Append('"');
                break;
            case BoolValue b:
                sb.Append(b.Value ? "true" : "false");
                break;
            case DateValue d:
                sb.Append('@').Append(d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                break;
            case DateTimeValue dt:
                sb.Append('@').Append(dt.Value.ToString(dt.Value.Second == 0 ? "yyyy-MM-dd'T'HH:mm" : "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture));
                break;
            case DurationValue duration:
                sb.Append(Durations.Format(duration.Value));
                break;
            case ListValue list:
                sb.Append('[');
                for (int i = 0; i < list.Items.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(", ");
                    }

                    Write(sb, list.Items[i]);
                }

                sb.Append(']');
                break;
            case RecordValue record:
                sb.Append('{');
                for (int i = 0; i < record.Fields.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(", ");
                    }

                    sb.Append(record.Fields[i].Key).Append(": ");
                    Write(sb, record.Fields[i].Value);
                }

                sb.Append('}');
                break;
            case FunctionValue fn:
                sb.Append("fn ").Append(fn.Name).Append('(').Append(string.Join(", ", fn.ParameterNames.Select(p => p.TrimEnd('?')))).Append(')');
                break;
            case NothingValue:
                sb.Append("nothing");
                break;
            case MissingValue:
                sb.Append("missing");
                break;
            case PeriodValue period:
                sb.Append(period.ToString());
                break;
            case ColumnRefValue column:
                sb.Append("column ").Append(column.Column);
                break;
            case TypeValue type:
                sb.Append(type.Type.Name);
                break;
            case Charts.ChartValue chart:
                sb.Append("chart (").Append(string.Join(" + ", chart.Layers.Select(l => l.MarkName))).Append(')');
                break;
            case Charts.LayerValue layer:
                sb.Append("layer ").Append(layer.MarkName);
                break;
            case Tables.TableValue table:
                sb.Append("table (").Append(string.Join(", ", table.Schema.Names)).Append(')');
                break;
            default:
                sb.Append(value.TypeName);
                break;
        }
    }
}
