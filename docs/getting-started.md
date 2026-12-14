---
title: Getting started
nav_order: 3
---

# Getting started

Open the REPL with `sinew` and type an expression:

<!-- no-run -->
```sinew
> 0.1 + 0.2 == 0.3
true
> price: dec(2) = 10.005
> price
10.01
> fn net(x) = x * 0.77
> 100 | net
77.00
```

Numbers are exact decimals, so sums of money come out exact to the cent. `dec(places, round: mode)` fixes the number of places and the rounding rule: `nearest` (the default), `even`, `up`, `down` or `zero`.

## Tables

`read csv` loads a file. It detects the delimiter (`,`, `;`, tab or `|`), a decimal comma, the encoding (UTF-8 or Windows-1250) and the header row, infers each column's type, and says what it decided:

```sinew
sales   = read csv "data/sales.csv" as { amount: dec(2), date: date }
regions = read csv "data/regions.csv"
```

```text
note: sales.csv: 24 rows, 6 columns; delimiter ',', decimal point, UTF-8, header row
```

Any guess can be overridden: `read csv "x.csv" with { sep: ";", decimal: ",", header: false, encoding: "windows-1250" }`. Blank cells are missing values, and the column's type gets a `?`.

A pipeline passes a table from verb to verb with `|`. Inside a verb, a bare name is a column; `$name` is always a variable:

```sinew
monthly =
  sales
  | where status == "paid"
  | join regions on region_id
  | group by month(date), region
  | summarize total = sum(amount), orders = count()
  | sort month

show monthly | top 5 by total
```

```text
monthly · 5 rows × 4 columns · from sales.csv, regions.csv
month    region    total  orders
month    text     number  number
-------  ------  -------  ------
2026-11  West    1577.68       3
2026-11  North   1359.47       2
2026-10  East    1350.91       2
2026-10  West    1296.66       3
2026-11  South   1144.35       2
```

The verbs:

| Verb | Does | Example |
| --- | --- | --- |
| `where` | keeps rows matching a condition | `where amount > 0` |
| `select` | keeps, renames or reorders columns | `select date, total = amount` |
| `derive` | adds or replaces computed columns | `derive net: dec(2) = amount * 0.77` |
| `group by` | groups rows for the next verb | `group by region, month(date)` |
| `summarize` | one row per group with aggregates | `summarize n = count(), total = sum(amount)` |
| `sort` | orders rows, `desc` to reverse a key | `sort month, total desc` |
| `top` | first n rows, ranked when `by` is given | `top 10 by total` |
| `join` | combines tables on keys; `left` and `anti` are prefixes | `left join regions on region_id expect one` |
| `union` | stacks tables with the same columns | `union archive` |
| `pivot` / `unpivot` | long to wide and back | `pivot region by month values total` |
| `distinct` | removes duplicate rows | `distinct customer_id` |
| `fill` | replaces missing values | `fill score = 0` |
| `window` | running and ranked values within groups | `window rank = rank(total desc)` |

Aggregates are `count`, `sum`, `mean`, `median`, `min`, `max`, `quantile`, `stdev`, `first`, `last` and `share`; window functions are `rank`, `dense_rank`, `row_number`, `running_sum`, `lag` and `lead`. `month(date)` and the other calendar helpers (`day`, `week`, `quarter`, `year`) return periods that print as `2026-11`.

Verbs build a plan; nothing is read or computed until a result is needed, and the reader converts only the columns the plan uses. A misspelt column fails at once, listing the columns that exist.

Your own verbs are ordinary functions. A parameter typed `column` receives a column name:

```sinew
fn top_share(t, value: column, by: column, n = 5) =
  t | group by by
    | summarize total = sum(value)
    | window share: dec(1) = total / sum(total) * 100
    | top n by total

show sales | top_share(amount, by: customer)
```

## Pictures

`show` picks a picture from the shape of the data. One numeric column becomes a sparkline, a date and a number a line chart, a category and a number sorted bars, and anything else a table:

```sinew
paid = sales | where status == "paid"
show paid.amount
show paid | group by customer | summarize total = sum(amount)
show paid | group by customer | summarize total = sum(amount) as table
```

`as` names the picture you want. For more control, build a chart from layers, and save it as SVG, PNG or an HTML page:

```sinew
chart(paid, x: date, y: amount, color: customer)
  + points()
  | title "Paid orders"
  | save "out/orders.png"
```

See [show](reference/show.md), [charts](reference/charts.md) and [marks](reference/marks.md).

## Units and checks

Numbers can carry units, and Sinew refuses to mix units that measure different things. Declare a column's unit when you read it:

```sinew
unit zl = currency "PLN"
priced = read csv "data/sales.csv" as { amount: zl dec(2), date: date }
show priced | summarize total = sum(amount) as table
```

Adding `2 kg` to `amount` would now stop the program before the file is even read. `expect` checks the data itself and stops the run, listing the rows that break the rule:

```sinew
expect priced.amount > 0 zl
expect priced.id is unique
```

`explain` shows where a number came from. Read more in [Units and currencies](reference/units.md) and [Types, missing values and checks](reference/checks.md).

## Arguments and questions

A script declares its command-line arguments in an `args` block at the top. The comment at the end of each line becomes its help text:

<!-- no-run -->
```sinew
args do
  file: path                    # positional, required
  since: date = today() - 30    # --since 2026-11-01
  top: int = 10                 # --top 5
  region: text?                 # may be left out
  verbose: bool = false         # --verbose
end
```

```sh
sinew run monthly.snw -- data/sales.csv --since 2026-11-01 --top 5
sinew run monthly.snw --help
```

Everything after `--` goes to the script. Arguments are converted and checked before anything else runs. A script without an `args` block sees its arguments in `args.raw`.

`ask`, `confirm` and `choose` ask the person running the script ([more](reference/arguments.md)), and ask again until the answer fits its type. An argument can fall back to a question: `since: date ask "Start date"`. Without a terminal (in CI, with input piped in, or with `sinew run --no-input`) nothing is asked: `ask` and `choose` use their defaults, `confirm` is false, and a question with no default stops the run. Piped data is read with `read csv stdin`.

## Projects

Create a project and run it:

```sh
sinew new project hello
cd hello
sinew run
```

`sinew.toml` holds the project's settings, its packages and its tasks. Add a package from the registry, use it, and commit `sinew.lock` so every computer gets the same versions:

```sh
sinew add money-tools
```

<!-- no-run -->
```sinew
use money_tools
print(money_tools.gross(100))
```

On a fresh clone, `sinew install` restores the packages. `sinew add owner/repo` adds a package published from a GitHub repository instead of the registry. Secrets such as passwords go in a `.env` file that is never committed, and are read with `secret("DB_URL")`. The [project tutorial](tutorials/projects-and-packages.md) walks through all of it; see also [Projects and settings](reference/projects.md) and [Packages and plugins](reference/packages.md).

## Next steps

- Follow a [tutorial](tutorials/index.md): build a monthly report, handle money in several currencies, clean messy data, write a script with tests, build a live dashboard, or set up a project with packages.
- Browse the [examples](examples.md) for ready-made answers to common questions.
- Look things up in the [reference](reference/index.md), starting with [the language](reference/language.md).
