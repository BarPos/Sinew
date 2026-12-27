using System.Text.Json.Nodes;

namespace BarPos.Sinew.Sdk;

/// <summary>The JSON forms of charts, chart changes and mark layers, as sinew and plugins exchange them.</summary>
public static class ChartJson
{
    /// <summary>A <see cref="SinewChart"/> as JSON (the value of <c>$chart</c>).</summary>
    public static JsonObject ToJson(SinewChart chart) => new()
    {
        ["table"] = PluginProtocol.ToJson(chart.Table),
        ["channels"] = PluginProtocol.ToJson(chart.Channels),
        ["titles"] = new JsonObject(chart.Titles.Select(t => KeyValuePair.Create(t.Key, (JsonNode?)JsonValue.Create(t.Value)))),
        ["layers"] = new JsonArray([.. chart.Layers.Select(l => (JsonNode)new JsonObject
        {
            ["mark"] = l.Mark,
            ["rows"] = PluginProtocol.ToJson(l.Rows),
            ["options"] = PluginProtocol.ToJson(l.Options),
        })]),
        ["picture"] = PluginProtocol.ToJson(chart.Picture),
        ["title"] = chart.Title,
        ["subtitle"] = chart.Subtitle,
        ["width"] = chart.Width,
        ["height"] = chart.Height,
        ["theme"] = chart.Theme,
        ["style"] = chart.Style is null ? null : Style(chart.Style),
        ["x_scale"] = chart.XScale,
        ["y_scale"] = chart.YScale,
        ["highlight"] = chart.Highlight is null ? null : new JsonArray([.. chart.Highlight.Select(i => (JsonNode)JsonValue.Create(i))]),
        ["frames"] = chart.Frames,
    };

    /// <summary>Reads the value of <c>$chart</c>.</summary>
    public static SinewChart FromJson(JsonObject json)
    {
        static SinewTable Table(JsonNode? node) => PluginProtocol.FromJson(node) as SinewTable ?? new SinewTable([], []);
        var layers = (json["layers"] as JsonArray ?? []).Select(l => new ChartLayer(
            (string?)l!["mark"] ?? "",
            Table(l["rows"]),
            PluginProtocol.FromJson(l["options"]) as IReadOnlyDictionary<string, object?> ?? new Dictionary<string, object?>())).ToList();
        var titles = (json["titles"] as JsonObject ?? []).ToDictionary(t => t.Key, t => (string?)t.Value ?? t.Key, StringComparer.Ordinal);
        return new SinewChart(
            Table(json["table"]),
            Table(json["channels"]),
            titles,
            layers,
            PluginProtocol.FromJson(json["picture"]) as SinewPicture ?? new SinewPicture(SinewPicture.Svg, [], 0, 0))
        {
            Title = (string?)json["title"],
            Subtitle = (string?)json["subtitle"],
            Width = (int?)json["width"] ?? 640,
            Height = (int?)json["height"] ?? 400,
            Theme = (string?)json["theme"] ?? "light",
            Style = json["style"] is JsonObject style ? ReadStyle(style) : null,
            XScale = (string?)json["x_scale"] ?? "linear",
            YScale = (string?)json["y_scale"] ?? "linear",
            Highlight = json["highlight"] is JsonArray highlight ? [.. highlight.Select(i => (int)i!)] : null,
            Frames = (string?)json["frames"],
        };
    }

    /// <summary>Mark layers as JSON, as the <c>mark</c> request answers.</summary>
    public static JsonArray Layers(IEnumerable<MarkLayer> layers) => new([.. layers.Select(layer => (JsonNode)new JsonObject
    {
        ["mark"] = layer.Mark,
        ["data"] = PluginProtocol.ToJson(layer.Data),
        ["encodings"] = new JsonObject(layer.Encodings.Select(e => KeyValuePair.Create(e.Key, (JsonNode?)JsonValue.Create(e.Value)))),
        ["constants"] = layer.Constants is null ? null : PluginProtocol.ToJson(layer.Constants),
        ["panel"] = layer.Panel,
        ["square"] = layer.Square ? true : null,
    })]);

    /// <summary>A <see cref="ChartChange"/> as JSON, as the <c>chart</c> request answers.</summary>
    public static JsonObject Change(ChartChange change) => new()
    {
        ["layers"] = change.Layers is null ? null : Layers(change.Layers),
        ["title"] = change.Title,
        ["subtitle"] = change.Subtitle,
        ["style"] = change.Style is null ? null : Style(change.Style),
        ["highlight"] = change.Highlight is null ? null : new JsonArray([.. change.Highlight.Select(r => (JsonNode)JsonValue.Create(r))]),
        ["frames"] = change.Frames,
        ["frame_seconds"] = change.FrameSeconds,
    };

    /// <summary>A style as JSON; fields left null are left out.</summary>
    public static JsonObject Style(ChartStyle style)
    {
        var json = new JsonObject();
        void Text(string key, string? value)
        {
            if (value is not null)
            {
                json[key] = value;
            }
        }

        void List(string key, IReadOnlyList<string>? value)
        {
            if (value is not null)
            {
                json[key] = new JsonArray([.. value.Select(v => (JsonNode)JsonValue.Create(v))]);
            }
        }

        List("palette", style.Palette);
        List("ramp", style.Ramp);
        Text("background", style.Background);
        Text("ink", style.Ink);
        Text("muted", style.Muted);
        Text("grid", style.Grid);
        if (style.GridLines is bool lines)
        {
            json["grid_lines"] = lines;
        }

        Text("font", style.Font);
        Text("legend", style.Legend);
        Text("x_format", style.XFormat);
        Text("y_format", style.YFormat);
        Text("x_prefix", style.XPrefix);
        Text("x_suffix", style.XSuffix);
        Text("y_prefix", style.YPrefix);
        Text("y_suffix", style.YSuffix);
        if (style.XPlaces is int xPlaces)
        {
            json["x_places"] = xPlaces;
        }

        if (style.YPlaces is int yPlaces)
        {
            json["y_places"] = yPlaces;
        }

        return json;
    }

    /// <summary>Reads a style.</summary>
    public static ChartStyle ReadStyle(JsonObject json)
    {
        static IReadOnlyList<string>? List(JsonNode? node) => node is JsonArray array ? [.. array.Select(v => (string?)v ?? "")] : null;
        return new ChartStyle
        {
            Palette = List(json["palette"]),
            Ramp = List(json["ramp"]),
            Background = (string?)json["background"],
            Ink = (string?)json["ink"],
            Muted = (string?)json["muted"],
            Grid = (string?)json["grid"],
            GridLines = (bool?)json["grid_lines"],
            Font = (string?)json["font"],
            Legend = (string?)json["legend"],
            XFormat = (string?)json["x_format"],
            YFormat = (string?)json["y_format"],
            XPrefix = (string?)json["x_prefix"],
            XSuffix = (string?)json["x_suffix"],
            YPrefix = (string?)json["y_prefix"],
            YSuffix = (string?)json["y_suffix"],
            XPlaces = (int?)json["x_places"],
            YPlaces = (int?)json["y_places"],
        };
    }
}
