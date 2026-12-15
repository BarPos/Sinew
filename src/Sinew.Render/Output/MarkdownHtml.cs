using System.Text;
using System.Text.RegularExpressions;

namespace Sinew.Render.Output;

/// <summary>
/// Turns the Markdown of a notebook's text cells into HTML: headings, paragraphs, lists, block quotes,
/// fenced code, rules, and inline code, bold, italic and links. Raw HTML is shown as text, never run.
/// </summary>
internal static partial class MarkdownHtml
{
    public static string Convert(string markdown, int headingOffset = 0)
    {
        var sb = new StringBuilder();
        string[] lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var paragraph = new List<string>();
        string? list = null;

        void FlushParagraph()
        {
            if (paragraph.Count > 0)
            {
                sb.Append("<p>").Append(Inline(string.Join(' ', paragraph))).Append("</p>\n");
                paragraph.Clear();
            }
        }

        void CloseList()
        {
            if (list is not null)
            {
                sb.Append("</").Append(list).Append(">\n");
                list = null;
            }
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                FlushParagraph();
                CloseList();
                var code = new StringBuilder();
                for (i++; i < lines.Length && lines[i].Trim() != "```"; i++)
                {
                    code.Append(lines[i]).Append('\n');
                }

                sb.Append("<pre><code>").Append(SvgWriter.Escape(code.ToString().TrimEnd('\n'))).Append("</code></pre>\n");
                continue;
            }

            if (trimmed.Length == 0)
            {
                FlushParagraph();
                CloseList();
                continue;
            }

            if (Heading().Match(trimmed) is { Success: true } heading)
            {
                FlushParagraph();
                CloseList();
                int level = Math.Min(heading.Groups[1].Length + headingOffset, 6);
                sb.Append("<h").Append(level).Append('>').Append(Inline(heading.Groups[2].Value.TrimEnd('#', ' '))).Append("</h").Append(level).Append(">\n");
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                FlushParagraph();
                CloseList();
                sb.Append("<hr>\n");
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                CloseList();
                sb.Append("<blockquote><p>").Append(Inline(trimmed.TrimStart('>', ' '))).Append("</p></blockquote>\n");
                continue;
            }

            var bullet = Bullet().Match(trimmed);
            var number = Numbered().Match(trimmed);
            if (bullet.Success || number.Success)
            {
                FlushParagraph();
                string kind = bullet.Success ? "ul" : "ol";
                if (list != kind)
                {
                    CloseList();
                    sb.Append('<').Append(kind).Append(">\n");
                    list = kind;
                }

                sb.Append("<li>").Append(Inline((bullet.Success ? bullet : number).Groups[1].Value)).Append("</li>\n");
                continue;
            }

            CloseList();
            paragraph.Add(trimmed);
        }

        FlushParagraph();
        CloseList();
        return sb.ToString();
    }

    /// <summary>Inline Markdown: `code`, **bold**, *italic* or _italic_, and [text](url) links (http, https and relative only).</summary>
    public static string Inline(string text)
    {
        var sb = new StringBuilder();
        var parts = Code().Split(text);
        for (int k = 0; k < parts.Length; k++)
        {
            if (k % 2 == 1)
            {
                sb.Append("<code>").Append(SvgWriter.Escape(parts[k])).Append("</code>");
                continue;
            }

            string html = SvgWriter.Escape(parts[k]);
            html = Link().Replace(html, m =>
            {
                string url = m.Groups[2].Value;
                bool safe = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !url.Contains(':', StringComparison.Ordinal);
                return safe ? $"<a href=\"{url}\">{m.Groups[1].Value}</a>" : m.Groups[1].Value;
            });
            html = Bold().Replace(html, "<strong>$1</strong>");
            html = Italic().Replace(html, "<em>$2</em>");
            sb.Append(html);
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^[-*+]\s+(.*)$")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"^\d+[.)]\s+(.*)$")]
    private static partial Regex Numbered();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex Code();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\w*])([*_])(?!\s)(.+?)(?<!\s)\1(?![\w*])")]
    private static partial Regex Italic();
}
