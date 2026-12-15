using BarPos.Sinew.Runtime;

namespace Sinew.Cli;

/// <summary>
/// <c>sinew test [path…] [--update]</c>: runs the .snw files under tests/ (or the paths given). A file with
/// a .out file next to it is a golden test: what it prints, and any error, must match that file. A file
/// without one passes when it runs without an error, so its expect checks hold. --update writes the .out
/// files from the current output. Files next to a test feed it, as in Sinew's own golden tests: .args
/// (one argument per line), .input (one answer per line) and .stdin (piped input).
/// </summary>
internal static class TestCommand
{
    public static int Run(string[] args)
    {
        bool update = args.Contains("--update");
        var paths = args.Where(a => a != "--update").ToList();
        if (paths.Any(p => p.StartsWith('-')))
        {
            Console.Error.WriteLine("usage: sinew test [folder or file.snw]... [--update]");
            return 2;
        }

        if (paths.Count == 0)
        {
            if (!Directory.Exists("tests"))
            {
                Console.Error.WriteLine("sinew: no tests folder here; give a folder or file: sinew test checks/");
                return 2;
            }

            paths.Add("tests");
        }

        var files = new List<string>();
        foreach (string path in paths)
        {
            if (Directory.Exists(path))
            {
                files.AddRange(Directory.EnumerateFiles(path, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".snw", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".snwnb", StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.Ordinal));
            }
            else if (File.Exists(path))
            {
                files.Add(path);
            }
            else
            {
                Console.Error.WriteLine($"sinew: not found: {path}");
                return 2;
            }
        }

        if (files.Count == 0)
        {
            Console.Error.WriteLine($"sinew: no .snw or .snwnb files in {string.Join(", ", paths)}");
            return 2;
        }

        int failed = 0;
        foreach (string file in files)
        {
            string? problem = RunOne(file, update);
            if (problem is null)
            {
                Console.WriteLine($"ok    {file}");
            }
            else
            {
                failed++;
                Console.WriteLine($"FAIL  {file}");
                foreach (string line in problem.Split('\n'))
                {
                    Console.WriteLine("      " + line);
                }
            }
        }

        int passed = files.Count - failed;
        Console.WriteLine();
        Console.WriteLine(failed == 0
            ? $"{Plural(passed, "test")} passed"
            : $"{failed} of {Plural(files.Count, "test")} failed, {passed} passed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Runs one test; returns null when it passes, or what went wrong.</summary>
    internal static string? RunOne(string file, bool update)
    {
        string? Sidecar(string extension)
        {
            string path = Path.ChangeExtension(file, extension);
            return File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : null;
        }

        static string[] Lines(string text) => text.Split('\n') is [.. var lines, ""] ? lines : text.Split('\n');

        var output = new StringWriter();
        string saved = Path.Combine(Path.GetTempPath(), "sinew-test-" + Guid.NewGuid().ToString("N"));
        SinewResult result;
        try
        {
            var engine = SinewEngine.Create(new SinewOptions
            {
                Output = output,
                BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(file)),
                OutputDirectory = saved,
                Arguments = Sidecar(".args") is { } arguments ? Lines(arguments) : [],
                Answers = Sidecar(".input") is { } input ? Lines(input) : null,
                Stdin = Sidecar(".stdin") is { } stdin ? new StringReader(stdin) : null,
            });
            result = engine.RunFile(file, file.Replace('\\', '/'));
        }
        finally
        {
            if (Directory.Exists(saved))
            {
                Directory.Delete(saved, recursive: true);
            }
        }

        if (result.Error is { } error)
        {
            output.Write(error.Formatted + "\n");
        }

        string actual = output.ToString().ReplaceLineEndings("\n");
        string expectedPath = Path.ChangeExtension(file, ".out");
        if (update)
        {
            File.WriteAllText(expectedPath, actual);
            return null;
        }

        if (!File.Exists(expectedPath))
        {
            return result.Error is { } failure ? failure.Formatted.ReplaceLineEndings("\n") : null;
        }

        string expected = File.ReadAllText(expectedPath).ReplaceLineEndings("\n");
        return expected == actual ? null : FirstDifference(expected, actual, Path.GetFileName(expectedPath));
    }

    private static string FirstDifference(string expected, string actual, string name)
    {
        string[] want = expected.Split('\n');
        string[] got = actual.Split('\n');
        for (int i = 0; i < Math.Max(want.Length, got.Length); i++)
        {
            string? w = i < want.Length ? want[i] : null;
            string? g = i < got.Length ? got[i] : null;
            if (w != g)
            {
                return $"output differs from {name} at line {i + 1}\n" +
                    $"expected: {w ?? "(end of output)"}\n" +
                    $"actual:   {g ?? "(end of output)"}\n" +
                    "if the new output is right: sinew test --update";
            }
        }

        return $"output differs from {name}";
    }

    private static string Plural(int count, string word) => $"{count} {word}{(count == 1 ? "" : "s")}";
}
