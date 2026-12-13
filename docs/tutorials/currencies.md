---
title: Money in several currencies
parent: Tutorials
nav_order: 2
---

# Money in several currencies
{: .no_toc }

A shop sells in zloty, euros and dollars. `orders.csv` holds one row per order, with its currency in a column. You will total the orders correctly, convert them with exchange rates, and see how Sinew stops the classic mistake of adding euros to zloty.

1. TOC
{:toc}

## The data

```sinew
orders = read csv "data/orders.csv" as { date: date }
show orders | head 4 as table
```

```text
    id  date        customer  currency   amount
number  date        text      text       number
------  ----------  --------  --------  -------
     1  2026-11-02  Ada       PLN       1200.00
     2  2026-11-03  Bruno     EUR        310.50
     3  2026-11-05  Chen      USD         99.99
     4  2026-11-07  Ada       PLN        450.25
```

Summing `amount` straight away would give a number, but a meaningless one: it adds zloty, euros and dollars as if they were the same thing. Spreadsheets do this without a word. Grouping by currency first is safe:

```sinew
show orders
  | group by currency
  | summarize orders = count(), total = sum(amount)
  | sort currency as table
```

```text
currency  orders    total
text      number   number
--------  ------  -------
EUR            4  2275.70
PLN            3  2630.25
USD            3   735.39
```

## Declare the currencies

A unit is declared once, at the top of a script:

```sinew
unit zl = currency "PLN"
unit eur = currency "EUR"
unit usd = currency "USD"
```

Now numbers can carry them: `12.50 zl`, `9.99 usd`. Amounts in the same currency add up as usual:

```sinew
show 12.50 zl + 7.50 zl
```

Amounts in different currencies do not, because the rate depends on the day. This line stops the program before it runs, with an error that explains how to fix it:

<!-- no-run -->
```sinew
show 100 zl + 20 eur > 150 zl
```

```text
error: cannot compare an amount that adds different currencies
 --> prices.snw:1:22
  |
1 | show 100 zl + 20 eur > 150 zl
  |                      ^ convert it with exchange rates first: (… | to zl using rates)
```

Adding them is allowed, but only on the way into a conversion: `(100 zl + 20 eur | to zl using rates)` is fine, as you will see below.

## Exchange rates

Rates live in a small table: a `currency` column with ISO codes, and a `rate` column with what one unit is worth in your base currency.

```sinew
rates = read csv "data/rates.csv"
show rates as table
```

```text
currency    rate
text      number
--------  ------
PLN            1
EUR         4.28
USD         3.95
```

`to … using rates` converts:

```sinew
show 100 eur | to zl using rates
show round((100 usd | to eur using rates), 2)
```

For a quick calculation the rates can also be a record: `5 eur | to zl using { EUR: 4.28 }`. In a project, set them once in `sinew.toml` and leave `using` out; see [rates from sinew.toml](../reference/units.md#rates-from-sinewtoml).

## Give each order its currency

The `currency` column says which unit each amount is in. A small function turns an amount and its currency code into zloty: multiplying by `1 eur` gives a plain number the unit euro, and `to zl using rates` converts it.

```sinew
fn in_zl(amount, currency) do
  if currency == "PLN" do amount * 1 zl
  else if currency == "EUR" do amount * 1 eur | to zl using rates
  else amount * 1 usd | to zl using rates
  end
end

in_pln = orders | derive value: zl dec(2) = in_zl(amount, currency)
show in_pln | select id, customer, currency, amount, value | head 4 as table
```

```text
    id  customer  currency   amount      value
number  text      text       number  zl dec(2)
------  --------  --------  -------  ---------
     1  Ada       PLN       1200.00    1200.00
     2  Bruno     EUR        310.50    1328.94
     3  Chen      USD         99.99     394.96
     4  Ada       PLN        450.25     450.25
```

`value: zl dec(2)` declares the new column as zloty with two places; if the expression produced euros, the program would stop before running instead of storing the wrong number.

## Totals that mean something

```sinew
by_customer = in_pln
  | group by customer
  | summarize total = sum(value)
  | sort total desc
show by_customer
show sum(in_pln.value)
```

```text
by_customer · bars: total (zl) by customer
Dora   ████████████████████████████████████████████████████████▋ 8,089.20
Chen   ████████████████████▍ 2,904.79
Ada    ██████████████████▍ 2,630.25
Bruno  ███████████▌ 1,650.80
15275.04 zl
```

The total keeps its unit, so you can never paste it into a report as euros by accident.

## What the checker catches

Every program is checked before it runs. Here `value` is zloty and the fee is in euros:

<!-- no-run -->
```sinew
show in_pln | derive with_fee = value + 2 eur
```

```text
error: column 'with_fee' adds different currencies, which never convert by themselves
 --> report.snw:1:22
  |
1 | show in_pln | derive with_fee = value + 2 eur
  |                      ^^^^^^^^^^^^^^^^^^^^^^^ convert with exchange rates: (… | to zl using rates)
```

No file is read and nothing is printed before this error, so a long script fails in a second instead of after minutes of work.

## Other units

Currencies are one kind of unit. Weights, times and distances work the same way, and they convert by themselves because their ratio never changes:

```sinew
unit kg
unit g = kg / 1000
price = 24 zl / 1 kg
show 250 g * price
```

See [Units and currencies](../reference/units.md) for everything units can do.

Next: [Cleaning messy data](clean-data.md).
