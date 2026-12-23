---
title: More chart marks
parent: Plugins
nav_order: 13
has_children: true
---

# More chart marks

The `charts` plugin adds ten chart marks to Sinew: box plots, violins, densities, smoothed trends with confidence bands, shaded bands, candlesticks, OHLC bars, waterfalls, lollipops and dumbbells. The plugin works out the statistics; Sinew draws the result with its own scales, colours, themes and small multiples, so these charts look like the built-in ones, show in the terminal, and save as SVG, PNG and HTML.

## Install

In a project:

```sh
sinew add charts
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)). It needs Sinew 2026.12.22 or later, the first release with plugin contract 3.

## Five-minute start

A box plot of scores by team, from a table with `team` and `score` columns:

<!-- no-run -->
```sinew
use charts

scores = read csv "data/scores.csv"
show chart(scores, x: team, y: score) + charts.box() | title "Scores"
```

```text
Scores
score
100 ┤                                                              ●
 90 ┤
    │                                  ⠒⠒⠒⡖⠒⠒⠒
 80 ┤            ●                        ⡇
    │         ⠉⠉⠉⢹⠉⠉⠉⠁            ⢰⠒⠒⠒⠒⠒⠒⠒⠓⠒⠒⠒⠒⠒⠒⠒⡆            ⠠⠤⠤⠤⡤⠤⠤⠤
 70 ┤    ⢀⣀⣀⣀⣀⣀⣀⣀⣸⣀⣀⣀⣀⣀⣀⣀⡀        ⢸⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⡇                ⡇
 60 ┤    ⢸⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⡇        ⠈⠉⠉⠉⠉⠉⠉⠉⡏⠉⠉⠉⠉⠉⠉⠉⠁        ⢰⠒⠒⠒⠒⠒⠒⠒⠓⠒⠒⠒⠒⠒⠒⠒⡆
    │    ⠘⠒⠒⠒⠒⠒⠒⠒⢲⠒⠒⠒⠒⠒⠒⠒⠃             ⠉⠉⠉⠉⠉⠉⠉             ⢸⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⠒⡇
 50 ┤            ⢸                                         ⠘⠒⠒⠒⠒⠒⠒⠒⡖⠒⠒⠒⠒⠒⠒⠒⠃
    │         ⠒⠒⠒⠚⠒⠒⠒⠂                                             ⡇
 40 ┤                                                              ⡇
 30 ┤                                                          ⠐⠒⠒⠒⠓⠒⠒⠒
    └────────────┬────────────────────────┬────────────────────────┬────────────
               North                    South                    East       team
```

Marks add to a chart with `+`, as `line()` and `points()` do, and mix with them: `charts.violin() + charts.box(width: 0.15)` draws a box inside each violin.

## The marks

| Mark | Draws |
| --- | --- |
| `charts.box()` | quartiles, median, whiskers and outliers per category |
| `charts.violin()` | each category's values as a mirrored density |
| `charts.density()` | a smooth curve of how values spread |
| `charts.smooth()` | a fitted trend, linear or loess, with its 95% confidence band |
| `charts.band()` | a shaded range, such as a forecast interval |
| `charts.candles()` | candlesticks from open, high, low and close |
| `charts.ohlc()` | OHLC bars from open, high, low and close |
| `charts.waterfall()` | how a total builds up from changes |
| `charts.lollipop()` | a stem and a dot per value |
| `charts.dumbbell()` | two values per category joined by a line |

## Next

- [Charts guide](guide.md): distributions, trends, finance and bridges, with colours and small multiples.
- [Charts reference](reference.md): every mark's channels and options, the statistics behind them, and the messages.
