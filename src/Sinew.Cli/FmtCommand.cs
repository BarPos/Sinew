using Sinew.Packages;
using Sinew.Syntax;

namespace Sinew.Cli;

/// <summary>
/// <c>sinew fmt [files or folders]... [--check]</c>: formats .snw files in place; <c>--check</c> only lists the
/// ones that are not formatted and fails. <c>sinew fmt -</c> formats standard input to standard output.
/// </summary>
internal static class FmtCommand
{
    public static int Run(string[] args)
    {
        bool check = args.Contains("--check");
        var paths = args.Where(a => a != "--check").ToList();
        if (paths.Any(p => p is "--help" or "-h"))
        {
            Console.WriteLine("""
                Usage: sinew fmt [file.snw or folder]... [--check]
                       sinew fmt -        format standard input to standard output

                Without files, formats every .snw file of the project in this folder (or of this
                folder, outside a project). --check changes nothing: it lists the files that are not
                formatted and exits with 1 when there are any.
                """);
            return 0;
        }

        if (paths.FirstOrDefault(p => p.StartsWith('-') && p != "-") is { } unknown)
        {
            Console.Error.WriteLine($"sinew: unknown option '{unknown}' for sinew fmt");
            return 2;
        }

        if (paths is ["-"])
        {
            string input = Console.In.ReadToEnd();
            try
            {
                string formatted = Formatter.Format(input, "<stdin>");
                Console.Out.Write(formatted);
                return check && formatted != input ? 1 : 0;
            }
            catch (SinewException ex)
            {
                Console.Error.WriteLine(DiagnosticFormatter.Format(ex));
                return 1;
            }
        }

        var files = new List<string>();
        if (paths.Count == 0)
        {
            string root = Workspace.Find(Directory.GetCurrentDirectory())?.RootDirectory ?? Directory.GetCurrentDirectory();
            paths.Add(root);
        }

        foreach (string path in paths)
        {
            if (Directory.Exists(path))
            {
                files.AddRange(Directory.EnumerateFiles(path, "*.snw", SearchOption.AllDirectories)
                    .Where(f => !Path.GetRelativePath(path, f).Replace('\\', '/').Split('/').Any(part => part is ".sinew" or ".git" or "node_modules"))
                    .Order(StringComparer.Ordinal));
            }
            else if (File.Exists(path))
            {
                files.Add(path);
            }
            else
            {
                Console.Error.WriteLine($"sinew: file not found: {path}");
                return 2;
            }
        }

        int failures = 0, changed = 0;
        foreach (string file in files)
        {
            string display = Path.GetRelativePath(Directory.GetCurrentDirectory(), file).Replace('\\', '/');
            string text = File.ReadAllText(file);
            string formatted;
            try
            {
                formatted = Formatter.Format(text, display);
            }
            catch (SinewException ex)
            {
                Console.Error.WriteLine(DiagnosticFormatter.Format(ex));
                failures++;
                continue;
            }

            if (formatted == text)
            {
                continue;
            }

            changed++;
            if (check)
            {
                Console.WriteLine($"{display}: not formatted");
            }
            else
            {
                File.WriteAllText(file, formatted);
                Console.WriteLine($"{display}: formatted");
            }
        }

        if (!check && changed == 0 && failures == 0)
        {
            Console.WriteLine(files.Count == 1 ? "already formatted" : $"all {files.Count} files already formatted");
        }

        return failures > 0 || (check && changed > 0) ? 1 : 0;
    }
}
