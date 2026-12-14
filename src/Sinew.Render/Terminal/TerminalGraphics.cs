using System.Text;
using Sinew.Render.Output;

namespace Sinew.Render.Terminal;

/// <summary>How show draws charts at a terminal.</summary>
public enum GraphicsMode
{
    /// <summary>Text: braille dots and block characters, which every terminal shows.</summary>
    Blocks,

    /// <summary>The kitty graphics protocol (kitty, WezTerm, Ghostty, Konsole).</summary>
    Kitty,

    /// <summary>Sixel images (foot, WezTerm, iTerm2, mlterm, xterm -ti vt340, Windows Terminal).</summary>
    Sixel,
}

/// <summary>Picks a graphics mode for a terminal, and draws pictures in it.</summary>
public static class TerminalGraphics
{
    public static readonly string[] ModeNames = ["auto", "blocks", "kitty", "sixel"];

    /// <summary>
    /// The mode for a name such as "kitty"; "auto" (or null) detects it from the terminal's environment
    /// variables. Returns null for a name that is not a mode.
    /// </summary>
    public static GraphicsMode? Parse(string? name, Func<string, string?> environment) => name?.Trim().ToLowerInvariant() switch
    {
        null or "" or "auto" => Detect(environment),
        "blocks" or "text" or "none" => GraphicsMode.Blocks,
        "kitty" => GraphicsMode.Kitty,
        "sixel" => GraphicsMode.Sixel,
        _ => null,
    };

    /// <summary>
    /// Guesses from the environment which images the terminal can show. It only names terminals known to
    /// support a protocol, so an unknown terminal gets text charts.
    /// </summary>
    public static GraphicsMode Detect(Func<string, string?> environment)
    {
        string term = environment("TERM") ?? "";
        string program = environment("TERM_PROGRAM") ?? "";
        if (term == "dumb" || !string.IsNullOrEmpty(environment("TMUX")) || term.StartsWith("screen", StringComparison.Ordinal))
        {
            return GraphicsMode.Blocks; // multiplexers do not pass images through by default
        }

        if (term == "xterm-kitty" || !string.IsNullOrEmpty(environment("KITTY_WINDOW_ID")) ||
            program is "WezTerm" or "ghostty" || term == "xterm-ghostty")
        {
            return GraphicsMode.Kitty;
        }

        if (term.StartsWith("foot", StringComparison.Ordinal) || term.Contains("sixel", StringComparison.Ordinal) ||
            term == "mlterm" || !string.IsNullOrEmpty(environment("MLTERM")) ||
            program == "iTerm.app" || !string.IsNullOrEmpty(environment("KONSOLE_VERSION")))
        {
            return GraphicsMode.Sixel;
        }

        return GraphicsMode.Blocks;
    }

