using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Render.Fonts;

namespace Sinew.Render.Charts;

/// <summary>
/// Lays a chart out as a <see cref="Scene"/>: title, legend, axes, gridlines and marks. Marks follow
/// fixed specs: 2px lines, bars at most 24px thick with a rounded data end, dots with a surface ring,
/// hairline gridlines and dashed reference lines.
/// </summary>
public static class ChartLayout
{
    private const double Pad = 20;
    private const double TickSize = 11;
    private const double LabelSize = 11;
    private const double TitleSize = 16;
    private const double SubtitleSize = 12.5;
    private const double LegendSize = 11.5;
    private const double MaxBar = 24;
    private const double BarRadius = 4;
    private const double Gap = 2;

    private static readonly double[] Dashed = [6, 4];

    public static Scene Draw(ChartValue chart) => Draw(PlotBuilder.Build(chart));

    public static Scene Draw(Plot plot)
    {
        var chart = plot.Chart;
        var theme = plot.Theme;
        var scene = new Scene(chart.Width, chart.Height, theme.Surface)
        {
            Title = chart.Title ?? DefaultTitle(plot),
            FontFamily = chart.Style?.Font,
        };

        double top = Pad;
        double width = chart.Width - (2 * Pad);
        if (chart.Title is { } title)
        {
            scene.Add(new TextShape(Pad, top + 13, Truncate(title, TitleSize, width, bold: true), TitleSize, theme.Ink, Bold: true));
            top += TitleSize + 8;
        }

        if (chart.Subtitle is { } subtitle)
        {
            scene.Add(new TextShape(Pad, top + 10, Truncate(subtitle, SubtitleSize, width), SubtitleSize, theme.Secondary));
            top += SubtitleSize + 8;
        }

        string legend = chart.Style?.Legend ?? "top";
        if (legend == "top")
        {
            top = Legend(scene, plot, Pad, top, width);
        }

        double bottom = chart.Height - Pad;
        if (legend == "bottom")
        {
            // measured on a scratch scene, then drawn along the bottom edge
            double height = Legend(new Scene(chart.Width, chart.Height, theme.Surface), plot, Pad, 0, width);
            if (height > 0)
            {
                Legend(scene, plot, Pad, bottom - height, width);
                bottom -= height + 6;
            }
        }
        if (plot.MissingRows > 0)
        {
            string note = plot.MissingRows == 1
                ? "1 row with a missing value is not drawn."
                : $"{plot.MissingRows} rows with missing values are not drawn.";
            scene.Add(new TextShape(Pad, bottom, note, LabelSize, theme.Secondary));
            bottom -= LabelSize + 8;
        }

        if (plot.Frames.Count > 0)
        {
            // an animated chart: each frame's name, large and faint in the top right corner
            scene.Frames = plot.Frames.Count;
            scene.FrameSeconds = chart.FrameSeconds;
            for (int i = 0; i < plot.Frames.Count; i++)
            {
                scene.Add(new TextShape(chart.Width - Pad, top + 22, Truncate(plot.Frames[i], 22, width / 2, bold: true), 22, theme.Secondary, TextAnchor.End, Bold: true) { Frame = i });
            }
        }

        if (plot.Facets.Count == 0)
        {
            Panel(scene, plot, Pad, top, chart.Width - Pad, bottom, null);
            return scene;
        }

        int count = plot.Facets.Count;
        int columns = chart.FacetColumns > 0 ? Math.Min(chart.FacetColumns, count) : (int)Math.Ceiling(Math.Sqrt(count));
        int rows = (int)Math.Ceiling(count / (double)columns);
        const double between = 24;
        double cellWidth = (chart.Width - (2 * Pad) - ((columns - 1) * between)) / columns;
        double cellHeight = (bottom - top - ((rows - 1) * between)) / rows;
        for (int i = 0; i < count; i++)
        {
            double x = Pad + ((i % columns) * (cellWidth + between));
            double y = top + ((i / columns) * (cellHeight + between));
            Panel(scene, plot, x, y, x + cellWidth, y + cellHeight, plot.Facets[i]);
        }

        return scene;
    }

