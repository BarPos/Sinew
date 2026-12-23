---
title: Charts guide
parent: More chart marks
grand_parent: Plugins
nav_order: 1
---

# Charts guide
{: .no_toc }

This guide picks the right mark for four common questions: how values spread, where a trend is going, how a price moved, and how a total was made. It assumes the plugin is added (`sinew add charts`); the sample files are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/charts/tests). The pictures are saved as SVG; `show` draws the same charts in the terminal.

1. TOC
{:toc}

## How marks fit into a chart

A plugin mark is used like a built-in one: start with `chart(…)`, add marks with `+`, then add a title, facets or a theme as usual. Channels such as `x:` and `y:` can be given in `chart(…)`, where every layer shares them, or in the mark:

<!-- no-run -->
```sinew
use charts

scores = read csv "data/scores.csv"           # team, score, month, shift
chart(scores, x: team, y: score) + charts.box() | save "out/box.svg"
chart(scores, x: team) + charts.box(y: score) | save "out/box-channel.svg"     # the same chart
```

`color:` splits a mark by a column, and `facet by` draws one small chart per value, as for any chart:

<!-- no-run -->
```sinew
use charts
chart(scores, x: team, y: score, color: shift) + charts.box() | save "out/box-dodged.svg"
chart(scores, x: team, y: score) + charts.box() | facet by shift | save "out/box-facets.png"
```

## How values spread

A **box plot** summarises each category with five numbers: the quartiles as a box, the median as a line, whiskers to the furthest values within 1.5 box heights, and the points beyond them as outliers. A **violin** shows the whole shape. Together they show both:

<!-- no-run -->
```sinew
use charts
chart(scores, x: team, y: score) + charts.violin() + charts.box(width: 0.15, outliers: false) | save "out/violin.svg"
```

For one numeric column without categories, a **density** curve shows where values cluster. With `color:`, one curve per group:

<!-- no-run -->
```sinew
use charts
chart(scores, x: score, color: team) + charts.density() | save "out/density.svg"
chart(scores, x: score) + charts.density(fill: true) | save "out/density-fill.svg"
```

`adjust` makes densities and violins smoother (above 1) or more detailed (below 1).

## Where a trend is going

`smooth` fits a trend through the points and shades its 95% confidence band. Linear is the default; `loess` follows bends in the data:

<!-- no-run -->
```sinew
use charts
chart(scores, x: month, y: score) + points() + charts.smooth() | save "out/smooth.svg"
chart(scores, x: month, y: score, color: team) + charts.smooth(method: "loess") | save "out/loess.svg"
```

`span` (from 0.1 to 1, default 0.75) is how much of the data each loess point looks at: smaller follows the data more closely. `band: false` draws the line alone.

When you already have the range, such as a forecast's low and high, draw it with `band`:

<!-- no-run -->
```sinew
use charts
prices = read csv "data/prices.csv"            # day, open, high, low, close
chart(prices, x: day, y: close) + charts.band(ymin: low, ymax: high) + line() | save "out/band.svg"
```

## How a price moved

`candles` and `ohlc` take four channels, `open`, `high`, `low` and `close`. A candle is green when the price closed above where it opened and red when below:

<!-- no-run -->
```sinew
use charts
chart(prices, x: day, open: open, high: high, low: low, close: close) + charts.candles() | title "March" | save "out/candles.svg"
chart(prices, x: day, open: open, high: high, low: low, close: close) + charts.ohlc() | save "out/ohlc.svg"
```

`up:` and `down:` choose other colours, for markets where red means up.

## How a total was made

A **waterfall** shows a start, the changes in order, and the total they add up to:

<!-- no-run -->
```sinew
use charts
bridge = read csv "data/bridge.csv"             # step, change: Sales 120, Returns -15, Costs -60, Other 8
chart(bridge, x: step, y: change) + charts.waterfall() | title "Profit bridge" | save "out/waterfall.svg"
```

`total: "Profit"` names the total bar, `total: false` leaves it out, and `start:` begins from a value other than 0, such as last year's profit.

## Compare values

A **lollipop** is a lighter bar chart: a stem from zero and a dot. When `y` holds the categories and `x` the numbers, it lies on its side:

<!-- no-run -->
```sinew
use charts
chart(bridge, x: step, y: change) + charts.lollipop() | save "out/lollipop.svg"
```

A **dumbbell** shows two values per category, such as before and after, or the lowest and highest:

<!-- no-run -->
```sinew
use charts
ranges = scores | group by team | summarize low = min(score), high = max(score)
chart(ranges, x: low, x2: high, y: team) + charts.dumbbell() | save "out/dumbbell.svg"
```

## In reports and documents

A chart with plugin marks is an ordinary chart: put it in a report with `show`, save it as `.png` for a slide, or give it to the [documents](../documents/index.md) plugin as a numbered figure.
