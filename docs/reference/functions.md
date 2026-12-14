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

`map` and `filter` take a function, usually a [lambda](language.md#lambdas):

```sinew
show [3, 1, 4] | map(x => x * 10)
show ["ada", "", "bo"] | filter(t => len(t) > 0) | map(upper)
```

## Dates

| Function | Result |
| --- | --- |
| `today()`, `now()` | the date, or the date and time, on this computer |
| `day(d)`, `week(d)`, `month(d)`, `quarter(d)`, `year(d)` | the period that contains `d`, such as `2026-11` |

Adding a number to a date adds days: `today() - 30`. Subtracting two dates gives the days between them.

```sinew
show month(@2026-11-17)
show quarter(@2026-11-17)
show @2026-12-24 - @2026-12-13
show @2026-12-13 + 30
```

Periods group naturally: `group by month(date)` makes a column named `month`, and sorting it puts the months in order.

## Other

| Function | Result |
| --- | --- |
| `print(…)` | prints its values, separated by spaces |
| `type_of(x)` | the name of the type of `x` |
| `columns(t)` | the column names of a table |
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