    private static string DefaultTitle(Plot plot)
    {
        string marks = string.Join(" and ", plot.Layers.Select(l => Engine.Charts.Charts.MarkName(l.Mark)).Distinct());
        return plot.Chart.Source is { } source ? $"{marks} chart of {source}" : $"{marks} chart";
    }

    /// <summary>Draws the legend and returns the y below it.</summary>
    private static double Legend(Scene scene, Plot plot, double left, double top, double width)
    {
        var theme = plot.Theme;
        if (plot.Layers.Count > 0 && plot.Layers.All(l => l.Mark == Mark.Arc))
        {
            return top; // a pie names its slices in its own legend
        }

        if (plot.Series.Count >= 2)
        {
            var layer = plot.Layers.FirstOrDefault(l => l.HasSeries);
            var items = plot.Series.Take(8).Select((name, i) => (name, theme.SeriesColor(i))).ToList();
            if (plot.Series.Count > 8)
            {
                items.Add(("other", theme.Other));
            }

            double x = left;
            double y = top + 10;
            foreach (var (name, color) in items)
            {
                string text = Truncate(name, LegendSize, 160);
                double itemWidth = 18 + Font.Regular.Measure(text, LegendSize) + 16;
                if (x + itemWidth > left + width && x > left)
                {
                    x = left;
                    y += 18;
                }

                switch (layer?.Mark)
                {
                    case Mark.Line:
                        scene.Add(new LineShape(x, y - 4, x + 12, y - 4, color, 2));
                        break;
                    case Mark.Points:
                        scene.Add(new CircleShape(x + 6, y - 4, 4, color));
                        break;
                    default:
                        scene.Add(new RectShape(x + 1, y - 9, 10, 10, color, Radius: 2));
                        break;
                }

                scene.Add(new TextShape(x + 18, y, text, LegendSize, theme.Secondary));
                x += itemWidth;
            }

            return y + 14;
        }

        if (plot.ColorRange is var (min, max) && plot.ColorTitle is { } title)
        {
            double y = top + 10;
            double x = left;
            scene.Add(new TextShape(x, y, title, LegendSize, theme.Secondary));
            x += Font.Regular.Measure(title, LegendSize) + 10;
            string low = Format.Tick(min, Ticks.NiceStep(max - min, 5), false);
            string high = Format.Tick(max, Ticks.NiceStep(max - min, 5), false);
            scene.Add(new TextShape(x, y, low, LegendSize, theme.Secondary));
            x += Font.Regular.Measure(low, LegendSize) + 6;
            for (int i = 0; i < 7; i++)
            {
                scene.Add(new RectShape(x + (i * 12), y - 9, 12, 10, theme.Ramp(i / 6.0)));
            }

            x += (7 * 12) + 6;
            scene.Add(new TextShape(x, y, high, LegendSize, theme.Secondary));
            return y + 14;
        }

        return top;
    }

    private static void Panel(Scene scene, Plot plot, double left, double top, double right, double bottom, string? facet)
    {
        var theme = plot.Theme;
        if (facet is not null)
        {
            scene.Add(new TextShape(left, top + 11, Truncate(facet, 12, right - left, bold: true), 12, theme.Ink, Bold: true));
            top += 20;
        }

        bool Visible(Datum d) => facet is null || d.Facet == facet || d.Facet == Datum.EveryFacet;

        if (plot.Layers.Count > 0 && plot.Layers.All(l => l.Mark == Mark.Arc))
        {
            Pie(scene, plot, plot.Layers[0].Data.Where(Visible).ToList(), left, top, right, bottom);
            return;
        }

        if (plot.Panel)
        {
            // treemaps, flows and the like: the whole panel, no axes
            top += 4;
            if (plot.Square)
            {
                double side = Math.Min(right - left, bottom - top);
                left += ((right - left) - side) / 2;
                top += ((bottom - top) - side) / 2;
                right = left + side;
                bottom = top + side;
            }

            var panel = new PlotArea(plot, left, top, right, bottom);
            DrawLayers(scene, plot, panel, Visible);
            return;
        }

        if (plot.Y.Title.Length > 0)
        {
            scene.Add(new TextShape(left, top + 10, Truncate(plot.Y.Title, LabelSize, right - left), LabelSize, theme.Secondary));
            top += 18;
        }

        // Room for the y tick labels on the left, and the x tick labels and title below.
        double maxLabel = Math.Min(180, (right - left) * 0.35);
        var yLabels = plot.Y.Ticks.Select(t => Truncate(t.Label, TickSize, maxLabel)).ToList();
        double yLabelWidth = yLabels.Count == 0 ? 0 : yLabels.Max(l => Font.Regular.Measure(l, TickSize));
        double plotLeft = left + yLabelWidth + 8;
        double plotBottom = bottom - TickSize - 8;
        if (plot.X.Title.Length > 0)
        {
            scene.Add(new TextShape(right, bottom, Truncate(plot.X.Title, LabelSize, right - left), LabelSize, theme.Secondary, TextAnchor.End));
            plotBottom -= LabelSize + 6;
        }

        double plotTop = top + 6;
        double plotRight = right - 6;
        if (plotRight - plotLeft < 20 || plotBottom - plotTop < 20)
        {
            return; // too small to draw anything useful
        }

        var area = new PlotArea(plot, plotLeft, plotTop, plotRight, plotBottom);
        Axes(scene, plot, area, yLabels);
        DrawLayers(scene, plot, area, Visible);
    }

