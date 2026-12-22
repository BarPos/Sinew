using BarPos.Sinew.Runtime;
using Sinew.Syntax;

namespace Sinew.Cli;

/// <summary>
/// <c>sinew render notebook.snwnb [--to html|md|format] [-o file]</c>: runs a notebook's code cells in order and saves
/// the text, the code and what each cell showed as one HTML or Markdown page, or in a format a plugin writes, such as PDF.
/// </summary>
internal static class RenderCommand
{
    public static int Run(string[] args)
    {
        if (args.Any(a => a is "--help" or "-h") || args.Length == 0)
        {
            Console.WriteLine("""
                Usage: sinew render notebook.snwnb [--to html|md|format] [-o file]

                Runs the code cells of a notebook from top to bottom and saves the text, the code and
                what every cell showed as one page. The default is HTML next to the notebook
                (notebook.html); --to md writes Markdown with the charts as SVG files beside it.
                Other formats, such as --to pdf or --to docx, are written by a plugin of the project
                (sinew add documents).
                A cell that fails shows its error on the page, the following cells still run, and
                the command exits with 1.
                """);
            return args.Length == 0 ? 2 : 0;
        }

        string? file = null;
        string to = "html";
        string? output = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--to" when i + 1 < args.Length:
                    to = args[++i].ToLowerInvariant();
                    break;
                case "-o" or "--output" when i + 1 < args.Length:
                    output = args[++i];
                    break;
                case var option when option.StartsWith('-'):
                    Console.Error.WriteLine($"sinew: unknown option '{option}' for sinew render");
                    return 2;
                default:
                    if (file is not null)
                    {
                        Console.Error.WriteLine("sinew: sinew render takes one notebook");
                        return 2;
                    }

                    file = args[i];
                    break;
            }
        }

        if (to is "markdown")
        {
            to = "md";
        }

        to = to.TrimStart('.');
        if (to.Length == 0 || !to.All(char.IsAsciiLetterOrDigit))
        {
            Console.Error.WriteLine($"sinew: --to takes a format such as html, md or pdf, not '{to}'");
            return 2;
        }

        if (file is null || !Notebook.IsNotebookPath(file))
        {
            Console.Error.WriteLine($"sinew: sinew render needs a {Notebook.Extension} notebook");
            return 2;
        }

        if (!File.Exists(file))
        {
            Console.Error.WriteLine($"sinew: {file} does not exist");
            return 2;
        }

        output ??= Path.ChangeExtension(file, to);
        string fullPath = Path.GetFullPath(file);
        using var engine = SinewEngine.Create(new SinewOptions
        {
            BaseDirectory = Path.GetDirectoryName(fullPath),
            Output = TextWriter.Null,
            Notes = Console.Error,
        });
        var errors = engine.SaveNotebook(File.ReadAllText(file), fullPath, output);
        foreach (var error in errors)
        {
            Console.Error.WriteLine(error.Formatted);
        }

        if (errors.Count == 0 || File.Exists(output))
        {
            Console.WriteLine($"saved {output}");
        }

        return errors.Count == 0 ? 0 : 1;
    }
}
