using System.Text;
using Sinew.Engine.Charts;
using Sinew.Render.Charts;

namespace Sinew.Render.Terminal;

/// <summary>
/// Draws charts with Unicode characters, so they work in any terminal: Braille dots for lines,
/// points and areas, block characters for bars, shades for heat maps. Colour is used only when the
/// terminal supports it; without it, series are told apart by their point symbols.
/// </summary>
public sealed class TerminalChart
{
    private static readonly string[] Symbols = ["●", "○", "◆", "◇", "■", "□", "▲", "△", "×"];
    private static readonly string[] Shades = ["█", "▓", "▒", "░"];
    private static readonly int[] Ansi = [33, 208, 36, 178, 211, 28, 98, 203];

    private readonly int _width;
    private readonly bool _color;

    public TerminalChart(int width, bool color)
    {
        _width = Math.Clamp(width, 40, 160);
        _color = color;
    }

    public string Render(ChartValue chart) => Render(PlotBuilder.Build(chart));

    public string Render(Plot plot)
    {
        var sb = new StringBuilder();
        var chart = plot.Chart;
        string heading = chart.Title ?? string.Join(" · ", new[] { chart.Source, Description(plot) }.Where(s => s is not null));
        sb.AppendLine(heading);
        if (chart.Subtitle is { } subtitle)
        {
            sb.AppendLine(subtitle);
        }

        string legend = Legend(plot);
        if (legend.Length > 0)
        {
            sb.AppendLine(legend);
        }

        var facets = plot.Facets.Count > 0 ? plot.Facets.Cast<string?>().ToList() : [null];
        foreach (string? facet in facets)
        {
            if (facet is not null)
            {
                sb.AppendLine().AppendLine($"{facet}");
            }

            Panel(sb, plot, facet);
        }

        if (plot.MissingRows > 0)
        {
            sb.AppendLine(plot.MissingRows == 1 ? "1 row with a missing value is not drawn." : $"{plot.MissingRows} rows with missing values are not drawn.");
        }

        return sb.ToString().TrimEnd('\n', '\r');
    }

    private static string Description(Plot plot)
    {
        string marks = string.Join(" + ", plot.Layers.Select(l => Engine.Charts.Charts.MarkName(l.Mark)).Distinct());
        string axes = string.Join(" by ", new[] { plot.Y.Title, plot.X.Title }.Where(t => t.Length > 0));
        if (plot.Layers.Any(l => l.Horizontal))
        {
            axes = string.Join(" by ", new[] { plot.X.Title, plot.Y.Title }.Where(t => t.Length > 0));
        }

        return axes.Length > 0 ? $"{marks}: {axes}" : marks;
    }

    private string Legend(Plot plot)
    {
        if (plot.Series.Count < 2)
        {
            return "";
        }

        bool shades = plot.Layers.Any(l => l.Mark == Mark.Bars && l.Stacked);
        var parts = plot.Series.Take(8).Select((name, i) => $"{Paint(shades ? Shades[Math.Min(i, 3)] : Symbols[i], i)} {name}").ToList();
        if (plot.Series.Count > 8)
        {
            parts.Add($"{Symbols[8]} other");
        }

        return string.Join("  ", parts);
    }

    private string Paint(string text, int series)
        => _color && series >= 0 && series < Ansi.Length ? $"\u001b[38;5;{Ansi[series]}m{text}\u001b[0m" : text;

    private void Panel(StringBuilder sb, Plot plot, string? facet)
    {
        // an animated chart shows its last frame
        int lastFrame = plot.Frames.Count - 1;
        bool Visible(Datum d) => (facet is null || d.Facet == facet || d.Facet == Datum.EveryFacet) && (d.Frame < 0 || d.Frame == lastFrame);
        var layers = plot.Layers;
        if (layers.Any(l => l.Mark == Mark.Arc))
        {
            Pie(sb, layers.First(l => l.Mark == Mark.Arc).Data.Where(Visible).ToList());
        }
        else if (layers.Any(l => l.Mark == Mark.Heat))
        {
            Heat(sb, plot, layers.First(l => l.Mark == Mark.Heat).Data.Where(Visible).ToList());
        }
        else if (layers.Any(l => l.Mark == Mark.Bars))
        {
            Bars(sb, plot, layers.First(l => l.Mark == Mark.Bars), Visible);
        }
        else
        {
            Canvas(sb, plot, Visible);
        }
    }

