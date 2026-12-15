---
title: Table verbs
parent: Reference
nav_order: 2
---

# Table verbs

A pipeline passes a table from verb to verb with `|`. Each verb takes a table and returns a new one; the table on the left is never changed. Inside a verb, a bare name is a column and `$name` is always a variable. A misspelt column stops the run before any data is read, and the message lists the columns that exist.

Verbs build a plan. Nothing is read or computed until a result is needed, and the CSV reader then converts only the columns the plan uses.

The examples on this page use these two tables:

```sinew
sales   = read csv "data/sales.csv" as { amount: dec(2), date: date }
regions = read csv "data/regions.csv"
```

`sales` has the columns `id`, `date`, `region_id`, `status`, `amount` and `customer`; `regions` has `region_id` and `region`.

A verb can also be called like a function, with the table first: `where(sales, amount > 0)` is `sales | where amount > 0`. Any function whose first parameter is a table works after `|`, so your own functions read like verbs (see [column parameters](#your-own-verbs)).

## where

Keeps the rows for which every condition is true. Several conditions separated by commas must all hold.

```sinew
show sales | where status == "paid", amount > 500 | select id, customer, amount as table
show sales | where (status == "refunded" or status == "pending") and amount < 400 as table
show sales | where customer in ["Ada", "Eve"], date >= @2026-11-01 | select id, customer, date as table
show sales | where date within last 2 years | summarize recent = count() as table
```

A comparison with a missing value is false, so `where` drops those rows. Test for them with `is missing` and `is not missing`.

## select

Keeps, renames and reorders columns. `new = old` renames; `new = expression` computes a column.

```sinew
show sales | select date, who = customer, amount | head 3
show sales | select id, net = amount * 0.77 | head 3
```

## derive

Adds columns, or replaces columns with the same name. A type after the name fixes the places and the rounding rule of the result.

```sinew
show sales | derive net: dec(2) = amount * 0.77, big = amount > 600 | select id, amount, net, big | head 3
```

A later column can use an earlier one in the same `derive`, and `if` makes a value from a condition:

```sinew
show sales
  | derive net: dec(2) = amount * 0.77, tax: dec(2) = amount - net
  | derive band = if amount >= 500 do "high" else "low" end
  | select id, amount, net, tax, band
  | head 3
```

## group by

Groups rows for the verb that follows: `summarize`, `window` or `top`. A key can be a column or an expression; `group by month(date)` makes a column named `month`.

```sinew
show sales | group by status | summarize orders = count() as table
show sales | group by status, month(date) | summarize orders = count() | sort status, month | head 4 as table
```

A grouped table shows its groups in the header of its preview.

## summarize

Gives one row per group (or one row for the whole table) with aggregates.

```sinew
show sales
  | group by status
  | summarize orders = count(), total = sum(amount), average = mean(amount)
  | sort status
```

Aggregates: `count()`, `count(x)` (rows where x is not missing), `sum`, `mean`, `median`, `min`, `max`, `quantile(x, p)`, `stdev`, `first`, `last`, and `share(x)`, a group's percentage of the total. Summing a column with missing values is an error: write `sum(x, skip na)` to leave them out, or `fill` them first (see [missing values](checks.md#missing-values)).

## count by

Counts the rows of each group. `count by status` is the same as `group by status | summarize n = count()`; the count is in a column named `n`. Keys work as in `group by`, so `count by month(date)` makes a column named `month`.

```sinew
show sales | count by status as table
show sales | count by status, month(date) | sort n desc | head 3 as table
```

Without `by`, `count` gives the number of rows: `sales | count` is a number. After `group by`, a bare `count` counts each group.

## sort

Orders rows by one or more keys. `desc` reverses a key, `asc` is the default. Sorting is stable, and missing values sort last.

```sinew
show sales | sort region_id, amount desc | select id, region_id, amount | head 4
```

## top

Keeps the first `n` rows, or, with `by`, the `n` rows with the largest values (`asc` for the smallest). After `group by`, it keeps `n` rows per group.

```sinew
show sales | top 3 by amount | select id, amount as table
show sales | top 2 by amount asc | select id, amount as table
show sales | group by region_id | top 1 by amount | select region_id, id, amount as table
```

## head and tail

The first or last `n` rows, in their current order.

```sinew
show sales | tail 2 | select id, amount as table
show sales | sort amount desc | head 3 | select id, amount as table
```

## join

Combines two tables on keys. A plain name joins on a column with the same name in both tables; `left_key == right_key` joins columns with different names. The default is an inner join; `left join` keeps every row on the left, and `anti join` keeps the left rows that have no match.

```sinew
show sales | join regions on region_id | select id, region, amount | head 3
show regions | anti join sales on region_id
```

`expect one` stops the run when a key on the left matches more than one row on the right, which catches the accidental multiplication of rows:

```sinew
show sales | join regions on region_id expect one | head 2
```

Two columns with the same name (other than the key) are an error rather than being renamed: `select` one of them away first.

## union

Stacks tables that have the same columns.

```sinew
archive = read csv "data/sales.csv" as { amount: dec(2), date: date }
show sales | union archive | summarize rows = count()
```

## pivot and unpivot

`pivot` turns rows into columns: one column per value of the `by` column, holding the `values` column. `unpivot` turns columns back into rows.

```sinew
by_month = sales | join regions on region_id | group by region, month(date) | summarize total = sum(amount)
wide = by_month | pivot region by month values total
show wide as table
show wide | unpivot region by month values total | head 4
```

## fill

Replaces missing values. `fill amount = 0` fills one column, which is then never missing; `fill 0` fills every column whose values are numbers like 0 (with a unit, every column in that unit). See [missing values](checks.md#missing-values).

```sinew
notes = read csv "data/notes.csv"
show notes | fill score = 0 as table
```

## complete

Adds a row for every step that has no row, so gaps show in charts and `lag` compares neighbouring periods. The key column holds periods (`month`, `week` …), dates (stepped by day) or whole numbers (stepped by one). `complete month(date)` steps a date column by months. `fill` gives values to the new rows; their other columns are missing.

```sinew
west = sales | where region_id == 2 | group by month = month(date) | summarize total = sum(amount), orders = count()
show west as table
show west | complete month fill total = 0, orders = 0 as table
```

The range runs from the first to the last key; `from` and `to` set it:

```sinew
show west | complete month from month(@2026-08-01) to month(@2026-12-01) fill total = 0, orders = 0 as table
```

After `group by`, each group gets a row for every step of the whole range, and the group's keys are copied into the new rows. Rows come out sorted by the key, group by group:

```sinew
show sales
  | group by region_id, month = month(date)
  | summarize total = sum(amount)
  | group by region_id
  | complete month fill total = 0
  | where total == 0 as table
```

## rename

Gives columns new names, `new = old`, and keeps every other column where it was.

```sinew
show sales | rename who = customer, value = amount | head 3 as table
```

## sample

Keeps rows picked at random, in their order: a number of rows, or a share of them. `seed:` picks the same rows on every run.

```sinew
show sales | sample 5, seed: 42 as table
show len(sales | sample 0.25)
```

## unnest

Flattens nested data, such as JSON read with [`read json`](readers.md#json-and-ndjson). A record column becomes one column per field, named `column_field`; a list column gives each item a row of its own, repeating the other columns (an empty list keeps its row, with a missing item). Without columns, `unnest` flattens every record column.

```sinew
orders = read json "data/orders.json" with { path: "data.orders" }
show orders | unnest customer | select id, customer_name, customer_city as table
show orders | unnest items | unnest items | select id, items_sku, items_qty as table
```

## distinct

Removes duplicate rows, keeping the first. With column names, it keeps only those columns.

```sinew
show sales | distinct status | sort status as table
show sales | distinct customer, status | sort customer | head 4 as table
```

## window

Adds columns computed over each group (or the whole table) while keeping every row: ranks, running totals, previous and next values, and aggregates such as a group's total.

```sinew
show sales
  | group by region_id
  | window rank = rank(amount desc), running = running_sum(amount), share: dec(1) = amount / sum(amount) * 100
  | select region_id, id, amount, rank, running, share
  | sort region_id, rank
  | head 5
```

Window functions: `rank`, `dense_rank`, `row_number`, `running_sum`, `lag(x)` and `lead(x)`, plus every aggregate. The [statistics](functions.md#statistics) `zscore`, `outliers` and `bins` give a value per row the same way.

## compare

Shows how a table changed: `old | compare new by id` matches the rows of the two tables by their key and gives one row for each row that was added, removed or changed. Rows that are the same in both are left out, so an empty result means nothing changed.

```sinew
march = sales | where date < @2026-11-01
april = sales | where id != 3 | derive amount: dec(2) = if id == 5 do amount + 10 else amount end
show march | compare april by id | select id, change, changed, amount, amount_before | head 4 as table
```

The result has the key columns, then `change` (`"added"`, `"removed"` or `"changed"`) and `changed` (the names of the columns whose values differ, for a changed row). Every other column comes twice: its value in the new table, and its value in the old one as `column_before`. Only columns that both tables have are compared; a column that only one of them has is shown but never makes a row "changed". Rows of the old table come first, in its order, then the added rows. Each key must appear once in each table; add key columns (`by id, date`) until it does.

## Your own verbs

A function whose first parameter is a table works after `|`. A parameter typed `column` receives a column name, so the function reads like a built-in verb:

```sinew
fn top_share(t, value: column, by: column, n = 3) =
  t | group by by
    | summarize total = sum(value)
    | window share: dec(1) = total / sum(total) * 100
    | top n by total

show sales | top_share(amount, by: customer) as table
```

## Helpers

`columns(t)` lists a table's column names, `schema(t)` gives a table of its columns and their types, `len(t)` counts its rows, `t.amount` is a column as a list, and `t[1]` is its first row as a record.
