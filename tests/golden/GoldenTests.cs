using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Golden;

/// <summary>
/// Runs every cases/**/*.snw file and compares what it prints (output, then any error) with the
/// .out file next to it. Set SINEW_UPDATE_GOLDEN=1 to write the .out files from the current output.
/// Optional files next to a case feed it: .args (one script argument per line), .input (one answer
/// per line; without it the case runs as if there were no terminal) and .stdin (piped input).
/// Relative paths in a case are read from its folder.
/// </summary>
public class GoldenTests
{
    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        string root = CasesDirectory();
        foreach (string file in Directory.EnumerateFiles(root, "*.snw", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Output_matches_the_stored_copy(string relativePath)
    {
        string root = CasesDirectory();
        string source = Path.Combine(root, relativePath);
        string expectedPath = Path.ChangeExtension(source, ".out");

        string actual = RunCase(source, relativePath);

        if (System.Environment.GetEnvironmentVariable("SINEW_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(expectedPath, actual);
            return;
        }

        Assert.True(File.Exists(expectedPath), $"missing {Path.GetFileName(expectedPath)}; run with SINEW_UPDATE_GOLDEN=1 to create it");
        string expected = File.ReadAllText(expectedPath).ReplaceLineEndings("\n");
        Assert.Equal(expected, actual);
    }

    public static string RunCase(string path, string displayName)
    {
        string? Sidecar(string extension)
        {
            string file = Path.ChangeExtension(path, extension);
            return File.Exists(file) ? File.ReadAllText(file).ReplaceLineEndings("\n") : null;
        }

        static string[] Lines(string text) => text.Split('\n') is [.. var lines, ""] ? lines : text.Split('\n');

        var output = new StringWriter();
        var engine = SinewEngine.Create(new SinewOptions
        {
            Output = output,
            BaseDirectory = Path.GetDirectoryName(path),
            Arguments = Sidecar(".args") is { } args ? Lines(args) : [],
            Answers = Sidecar(".input") is { } input ? Lines(input) : null,
            Stdin = Sidecar(".stdin") is { } stdin ? new StringReader(stdin) : null,
        });
        var result = engine.RunFile(path, displayName);
        if (result.Error is { } error)
        {
            output.Write(error.Formatted + "\n");
        }

        return output.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>The source folder when running from the repository, so updates land there; else the copy next to the tests.</summary>
    private static string CasesDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "tests", "golden", "cases");
            if (File.Exists(Path.Combine(dir.FullName, "Sinew.slnx")) && Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, "cases");
    }
}
