using System.Text;

namespace Sinew.Syntax;

/// <summary>Formats errors the way rustc and Elm do: the message, the location, and a caret under the failing token.</summary>
public static class DiagnosticFormatter
{
    public static string Format(SinewException error)
    {
        var sb = new StringBuilder();
        string label = error.Kind switch
        {
            ErrorKind.Syntax => "syntax error",
            ErrorKind.Type => "type error",
            _ => "error",
        };
        sb.Append(label).Append(": ").Append(error.Message);

        if (error.Span is not { } span)
        {
            if (error.Hint is not null)
            {
                sb.AppendLine().Append("  hint: ").Append(error.Hint);
            }

            return sb.ToString();
        }

        var source = span.Source;
        var (line, column) = source.GetPosition(span.Start);
        string lineText = source.GetLineText(line);
        string number = line.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string gutter = new(' ', number.Length);

        int caretCount = Math.Max(1, Math.Min(span.Length, lineText.Length - (column - 1)));
        string carets = new string(' ', column - 1) + new string('^', caretCount);

        sb.AppendLine();
        sb.Append(gutter).Append("--> ").Append(source.Name).Append(':').Append(line).Append(':').Append(column).AppendLine();
        sb.Append(gutter).AppendLine(" |");
        sb.Append(number).Append(" | ").AppendLine(lineText);
        sb.Append(gutter).Append(" | ").Append(carets);
        if (error.Hint is not null)
        {
            sb.Append(' ').Append(error.Hint);
        }

        return sb.ToString();
    }
}
