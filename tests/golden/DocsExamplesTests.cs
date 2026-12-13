using System.Text.RegularExpressions;
using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Golden;

/// <summary>
/// Runs every <c>```sinew</c> block in docs/, so an example that stops working fails CI instead of
/// misleading readers. The blocks of one page run in order in one engine, like a REPL session, with
/// docs/ as the folder files are read from. A block right after <c>&lt;!-- no-run --&gt;</c> is skipped
/// (REPL transcripts, scripts that need arguments).
/// </summary>
public partial class DocsExamplesTests
{
    public static TheoryData<string> Pages()
    {
        var data = new TheoryData<string>();
        if (DocsDirectory() is { } docs)
        {
            foreach (string file in Directory.EnumerateFiles(docs, "*.md", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                data.Add(Path.GetRelativePath(docs, file).Replace('\\', '/'));
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Examples_run_without_errors(string page)
    {
        string docs = DocsDirectory()!;
        string text = File.ReadAllText(Path.Combine(docs, page)).ReplaceLineEndings("\n");
        string saved = Path.Combine(Path.GetTempPath(), "sinew-docs-" + Guid.NewGuid().ToString("N"));
        var engine = SinewEngine.Create(new SinewOptions
        {
            Output = new StringWriter(),
            BaseDirectory = docs,
            OutputDirectory = saved,
            AllowRebinding = true,
        });

        try
        {
            foreach (Match block in Block().Matches(text))
            {
                if (block.Groups["skip"].Success)
                {
                    continue;
                }

                string code = block.Groups["code"].Value;
                int line = text[..block.Index].Count(c => c == '\n') + 2;
                var result = engine.Run(code, $"{page}:{line}");
                Assert.True(result.Success, $"the example at {page} line {line} failed:\n{result.Error?.Formatted}");
            }
        }
        finally
        {
            if (Directory.Exists(saved))
            {
                Directory.Delete(saved, recursive: true);
            }
        }
    }

    [GeneratedRegex(@"(?<skip><!-- no-run -->\n)?```sinew\n(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex Block();

    private static string? DocsDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "docs");
            if (File.Exists(Path.Combine(dir.FullName, "Sinew.slnx")) && Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