    private static void DrawLayers(Scene scene, Plot plot, PlotArea area, Func<Datum, bool> visible)
    {
        if (plot.Frames.Count == 0)
        {
            DrawFrame(scene, plot, area, visible);
            return;
        }

        // an animated chart: what shows in every frame, then each frame's own rows, tagged with the frame
        DrawFrame(scene, plot, area, d => visible(d) && d.Frame < 0);
        for (int frame = 0; frame < plot.Frames.Count; frame++)
        {
            int start = scene.Shapes.Count;
            int f = frame;
            DrawFrame(scene, plot, area, d => visible(d) && d.Frame == f, rules: false);
            for (int i = start; i < scene.Shapes.Count; i++)
            {
                scene.Shapes[i] = scene.Shapes[i] with { Frame = f };
            }
        }
    }

    private static void DrawFrame(Scene scene, Plot plot, PlotArea area, Func<Datum, bool> visible, bool rules = true)
    {
        var theme = plot.Theme;
        var order = new[] { Mark.Heat, Mark.Hex, Mark.Shape, Mark.Area, Mark.Bars, Mark.Rect, Mark.Rule, Mark.Line, Mark.ErrorBar, Mark.Points, Mark.Text };
        foreach (var layer in plot.Layers.OrderBy(l => Array.IndexOf(order, l.Mark)))
        {
            var data = layer.Data.Where(visible).ToList();
            switch (layer.Mark)
            {
                case Mark.Rect:
                    Rects(scene, plot, layer, data, area);
                    break;
                case Mark.Shape:
                    Shapes(scene, plot, layer, data, area);
                    break;
                case Mark.Line:
                    Lines(scene, plot, layer, data, area);
                    break;
                case Mark.Points:
                    Points(scene, plot, layer, data, area);
                    break;
                case Mark.Area:
                    Areas(scene, plot, layer, data, area);
                    break;
                case Mark.Bars:
                    Bars(scene, plot, layer, data, area);
                    break;
                case Mark.Rule when rules:
                    Rules(scene, plot, layer, area);
                    break;
                case Mark.Text:
                    foreach (var d in data)
                    {
                        scene.Add(new TextShape(area.X(d.Xd), area.Y(d.Yd) - 8, d.Label ?? "", LabelSize, theme.Ink, TextAnchor.Middle) { Tip = d.Tip });
                    }

                    break;
                case Mark.ErrorBar:
                    foreach (var d in data)
                    {
                        double x = area.X(d.Xd);
                        double y1 = area.Y(d.Low ?? d.Yd), y2 = area.Y(d.High ?? d.Yd);
                        var color = d.SeriesIndex >= 0 || layer.Color is not null ? plot.ColorOf(layer, d) : theme.Ink;
                        scene.Add(new LineShape(x, y1, x, y2, color, 1.5) { Tip = d.Tip });
                        scene.Add(new LineShape(x - 4, y1, x + 4, y1, color, 1.5));
                        scene.Add(new LineShape(x - 4, y2, x + 4, y2, color, 1.5));
                    }

                    break;
                case Mark.Heat:
                    Heat(scene, plot, data, area);
                    break;
                case Mark.Hex:
                    Hexes(scene, plot, data, area);
                    break;
            }
        }
    }

