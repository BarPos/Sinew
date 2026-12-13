using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Golden;

/// <summary>
/// Runs every cases/**/*.snw file and compares what it prints (output, then any error) with the
/// .out file next to it. Set SINEW_UPDATE_GOLDEN=1 to write the .out files from the current output.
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
        var engine = SinewEngine.Create();
        var result = engine.RunFile(path, displayName);
        string output = result.Output;
        if (result.Error is { } error)
        {
            output += error.Formatted + "\n";
        }

        return output.ReplaceLineEndings("\n");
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
