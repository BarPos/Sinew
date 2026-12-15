using System.Collections.Immutable;
using Sinew.Syntax;

namespace Sinew.Engine.Reports;

/// <summary>One part of a report: a paragraph, a picture or table, or a section with its own parts.</summary>
public abstract record ReportItem;

/// <summary><c>text "…"</c>: a paragraph. <see cref="Printed"/> marks lines from print under <c>sinew serve</c>, kept as written.</summary>
public sealed record TextItem(string Text, bool Printed = false) : ReportItem;

/// <summary>
/// <c>show x [as bars]</c> inside a report: the value and how to show it, drawn when the report is shown
/// or saved. <see cref="Label"/> names what is shown, as in a show statement.
/// </summary>
public sealed record ShowItem(Value Value, string? Label, string? Representation, TextSpan? RepresentationSpan) : ReportItem;

/// <summary>Markdown kept as written: a notebook's text cell.</summary>
public sealed record MarkdownItem(string Markdown) : ReportItem;

/// <summary>Source code shown as a block: a notebook's code cell.</summary>
public sealed record CodeItem(string Code) : ReportItem;

/// <summary><c>section "Title" do … end</c>.</summary>
public sealed record SectionItem(string Title, ImmutableArray<ReportItem> Items) : ReportItem;

/// <summary>
/// A report: a title and its parts, in order. It is a value: shown in the terminal it prints as text and
/// pictures; saved as .html it becomes one self-contained page with a sources footer.
/// </summary>
public sealed record ReportValue(string Title, ImmutableArray<ReportItem> Items, DateTime CreatedAt) : Value
{
    public override string TypeName => "report";

    /// <summary>Every item, sections included, depth first.</summary>
    public IEnumerable<ReportItem> AllItems()
    {
        var stack = new Stack<ReportItem>(Items.Reverse());
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            yield return item;
            if (item is SectionItem section)
            {
                foreach (var inner in section.Items.Reverse())
                {
                    stack.Push(inner);
                }
            }
        }
    }
}