    /// <summary>Floating rectangles: a share of the band on a category axis, from one value to another on a value axis.</summary>
    private static void Rects(Scene scene, Plot plot, PlotLayer layer, List<Datum> data, PlotArea area)
    {
        foreach (var d in data)
        {
            double halfWidth = (d.Width ?? 0.6) / 2, halfHeight = (d.Height ?? 0.6) / 2;
            var (x1, x2) = plot.X.IsBand ? (area.X(d.Xd - halfWidth), area.X(d.Xd + halfWidth)) : (area.X(d.Xd), area.X(d.X2d ?? d.Xd));
            var (y1, y2) = plot.Y.IsBand ? (area.Y(d.Yd - halfHeight), area.Y(d.Yd + halfHeight)) : (area.Y(d.Yd), area.Y(d.Y2d ?? d.Yd));
            var color = d.SeriesIndex >= 0 || layer.Color is not null || d.ColorValue is not null ? plot.ColorOf(layer, d) : plot.Mute(layer, d, plot.SeriesColor(0));
            scene.Add(new RectShape(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(1, Math.Abs(x2 - x1)), Math.Max(1, Math.Abs(y2 - y1)), color, d.Opacity ?? 0.85) { Tip = d.Tip });
            if (d.Label is { Length: > 0 } label && Math.Abs(x2 - x1) > 24 && Math.Abs(y2 - y1) > LabelSize + 4)
            {
                // a label inside, as treemaps have
                scene.Add(new TextShape(Math.Min(x1, x2) + 4, Math.Min(y1, y2) + LabelSize + 2, Truncate(label, LabelSize, Math.Abs(x2 - x1) - 8), LabelSize, plot.Theme.Surface));
            }
        }
    }

    /// <summary>Filled polygons through the rows of each group, in order.</summary>
    private static void Shapes(Scene scene, Plot plot, PlotLayer layer, List<Datum> data, PlotArea area)
    {
        foreach (var shape in data.GroupBy(d => (d.Facet, d.Group, d.SeriesIndex)))
        {
            var points = shape.Select(d => new Point(area.X(d.Xd), area.Y(d.Yd))).ToList();
            if (points.Count < 2)
            {
                continue;
            }

            var first = shape.First();
            var color = first.SeriesIndex >= 0 || layer.Color is not null || first.ColorValue is not null ? plot.ColorOf(layer, first) : plot.Mute(layer, first, plot.SeriesColor(0));
            scene.Add(new PolygonShape(points, color, first.Opacity ?? 0.7, color, first.Opacity is double o && o < 0.5 ? 0 : 1) { Tip = first.Tip.Length > 0 ? first.Tip : null });
        }
    }

    /// <summary>Maps scale values to pixels inside one panel.</summary>
    private sealed class PlotArea(Plot plot, double left, double top, double right, double bottom)
    {
        public double Left => left;

        public double Top => top;

        public double Right => right;

        public double Bottom => bottom;

        public double BandWidth => (right - left) / Math.Max(1, plot.X.Categories.Count);

        public double BandHeight => (bottom - top) / Math.Max(1, plot.Y.Categories.Count);

        public double X(double d) => plot.X.IsBand
            ? left + ((d + 0.5) * BandWidth)
            : left + (Math.Clamp(plot.X.Normalize(d), -0.05, 1.05) * (right - left));

        public double Y(double d) => plot.Y.IsBand
            ? top + ((d + 0.5) * BandHeight)
            : bottom - (Math.Clamp(plot.Y.Normalize(d), -0.05, 1.05) * (bottom - top));

        /// <summary>The baseline of bars and areas on the value axis: zero, or the edge nearest it.</summary>
        public double Zero(Scale scale) => scale.Kind == ScaleKind.Log ? scale.Min : Math.Clamp(0, scale.Min, scale.Max);
    }