    /// <summary>The escape sequences that draw a chart, ending with a new line.</summary>
    public static string Draw(Scene scene, GraphicsMode mode, int columns) => mode switch
    {
        GraphicsMode.Kitty => Kitty(PngWriter.Write(scene), columns),
        GraphicsMode.Sixel => Sixel(new Rasterizer(scene, 1)),
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    /// <summary>
    /// A PNG in the kitty graphics protocol, sent in chunks of 4096 characters and scaled to
    /// <paramref name="columns"/> cells wide. q=2 keeps the terminal from answering on standard input.
    /// </summary>
    public static string Kitty(byte[] png, int columns)
    {
        string data = Convert.ToBase64String(png);
        var sb = new StringBuilder(data.Length + 256);
        const int chunk = 4096;
        for (int at = 0; at < data.Length; at += chunk)
        {
            bool first = at == 0;
            bool more = at + chunk < data.Length;
            sb.Append("\x1b_G");
            if (first)
            {
                sb.Append("a=T,f=100,q=2");
                if (columns > 0)
                {
                    sb.Append(",c=").Append(columns);
                }

                sb.Append(',');
            }

            sb.Append("m=").Append(more ? '1' : '0').Append(';');
            sb.Append(data, at, Math.Min(chunk, data.Length - at));
            sb.Append("\x1b\\");
        }

        return sb.Append('\n').ToString();
    }

    /// <summary>The raster as a Sixel image, with a palette of its 255 most used colours.</summary>
    public static string Sixel(Rasterizer raster) => Sixel(raster.ToRgb(), raster.Width, raster.Height);

    public static string Sixel(byte[] rgb, int width, int height)
    {
        var (palette, indices) = Quantize(rgb, width * height);
        var sb = new StringBuilder();
        sb.Append("\x1bP0;1;0q");
        sb.Append("\"1;1;").Append(width).Append(';').Append(height);
        for (int i = 0; i < palette.Count; i++)
        {
            int c = palette[i];
            sb.Append('#').Append(i).Append(";2;")
                .Append(Percent(c >> 16)).Append(';').Append(Percent((c >> 8) & 0xFF)).Append(';').Append(Percent(c & 0xFF));
        }

        var bits = new byte[width];
        for (int band = 0; band < height; band += 6)
        {
            int rows = Math.Min(6, height - band);
            var used = new SortedSet<int>();
            for (int y = band; y < band + rows; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    used.Add(indices[(y * width) + x]);
                }
            }

            bool firstColor = true;
            foreach (int color in used)
            {
                Array.Clear(bits);
                for (int dy = 0; dy < rows; dy++)
                {
                    int row = (band + dy) * width;
                    for (int x = 0; x < width; x++)
                    {
                        if (indices[row + x] == color)
                        {
                            bits[x] |= (byte)(1 << dy);
                        }
                    }
                }

                if (!firstColor)
                {
                    sb.Append('$'); // back to the start of the band for the next colour
                }

                firstColor = false;
                sb.Append('#').Append(color);
                for (int x = 0; x < width;)
                {
                    int run = 1;
                    while (x + run < width && bits[x + run] == bits[x])
                    {
                        run++;
                    }

                    char ch = (char)(63 + bits[x]);
                    if (run > 3)
                    {
                        sb.Append('!').Append(run).Append(ch);
                    }
                    else
                    {
                        sb.Append(ch, run);
                    }

                    x += run;
                }
            }

            sb.Append('-');
        }

        return sb.Append("\x1b\\\n").ToString();
    }

    private static int Percent(int channel) => (int)Math.Round(channel * 100 / 255.0);

    /// <summary>
    /// Picks up to 255 colours: the most used ones, with nearby shades (the anti-aliased edges) merged
    /// first. Each pixel gets the index of its nearest palette colour.
    /// </summary>
    private static (List<int> Palette, int[] Indices) Quantize(byte[] rgb, int pixels)
    {
        const int maxColors = 255;
        static int Key(int r, int g, int b) => ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);

        var counts = new Dictionary<int, (long Count, long R, long G, long B)>();
        for (int p = 0; p < pixels; p++)
        {
            int r = rgb[p * 3], g = rgb[(p * 3) + 1], b = rgb[(p * 3) + 2];
            int key = Key(r, g, b);
            counts.TryGetValue(key, out var entry);
            counts[key] = (entry.Count + 1, entry.R + r, entry.G + g, entry.B + b);
        }

        var palette = counts
            .OrderByDescending(e => e.Value.Count)
            .Take(maxColors)
            .Select(e => (int)((e.Value.R / e.Value.Count) << 16 | (e.Value.G / e.Value.Count) << 8 | (e.Value.B / e.Value.Count)))
            .ToList();

        var nearest = new Dictionary<int, int>();
        var indices = new int[pixels];
        for (int p = 0; p < pixels; p++)
        {
            int r = rgb[p * 3], g = rgb[(p * 3) + 1], b = rgb[(p * 3) + 2];
            int key = Key(r, g, b);
            if (!nearest.TryGetValue(key, out int index))
            {
                int best = int.MaxValue;
                for (int i = 0; i < palette.Count; i++)
                {
                    int c = palette[i];
                    int dr = (c >> 16) - r, dg = ((c >> 8) & 0xFF) - g, db = (c & 0xFF) - b;
                    int d = (dr * dr) + (dg * dg) + (db * db);
                    if (d < best)
                    {
                        best = d;
                        index = i;
                    }
                }

                nearest[key] = index;
            }

            indices[p] = index;
        }

        return (palette, indices);
    }
}