    // ----- Bars, drawn horizontally: one row per category -----

    private void Bars(StringBuilder sb, Plot plot, PlotLayer layer, Func<Datum, bool> visible)
    {
        bool horizontal = layer.Horizontal;
        var band = horizontal ? plot.Y : plot.X;
        var valueScale = horizontal ? plot.X : plot.Y;
        var data = layer.Data.Where(visible).ToList();
        double Value(Datum d) => horizontal ? d.Xd : d.Yd;
        double Position(Datum d) => horizontal ? d.Yd : d.Xd;

        var rows = new List<(string Label, List<Datum> Items)>();
        for (int i = 0; i < band.Categories.Count; i++)
        {
            var items = data.Where(d => Position(d) == i).OrderBy(d => d.SeriesIndex).ToList();
            if (items.Count == 0)
            {
                continue;
            }

            if (layer.Stacked || items.Count == 1)
            {
                rows.Add((band.Categories[i], items));
            }
            else
            {
                for (int k = 0; k < items.Count; k++)
                {
                    rows.Add((k == 0 ? band.Categories[i] : "", [items[k]]));
                }
            }
        }

        if (rows.Count == 0)
        {
            sb.AppendLine("(nothing to draw)");
            return;
        }

        int labelWidth = Math.Min(24, rows.Max(r => r.Label.Length));
        var valueTexts = rows.Select(r => Plot.Show(layer.Stacked ? Total(r.Items, horizontal) : (horizontal ? r.Items[^1].X : r.Items[^1].Y))).ToList();
        int valueWidth = valueTexts.Max(v => v.Length);
        int barWidth = Math.Max(10, _width - labelWidth - valueWidth - 4);
        double min = Math.Min(0, valueScale.Min), max = Math.Max(0, valueScale.Max);
        double perCell = (max - min) / barWidth;
        int zeroCell = (int)Math.Round(-min / perCell);

        for (int r = 0; r < rows.Count; r++)
        {
            var (label, items) = rows[r];
            var line = new StringBuilder();
            line.Append(Fit(label, labelWidth).PadRight(labelWidth)).Append("  ");
            var cells = new string[barWidth + 1];
            Array.Fill(cells, " ");
            foreach (var d in items)
            {
                double end = Value(d);
                double start = layer.Stacked ? d.Base : 0;
                int series = d.SeriesIndex;
                string fill = layer.Stacked && plot.Series.Count > 1 ? Shades[Math.Clamp(series, 0, 3)] : "█";
                double a = (Math.Min(start, end) - min) / perCell, b = (Math.Max(start, end) - min) / perCell;
                for (int c = (int)Math.Floor(a); c < (int)Math.Ceiling(b) && c <= barWidth; c++)
                {
                    double covered = Math.Min(b, c + 1) - Math.Max(a, c);
                    string glyph = covered >= 0.94 || layer.Stacked ? fill : Partial(covered);
                    if (glyph != " ")
                    {
                        cells[c] = Paint(glyph, plot.Series.Count > 1 ? series : -1);
                    }
                }
            }

            if (min < 0)
            {
                cells[Math.Clamp(zeroCell, 0, barWidth)] = cells[Math.Clamp(zeroCell, 0, barWidth)] == " " ? "│" : cells[Math.Clamp(zeroCell, 0, barWidth)];
            }

            line.Append(string.Concat(cells).TrimEnd());
            string marker = !layer.Stacked && items[0].SeriesIndex >= 0 && plot.Series.Count > 1 ? Paint(Symbols[Math.Min(items[0].SeriesIndex, 8)], items[0].SeriesIndex) + " " : "";
            line.Append(' ').Append(marker).Append(valueTexts[r]);
            sb.AppendLine(line.ToString());
        }

        foreach (var rule in plot.Layers.Where(l => l.Mark == Mark.Rule).SelectMany(l => l.Rules).Where(r => r.Vertical == horizontal))
        {
            sb.AppendLine($"{rule.Label ?? "rule"}: {Plot.Show(rule.Value)}");
        }
    }

