---
title: Packages and plugins
parent: Reference
nav_order: 16
---

# Packages and plugins
{: .no_toc }

A package is code someone else wrote that your project uses. A Sinew package is a folder of `.snw` files; a plugin is a small program written in C# that adds functions, readers and output formats. Both are listed in the registry, [github.com/BarPos/SinewPackages](https://github.com/BarPos/SinewPackages), and installed into `.sinew/packages`.

1. TOC
{:toc}

## Using a package

```sh
sinew add charts-extra          # the newest version, written as ^2.1.3 in sinew.toml
sinew add charts-extra@^2.1     # a version range of your choice
sinew add common --path ../common   # a project next to this one
sinew add someone/their-package # a package published on GitHub, outside the registry
```

`sinew add` finds the newest version that fits the range, downloads its archive, checks its SHA-256 against the registry, unpacks it into `.sinew/packages/charts-extra/2.1.3/`, type-checks its code, and writes the exact version and hash to `sinew.lock`. If anything fails, `sinew.toml` is left as it was.

In code, `use` brings a package in. Its names are written after the package name, which keeps names from different packages apart:

<!-- no-run -->
```sinew
use charts_extra                        # a package called charts-extra is used as charts_extra
monthly | charts_extra.waterfall(total)
c = charts_extra.house_theme(chart(monthly, x: month, y: total))

use charts_extra as cx                  # a shorter name
monthly | cx.waterfall(total)

use charts_extra (waterfall, house_theme as theme)   # chosen names, without the package name
monthly | waterfall(total)
```

Everything a package defines at top level is public, except names that start with `_`. That includes named schemas (`type Sale = { … }`), which a program reads with `as pkg.Sale`. Units a package declares can be used by the program too. `sinew check` loads the packages a program uses, so a misspelt package function or a wrong unit is found before any data is read.

## Packages from GitHub

Anyone can publish a package from their own GitHub repository, without adding it to the registry. Give `sinew add` the repository as `owner/repo`:

```sh
sinew add someone/their-package
sinew add someone/their-package@^0.2
```

Every release of the repository whose tag is a version (`v0.2.0` or `0.2.0`) and which has the `.zip` from `sinew pack` attached is a version of the package. The package's name is the one in its `sinew.toml`, so `use` works as for any package. In `sinew.toml` the dependency names its repository:

```toml
[dependencies]
their-package = { github = "someone/their-package", version = "^0.2.0" }
```

`sinew.lock` records the source (`source = "github:someone/their-package"`), the download address and the archive's SHA-256, which GitHub publishes for every release asset. From then on `sinew install` refuses an archive that does not match, as for registry packages. Plugins from GitHub are confirmed on every new version, as plugins from the registry are.

