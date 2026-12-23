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

Every styling function takes a table or a styled table as its first argument and returns a styled table, so they chain with `|`. The [data functions](#data-functions) take a plain table and return a plain table. A styled table is a value of the plugin's own kind: it holds the rows unchanged and the styling. Table verbs such as `where` do not take it (`where needs a table … but this is a styled table`); shape the data first and style it last, or take the rows back with `tables.rows`.

Columns are named as text (`"total"`) or a list of texts (`["total", "orders"]`). Arguments after the first can be given by position or by name.

## Styling functions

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
| `icons(t, columns, set?, above?, below?, reverse?, only?)` | an icon before each value: see [Icons](#icons) |
| `spark(t, columns)` | a sparkline from a column holding a list of numbers in each row |

`above` and `below` compare numbers (a unit's number counts: `above: 1000` for a column in `zl`), `equals` matches any value. Given together, a cell must match all of them. Colours are names (`"red"`, `"blue"`, `"yellow"`, `"green"`, `"orange"`, `"purple"`, `"gray"`, …) or codes such as `"#ffcc00"`.

### Pages and data

| Function | What it does |
| --- | --- |
| `paginate(t, rows)` | repeats the header every so many rows; in an interactive HTML page, pages of that many rows |
| `rows(t)` | the plain table back, without styling |

## Icons

`icons` works on number columns, and on true or false columns. A value above `above` gets the good icon, a value below `below` the bad one, and the rest the middle one. The value takes the icon's colour, unless the cell has a colour of its own.

| Set | Good, middle, bad | Without `above` and `below` |
| --- | --- | --- |
| `"arrows"` (default) | ▲ ▶ ▼ | above zero, zero, below zero |
| `"lights"` | ● ◐ ○ | the top, middle and bottom third of the column's range |
| `"signs"` | ✓ ! ✗ | the same thirds |
| `"stars"` | ★★★☆☆ | a rating from 0 to 5, rounded to whole stars; takes no `above`, `below` or `reverse` |

With only one of `above` and `below`, both limits are that number. `reverse: true` is for columns where less is better: an arrow still points the way the number went, but the colours swap, and lights and signs swap. `only: true` leaves the value out and shows the icon alone. True counts as good and false as bad.

## Data functions

These shape data rather than style it. They take a plain table and return a plain table, so table verbs and the styling functions both work on the result. A styled table is refused, because its styling would be lost. They run in the plugin, not in the lazy query that Sinew's verbs build, so filter first when the data is large.

### rollup

`rollup(t, by, sum?, mean?, median?, min?, max?, count?, cube?, label?)` groups by the `by` columns, adds a subtotal for each level and a grand total at the end.

| Argument | What it is |
| --- | --- |
| `by` | the columns to group by, from the outermost to the innermost; at most 8 |
| `sum`, `mean`, `median`, `min`, `max` | the columns to work out that way; at least one of these or `count` |
| `count` | `true` adds a `count` column with the number of rows |
| `cube` | `true` adds subtotals for every combination of the `by` columns, not only the levels |
| `label` | the text for "all of them", such as `"All"`, in place of a missing value; the `by` columns become text |

The `level` column says how many of the `by` columns a row adds up over: 0 for an ordinary group, and the number of `by` columns for the grand total. Use it to pick rows, as in `where level == 1`. A column keeps its name; one worked out in several ways becomes `total_sum`, `total_mean` and so on.

### crosstab

`crosstab(t, rows, cols, values?, function?, percent?, margins?)` makes one row per value of the `rows` columns and one column per value of `cols`, in order.

| Argument | What it is |
| --- | --- |
| `values` | the column to work out; without it, cells count rows |
| `function` | `"sum"` (default with `values`), `"mean"`, `"median"`, `"min"`, `"max"` or `"count"` |
| `percent` | shares from 0 to 1: of the `"row"`, the `"col"` or `"all"`; with `"sum"` and `"count"` only. Show them with `tables.format(…, "percent")` |
| `margins` | `true` adds a `Total` column and a `Total` row; the first `rows` column becomes text |

An empty cell is 0 for sums and counts, and missing for the other functions. The total of a mean is the mean of all the rows, not of the cells.

### fuzzy_join

`fuzzy_join(a, b, on, right_on?, threshold?, by?, all?, left?)` joins rows whose texts are nearly the same.

| Argument | What it is |
| --- | --- |
| `on`, `right_on` | the columns to compare; `right_on` when they have other names in `b` |
| `threshold` | the lowest [score](#how-alike-two-texts-are) that counts as a match, above 0 and up to 1; 0.9 by default |
| `by` | columns that must be exactly equal in both tables; this also makes large joins much faster |
| `all` | `true` gives every match; without it, each row of `a` gets its best one |
| `left` | `true` keeps rows of `a` that have no match |

The result has the columns of `a`, the columns of `b` and `score`. The compared column of `b` comes along as `name_match`, so you can see what was matched.

### dedupe

`dedupe(t, on?, threshold?, by?, keep?, mark?)` keeps one row of each set of rows that are nearly the same. `on` names the columns to compare (all of them by default), and `threshold` and `by` work as in `fuzzy_join`. `keep` is `"first"` (default) or `"last"`.

The result has two more columns: `matches`, the number of rows that a kept row stands for, and `score`, the lowest score among them. With `mark: true` every row stays, and `duplicate_of` gives the number of the row it repeats (counting from 1), with its `score`. Look at the marked table before you drop rows.

### How alike two texts are

The score is 1 minus the number of edits between the two texts, as a share of the longer one. An edit adds, removes or changes a letter, or swaps two neighbours. So 0.9 allows one edit in ten letters. Capital letters, accents, punctuation and the order of words do not count: `KOWALSKI JAN` and `Kowalski, Jan` score 1. E-mail addresses are compared letter by letter, apart from capitals. Numbers and dates score 1 when they are equal and 0 when not, and a missing value matches nothing. With several columns, the score is their mean.

### asof_join

`asof_join(a, b, on, right_on?, by?, direction?, within?)` gives each row of `a` the row of `b` at the nearest earlier date, such as the price at the time of a trade.

| Argument | What it is |
| --- | --- |
| `on`, `right_on` | a date, datetime or number column in both tables; `right_on` when it has another name in `b` |
| `by` | columns that must be equal, such as `"symbol"` |
| `direction` | `"earlier"` (default), `"later"` or `"nearest"`; an equal value always counts |
| `within` | how far away a match may be: a duration such as `45 min` or `2 days`, or a number (days, when `on` is a date) |

Every row of `a` stays; without a match, the columns of `b` are missing. The value that was matched comes along as `time_match` (after the `on` column's name).

### transpose

`transpose(t, names?, into?)` turns rows into columns. The values of `names` (the first column by default) become the headers, and must differ. The old column names go into a first column called `column`, or what `into` says. Values keep their type when the other columns all have the same type and unit; otherwise they become text.

### split_rows

`split_rows(t, column, separator?)` gives each piece of a text its own row and repeats the other columns: `"red, blue"` becomes two rows. The separator is `","` by default. Spaces around pieces and empty pieces are dropped, and a row with nothing in the column stays. A column of lists gives a row per item.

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
| `this is already styled; shape the data before styling it, …` | a data function got a styled table: call it before the styling functions |
| `say what to work out for each group, such as sum: "total" or count: true` | `rollup` without a column to work out |
| `the result would have two columns named 'email'; rename one of them …` | both tables of a join have the column, or a result column takes its name; `rename` or `select` first |
| `in the other table there is no column 'name'; …` | give the column's name in the second table with `right_on` |
| `'region' names the new columns, but "North" is in it more than once` | `transpose` needs a different header for each row; summarize first |
| `threshold must be above 0 and at most 1, such as 0.9` | write 90% as 0.9 |
| `a styled table from tables cannot be saved as .svg` | pictures are not a format for tables; save `.html`, `.md`, `.xlsx` or `.csv` |
| <code>where needs a table on the left of &#124;, but this is a styled table</code> | shape the data before styling, or use `tables.rows(t)` |

## Limits

- Data functions pass the whole table to the plugin. Fuzzy matching compares each row with every row of the other table that has the same `by` values, so use `by` for tables with tens of thousands of rows.
- In `.xlsx` files, Sinew 2026.12.22 keeps the colours of `icons` but not the icons themselves. Later releases keep both, and the cells stay numbers.
- `.md` output has no spanners, colours or bars, as Markdown cannot show them.
