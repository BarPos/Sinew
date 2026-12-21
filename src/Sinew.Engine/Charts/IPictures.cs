using Sinew.Syntax;

namespace Sinew.Engine.Charts;

/// <summary>Turns values into pictures. Sinew.Render implements it; the interpreter only calls it.</summary>
public interface IPictures
{
    /// <summary>
    /// The text <c>show</c> prints. <paramref name="representation"/> is the name after <c>as</c>
    /// (bars, histogram, …), or null to pick one from the value's shape.
    /// </summary>
    string Show(Value value, string? label, string? representation, TextSpan? representationSpan);

    /// <summary>
    /// Saves <paramref name="value"/> to <paramref name="fullPath"/>, choosing the format from its extension, and returns a
    /// note on what was written. <paramref name="options"/> is the record after <c>with</c>, or null.
    /// </summary>
    string Save(Value value, string fullPath, string displayPath, TextSpan span, TextSpan pathSpan, RecordValue? options = null, TextSpan? optionsSpan = null);
}
