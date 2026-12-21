using System.Globalization;

namespace Sinew.Engine;

/// <summary>
/// A picture a plugin drew: SVG or PNG bytes. <c>show</c> prints it in terminals that show images,
/// <c>save</c> writes it as .svg or .png, and reports embed it.
/// </summary>
public sealed record PictureValue(string Mime, byte[] Data, double Width, double Height, string? Alt) : Value
{
    public const string Svg = "image/svg+xml";
    public const string Png = "image/png";

    public override string TypeName => "picture";

    public bool IsSvg => Mime == Svg;

    /// <summary>svg or png, for messages and file names.</summary>
    public string Format => IsSvg ? "svg" : Mime == Png ? "png" : Mime;

    /// <summary>How the picture is written as text: its size, format and description.</summary>
    public string Describe()
        => string.Create(CultureInfo.InvariantCulture, $"<picture {Width:0.##} × {Height:0.##} {Format}{(Alt is null ? "" : ": " + Alt)}>");

    public bool Equals(PictureValue? other)
        => other is not null && Mime == other.Mime && Data.AsSpan().SequenceEqual(other.Data) && Width.Equals(other.Width) && Height.Equals(other.Height) && Alt == other.Alt;

    public override int GetHashCode() => HashCode.Combine(Mime, Data.Length, Width, Height);
}

/// <summary>
/// A value that belongs to a plugin, such as a styled table: plain data the plugin understands, and a way to ask
/// the plugin to present it. The runtime implements it; the engine and renderers only call it.
/// </summary>
public interface IPluginObject
{
    /// <summary>The plugin it belongs to.</summary>
    string Plugin { get; }

    /// <summary>Its kind, such as styled_table.</summary>
    string Kind { get; }

    /// <summary>The formats its plugin can present it in: terminal, html, markdown, svg, png, sdm.</summary>
    IReadOnlyList<string> Formats { get; }

    /// <summary>
    /// The value presented as <paramref name="format"/>: a <see cref="TextValue"/> for terminal, html and markdown,
    /// a <see cref="PictureValue"/> for svg and png. Throws a <see cref="Syntax.SinewException"/> when the plugin fails.
    /// </summary>
    Value Present(string format, RecordValue? options, Syntax.TextSpan span);

    /// <summary>
    /// A file Sinew writes itself from what the plugin presents, for formats the plugin does not present: a
    /// styled .xlsx or a .csv from a value whose <c>sdm</c> presentation is a table. Null when Sinew cannot.
    /// </summary>
    byte[]? Write(string format, RecordValue? options, Syntax.TextSpan span) => null;

    /// <summary>The formats <see cref="Write"/> can write.</summary>
    IReadOnlyList<string> Writes => [];
}

/// <summary>A plugin's own value; see <see cref="IPluginObject"/>.</summary>
public sealed record PluginObjectValue(IPluginObject Object) : Value
{
    public override string TypeName => Object.Kind.Replace('_', ' ');

    public bool CanPresent(string format) => Object.Formats.Contains(format, StringComparer.OrdinalIgnoreCase);

    /// <summary>Sinew writes the value as <paramref name="format"/> itself, from the plugin's sdm table.</summary>
    public bool CanWrite(string format) => !CanPresent(format) && Object.Writes.Contains(format, StringComparer.OrdinalIgnoreCase);
}