    private static void Axes(Scene scene, Plot plot, PlotArea area, List<string> yLabels)
    {
        var theme = plot.Theme;

        // Horizontal gridlines at y ticks, or vertical ones at x ticks for horizontal bars.
        bool grid = plot.Chart.Style?.GridLines != false;
        if (grid && !plot.Y.IsBand)
        {
            foreach (var (position, _) in plot.Y.Ticks)
            {
                double y = Snap(area.Y(position));
                scene.Add(new LineShape(area.Left, y, area.Right, y, theme.Grid, 1));
            }
        }

        if (grid && !plot.X.IsBand && plot.Y.IsBand)
        {
            foreach (var (position, _) in plot.X.Ticks)
            {
                double x = Snap(area.X(position));
                scene.Add(new LineShape(x, area.Top, x, area.Bottom, theme.Grid, 1));
            }
        }

        // The baseline.
        if (plot.Y.IsBand && !plot.X.IsBand)
        {
            double x = Snap(area.X(area.Zero(plot.X)));
            scene.Add(new LineShape(x, area.Top, x, area.Bottom, theme.Axis, 1));
        }
        else
        {
            double y = plot.Y.IsBand ? area.Bottom : Snap(area.Y(area.Zero(plot.Y)));
            scene.Add(new LineShape(area.Left, y, area.Right, y, theme.Axis, 1));
        }

        // Y tick labels, right-aligned against the plot.
        for (int i = 0; i < plot.Y.Ticks.Count; i++)
        {
            double y = area.Y(plot.Y.Ticks[i].Position);
            scene.Add(new TextShape(area.Left - 8, y + 4, yLabels[i], TickSize, theme.Secondary, TextAnchor.End));
        }

        // X tick labels, skipping any that would overlap the one before.
        double lastRight = double.NegativeInfinity;
        double step = plot.X.IsBand ? Math.Max(1, Math.Ceiling(plot.X.Ticks.Count * 60 / (area.Right - area.Left))) : 1;
        for (int i = 0; i < plot.X.Ticks.Count; i++)
        {
            if (i % step != 0)
            {
                continue;
            }

            var (position, label) = plot.X.Ticks[i];
            string text = Truncate(label, TickSize, plot.X.IsBand ? area.BandWidth * step - 4 : 120);
            double x = area.X(position);
            double w = Font.Regular.Measure(text, TickSize);
            var anchor = TextAnchor.Middle;
            double textLeft = x - (w / 2);
            if (!plot.X.IsBand && i == 0 && textLeft < area.Left - 8)
            {
                anchor = TextAnchor.Start;
                textLeft = x;
            }
            else if (!plot.X.IsBand && i == plot.X.Ticks.Count - 1 && x + (w / 2) > area.Right + 6)
            {
                anchor = TextAnchor.End;
                textLeft = x - w;
            }

            if (textLeft < lastRight + 8)
            {
                continue;
            }

            scene.Add(new TextShape(x, area.Bottom + TickSize + 6, text, TickSize, theme.Secondary, anchor));
            lastRight = textLeft + w;
        }
    }

    private static double Snap(double v) => Math.Round(v - 0.5) + 0.5;

    private static void Lines(Scene scene, Plot plot, PlotLayer layer, List<Datum> data, PlotArea area)
    {
        // one line per series, and per group within it, as plugin marks draw segments
        foreach (var series in data.GroupBy(d => (d.SeriesIndex, d.Group)))
        {
            var points = series.OrderBy(d => d.Xd).ToList();
            var color = plot.ColorOf(layer, points[0]);
            if (points.Count == 1)
            {
                scene.Add(new CircleShape(area.X(points[0].Xd), area.Y(points[0].Yd), 4, color, plot.Theme.Surface, 2) { Tip = points[0].Tip });
                continue;
            }

            scene.Add(new PolylineShape([.. points.Select(d => new Point(area.X(d.Xd), area.Y(d.Yd)))], color, 2)
            {
                Tip = points[0].Series.Length > 0 ? points[0].Series : null,
            });
            foreach (var d in points)
            {
                scene.Add(new HitShape(area.X(d.Xd), area.Y(d.Yd), 6) { Tip = d.Tip });
            }
        }
    }

