using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Golden;

/// <summary>
/// Runs every cases/**/*.snw file and compares what it prints (output, then any error) with the
/// .out file next to it. Set SINEW_UPDATE_GOLDEN=1 to write the .out files from the current output.
/// Optional files next to a case feed it: .args (one script argument per line), .input (one answer
/// per line; without it the case runs as if there were no terminal) and .stdin (piped input).
/// Relative paths in a case are read from its folder. Files a case saves are written to a temporary
/// folder: text files (.svg, .html, .csv, .md) are compared with the copies in a folder named like the
/// case with ".files" added; for a PNG the output records its size.
/// </summary>
public class GoldenTests
{
    /// <summary>The time every case runs at, so today() and file read times never change the output.</summary>
    public static readonly DateTime FixedNow = new(2026, 12, 13, 11, 40, 0);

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
        string saved = Path.Combine(Path.GetTempPath(), "sinew-golden-" + Guid.NewGuid().ToString("N"));
        var engine = SinewEngine.Create(new SinewOptions
        {
            Output = output,
            BaseDirectory = Path.GetDirectoryName(path),
            OutputDirectory = saved,
            Arguments = Sidecar(".args") is { } args ? Lines(args) : [],
            Answers = Sidecar(".input") is { } input ? Lines(input) : null,
            Stdin = Sidecar(".stdin") is { } stdin ? new StringReader(stdin) : null,
            Clock = () => FixedNow,
        });
        var result = engine.RunFile(path, displayName);
        if (result.Error is { } error)
        {
            output.Write(error.Formatted + "\n");
        }

        try
        {
            CompareSavedFiles(path, saved, output);
        }
        finally
        {
            if (Directory.Exists(saved))
            {
                Directory.Delete(saved, recursive: true);
            }
        }

        return output.ToString().ReplaceLineEndings("\n");
    }

    private static void CompareSavedFiles(string casePath, string saved, StringWriter output)
    {
        string expectedFolder = Path.ChangeExtension(casePath, ".files");
        bool update = System.Environment.GetEnvironmentVariable("SINEW_UPDATE_GOLDEN") == "1";
        var files = Directory.Exists(saved)
            ? Directory.EnumerateFiles(saved, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(saved, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList()
            : [];
        foreach (string file in files)
        {
            string full = Path.Combine(saved, file);
            if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                byte[] png = File.ReadAllBytes(full);
                Assert.True(png.Length > 33 && png[1] == 'P' && png[2] == 'N' && png[3] == 'G', $"{file} is not a PNG");
                int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
                int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
                output.Write($"[saved {file}: PNG {width} × {height}]\n");
                continue;
            }

            string actual = File.ReadAllText(full).ReplaceLineEndings("\n");
            string expectedPath = Path.Combine(expectedFolder, file);
            if (update)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(expectedPath)!);
                File.WriteAllText(expectedPath, actual);
            }
            else
            {
                Assert.True(File.Exists(expectedPath), $"missing {Path.GetRelativePath(Path.GetDirectoryName(casePath)!, expectedPath)}; run with SINEW_UPDATE_GOLDEN=1 to create it");
                Assert.Equal(File.ReadAllText(expectedPath).ReplaceLineEndings("\n"), actual);
            }

            output.Write($"[saved {file}]\n");
        }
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