    private static Engine.Value Total(List<Datum> items, bool horizontal)
    {
        decimal sum = 0;
        foreach (var d in items)
        {
            var v = horizontal ? d.X : d.Y;
            sum += v is Engine.NumberValue n ? n.Value : (decimal)Plot.ToDouble(v);
        }

        return new Engine.NumberValue(sum);
    }

    private static string Partial(double covered)
    {
        string[] eighths = [" ", "▏", "▎", "▍", "▌", "▋", "▊", "▉", "█"];
        return eighths[Math.Clamp((int)Math.Round(covered * 8), 0, 8)];
    }

    private static string Fit(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";

    // ----- Pie and heat map -----

    private void Pie(StringBuilder sb, List<Datum> data)
    {
        double total = data.Where(d => d.Yd > 0).Sum(d => d.Yd);
        if (total <= 0)
        {
            sb.AppendLine("(nothing to draw)");
            return;
        }

        int labelWidth = Math.Min(24, data.Max(d => Plot.Show(d.X).Length));
        int barWidth = Math.Max(10, _width - labelWidth - 10);
        for (int i = 0; i < data.Count; i++)
        {
            double share = data[i].Yd / total;
            string bar = new('█', (int)Math.Round(share * barWidth));
            sb.Append(Fit(Plot.Show(data[i].X), labelWidth).PadRight(labelWidth)).Append("  ")
              .Append(Paint(bar, i)).Append(' ')
              .AppendLine(FormattableString.Invariant($"{share * 100:0.#}%"));
        }
    }

    private static void Heat(StringBuilder sb, Plot plot, List<Datum> data)
    {
        string[] ramp = [" ", "░", "▒", "▓", "█"];
        var (min, max) = plot.ColorRange ?? (0, 1);
        int labelWidth = Math.Min(20, plot.Y.Categories.DefaultIfEmpty("").Max(c => c.Length));
        int cell = Math.Clamp(plot.X.Categories.DefaultIfEmpty("").Max(c => c.Length), 2, 8);
        sb.Append(new string(' ', labelWidth + 2));
        sb.AppendLine(string.Join(" ", plot.X.Categories.Select(c => Fit(c, cell).PadRight(cell))).TrimEnd());
        for (int y = 0; y < plot.Y.Categories.Count; y++)
        {
            sb.Append(Fit(plot.Y.Categories[y], labelWidth).PadRight(labelWidth)).Append("  ");
            var parts = new List<string>();
            for (int x = 0; x < plot.X.Categories.Count; x++)
            {
                var d = data.FirstOrDefault(d => d.Xd == x && d.Yd == y);
                string shade = d?.Fill is double f ? ramp[1 + (int)Math.Round((max > min ? (f - min) / (max - min) : 0.5) * 3)] : " ";
                parts.Add(string.Concat(Enumerable.Repeat(shade, cell)));
            }

            sb.AppendLine(string.Join(" ", parts).TrimEnd());
        }

        if (plot.ColorTitle is { } title)
        {
            sb.AppendLine($"{title}: ░ {Format.Float(min)} … █ {Format.Float(max)}");
        }
    }

    // ----- Lines, points and areas on a Braille canvas -----

    private void Canvas(StringBuilder sb, Plot plot, Func<Datum, bool> visible)
    {
        var yLabels = plot.Y.Ticks.Select(t => t.Label).ToList();
        int labelWidth = Math.Min(16, yLabels.DefaultIfEmpty("").Max(l => l.Length));
        int cols = Math.Max(10, _width - labelWidth - 2);
        int rows = _width >= 100 ? 16 : 12;
        var canvas = new BrailleCanvas(cols, rows);
        var symbols = new string?[cols, rows];
        var colors = new int[cols, rows];

        double Px(double d) => plot.X.Normalize(d) * ((cols * 2) - 1);
        double Py(double d) => (1 - plot.Y.Normalize(d)) * ((rows * 4) - 1);

        bool marks = plot.Series.Count > 1;
        foreach (var layer in plot.Layers)
        {
            var data = layer.Data.Where(visible).ToList();
            switch (layer.Mark)
            {
                case Mark.Line or Mark.Area:
                    foreach (var series in data.GroupBy(d => (d.SeriesIndex, d.Group)))
                    {
                        var points = series.OrderBy(d => d.Xd).ToList();
                        int seriesIndex = series.Key.SeriesIndex;
                        for (int i = 0; i + 1 < points.Count; i++)
                        {
                            canvas.Line(Px(points[i].Xd), Py(points[i].Yd), Px(points[i + 1].Xd), Py(points[i + 1].Yd), seriesIndex, colors);
                        }

                        if (layer.Mark == Mark.Area)
                        {
                            double baseY = Py(Math.Clamp(0, plot.Y.Min, plot.Y.Max));
                            for (int i = 0; i + 1 < points.Count; i++)
                            {
                                canvas.FillBelow(Px(points[i].Xd), Py(points[i].Yd), Px(points[i + 1].Xd), Py(points[i + 1].Yd), baseY, seriesIndex, colors);
                            }
                        }

                        foreach (var d in points)
                        {
                            canvas.Dot(Px(d.Xd), Py(d.Yd), seriesIndex, colors);
                            if (marks && points.Count <= cols / 3)
                            {
                                PutSymbol(symbols, colors, Px(d.Xd), Py(d.Yd), d.SeriesIndex);
                            }
                        }
                    }

                    break;
                case Mark.Points or Mark.Hex or Mark.Text:
                    foreach (var d in data)
                    {
                        if (marks || layer.Mark == Mark.Points)
                        {
                            PutSymbol(symbols, colors, Px(d.Xd), Py(d.Yd), marks ? d.SeriesIndex : 0);
                        }
                        else
                        {
                            canvas.Dot(Px(d.Xd), Py(d.Yd), d.SeriesIndex, colors);
                        }
                    }

                    break;
                case Mark.ErrorBar:
                    foreach (var d in data)
                    {
                        canvas.Line(Px(d.Xd), Py(d.Low ?? d.Yd), Px(d.Xd), Py(d.High ?? d.Yd), d.SeriesIndex, colors);
                    }

                    break;
                case Mark.Rect:
                    foreach (var d in data)
                    {
                        double halfWidth = (d.Width ?? 0.6) / 2, halfHeight = (d.Height ?? 0.6) / 2;
                        var (x1, x2) = plot.X.IsBand ? (Px(d.Xd - halfWidth), Px(d.Xd + halfWidth)) : (Px(d.Xd), Px(d.X2d ?? d.Xd));
                        var (y1, y2) = plot.Y.IsBand ? (Py(d.Yd - halfHeight), Py(d.Yd + halfHeight)) : (Py(d.Yd), Py(d.Y2d ?? d.Yd));
                        canvas.Line(x1, y1, x2, y1, d.SeriesIndex, colors);
                        canvas.Line(x2, y1, x2, y2, d.SeriesIndex, colors);
                        canvas.Line(x2, y2, x1, y2, d.SeriesIndex, colors);
                        canvas.Line(x1, y2, x1, y1, d.SeriesIndex, colors);
                    }

                    break;
                case Mark.Shape:
                    foreach (var shape in data.GroupBy(d => (d.Group, d.SeriesIndex)))
                    {
                        var points = shape.ToList();
                        for (int i = 0; i < points.Count; i++)
                        {
                            var (a, b) = (points[i], points[(i + 1) % points.Count]);
                            canvas.Line(Px(a.Xd), Py(a.Yd), Px(b.Xd), Py(b.Yd), shape.Key.SeriesIndex, colors);
                        }
                    }

                    break;
                case Mark.Rule:
                    foreach (var rule in layer.Rules)
                    {
                        if (rule.Vertical)
                        {
                            for (double y = 0; y < rows * 4; y += 2)
                            {
                                canvas.Dot(Px(rule.Position), y, -1, colors);
                            }
                        }
                        else
                        {
                            for (double x = 0; x < cols * 2; x += 2)
                            {
                                canvas.Dot(x, Py(rule.Position), -1, colors);
                            }
                        }
                    }

                    break;
            }
        }

        // The y axis: labels on the rows nearest their ticks.
        var labelAt = new string?[rows];
        foreach (var (position, label) in plot.Y.Ticks)
        {
            int row = Math.Clamp((int)Math.Round(Py(position) / 4 - 0.375), 0, rows - 1);
            labelAt[row] ??= label;
        }

        if (plot.Y.Title.Length > 0)
        {
            sb.AppendLine(plot.Y.Title);
        }

        for (int r = 0; r < rows; r++)
        {
            var line = new StringBuilder();
            line.Append((labelAt[r] is { } l ? Fit(l, labelWidth) : "").PadLeft(labelWidth)).Append(labelAt[r] is null ? " │" : " ┤");
            for (int c = 0; c < cols; c++)
            {
                string glyph = symbols[c, r] ?? canvas.Cell(c, r);
                int series = colors[c, r] - 1;
                line.Append(glyph == "⠀" ? " " : Paint(glyph, plot.Series.Count > 1 ? series : -1));
            }

            sb.AppendLine(line.ToString().TrimEnd());
        }

        // The x axis: a rule with tick marks, and labels that do not overlap.
        var axis = new char[cols];
        Array.Fill(axis, '─');
        var labels = new char[cols + 20];
        Array.Fill(labels, ' ');
        int lastEnd = -2;
        foreach (var (position, label) in plot.X.Ticks)
        {
            int c = Math.Clamp((int)Math.Round(Px(position) / 2), 0, cols - 1);
            axis[c] = '┬';
            int start = Math.Clamp(c - (label.Length / 2), 0, Math.Max(0, cols - label.Length));
            if (start > lastEnd + 1)
            {
                label.CopyTo(0, labels, start, Math.Min(label.Length, labels.Length - start));
                lastEnd = start + label.Length;
            }
        }

        sb.Append(new string(' ', labelWidth)).Append(" └").AppendLine(new string(axis));
        string labelLine = new string(labels).TrimEnd();
        string xTitle = plot.X.Title;
        sb.Append(new string(' ', labelWidth + 2)).Append(labelLine);
        if (xTitle.Length > 0)
        {
            int pad = Math.Max(2, cols - labelLine.Length - xTitle.Length);
            sb.Append(new string(' ', pad)).Append(xTitle);
        }

        sb.AppendLine();
        foreach (var rule in plot.Layers.Where(l => l.Mark == Mark.Rule).SelectMany(l => l.Rules))
        {
            sb.AppendLine($"┄ {rule.Label ?? "rule"}: {Plot.Show(rule.Value)}");
        }
    }

    private static void PutSymbol(string?[,] symbols, int[,] colors, double px, double py, int series)
    {
        int c = Math.Clamp((int)Math.Round(px) / 2, 0, symbols.GetLength(0) - 1);
        int r = Math.Clamp((int)Math.Round(py) / 4, 0, symbols.GetLength(1) - 1);
        symbols[c, r] = Symbols[Math.Clamp(series, 0, 8)];
        colors[c, r] = series + 1;
    }

    /// <summary>A grid of Braille characters, each a 2 × 4 block of dots.</summary>
    private sealed class BrailleCanvas(int cols, int rows)
    {
        private static readonly int[,] Bits = { { 0x01, 0x08 }, { 0x02, 0x10 }, { 0x04, 0x20 }, { 0x40, 0x80 } };
        private readonly int[,] _cells = new int[cols, rows];

        public string Cell(int c, int r) => ((char)(0x2800 + _cells[c, r])).ToString();

        public void Dot(double x, double y, int series, int[,] colors)
        {
            int px = (int)Math.Round(x), py = (int)Math.Round(y);
            if (px < 0 || py < 0 || px >= cols * 2 || py >= rows * 4)
            {
                return;
            }

            _cells[px / 2, py / 4] |= Bits[py % 4, px % 2];
            colors[px / 2, py / 4] = series + 1;
        }

        public void Line(double x0, double y0, double x1, double y1, int series, int[,] colors)
        {
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)));
            for (int i = 0; i <= steps; i++)
            {
                double t = steps == 0 ? 0 : i / (double)steps;
                Dot(x0 + ((x1 - x0) * t), y0 + ((y1 - y0) * t), series, colors);
            }
        }

        public void FillBelow(double x0, double y0, double x1, double y1, double baseY, int series, int[,] colors)
        {
            for (int x = (int)Math.Ceiling(x0); x <= (int)Math.Floor(x1); x++)
            {
                double t = x1 == x0 ? 0 : (x - x0) / (x1 - x0);
                double top = y0 + ((y1 - y0) * t);
                for (double y = Math.Min(top, baseY); y <= Math.Max(top, baseY); y += 2)
                {
                    Dot(x, y, series, colors);
                }
            }
        }
    }
}
