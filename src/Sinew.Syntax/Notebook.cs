using System.Text;

namespace Sinew.Syntax;

/// <summary>One cell of a notebook: Markdown text, or Sinew code from a <c>```sinew</c> block.</summary>
/// <param name="IsCode">True for a code cell.</param>
/// <param name="Source">The cell's text, without the fences.</param>
/// <param name="Name">For a code cell, the word after <c>```sinew</c>, such as <c>load</c> in <c>```sinew load</c>; otherwise null.</param>
/// <param name="Line">The line of the file, from 1, where the cell's text starts.</param>
public sealed record NotebookCell(bool IsCode, string Source, string? Name, int Line);

/// <summary>
/// A Sinew notebook (<c>.snwnb</c>): a Markdown file whose <c>```sinew</c> blocks are code cells and
/// everything else is text. An optional front matter block (<c>---</c> … <c>---</c>) at the top may give a
/// <c>title:</c>. The file holds only text, so it diffs and merges like any other.
/// </summary>
public sealed class Notebook
{
    public const string Extension = ".snwnb";

    private Notebook(string? title, IReadOnlyList<NotebookCell> cells)
    {
        Title = title;
        Cells = cells;
    }

    /// <summary>The title from the front matter, or null.</summary>
    public string? Title { get; }

    public IReadOnlyList<NotebookCell> Cells { get; }

    public IEnumerable<NotebookCell> CodeCells => Cells.Where(c => c.IsCode);

    public static bool IsNotebookPath(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    public static Notebook Parse(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        var cells = new List<NotebookCell>();
        string? title = null;
        int i = 0;
        if (lines.Length > 0 && lines[0].TrimEnd() == "---")
        {
            int end = Array.FindIndex(lines, 1, l => l.TrimEnd() is "---" or "...");
            if (end > 0)
            {
                foreach (string line in lines[1..end])
                {
                    if (line.StartsWith("title:", StringComparison.Ordinal))
                    {
                        title = line["title:".Length..].Trim().Trim('"', '\'');
                    }
                }

                i = end + 1;
            }
        }

        var text_ = new StringBuilder();
        int textStart = i + 1;
        void FlushText()
        {
            string body = text_.ToString().Trim('\n');
            if (body.Trim().Length > 0)
            {
                // the cell starts at its first line that is not blank
                int skipped = text_.ToString().TakeWhile(c => c == '\n').Count();
                cells.Add(new NotebookCell(false, body, null, textStart + skipped));
            }

            text_.Clear();
        }

        while (i < lines.Length)
        {
            if (OpensCode(lines[i], out string? name))
            {
                FlushText();
                int start = i + 1;
                int close = start;
                while (close < lines.Length && lines[close].Trim() != "```")
                {
                    close++;
                }

                cells.Add(new NotebookCell(true, string.Join('\n', lines[start..Math.Min(close, lines.Length)]), name, start + 1));
                i = close + 1;
                textStart = i + 1;
                continue;
            }

            text_.Append(lines[i]).Append('\n');
            i++;
        }

        FlushText();
        return new Notebook(title, cells);
    }

    /// <summary>
    /// The code cells as one program, with every other line left blank, so that line numbers in errors are
    /// the lines of the notebook file. This is what <c>sinew run</c>, <c>check</c> and <c>test</c> run.
    /// </summary>
    public static string ToProgram(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        var program = new string[lines.Length];
        Array.Fill(program, "");
        foreach (var cell in Parse(text).CodeCells)
        {
            string[] code = cell.Source.Split('\n');
            for (int k = 0; k < code.Length; k++)
            {
                program[cell.Line - 1 + k] = code[k];
            }
        }

        return string.Join('\n', program);
    }

    /// <summary>A cell's code with blank lines in front, so that errors in it carry the notebook's line numbers.</summary>
    public static string Positioned(NotebookCell cell) => new string('\n', cell.Line - 1) + cell.Source;

    private static bool OpensCode(string line, out string? name)
    {
        name = null;
        string trimmed = line.TrimEnd();
        if (!trimmed.StartsWith("```sinew", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = trimmed["```sinew".Length..];
        if (rest.Length > 0 && !char.IsWhiteSpace(rest[0]))
        {
            return false; // ```sinewfoo is another language
        }

        rest = rest.Trim();
        name = rest.Length > 0 ? rest.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0] : null;
        return true;
    }
}
