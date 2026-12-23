---
title: Charts
parent: Reference
nav_order: 5
---

# Charts

A chart is a value. You build it from a table and layers, keep it in a variable, change it with ordinary functions, and draw it when you `show` or `save` it.

```sinew
sales   = read csv "data/sales.csv" as { amount: dec(2), date: date }
regions = read csv "data/regions.csv"
monthly =
  sales
  | where status == "paid"
  | join regions on region_id
  | group by month(date), region
  | summarize total = sum(amount), orders = count()
  | sort month

chart(monthly, x: month, y: total)
  + line(color: region)
  + points()
  | title "Paid revenue by region"
  | save "out/revenue.svg"
```

![A line chart of paid revenue by region](../images/revenue.svg)

## chart

`chart(table, x: …, y: …)` starts a chart. The encodings name columns of the table, or any expression of them (`y: total / 1000`). `table | chart(x: …, y: …)` does the same. A misspelt column fails at once, with a suggestion.

| Encoding | Means |
| --- | --- |
| `x`, `y` | position |
| `color` | a series per value of a column, or one colour: `color: "gray"`, `color: "#1b64be"` |
| `size` | the size of points, from a number column |
| `label` | the text of `text()` labels |
| `fill` | the colour of `heat()` cells, from a number column |
| `ymin`, `ymax` | the ends of `errorbar()` lines |

Encodings given to `chart()` apply to every layer; a layer can set its own. A layer without `color` takes the series colour of the layer that has one, so `line(color: region) + points()` draws each region's points in its line's colour.

A chart with no layers draws a line for a date and a number, bars when an axis is a category, and points otherwise.

## Layers

`+` adds a layer to a chart: `chart(…) + line() + points()`. The marks are `line`, `points`, `area`, `bars`, `rule`, `text`, `errorbar` and `heat`; see [Marks](marks.md). A layer is a value too, so you can keep one in a variable: `trend = line(color: region)`.

Plugins can add marks of their own, used the same way: `chart(t, x: region, y: sales) + charts.box()`. Sinew draws them with the chart's scales, colours, themes and small multiples, so they save as SVG, PNG and HTML and show in the terminal like any other layer. A plugin's marks may read channels of their own, such as `open:` for candles, which `chart(…)` then accepts too. The [charts plugin](../plugins/charts/index.md) has ten such marks.

## Changing a chart

These are ordinary functions that take a chart and return a new one, so they follow `|`:

| Function | Does |
| --- | --- |
| `title "…"` | sets the title; `title("…", "subtitle")` adds a subtitle |
| `size 800 by 400` | sets the size in pixels (default 640 by 400) |
| `theme "dark"` | `light` (the default) or `dark` |
| `labels(x: "Month", y: "Revenue")` | replaces the axis titles, which default to the column names |
| `scale(y: log)` | a logarithmic `x` or `y` axis; `linear` is the default |
| `facet by region, columns: 2` | one small chart per value of a column, sharing their axes |

Because a chart is a value, a house style is a function:

```sinew
fn house(c) = c | theme "dark" | size 800 by 400
show chart(monthly, x: month, y: total) + line(color: region) | house | title "House style"
```

![Small multiples, one per region](../images/facet.svg)

## Scales and axes

Numbers get a linear axis with round ticks: in full under 10,000 (`1,500`) and compact above (`10K`, `2.5M`). Dates, datetimes and periods such as `2026-11` get a time axis with ticks on days, months or years. Text and true/false values get one band per value, in the order they first appear; dates and numbers on a band axis are sorted.

Bars and areas start from zero. Bars grow from a category axis: up from a date or category on `x`, or to the right from a category on `y` (`chart(t, x: total, y: region) + bars()`).

Rows with a missing value in a position encoding are not drawn, and the chart says how many were left out.

## Saving

`save "file"` writes a chart in the format its extension names. Relative paths start from the folder `sinew` runs in, and missing folders are created.

| Extension | Writes |
| --- | --- |
| `.svg` | an SVG image: the reference output, crisp at any size, with hover values |
| `.png` | a PNG image at twice the chart's size, drawn by Sinew itself (no other software needed) |
| `.html` | one self-contained page: the chart with hover values, and its data as a table |
| `.csv`, `.md` | tables only: the data as CSV or as a Markdown table |
| `.xlsx` | tables only: an Excel workbook with one sheet. Numbers stay numbers (a unit and fixed places become the cell format), dates stay dates, and a column with [error margins](language.md#error-margins) becomes two, `x` and `x ±` |

A table saves as `.svg`, `.png` or `.html` when [`show`](show.md) would draw it as a chart, for example a category and a number:

```sinew
monthly | group by region | summarize total = sum(total) | save "out/by-region.svg"
monthly | save "out/monthly.csv"
monthly | save "out/monthly.xlsx"
```

`save` prints a note such as `note: saved out/revenue.svg (640 × 400)`.

Plugins can add more formats, such as `.pdf` and `.docx` from the [documents plugin](../plugins/documents/index.md). Their options follow `with`: `report | save "out/q4.pdf" with { paper: "a4" }`. Sinew's own formats take no options.

## Colours

Series take eight colours in a fixed order (blue, orange, aqua, yellow, magenta, green, violet, red), chosen so neighbouring colours stay apart for colour-blind readers. A ninth series and any after it are drawn in grey as "other": use `facet by` or filter the data when there are more. Number colours (`fill`, or `color` from a number column) use one blue ramp from light to dark. The dark theme uses the same hues stepped for a dark background.

Labels, axes and legends always use the text colours, never a series colour, and a legend appears when a chart has two or more series.
