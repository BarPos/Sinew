---
title: show
parent: Reference
nav_order: 4
---

# show

`show value` prints a picture of a value; `… | show` does the same at the end of a pipeline. In the REPL, every expression is shown this way. `show` picks the picture from the shape of the value:

| Value | Picture |
| --- | --- |
| a number, text, a list or a record | the value as you would write it |
| one numeric column (`monthly.total`), or a table with one | a sparkline with the minimum, median and maximum |
| a date and a number | a line chart |
| a category and a number | horizontal bars, largest first |
| two numbers | a scatter plot |
| a chart | the chart |
| any other table, or a table of one row | a table with column types, at most 20 rows |

```sinew
sales = read csv "data/sales.csv" as { amount: dec(2), date: date }
paid  = sales | where status == "paid"

show paid.amount
show paid | group by customer | summarize total = sum(amount)
show paid | group by month(date) | summarize total = sum(amount)
show paid | select id, customer, amount | head 3
```

```text
amount · 20 values · min 54.5 · median 574.35 · max 780.31
▆▆▄█▁▄▁▅▇▆▇▁▇█▇▇▂▇▄█
paid · bars: total by customer
Ben   ███████████████████████████████████████████████████████▊ 2,613.29
Eve   ███████████████████████████████████████████████ 2,202.90
Dev   ████████████████████████████████████▍ 1,703.53
…
```

## show … as

`as` picks the picture by name:

| Name | Picture | Needs |
| --- | --- | --- |
| `table` | the table | a table |
| `text` | the value as text, a table as its preview | anything |
| `sparkline` | a sparkline | numbers |
| `histogram` | bars counting values in round bins | numbers |
| `line`, `area` | a line or area chart | a date or number, and a number |
| `bars` | bars; largest first when the other column is a category | a number and another column |
| `dots` | a dot per category | a category and a number |
| `points`, `scatter` | a scatter plot | two numbers |
| `pie` | a pie chart (in the terminal, shares as bars) | a category and positive numbers |
| `hexbin` | hexagonal bins of many points | two numbers |

```sinew
show sales.amount as histogram
show sales | group by status | summarize total = sum(amount) as pie
show paid | group by customer | summarize total = sum(amount) as table
```

Plugins in use can add names, such as `show sales as treemap` with the charts plugin. The editor offers them after `as`, and a misspelt name lists them with Sinew's own.

`as chart(…)` pipes the value into `chart` and shows the result:

```sinew
show sales | group by status | summarize total = sum(amount), orders = count() as chart(x: orders, y: total)
```

## Width and colour

In a terminal, charts use its full width; when output is redirected they are 80 characters wide. Colour is used only at a terminal, and never when `NO_COLOR` is set or `TERM` is `dumb`. Programs that embed Sinew set `TerminalWidth` and `TerminalColor` in `SinewOptions`.

## Pictures in the terminal

Terminals that show images get charts as pictures, drawn like the PNG that `save` writes, instead of text. Sinew speaks two image protocols:

| Mode | Terminals |
| --- | --- |
| `kitty` | kitty, WezTerm, Ghostty |
| `sixel` | foot, iTerm2, mlterm, Konsole, xterm started with `-ti vt340`, Windows Terminal 1.22 and later |
| `blocks` | every terminal: braille dots and block characters |

By default Sinew picks the mode from the terminal's environment variables (`TERM`, `TERM_PROGRAM`, `KITTY_WINDOW_ID` …) and uses text for any terminal it does not know, inside `tmux` and `screen`, and whenever the output is redirected. To choose, set `[settings] graphics` in `sinew.toml` or the `SINEW_GRAPHICS` environment variable, which wins: `auto`, `blocks`, `kitty` or `sixel`. Tables, sparklines and the text of reports stay text. Programs that embed Sinew set `TerminalGraphics` in `SinewOptions`.
