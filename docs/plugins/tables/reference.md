---
title: Tables reference
parent: Styled tables
grand_parent: Plugins
nav_order: 2
---

# Tables reference
{: .no_toc }

1. TOC
{:toc}

## How the functions work

Every function takes a table or a styled table as its first argument and returns a styled table, so they chain with `|`. A styled table is a value of the plugin's own kind: it holds the rows unchanged and the styling. Table verbs such as `where` do not take it (`where needs a table … but this is a styled table`); shape the data first and style it last, or take the rows back with `tables.rows`.

Columns are named as text (`"total"`) or a list of texts (`["total", "orders"]`). Arguments after the first can be given by position or by name.

## Functions

### Titles, notes and labels

| Function | What it does |
| --- | --- |
| `styled(t, title?, subtitle?)` | a title and a subtitle above the table |
| `footnote(t, text, column?)` | a note under the table; with a column, its header gets a mark (¹, ², …) that points to the note |
| `source(t, text)` | a source line under the notes |
| `label(t, column, text)` | the header text of a column |
| `spanner(t, text, columns)` | a label over neighbouring columns, with a rule under it |

### Columns

| Function | What it does |
| --- | --- |
| `hide(t, columns)` | leaves columns out of the output; they stay in the data |
| `move(t, columns, after?)` | moves columns after another one, or to the front without `after` |
| `align(t, columns, side)` | `"left"`, `"right"` or `"center"` |
| `width(t, columns, characters)` | a fixed width, from 1 to 200 characters; longer text wraps |
| `wrap(t, columns)` | wraps long text (at 30 characters in the terminal) |

### Numbers

| Function | What it does |
| --- | --- |
| `format(t, columns, style, places?, pattern?)` | how numbers or dates are written: see [Formats](#formats); `places` from 0 to 12 |
| `totals(t, columns?, function?, label?)` | a row at the bottom with the `sum` (default), `mean`, `median`, `min`, `max` or `count` of the number columns, or of the ones given; `label` replaces "Total" |
| `group_rows(t, column, subtotals?)` | a heading row for each value of the column, which leaves the body; `subtotals` adds a row per group with `sum`, `mean`, `median`, `min`, `max` or `count` |

### Colour and emphasis

| Function | What it does |
| --- | --- |
| `stripe(t)` | shades every other row |
| `color(t, columns, scale?)` | colours number cells by value: `"blue"` (default), `"green"`, `"red"`, `"orange"`, `"purple"`, `"gray"`, or `"diverging"` (red below zero, blue above) |
| `highlight(t, column, above?, below?, equals?, background?, color?, bold?, row?)` | styles the cells of `column` that match; with no style given, a yellow background; `row: true` styles the whole row |
| `bold(t, column, above?, below?, equals?, row?)` | bold text where cells match |
| `bar(t, columns, color?)` | a bar in each cell, as long as its share of the column's largest value |
| `spark(t, columns)` | a sparkline from a column holding a list of numbers in each row |

`above` and `below` compare numbers (a unit's number counts: `above: 1000` for a column in `zl`), `equals` matches any value. Given together, a cell must match all of them. Colours are names (`"red"`, `"blue"`, `"yellow"`, `"green"`, `"orange"`, `"purple"`, `"gray"`, …) or codes such as `"#ffcc00"`.

### Pages and data

| Function | What it does |
| --- | --- |
| `paginate(t, rows)` | repeats the header every so many rows; in an interactive HTML page, pages of that many rows |
| `rows(t)` | the plain table back, without styling |

## Formats

| Style | Example | Places by default |
| --- | --- | --- |
| `"number"` | `1,250.5` | as the value has them, or the column's `dec(n)` |
| `"plain"` | `1250.5` | as the value has them |
| `"currency"` | `1,250.50 zl`, `$1,250.50` | 2 |
| `"percent"` | `31%`, from 0.31 | 0 |
| `"compact"` | `1.3K zl`, `4.2M` | 1 |
| `"scientific"` | `1.25e+03` | up to 2 |
| `"date"` | `5 Jan 2026` with `pattern: "d MMM yyyy"` | |

Without `format`, a number column with a unit shows it, and its places come from `dec(n)`. `zl`, `$`, `€`, `£` and `¥` are written before or after the number as is usual for them. `currency` needs a column with a unit; `date` needs a date or datetime column; the other styles need number or float columns.

## Where a styled table shows

| Where | What you get |
| --- | --- |
| `show` | rules above and below the header and the body; colours and bars where the terminal shows colours, and not when `NO_COLOR` is set |
| `save "x.html"` | a page with the table and its own small style sheet, and no script |
| `save "x.html" with { interactive: true }` | the same, with sorting (click a header), search and paging; the script is included only then |
| `save "x.md"` | a plain Markdown table; spanners and colours are left out |
| `save "x.xlsx"` | a workbook with the title, spanners as merged cells, bold, fills, colours, group and total rows, number formats with units, notes and source; cells keep their values |
| `save "x.csv"` | the shown columns' values, one line per row, without titles, group or total rows; a column used by `group_rows` is left out, so keep a copy with `tables.rows` when you need it |
| reports | the table, in HTML and Markdown reports |
| the [documents](../documents/index.md) plugin | a real table in PDF, Word, HTML and Typst, with spanners, cell colours, bold, formats, notes and source |

`show t as table` is for plain tables; a styled table already shows as one.

## Messages

Every message starts with the function's name, such as `tables.hide:`.

| Message | Means |
| --- | --- |
| `there is no column 'totl'; did you mean 'total'?` | the column name is misspelt |
| `'orders' has no unit, so it has no currency to show` | give the column a unit, as in `read csv … as { orders: zl }`, or use `"number"` |
| `'region' is a text column, and "percent" is for numbers` | the format does not fit the column's type |
| `'region' is a text column, and this works only on numbers` | `color`, `bar` and `totals` need number columns |
| `the columns must sit next to each other; move them together first with tables.move` | a spanner over columns that are apart |
| `a column cannot be moved after itself` | `after` names one of the moved columns |
| `'reddish' is not a colour; use a name such as "red" or a code such as "#ffcc00"` | the colour is unknown |
| `scale must be one of "blue", "green", …` | `color`'s scale is unknown |
| `function must be one of "sum", "mean", "median", "min", "max", "count"` | the totals or subtotals function is unknown |
| `this needs a table, but got a …` | the first argument is not a table |
| `a styled table from tables cannot be saved as .svg` | pictures are not a format for tables; save `.html`, `.md`, `.xlsx` or `.csv` |
| <code>where needs a table on the left of &#124;, but this is a styled table</code> | shape the data before styling, or use `tables.rows(t)` |

## Limits

- Styling is about presentation; the data operations planned for the plugin (rollups, crosstabs, fuzzy joins) are not built yet.
- Icons in cells are not built yet.
- `.md` output has no spanners, colours or bars, as Markdown cannot show them.
