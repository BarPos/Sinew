---
title: Charts reference
parent: More chart marks
grand_parent: Plugins
nav_order: 2
---

# Charts reference
{: .no_toc }

1. TOC
{:toc}

## Using a mark

<!-- no-run -->
```sinew
use charts
chart(t, x: team, y: score) + charts.box()
chart(t, x: team) + charts.box(y: score, whisker: 3, outliers: false)
chart(t, x: team, y: score, color: shift) + charts.box() | facet by region
```

Channels (columns) can be given in `chart(…)` or in the mark; options are given in the mark. `color:` splits a mark by a column: boxes and violins sit side by side within each category, and lines and curves get one per group. Facets work for every mark. A channel that is not given, but needed, stops with a message that says where to write it.

## Marks

| Mark | Channels | Options |
| --- | --- | --- |
| `box()` | x (categories), y (numbers), color? | `whisker: 1.5` (0 to 100), `outliers: true`, `width: 0.7` (0.05 to 1) |
| `violin()` | x (categories), y (numbers), color? | `adjust: 1` (0.05 to 20), `width: 0.8` (0.05 to 1), `median: true` |
| `density()` | x (numbers or dates), color? | `adjust: 1` (0.05 to 20), `fill: false` |
| `smooth()` | x (numbers or dates), y (numbers), color? | `method: "linear"` or `"loess"`, `span: 0.75` (0.1 to 1), `band: true` |
| `band()` | x, ymin, ymax, color? | `opacity: 0.25` (0 to 1) |
| `candles()` | x, open, high, low, close | `up: "green"`, `down: "red"`, `width: 0.7` (0.05 to 1) |
| `ohlc()` | x, open, high, low, close | `up: "green"`, `down: "red"`, `width: 0.7` (0.05 to 1) |
| `waterfall()` | x (categories, in order), y (changes) | `total: true` (or the total bar's label, or `false`), `start: 0`, `up:`, `down:` |
| `lollipop()` | x, y, color? | none |
| `dumbbell()` | x, x2 (numbers), y (categories) | `from: "gray"`, `to: "blue"` |

`width` is the share of each category's band that a box, violin or candle takes. Colours are names such as `"green"` or codes such as `"#008a17"`. `lollipop` stands up when `x` holds the categories, and lies on its side when `y` does.

## How the statistics are worked out

| Mark | Method |
| --- | --- |
| `box` | quartiles interpolated between neighbouring values (type 7, as R and Excel); whiskers reach the furthest values within `whisker` times the box's height from the box; values beyond are outliers |
| `violin`, `density` | a Gaussian kernel density with Silverman's rule-of-thumb bandwidth, times `adjust` |
| `smooth`, linear | least squares, with a t-based 95% confidence band for the mean |
| `smooth`, loess | a local linear fit with tricube weights over the nearest `span` of the points, with an approximate 95% band |
| `waterfall` | a running total from `start`; each bar spans from the total before to the total after its change |

Missing values are left out of every calculation.

## Where the charts go

Sinew draws what the marks return, so a chart with plugin marks works everywhere a chart does: `show` in the terminal, `save` as `.svg`, `.png` and `.html`, reports, notebooks, themes, `title`, and the [documents](../documents/index.md) plugin.

## Messages

Every message starts with the mark's name, such as `charts.box:`, and points at the mark.

| Message | Means |
| --- | --- |
| `charts.box() has no channel 'colour'` … `did you mean 'color'?` | a misspelt channel |
| `box() has no option 'whiskers'; it takes whisker, outliers, width` | a misspelt option |
| `lollipop() takes no option 'size'` | the mark has no options |
| `width must be a number from 0.05 to 1` | an option is out of range |
| `method must be one of "linear", "loess"` | an option takes only these words |
| `x must be a category (text) column; to group numbers, turn them into text first` | `box`, `violin` and `waterfall` group `x` by text, and `dumbbell` groups `y`; write `derive month = "{month}"` first |
| `x must be a number column, not text` | `density` and `smooth` need numbers or dates on `x`; the same message names `y`, `open` and the other number channels |
| `charts.candles() needs open:, in chart(…) or in the layer` | a channel the mark needs is not given |
| `up must be a colour, such as "green" or "#008a17"` | the colour is unknown |
| `total must be true, false or the total bar's label` | `waterfall`'s `total` takes only these |

## Not built yet

Chart-wide helpers such as annotations and extra themes, and marks such as treemaps, ridgelines and Sankey diagrams, are planned but not in version 0.1.0.
