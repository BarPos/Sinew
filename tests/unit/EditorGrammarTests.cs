using System.Text.Json;
using System.Text.RegularExpressions;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 7: the VS Code grammar knows every keyword.</summary>
public sealed class EditorGrammarTests
{
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void The_grammar_highlights_every_keyword()
    {
        using var grammar = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "editors", "vscode", "syntaxes", "sinew.tmLanguage.json")));
        var keywordPatterns = grammar.RootElement.GetProperty("repository").GetProperty("keyword").GetProperty("patterns")
            .EnumerateArray().Select(p => p.GetProperty("match").GetString()!).ToList();
        foreach (string keyword in Keywords.All)
        {
            Assert.True(keywordPatterns.Any(p => Regex.IsMatch(keyword, "^" + p + "$")), $"the grammar does not highlight '{keyword}'");
        }
    }

    [Fact]
    public void The_extension_files_are_valid_json()
    {
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "editors", "vscode"), "*.json", SearchOption.AllDirectories).Where(f => !f.Contains("node_modules", StringComparison.Ordinal)))
        {
            using var _ = JsonDocument.Parse(File.ReadAllText(file));
        }
    }
}
