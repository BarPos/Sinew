---
title: Types, missing values and checks
parent: Reference
nav_order: 8
---

# Types, missing values and checks

Sinew checks a program twice. Before it runs, the type checker looks for mistakes that are certain whatever the data holds, such as adding zloty to kilograms. While it runs, `expect` and `warn` check what only the data can show.

## The type checker

Every `sinew run`, and `sinew check`, type-checks the program before running any of it. The checker:

- knows the type of every literal, every declared value and every declared column (`as { amount: zl dec(2) }`);
- reads only the first lines of each CSV file, for its column names, so a misspelled column is reported before the file is loaded;
- follows tables through `where`, `select`, `derive`, `group by`, `summarize`, `window`, `sort`, `top`, `fill` and the other verbs, so it knows which columns a pipeline has;
- reports unknown names, unknown columns, unknown units, units that do not fit (`zl + kg`), declared types that do not fit (`weight: kg = 5 zl`) and floats mixed with decimals.

A column nobody declared has a type only the data shows, so the checker treats it as unknown and never reports an error about it. The run checks it instead, with the same message.

<!-- no-run -->
```sinew
unit zl = currency "PLN"
unit kg
sales = read csv "data/sales.csv" as { amount: zl dec(2) }
show sales | derive per_kg = amount + 2 kg
```

stops before reading `sales.csv`:

```text
error: cannot add zl and kg: they measure different things
 --> report.snw:4:37
  |
4 | show sales | derive per_kg = amount + 2 kg
  |                                     ^
```

## Missing values

A blank cell in a file is a missing value. Columns are optional by default when they are inferred; a declared column is never missing unless its type ends in `?`:

<!-- no-run -->
```sinew
notes = read csv "data/notes.csv" as { score: number }    # error at the first blank score
notes = read csv "data/notes.csv" as { score: number? }   # fine: score may be missing
```

The rules for missing values:

| Where | What happens |
| --- | --- |
| arithmetic (`score * 2`) | the result is missing |
| comparisons (`score > 5`) | false, so `where` drops the row |
| `x is missing`, `x is not missing` | true or false |
| `count()` | counts rows; `count(score)` counts the values that are there |
| `sum`, `mean` and other aggregates | an error, until you say what to do: `skip na` or `fill` |

```sinew
notes = read csv "data/notes.csv"
show notes | summarize rows = count(), scores = count(score), total = sum(score, skip na) as table
show sum(notes.score, skip na)
```

`fill` replaces missing values. As a verb it names the column, or fills every column the value fits; as a function it works on one value or a list:

```sinew
show notes | fill score = 0 as table
show notes | fill 0 | summarize total = sum(score) as table
show notes | derive doubled = fill(score, 0) * 2 as table
show notes.score | fill 1
```

## expect and warn

`expect` states something that must be true. When the data breaks it, the run stops, prints the offending rows and exits with code 1, so a scheduled job fails loudly instead of publishing wrong numbers. `warn` reports the same way on standard error, and the run goes on.

```sinew
unit zl = currency "PLN"
sales = read csv "data/sales.csv" as { amount: zl dec(2), date: date }
expect sales.id is unique
expect no missing in sales.customer
expect count(sales) > 0
expect sales.amount > 0 zl
warn sales.date within last 90 days
```

A condition about one table's columns (`sales.amount > 0 zl`) is checked row by row, and a failure lists the rows that break it:

```text
expect failed: 5 of 24 rows of sales break this
 --> report.snw:3:8
  |
3 | expect sales.amount < 700 zl
  |        ^^^^^^^^^^^^^^^^^^^^^
sales · 5 rows × 6 columns · from sales.csv
    id  date        region_id  status      amount  customer
number  date           number  text     zl dec(2)  text
------  ----------  ---------  -------  ---------  --------
     4  2026-09-03          4  paid        747.63  Ben
     7  2026-09-19          3  pending     738.19  Cleo
   ...
```

The checks:

| Condition | True when |
| --- | --- |
| any bool expression | it is true (for each row, when it names a table's columns) |
| `t.column is unique` | no value appears twice |
| `no missing in t.column` | no value is missing |
| `t.date within last 31 days` | every date is in the period that ends today (also `weeks`, `months`, `years`) |

## explain and why

`explain` prints where a value came from: the files, with a hash of their content and when they were read, and every verb on the way, with the rows before and after:

```sinew
regions = read csv "data/regions.csv"
monthly =
  sales
  | where status == "paid"
  | join regions on region_id
  | group by month(date), region
  | summarize total = sum(amount), orders = count()
  | sort month
explain monthly.total
```

`why` traces one row of a result back to the input rows that made it, with their line numbers in the file. Piped on, it is a table you can show or save:

```sinew
why monthly[1]
why monthly[1] | show
```

## sinew test

`sinew test` runs every `.snw` file and [notebook](notebooks.md) (`.snwnb`) under `tests/` (or the folders and files given):

- a file with a `.out` file next to it is a golden test: what it prints, and any error, must match that file;
- a file without one passes when it runs without an error, so its `expect` checks hold.

`sinew test --update` writes the `.out` files from the current output. Files next to a test feed it: `.args` (one argument per line), `.input` (one answer per line) and `.stdin` (piped input). See the [command line](cli.md).
