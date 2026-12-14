---
title: Examples
nav_order: 5
---

# Examples
{: .no_toc }

Short answers to common questions. Each one runs on the sample files in [`docs/data`](https://github.com/BarPos/Sinew/tree/main/docs/data) and is tested on every change, so you can copy it as it is. Use the search box to find a recipe by word, or jump from the list:

1. TOC
{:toc}

All examples start from these two tables:

```sinew
sales   = read csv "data/sales.csv" as { amount: dec(2), date: date }
regions = read csv "data/regions.csv"
```

## Reading data

### A file with semicolons and decimal commas

`read csv` detects both by itself, and says what it found. To be explicit, give the options:

```sinew
receipts = read csv "data/receipts.csv" with { sep: ";", decimal: "," } as { date: date, amount: dec(2) }
show receipts | group by product | summarize total = sum(amount) | sort total desc as table
```

```text
product   total
text     number
-------  ------
Coffee    25.50
Cake      21.75
Tea        8.90
```

### Only some columns

```sinew
show sales | select date, customer, amount | head 3
```

Columns you never use are never converted, so selecting early costs nothing and reads clearly.

### What a table holds

```sinew
show columns(sales)
show len(sales)
show sales.amount
```

`show` of one numeric column draws a sparkline with the minimum, median and maximum.

## Filtering

### Rows in a date range

```sinew
show sales
  | where date >= @2026-10-01, date < @2026-11-01
  | summarize orders = count(), total = sum(amount) as table
```

Dates are written with `@`. Conditions separated by commas must all hold.

### Rows from the last few weeks

```sinew
recent = sales | where date within last 90 days
```

`within last` also takes `weeks`, `months` and `years`, and always counts back from today.

### Rows matching one of several values

```sinew
show sales | where customer in ["Ada", "Ben", "Cleo"] | summarize n = count() as table
```

### Rows with no match in another table

```sinew
show regions | anti join sales on region_id
```

`anti join` keeps the rows on the left that have no match on the right: here, regions that never sold anything.

## Grouping and totals

### Totals per group

```sinew
show sales | group by status | summarize orders = count(), total = sum(amount) | sort status as table
```

### Each group's share of the total

```sinew
show sales | group by status | summarize pct: dec(1) = share(amount) | sort status as table
```

```text
status       pct
text      dec(1)
--------  ------
paid        82.6
pending      9.9
refunded     7.5
```

### Count distinct values

```sinew
show sales | distinct customer | summarize customers = count() as table
```

### Median, percentiles and extremes

```sinew
show sales | summarize median = median(amount), p90 = quantile(amount, 0.9), biggest = max(amount) as table
```

### Totals per week, month, quarter or year

```sinew
show sales | group by week(date) | summarize total = sum(amount) | sort week | head 3 as table
show sales | group by quarter(date) | summarize total = sum(amount) as table
```

`month(date)`, `week(date)`, `quarter(date)` and `year(date)` make periods that print as `2026-11`, `2026-W45`, `2026-Q4` and `2026`.

### Put values into buckets

```sinew
show sales
  | derive size = if amount >= 500 do "large" else if amount >= 200 do "medium" else "small" end
  | group by size
  | summarize orders = count()
  | sort size as table
```

## Ranking

### The top N rows

```sinew
show sales | top 3 by amount | select id, customer, amount as table
```

### The top row in each group

```sinew
show sales
  | join regions on region_id
  | group by region
  | top 1 by amount
  | select region, customer, amount
  | sort region as table
```

```text
region  customer  amount
text    text      dec(2)
------  --------  ------
East    Cleo      738.19
North   Cleo      696.05
South   Eve       780.31
West    Eve       759.17
```

### A rank column

```sinew
show sales
  | group by customer
  | summarize orders = count(), total = sum(amount)
  | window rank = rank(total desc)
  | sort rank
  | head 3 as table
```

`dense_rank` gives ties the same rank without gaps; `row_number` numbers rows one by one.

## Running values and changes

### A running total

```sinew
show sales
  | where status == "paid"
  | sort date
  | window running = running_sum(amount)
  | select date, amount, running
  | head 5 as table
```

### Change from the previous month

```sinew
monthly = sales | where status == "paid" | group by month(date) | summarize total = sum(amount) | sort month
show monthly
  | window previous = lag(total)
  | derive change = total - previous, pct: dec(1) = (total - previous) / previous * 100 as table
```

```text
month      total  previous   change      pct
month     number   number?  number?  dec(1)?
-------  -------  --------  -------  -------
2026-09  2819.51   missing  missing  missing
2026-10  3104.41   2819.51   284.90     10.1
2026-11  4081.50   3104.41   977.09     31.5
```

The first month has no previous one, so its change is missing rather than a made-up zero.

## Reshaping

### Months as columns

```sinew
show sales
  | join regions on region_id
  | group by region, month(date)
  | summarize total = sum(amount)
  | pivot region by month values total as table
```

`unpivot` turns the columns back into rows.

### Missing matches become zero

```sinew
refunds = sales | where status == "refunded" | group by region_id | summarize refunded = sum(amount)
show regions | left join refunds on region_id | fill refunded = 0 | sort region_id as table
```

A `left join` keeps every region; regions with no refunds get a missing value, which `fill` turns into zero.

### Stack two tables

```sinew
archive = read csv "data/sales.csv" as { amount: dec(2), date: date }
show sales | union archive | summarize rows = count()
```

## Text and dates

### Clean up text

```sinew
show sales | derive who = upper(trim(customer)) | select id, who | head 3 as table
show split("north, south, east", ", ")
show replace("2026/11/03", "/", "-")
```

### Days between dates

```sinew
show @2026-12-24 - @2026-12-13
show @2026-12-13 + 30
```

Subtracting dates gives days; adding a number moves a date by that many days.

## Pictures

### A quick look

```sinew
show sales.amount as histogram
show sales | group by status | summarize total = sum(amount)
```

`show` picks a picture from the shape of the data; `as` names one: `table`, `bars`, `line`, `histogram`, `pie` and more (see [show](reference/show.md)).

### Horizontal bars, largest first

```sinew
by_customer = sales | group by customer | summarize total = sum(amount)
chart(by_customer, x: total, y: customer) + bars() | title "Revenue by customer" | save "out/customers.svg"
```

### One line per group

```sinew
monthly_by_region = sales | join regions on region_id | group by month(date), region | summarize total = sum(amount)
chart(monthly_by_region, x: month, y: total) + line(color: region) + points() | save "out/regions.svg"
```

### Small multiples

```sinew
chart(monthly_by_region, x: month, y: total) + bars() | facet by region, columns: 2 | save "out/facets.svg"
```

### A house style

```sinew
fn house(c) = c | theme "dark" | size 800 by 400
chart(by_customer, x: total, y: customer) + bars() | house | save "out/dark.png"
```

### Save in several formats

```sinew
c = chart(by_customer, x: total, y: customer) + bars()
c | save "out/customers.png"
c | save "out/customers.html"
by_customer | save "out/customers.csv"
by_customer | save "out/customers.md"
```

## Units and money

### Amounts with a currency

```sinew
unit zl = currency "PLN"
priced = read csv "data/sales.csv" as { amount: zl dec(2) }
show sum(priced.amount)
```

### Convert currencies

```sinew
unit eur = currency "EUR"
rates = read csv "data/rates.csv"
show sum(priced.amount) | to eur using rates
```

### Weights and times

```sinew
unit kg
unit g = kg / 1000
unit h
unit min = h / 60
show 250 g + 1.2 kg
show 95 min | to h
show 12 zl / 1 kg * 300 g
```

See the [currencies tutorial](tutorials/currencies.md) and [units reference](reference/units.md).

## Checking data

### Stop when something is wrong

```sinew
expect sales.id is unique
expect no missing in sales.customer
expect count(sales) > 0
```

### Warn but carry on

```sinew
warn sales.amount < 750
```

### Where a number came from

```sinew
paid_monthly = sales | where status == "paid" | group by month(date) | summarize total = sum(amount)
explain paid_monthly.total
why paid_monthly[1]
```

See the [cleaning tutorial](tutorials/clean-data.md) for more.

## Other sources

### A sheet of an Excel workbook

```sinew
plan = read xlsx "data/clinic.xlsx" sheet "March" range "B3:F7"
show plan | select date, clinic, visits as table
```

### A query on a SQLite file

```sinew
show read sql "sqlite:data/clinic.db" "select clinic, count(*) as days from visits group by clinic" as table
```

### A PostgreSQL query with the password in .env

<!-- no-run -->
```sinew
# sinew.toml: [databases] clinic = "postgres://reports:${CLINIC_PASSWORD}@db.example.com/clinic"
visits = read sql clinic "select * from visits where day >= @since" with { since: @2026-11-01 }
```

## Reports and live data

### A report with a sentence written from the data

```sinew
by_day = read sql "data/clinic.db" "select day, sum(revenue) as revenue from visits group by day"
report "Revenue by day" do
  text describe(by_day.revenue, by: day)
  show chart(by_day, x: day, y: revenue) + bars()
end | save "out/revenue.html"
```

### A table that follows a folder of files

```sinew
watch "data/logs/*.csv" as logs
live errors = logs | where level == "ERROR" | group by message | summarize n = count()
show errors as table
```

Run it with `sinew watch` to redraw whenever a file in `data/logs` changes. See [live data](reference/live.md).

## Your own verbs

### A reusable step

```sinew
fn paid(t) = t | where status == "paid"
show sales | paid | summarize total = sum(amount) as table
```

### A verb with column parameters

```sinew
fn top_share(t, value: column, by: column, n = 3) =
  t | group by by
    | summarize total = sum(value)
    | window share: dec(1) = total / sum(total) * 100
    | top n by total

show sales | top_share(amount, by: customer) as table
show sales | top_share(amount, by: status, n: 2) as table
```

A parameter typed `column` takes a column name, so your function reads like a built-in verb.

## Scripts and projects

### Ask a question, with a default for CI

```sinew
n = ask("How many rows?", type: int, default: 3)
show sales | top n by amount | select id, customer, amount as table
```

At a terminal the script asks, and Enter takes the default; in CI or with `--no-input` it uses the default without asking. See [arguments and questions](reference/arguments.md).

### Take a file and options on the command line

<!-- no-run -->
```sinew
args do
  file: path = "data/sales.csv"   # the export to read
  top: int = 5                    # how many rows to show
end

sales = read csv file as { amount: dec(2) }
show sales | top top by amount as table
```

```sh
sinew run best.snw -- data/archive.csv --top 3
sinew run best.snw --help
```

### Use a function from a package

```sh
sinew add money-tools
```

<!-- no-run -->
```sinew
use money_tools (gross, vat as tax)
print(gross(100), tax(123))
```

`use money_tools` alone keeps the package's name in front: `money_tools.gross(100)`. See [packages](reference/packages.md).

### A password that never shows

<!-- no-run -->
```sinew
key = secret("API_KEY")     # from .env, or the API_KEY environment variable
print("calling with {key}") # calling with ****
```

See [secrets](reference/projects.md#secrets).