    private static void Points(Scene scene, Plot plot, PlotLayer layer, List<Datum> data, PlotArea area)
    {
        foreach (var d in data)
        {
            double r = 4;
            if (d.Size is double size && plot.SizeRange is var (min, max))
            {
                r = 3 + (9 * Math.Sqrt(max == min ? 0.5 : (size - min) / (max - min)));
            }

            scene.Add(new CircleShape(area.X(d.Xd), area.Y(d.Yd), r, plot.ColorOf(layer, d), plot.Theme.Surface, 2) { Tip = d.Tip });
        }
    }

    private static void Areas(Scene scene, Plot plot, PlotLayer layer, List<Datum> data, PlotArea area)
    {
        double zero = area.Zero(plot.Y);
        foreach (var series in data.GroupBy(d => d.SeriesIndex).OrderByDescending(g => layer.Stacked ? g.Key : -g.Key))
        {
            var points = series.OrderBy(d => d.Xd).ToList();
            var color = plot.ColorOf(layer, points[0]);
            var top = points.Select(d => new Point(area.X(d.Xd), area.Y(d.Yd))).ToList();
            var baseLine = points.Select(d => new Point(area.X(d.Xd), area.Y(layer.Stacked ? d.Base : zero))).Reverse();
            scene.Add(new PolygonShape([.. top, .. baseLine], color, layer.Stacked ? 0.85 : 0.12) { Tip = points[0].Series.Length > 0 ? points[0].Series : null });
            if (!layer.Stacked)
            {
                scene.Add(new PolylineShape(top, color, 2));
            }

            foreach (var d in points.Where(d => d.Row >= 0))
            {
                scene.Add(new HitShape(area.X(d.Xd), area.Y(d.Yd), 6) { Tip = d.Tip });
            }
        }
    }

    private static void Bars(Scene scene, Plot plot, PlotLayer layer, List<Datum> data, PlotArea area)
    {
        bool horizontal = layer.Horizontal;
        double band = horizontal ? area.BandHeight : area.BandWidth;
        var valueScale = horizontal ? plot.X : plot.Y;
        double zero = area.Zero(valueScale);
        bool labels = !layer.HasSeries && !layer.Stacked && data.Count <= 24 && !plot.Layers.Any(l => l.Mark == Mark.Text);

        // In a stack only the outermost segment gets the rounded end.
        var outermost = new HashSet<Datum>();
        foreach (var group in data.GroupBy(d => horizontal ? d.Yd : d.Xd))
        {
            if (group.Where(d => (horizontal ? d.Xd : d.Yd) >= d.Base).MaxBy(d => horizontal ? d.Xd : d.Yd) is { } up)
            {
                outermost.Add(up);
            }

            if (group.Where(d => (horizontal ? d.Xd : d.Yd) < d.Base).MinBy(d => horizontal ? d.Xd : d.Yd) is { } down)
            {
                outermost.Add(down);
            }
        }

        foreach (var d in data)
        {
            int slots = layer.Stacked ? 1 : d.Slots;
            double thickness = Math.Min(MaxBar, ((band * 0.8) - (Gap * (slots - 1))) / slots);
            thickness = Math.Max(1, thickness);
            double groupSize = (slots * thickness) + ((slots - 1) * Gap);
            double centre = horizontal ? area.Y(d.Yd) : area.X(d.Xd);
            double start = centre - (groupSize / 2) + ((layer.Stacked ? 0 : d.Slot) * (thickness + Gap));

            double value = horizontal ? d.Xd : d.Yd;
            double from = layer.Stacked ? d.Base : zero;
            double a = horizontal ? area.X(from) : area.Y(from);
            double b = horizontal ? area.X(value) : area.Y(value);
            bool stackedInside = layer.Stacked && d.Base != 0;
            if (stackedInside)
            {
                a += (b > a ? 1 : -1) * Gap / 2;
            }

            if (layer.Stacked && !outermost.Contains(d))
            {
                b -= (b > a ? 1 : -1) * Gap / 2;
            }

            bool positive = horizontal ? b >= a : b <= a;
            double length = Math.Abs(b - a);
            var rounded = !outermost.Contains(d) && layer.Stacked ? RoundedEnd.None
                : horizontal ? (positive ? RoundedEnd.Right : RoundedEnd.Left)
                : (positive ? RoundedEnd.Top : RoundedEnd.Bottom);
            double radius = Math.Min(BarRadius, Math.Min(length, thickness / 2));
            var color = plot.ColorOf(layer, d);
            var shape = horizontal
                ? new RectShape(Math.Min(a, b), start, length, thickness, color, 1, rounded, radius)
                : new RectShape(start, Math.Min(a, b), thickness, length, color, 1, rounded, radius);
            scene.Add(shape with { Tip = d.Tip });

            if (labels)
            {
                string text = Plot.Show(horizontal ? d.X : d.Y);
                double w = Font.Regular.Measure(text, LabelSize);
                if (horizontal)
                {
                    double x = positive ? b + 4 : b - 4;
                    if ((positive && x + w <= area.Right + Pad - 4) || (!positive && x - w >= area.Left))
                    {
                        scene.Add(new TextShape(x, centre + 4, text, LabelSize, plot.Theme.Ink, positive ? TextAnchor.Start : TextAnchor.End));
                    }
                }
                else if (w <= band)
                {
                    // above the error bar, when the value has an error margin
                    double end = positive ? Math.Min(b, d.High is double high ? area.Y(high) : b) : Math.Max(b, d.Low is double low ? area.Y(low) : b);
                    double y = positive ? end - 4 : end + LabelSize + 2;
                    scene.Add(new TextShape(centre, y, text, LabelSize, plot.Theme.Ink, TextAnchor.Middle));
                }
            }
        }
    }