The registry has been looked at by someone; a GitHub package has not, so read its code before you add it. GitHub allows 60 requests an hour without a token: set `GITHUB_TOKEN` (or `GH_TOKEN`) when you hit that limit, for example in CI. To start a package of your own, use the template at [github.com/BarPos/SinewCustomPackage](https://github.com/BarPos/SinewCustomPackage).

## Versions and ranges

Package versions are semantic versions, `major.minor.patch`. Ranges follow Cargo's rules:

| Range | Allows |
| --- | --- |
| `^2.1` or `2.1` | 2.1.0 up to, not including, 3.0.0 |
| `^0.4.2` | 0.4.2 up to 0.5.0: before 1.0, the minor version is the breaking one |
| `~2.1` | 2.1.x only |
| `=2.1.3` | exactly 2.1.3 |
| `>=1.2, <1.5` | anything in between |
| `*` | any version |

A pre-release such as `3.0.0-beta.1` is only picked when the range names a pre-release of the same version.

## The lockfile

`sinew.lock` pins the exact version, download address and SHA-256 of every package, including the packages your packages use. Commit it, for applications and libraries alike: then every computer, and CI, runs with the same code.

| Command | What it does |
| --- | --- |
| `sinew install` | makes `.sinew/packages` match `sinew.lock`; anything new in `[dependencies]` is added to the lock |
| `sinew install --locked` | the same, but fails if `sinew.lock` is missing or out of date (use it in CI) |
| `sinew upgrade` | moves every package to the newest version its range allows |
| `sinew upgrade charts-extra` | moves only that package |
| `sinew remove charts-extra` | removes it from `sinew.toml` and the lock |

On a fresh clone, run `sinew install` once; after that `sinew run` works exactly as on the computer that wrote the lock. A package in `sinew.lock` that is not installed stops a program at its `use` line with a hint to run `sinew install`.

When two packages need different ranges of the same package, Sinew picks one version that fits both, or stops and says who needs what.

## Seeing what you have

`sinew packages` lists the dependencies of the project: where each comes from (the registry, GitHub or a folder), its range, the version `sinew.lock` pins, the newest version the range allows and the newest version published. A package marked `upgrade` moves with `sinew upgrade`. `--offline` reads only `sinew.toml` and `sinew.lock`, and `--json` prints the same for editors such as Sinew Studio.

`sinew search [text]` lists the packages in the registry whose name or description contains the text, with their latest version; with no text it lists them all. Packages from GitHub are not in the registry: add them by `owner/repo`.

A registry on GitHub is listed through the GitHub API, which allows 60 requests an hour without a token; set `GITHUB_TOKEN` (or `GH_TOKEN`) for more.

## Plugins

A plugin runs its own program on your computer, so it is never installed silently. The first time a plugin version is installed, `sinew` shows what it is and asks for confirmation; it asks again for every new version, including after `sinew upgrade`. `--yes` confirms without asking, for CI:

```sh
sinew add pdf-export --yes
sinew install --locked --yes
```

Confirmed versions are recorded in `sinew.lock` (`approved = true`), so a teammate who clones the project is not asked again about a version the team already accepted. A plugin built for a newer `sinew` than yours is refused with a message to run `sinew update`.

In code a plugin is used like any package. Its readers and output formats join Sinew's own:

<!-- no-run -->
```sinew
use pdf_export
invoices = read pdf "invoices/2026-11.pdf"
invoices | save "out/invoices.pdf"
print(pdf_export.page_count("invoices/2026-11.pdf"))
```

## Writing a package

```sh
sinew new package money-tools
```

```toml
[package]
name        = "money-tools"
version     = "0.1.0"
description = "VAT and currency helpers"
licence     = "MIT"

[dependencies]
```

The package's code is `src/lib.snw`, or the file named by `entry` in `[package]`. Inside the package's own folder, its tests and examples can `use` it by name, so `sinew test` checks it directly. Use it from a project next to it while you work on it:

```sh
cd ../reports && sinew add money-tools --path ../money-tools
```

## Writing a plugin

```sh
sinew new plugin pdf-export
```

This creates a C# console program that references the `BarPos.Sinew.Sdk` NuGet package. `sinew` starts the program when a script uses it and talks to it over standard input and output, so plugins work with the single-file `sinew` and do not need .NET installed on the computer that runs them.

```csharp
using BarPos.Sinew.Sdk;

namespace PdfExport;

public sealed class Plugin : ISinewPlugin
{
    public string Name => "pdf_export";

    public void Register(IPluginRegistry registry)
    {
        registry.AddFunction(new PluginFunction("page_count", ["file"], args => (decimal)CountPages((string)args[0]!)));
        registry.AddReader(new PdfReader());       // read pdf "file.pdf"
        registry.AddRenderer(new PdfRenderer());   // save "out/report.pdf"
    }
}
```

A reader gets the source and the options written after `with`: `read pdf "invoices.pdf" with { pages: 2 }` calls it with the full path and `{ pages: 2 }`. Relative paths are made full when the file is next to the script; otherwise they start from the folder `sinew` runs in, which is also the plugin's working folder.

`Program.cs` only calls `PluginHost.Run(new PdfExport.Plugin(), args)`. Values arrive as .NET values: `decimal` for numbers, `string`, `bool`, `DateOnly`, `DateTime`, lists, dictionaries for records, `SinewTable` for tables and `SinewSecret` for secrets; `null` is a missing value. Throw `SinewPluginException` for an error the person running the script should read. Write messages with `Console.Error`: standard output belongs to `sinew`.

### Databases

A plugin can also add a database for `read sql`. It names the connection schemes it handles, and gets every query whose connection starts with one of them, with the connection's secrets already filled in:

```csharp
public sealed class Plugin : ISinewPlugin
{
    public string Name => "warehouse";

    public void Register(IPluginRegistry registry) => registry.AddDatabase(new WarehouseDatabase());
}

public sealed class WarehouseDatabase : IDatabase
{
    public string Name => "Warehouse";
    public IReadOnlyList<string> Schemes => ["warehouse"];   // read sql "warehouse://…" "select …"

    public SinewTable Query(string connection, string query, IReadOnlyDictionary<string, object?> parameters)
    {
        // connect, run the query with the parameters from with { … }, return the rows
    }
}
```

A plugin that adds a database needs plugin contract 2, so write `sdk = 2` in its `[plugin]` table; `sinew pack` copies it into the registry entry, and an older `sinew` asks for `sinew update` instead of failing later. Never write the connection anywhere: it holds the password.

### Pictures, documents and values of a plugin's own

Plugin contract 3 lets a plugin draw, typeset and keep values of its own. A plugin built with SDK 3 is sent richer values than older ones:

| Sinew value | Arrives as |
| --- | --- |
| a number with a unit, such as `12.50 zl` | `SinewQuantity` (value and unit name); table columns carry `Unit` and `Places` |
| a report | `SinewDocument`: sections, paragraphs, tables (`DocTable`, every cell formatted the Sinew way), charts as SVG figures, code and Markdown |
| a chart | `SinewPicture`, the chart drawn as SVG |
| a picture | `SinewPicture` |
| another plugin's value | `SinewObject`, with `Document` holding that plugin's own `sdm` presentation of it |

Plugins built before contract 3 still get these as text, as before.

A function can return a `SinewPicture` (SVG or PNG bytes): `show` prints it in terminals that show images, `save` writes it as `.svg`, `.png` or `.html`, and reports embed it. It can also return a `SinewObject`, a value of the plugin's own kind with plain data inside. Sinew keeps the data as it is and gives it back when the value is passed to the plugin's functions again, so the plugin keeps no state. To show or save one, Sinew asks the plugin's presenter for that kind:

```csharp
registry.AddFunction(new PluginFunction("box", ["text"], args => new SinewObject("boxed", new Dictionary<string, object?> { ["text"] = args[0] })));
registry.AddPresenter(new BoxPresenter());

public sealed class BoxPresenter : IPresenter
{
    public string Kind => "boxed";
    public IReadOnlyList<string> Formats => ["terminal", "html", "markdown", "sdm"];

    public object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options)
    {
        string text = (string)((IReadOnlyDictionary<string, object?>)value.Data!)["text"]!;
        return format switch
        {
            "terminal" => $"[{text}]",
            "html" => $"<b>{text}</b>",
            "markdown" => $"**{text}**",
            _ => new DocParagraph([new DocStrong([new DocText(text)])]),   // sdm: for other plugins, such as document writers
        };
    }
}
```

| Format | Used by | Return |
| --- | --- | --- |
| `terminal` | `show` | text |
| `html` | `save "x.html"`, HTML reports | text (a fragment, or a whole page starting with `<!DOCTYPE`) |
| `markdown` | `save "x.md"`, Markdown reports | text |
| `svg`, `png` | `save "x.svg"`, `save "x.png"` | a `SinewPicture` |
| `sdm` | other plugins that write documents | a `DocBlock`, a list of blocks or a `SinewDocument` |

When a value's `sdm` presentation is a table (`DocTable`), Sinew also writes it as `.xlsx` and `.csv` itself, so the plugin does not need to: the workbook keeps the title, spanners (as merged cells), bold, fills, text colours, group and total rows, number formats with units and places, notes and source, and its cells keep their values. A number cell whose text starts with an icon and a space, such as `▲ 12%`, or is made only of icons, such as `★★★☆☆`, keeps the icon as part of its number format, so the cell is still a number. A plugin that presents `xlsx` or `csv` itself is asked instead.

A plugin's value keeps its own picture of `.html`, `.md`, `.svg`, `.png`, `.csv` and `.xlsx`, even when another plugin in use writes every file of that format (as a document writer does for `.html`).

At the terminal, `present` gets `{ width, color }`: the columns available and whether the terminal shows colours.

Renderers receive the record written after `with`: `report | save "out/q4.pdf" with { paper: "A4" }` calls the `pdf` renderer with `{ paper: "A4" }`. Sinew's own formats take no options. A plugin that adds a presenter needs contract 3: write `sdk = 3` in its `[plugin]` table.

### Chart marks

A plugin can add chart marks, such as box plots or treemaps, and Sinew draws them. The plugin does the statistics or the layout; Sinew keeps the scales, axes, colours, themes, small multiples and every output format. When the chart is drawn, the mark gets one row per row of the chart's table, with one column per channel it reads (named after the channel) and a `facet` column when the chart has small multiples, plus its other named arguments as options. It returns ordinary layers, each with a table of its own:

```csharp
registry.AddMark(new Spread());

public sealed class Spread : IMark
{
    public string Name => "spread";
    public IReadOnlyList<string> Channels => ["x", "y", "color?"];   // ? marks an optional channel

    public IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options)
    {
        var boxes = new SinewTable(
            [new SinewColumn("x", "text"), new SinewColumn("low", "number"), new SinewColumn("high", "number")],
            [.. rows.Rows.GroupBy(r => (string)r[0]!).Select(g => (IReadOnlyList<object?>)
                [g.Key, g.Min(r => Convert.ToDecimal(r[1])), g.Max(r => Convert.ToDecimal(r[1]))])]);
        return [new MarkLayer("rect", boxes, new Dictionary<string, string> { ["x"] = "x", ["y"] = "low", ["y2"] = "high" },
            new Dictionary<string, object?> { ["width"] = 0.5m })];
    }
}
```

`chart(t, x: region, y: sales) + myplugin.spread()` then draws one rectangle per region, from the lowest to the highest sale. A mark can return any of Sinew's marks (`line`, `points`, `area`, `bars`, `rule`, `text`, `errorbar`, `heat`) and two that only plugins use:

| Mark | Draws |
| --- | --- |
| `rect` | floating rectangles: on a category axis centred on the category and `width` (or `height`) of the band wide, a share from 0 to 1; on a value axis from `x` to `x2` (or `y` to `y2`) |
| `shape` | a filled polygon through the rows of each `group`, in order, as violins and flows need |

Layers can also use `x2`, `y2`, `width`, `height`, `group` (a `line` layer draws one line per group, so one layer can hold many segments), `opacity` (from 0 to 1, for rectangles and shapes such as confidence bands), and `dx` and `dy`, which move a row within its band on a category axis. A layer with `Panel` set is drawn on a plain panel from 0 to 1 on both axes, without axes, as treemaps are; set `Square` too to keep the panel square, as round marks such as sunbursts need. Rows keep to their small multiple through the `facet` column; a layer without one is drawn in every small multiple. Axes and legends keep the names of the columns the person chose; when the chart has layers of its own, they name the axes first. A mark that reads channels Sinew does not know, such as `open`, makes `chart(…)` accept them. Marks need contract 3 (`sdk = 3`).

### Chart functions, charts as data and show names

From contract 4 a plugin can change charts and name pictures for `show … as`. A chart function is used after a pipe, as `chart(t, x: month, y: total) + line() | myplugin.annotate("Launch", @2026-03-01)`. Sinew passes it the chart as a `SinewChart` and its arguments, and the function returns a `ChartChange`:

```csharp
registry.AddChartFunction(new PluginChartFunction("house", [], (chart, args) => new ChartChange
{
    Style = new ChartStyle { Palette = ["#d33682", "#2aa198"], Font = "Georgia, serif", GridLines = false, YFormat = "percent" },
}));
```

| `ChartChange` | Does |
| --- | --- |
| `Layers` | adds layers on top, as a mark returns them (`text` and `rule` layers make annotations) |
| `Title`, `Subtitle` | replace the title and subtitle |
| `Style` | sets any of `Palette`, `Ramp`, `Background`, `Ink`, `Muted`, `Grid`, `GridLines`, `Font` (SVG and HTML only), `Legend` (`top`, `bottom` or `none`), and per axis a format (`number`, `plain`, `percent`, `compact`, `currency`), prefix, suffix and places; fields left null keep what the chart has |
| `Highlight` | row numbers of the chart's table that stand out; the other rows of layers drawn from it turn grey |
| `Frames`, `FrameSeconds` | a column of the chart's table to animate by: one frame per value, on the same axes, each shown for `FrameSeconds` (1 when null). Saved SVG and HTML play the frames in a loop; PNG and the terminal show the last frame |

A `SinewChart` has the chart's `Table` with every column, `Channels` (each of the chart's encodings evaluated for every row, one column per channel, plus `facet`), `Titles` (for `x` and `y`, the axis titles the chart shows, so `labels(…)` wins over the column names), its `Layers` (each with the rows of its channels and a plugin mark's options), the chart drawn as SVG (`Picture`), its title, size, theme and style, `XScale` and `YScale` (`linear` or `log`; null from a sinew released before these fields), the `Highlight`ed rows (counted from 0) and the `Frames` column it is animated by. A plugin built for contract 4 gets charts this way wherever it is passed one, as a function argument or a value to render; earlier plugins get the SVG picture. A chart shown in a report reaches a renderer as a `DocImage` whose `Chart` holds the same `SinewChart`, so the plugin can draw it its own way or keep the picture.

A show name is drawn by one of the plugin's marks or made by one of its functions:

```csharp
registry.AddShow(new ShowName("treemap", "nested rectangles sized by a number")
{
    Mark = "treemap",
    Channels = ["path:category*", "size:number"],
});
registry.AddShow(new ShowName("summary", "a styled summary table") { Function = "summary" });
```

For a mark, Sinew picks the table's columns for the channels in order, left to right, each column once: `category` takes text or yes/no columns, `number` numbers, `date` dates, times and periods, and `any` any column. A trailing `?` leaves the channel out when no column fits, or when taking one would leave too few for the channels after it that need one, and `*` takes every remaining column of the kind as a list. A function gets the table and the name it was shown by, and returns the value to show. Chart functions and show names need contract 4 (`sdk = 4`).

### Building and testing

Build the plugin once per platform it should run on, into `bin/<platform>/`:

```sh
dotnet publish -c Release -r osx-arm64 -o bin/osx-arm64
dotnet publish -c Release -r linux-x64 -o bin/linux-x64
dotnet publish -c Release -r win-x64   -o bin/win-x64
```

The platforms are `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64` and `osx-arm64`, the same six that `sinew` itself is built for. A computer whose platform has no build gets a message listing the ones that exist.

Inside the plugin's own folder, scripts can `use` it by name, and it runs from `bin/<platform>/` for the computer they run on. So `sinew test` tests the build directly: put scripts and their expected `.out` files in `tests/`. The plugins in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources) (database drivers and file readers, documented under [Plugins](../plugins/index.md)) are worked examples, built for all six platforms by its CI.

## Publishing

`sinew pack` checks the package, zips it (`sinew.toml`, `src/`, README and LICENSE files; a plugin's `bin/<platform>/` folders) into `.sinew/build/<name>-<version>.zip`, and prints its registry entry. The archive is reproducible: packing the same files twice gives the same SHA-256.

A plugin is also packed once per platform, as `<name>-<version>-<platform>.zip` with only that platform's `bin/` folder, and its registry entry lists each one under `[versions.platforms.<platform>]`. `sinew add` and `sinew install` download only the build for the computer they run on, and `sinew.lock` records every platform's hash, so the same lock works on all of them. The archive with every platform stays for older versions of sinew, and for a lock or entry without platform archives. Upload all the archives.

```sh
sinew pack --registry ~/dev/SinewPackages
```

With `--registry`, the entry is added to `packages/<name>/package.toml` in a clone of the registry. The archive's address defaults to a release of SinewPackages named `<name>-<version>`; `--url` gives another, with `{name}` and `{version}` filled in; platform archives go next to it with `-<platform>` before `.zip`, or wherever `{platform}` says. Upload the archive to that address, then open a pull request on SinewPackages with the entry. Published versions never change: to fix one, publish a new version.

A registry entry looks like this:

```toml
name        = "money-tools"
description = "VAT and currency helpers"
kind        = "sinew"          # or "plugin"
licence     = "MIT"

[[versions]]
version = "0.1.0"
url     = "https://github.com/BarPos/SinewPackages/releases/download/money-tools-0.1.0/money-tools-0.1.0.zip"
sha256  = "a4b1264fd381775d54df4724617198946e1eae194b0dd8cc77a36323f06e2684"
dependencies = { dates = "^1.0" }
```

A package published from its own GitHub repository needs no entry: pack it with `sinew pack`, create a release tagged with its version, and attach the `.zip` (see [Packages from GitHub](#packages-from-github)). A registry package can only depend on registry packages; a GitHub package can depend on both.

`yanked = true` on a version keeps it out of new installs while lockfiles that already pin it still work. Set `SINEW_REGISTRY` to another registry's address, or to a local folder, to use it instead of SinewPackages.
