---
title: Functions
parent: Reference
nav_order: 9
---

# Functions

Functions that work on single values. Table functions (`sum`, `rank` and the rest) are listed with the [verbs](verbs.md); chart functions with [charts](charts.md) and [marks](marks.md).

## Numbers

| Function | Result |
| --- | --- |
| `round(x, places = 0, mode = "nearest")` | `x` rounded; modes are `nearest` (halves away from zero), `even` (halves to the even digit), `up`, `down` and `zero` (drops digits) |
| `floor(x)`, `ceil(x)` | the whole number below or above `x` |
| `abs(x)` | `x` without its sign |
| `clamp(x, low, high)` | `x` kept between `low` and `high` |
| `sqrt(x)`, `log(x)`, `exp(x)` | square root, natural logarithm, e to the power of `x` |
| `sin(x)`, `cos(x)`, `tan(x)` | trigonometry, in radians |
| `float(x)`, `decimal(x)` | `x` as a binary float or an exact decimal |

```sinew
show round(2.675, 2)
show round(2.665, 2, "even")
show floor(-2.5)
show clamp(120, 0, 100)
show sqrt(float(2))
```

Numbers are exact decimals, so `0.1 + 0.2 == 0.3` is true. Floats come only from `float(x)` and functions such as `sqrt`, and never mix with decimals without an explicit conversion.

Numbers with a unit keep it through `round`, `floor`, `ceil`, `abs` and `clamp`; `sqrt`, `log`, `exp`, the trigonometry and `float` need a plain number.

## Text

| Function | Result |
| --- | --- |
| `text(x)` | any value as text |
| `len(x)` | the length of a text or a list, or the rows of a table |
| `lower(t)`, `upper(t)`, `trim(t)` | changed case, or spaces removed at both ends |
| `split(t, separator)` | a list of the parts |
| `replace(t, old, new)` | every `old` replaced by `new` |
| `join(list, separator = "")` | the items joined into one text |
| `map(list, f)` | each item passed through the function `f` |
| `filter(list, f)` | the items for which `f` gives `true` |

```sinew
show split("a, b, c", ", ") | join(" / ")
show upper(trim("  north "))
show len("Sinew")
show replace("2026/11/03", "/", "-")
name = "Ada"
show "Hello, {name}! You have {len(name)} letters."
```

Strings interpolate anything in braces.