    private static void Rules(Scene scene, Plot plot, PlotLayer layer, PlotArea area)
    {
        var color = layer.Color ?? plot.Theme.Secondary;
        foreach (var (vertical, position, value, label) in layer.Rules)
        {
            string text = label is null ? Plot.Show(value) : $"{label} {Plot.Show(value)}";
            if (vertical)
            {
                double x = area.X(position);
                scene.Add(new LineShape(x, area.Top, x, area.Bottom, color, 1.5, Dashed) { Tip = text });
                scene.Add(new TextShape(x + 4, area.Top + 10, text, LabelSize, plot.Theme.Secondary));
            }
            else
            {
                double y = area.Y(position);
                scene.Add(new LineShape(area.Left, y, area.Right, y, color, 1.5, Dashed) { Tip = text });
                scene.Add(new TextShape(area.Right, y - 5, text, LabelSize, plot.Theme.Secondary, TextAnchor.End));
            }
        }
    }

    private static void Heat(Scene scene, Plot plot, List<Datum> data, PlotArea area)
    {
        double w = area.BandWidth, h = area.BandHeight;
        var (min, max) = plot.ColorRange ?? (0, 1);
        foreach (var d in data)
        {
            double t = d.Fill is double f && max > min ? (f - min) / (max - min) : 0.5;
            var fill = plot.Theme.Ramp(t);
            double x = area.X(d.Xd) - (w / 2) + (Gap / 2);
            double y = area.Y(d.Yd) - (h / 2) + (Gap / 2);
            scene.Add(new RectShape(x, y, Math.Max(1, w - Gap), Math.Max(1, h - Gap), fill, Radius: 2) { Tip = d.Tip });
            string text = d.Fill is not null && d.FillValue is { } value ? Plot.Show(value) : "";
            if (text.Length > 0 && Font.Regular.Measure(text, LabelSize) + 8 <= w - Gap && h - Gap >= LabelSize + 6)
            {
                scene.Add(new TextShape(x + ((w - Gap) / 2), y + ((h - Gap) / 2) + 4, text, LabelSize, Theme.LabelOn(fill), TextAnchor.Middle));
            }
        }
    }

    private static void Hexes(Scene scene, Plot plot, List<Datum> data, PlotArea area)
    {
        const double r = 10;
        double w = Math.Sqrt(3) * r;
        var bins = new Dictionary<(int Q, int R), List<Datum>>();
        foreach (var d in data)
        {
            double px = area.X(d.Xd) - area.Left, py = area.Y(d.Yd) - area.Top;
            double q = ((Math.Sqrt(3) / 3 * px) - (py / 3.0)) / r;
            double rr = 2.0 / 3 * py / r;
            var key = AxialRound(q, rr);
            if (!bins.TryGetValue(key, out var list))
            {
                bins[key] = list = [];
            }

            list.Add(d);
        }

        if (bins.Count == 0)
        {
            return;
        }

        int most = bins.Values.Max(b => b.Count);
        foreach (var ((q, rr), items) in bins.OrderBy(b => b.Key.R).ThenBy(b => b.Key.Q))
        {
            double cx = area.Left + (w * (q + (rr / 2.0)));
            double cy = area.Top + (1.5 * r * rr);
            var corners = Enumerable.Range(0, 6).Select(i =>
            {
                double angle = Math.PI / 180 * ((60 * i) - 30);
                return new Point(cx + ((r - 1) * Math.Cos(angle)), cy + ((r - 1) * Math.Sin(angle)));
            }).ToList();
            var fill = plot.Theme.Ramp(most == 1 ? 0.6 : 0.15 + (0.85 * (items.Count - 1) / (most - 1)));
            scene.Add(new PolygonShape(corners, fill) { Tip = items.Count == 1 ? items[0].Tip : $"{items.Count} rows" });
        }
    }

    private static (int Q, int R) AxialRound(double q, double r)
    {
        double s = -q - r;
        double rq = Math.Round(q), rr = Math.Round(r), rs = Math.Round(s);
        double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds)
        {
            rq = -rr - rs;
        }
        else if (dr > ds)
        {
            rr = -rq - rs;
        }

        return ((int)rq, (int)rr);
    }

    private static void Pie(Scene scene, Plot plot, List<Datum> data, double left, double top, double right, double bottom)
    {
        var theme = plot.Theme;
        var slices = data.Where(d => d.Yd > 0).ToList();
        double total = slices.Sum(d => d.Yd);
        if (total <= 0)
        {
            return;
        }

        double legendWidth = Math.Min(220, (right - left) * 0.4);
        double radius = Math.Max(10, Math.Min(right - left - legendWidth - 24, bottom - top) / 2);
        double cx = left + radius, cy = top + ((bottom - top) / 2);
        double angle = -Math.PI / 2;
        double ly = top + 12;
        for (int i = 0; i < slices.Count; i++)
        {
            var d = slices[i];
            var color = theme.SeriesColor(Math.Min(i, theme.Series.Count));
            double sweep = d.Yd / total * Math.PI * 2;
            var points = new List<Point> { new(cx, cy) };
            int steps = Math.Max(2, (int)Math.Ceiling(sweep / (Math.PI / 90)));
            for (int s = 0; s <= steps; s++)
            {
                double a = angle + (sweep * s / steps);
                points.Add(new Point(cx + (radius * Math.Cos(a)), cy + (radius * Math.Sin(a))));
            }

            double share = d.Yd / total * 100;
            string name = Plot.Show(d.X);
            scene.Add(new PolygonShape(points, color, 1, theme.Surface, 2) { Tip = FormattableString.Invariant($"{d.Tip}\nshare: {share:0.#}%") });
            angle += sweep;

            if (ly < bottom)
            {
                double lx = cx + radius + 24;
                scene.Add(new RectShape(lx, ly - 9, 10, 10, color, Radius: 2));
                string text = Truncate(FormattableString.Invariant($"{name}  {share:0.#}%"), LegendSize, right - lx - 18);
                scene.Add(new TextShape(lx + 18, ly, text, LegendSize, theme.Secondary));
                ly += 18;
            }
        }
    }

    /// <summary>Shortens text with an ellipsis to fit <paramref name="maxWidth"/> pixels.</summary>
    public static string Truncate(string text, double size, double maxWidth, bool bold = false)
    {
        var font = Font.For(bold);
        if (font.Measure(text, size) <= maxWidth)
        {
            return text;
        }

        for (int length = text.Length - 1; length > 0; length--)
        {
            string candidate = text[..length].TrimEnd() + "…";
            if (font.Measure(candidate, size) <= maxWidth)
            {
                return candidate;
            }
        }

        return "…";
    }
}