| Function | Result |
| --- | --- |
| `matches(t, pattern)` | true when the [pattern](#patterns) matches somewhere in `t`; use `^…$` for the whole text |
| `pad(x, width, char = " ", side = "left")` | `x` as text, filled with `char` to `width` characters; `side` is `"left"`, `"right"` or `"both"` |
| `format(x, pattern)` | a number, date, datetime or duration written with a pattern, such as `"#,##0.00"` or `"dd.MM.yyyy"` |

```sinew
show matches("INV-2026-001", "^INV-")
show pad(7, 3, "0")
show format(1234.5, "#,##0.00")
show format(0.256, "0.0%")
show format(@2026-12-14, "d MMM yyyy")
```

Number patterns use `0` for a digit that is always written, `#` for one written only when needed, `,` for thousands and `%` for a percentage. Date patterns use `d`, `dd` (day), `MM`, `MMM` (month), `yy`, `yyyy` (year), `HH` (hour), `mm` (minute) and `ss` (second). A duration pattern writes separators after a backslash: `format(90 min, "hh\\:mm")`.

`map` and `filter` take a function, usually a [lambda](language.md#lambdas):

```sinew
show [3, 1, 4] | map(x => x * 10)
show ["ada", "", "bo"] | filter(t => len(t) > 0) | map(upper)
```

## Parsing text

Data often arrives as text in a local format. These functions read it, and give `missing` when the text does not match, so a bad value never stops a whole pipeline; check for them with `is missing` or `expect`.

| Function | Result |
| --- | --- |
| `parse_date(t, format = "yyyy-MM-dd")` | a date written in `format`, such as `"dd.MM.yyyy"` |
| `parse_datetime(t, format)` | a datetime; without a format, ISO forms such as `2026-12-14T08:30` |
| `parse_number(t, locale)` | a number written with thousands separators and a decimal comma or point, as in `locale` (`"pl"`, `"de-DE"`, `"en"`), or `","` or `"."` for the decimal separator; without a locale, as `[settings] decimal` in `sinew.toml` says, else a point |
| `parse_duration(t)` | a duration: `1:30`, `1:30:15`, `90 min`, `1 h 30 min` |
| `extract(t, pattern, group)` | the part of `t` the [pattern](#patterns) matches: its first group in parentheses when it has one, else the whole match; `group` picks another by number or name |

```sinew
show parse_date("14.12.2026", "dd.MM.yyyy")
show parse_number("1 234,56", "pl")
show parse_number("1,234.5")
show extract("order #4411 paid", "#([0-9]+)")
show parse_date("soon")
```

Thousands separators must split the number into groups of three, so `parse_number("12,5")` is missing rather than 125. Inside a verb they work row by row: `derive day = parse_date(day, "dd.MM.yyyy")`.

### Patterns

`matches` and `extract` take regular expressions, as in most languages: `[0-9]+` is one or more digits, `^` and `$` are the start and end of the text, `(…)` is a group and `(?<name>…)` a named one. Braces in a Sinew string fill in a value, so write a count such as `{4}` as `\{4\}`: `"^[0-9]\{4\}$"`.

## Dates

| Function | Result |
| --- | --- |
| `today()`, `now()` | the date, or the date and time, on this computer |
| `day(d)`, `week(d)`, `month(d)`, `quarter(d)`, `year(d)` | the period that contains `d`, such as `2026-11` |
| `between(x, low, high)` | true when `low <= x <= high`; works for dates, numbers, text and anything else that compares |
| `age(born, on = today())` | whole years from `born` to `on` |
| `business_days(start, end, holidays = [])` | the weekdays from `start` to `end`, both included, less the dates in `holidays`; negative when `end` is earlier |

Adding a number to a date adds days: `today() - 30`. Subtracting two dates gives the days between them.

```sinew
show month(@2026-11-17)
show quarter(@2026-11-17)
show @2026-12-24 - @2026-12-13
show @2026-12-13 + 30
show between(@2026-12-24, @2026-12-01, @2026-12-31)
show age(@1990-06-15, on: @2026-12-14)
show business_days(@2026-12-01, @2026-12-31, [@2026-12-24, @2026-12-25])
```

Durations such as `90 min` and the difference of two datetimes are described with [the language](language.md#durations).

Periods group naturally: `group by month(date)` makes a column named `month`, and sorting it puts the months in order.

## Statistics

| Function | Result |
| --- | --- |
| `corr(x, y)` | Pearson's correlation of two columns or lists, from -1 to 1 |
| `linfit(x, y)` | the straight line that fits the points best: a record `{slope, intercept, r2}`, with the slope in the unit of `y` per unit of `x` |
| `zscore(x)` | how many standard deviations each value is from the mean |
| `outliers(x, factor = 1.5)` | in a verb, true for values more than `factor` interquartile ranges outside the middle half (Tukey's rule); on a list, the outlying values |
| `bins(x, count = 10)`, `bins(x, width: w)` | the bin each value falls in, as the bin's lower edge: `count` equal bins across the range, or bins of width `w` that start at multiples of it |

Inside table verbs, `corr` and `linfit` summarize two columns like any aggregate (per group after `group by`), and `zscore`, `outliers` and `bins` give a value for every row, like `rank`. Missing values make `corr` and `linfit` ask what to do: add `skip na` to leave those rows out.

```sinew
sales = read csv "data/sales.csv" as { amount: dec(2), date: date }
show sales | summarize r = corr(id, amount), fit = linfit(id, amount)
show sales | derive band = bins(amount, width: 250), far = outliers(amount) | group by band | summarize orders = count() | sort band as table
show [1, 2, 3, 4, 100] | outliers
```

## Other

| Function | Result |
| --- | --- |
| `print(…)` | prints its values, separated by spaces |
| `type_of(x)` | the name of the type of `x` |
| `columns(t)` | the column names of a table |
| `schema(t)` | a table of a table's columns: `column`, `type` and `nullable` |
| `exit(code = 0)` | ends the script; `sinew run` exits with `code` (0 to 255), so a scheduled job can report a problem |
| `x \| to unit`, `x \| to unit using rates` | `x` converted to another unit, or to another currency with exchange rates; see [units](units.md#converting-with-to) |
| `fill(x, value)` | `value` when `x` is missing, else `x`; on a list, every missing item; see [missing values](checks.md#missing-values) |
| `ask`, `confirm`, `choose` | questions for the person running the script; see [arguments and questions](arguments.md#questions) |
| `interactive()` | true when questions can be asked: at a terminal, without `--no-input` |
| `secret("NAME")` | a secret from `.env` or the environment, never shown; see [secrets](projects.md#secrets) |
| `describe(column, by: period)` | plain sentences about a column of numbers; see [reports](reports.md#describe) |
| `missing` | the missing value; see [missing values](checks.md#missing-values) |
| `save(value, path)` | writes a chart or table to a file, such as `.png` or `.xlsx`; see [charts](charts.md#saving) |

```sinew
print("rows:", 24, "ok:", true)
show type_of(12.5)
show type_of(@2026-12-13)
show type_of([1, 2, 3])
```

## Places

Relative paths start from the folder the script runs in. To name a file by where it sits in the [project](projects.md), whatever folder the script is in or runs from, start the path from one of these:

| Function | Result |
| --- | --- |
| `project_dir()` | the folder of the project around the script: the nearest folder above it with a `sinew.toml` |
| `solution_dir()` | the folder of the solution the project belongs to |

```
sales = read csv "{project_dir()}/data/sales.csv"
```

Outside a project, or in a project that no solution lists in its `members`, they stop the script with a message that says so.
