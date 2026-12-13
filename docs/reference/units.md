---
title: Units and currencies
parent: Reference
nav_order: 5
---

# Units and currencies

A number can carry a unit: `12.5 zl`, `3 h`, `250 g`. Units stop the classic spreadsheet mistakes: adding zloty to euros, or kilograms to hours, is an error, and it is found before any data is read.

## Declaring units

Every unit is declared once, with `unit`:

```sinew
unit kg                      # a base unit
unit g = kg / 1000           # a unit made from another one
unit h
unit min = h / 60
unit zl = currency "PLN"     # a currency, with its ISO code
unit eur = currency "EUR"
unit usd = currency "USD"
```

A number with a unit is written with a space between them: `12.5 zl`, `1_000 g`.

## Arithmetic

Adding, subtracting and comparing convert amounts that measure the same thing. The result is in the larger unit:

```sinew
show 250 g + 1 kg            # 1.25 kg
show 90 min > 1 h            # true
show 90 min + 1 h            # 2.5 h
```

Multiplying and dividing combine units, so a price per kilogram times a weight is money:

```sinew
price = 12 zl / 1 kg
show price                   # 12 zl/kg
show 250 g * price           # 3 zl
show 2 kg / 500 g            # 4: kilograms divided by kilograms have no unit
```

`round`, `floor`, `ceil`, `abs`, `clamp`, `sum`, `mean`, `min`, `max` and the other aggregates keep the unit:

```sinew
show round(2.345 kg, 2)
show [1 kg, 500 g, 250 g] | sum
```

Amounts that measure different things never mix. Each of these stops before the program runs:

<!-- no-run -->
```sinew
show 12 zl + 3 kg            # error: cannot add zl and kg: they measure different things
show 5 kg > 2                # error: cannot compare kg and number
weight: kg = 5 zl            # error: 'weight' is kg but this is an amount in zl
```

To drop a unit on purpose, divide by one of it: `2.5 kg / 1 kg` is the plain number `2.5`.

## Converting with `to`

`to` converts an amount to another unit of the same kind:

```sinew
show 1.5 h | to min          # 90 min
show 1200 g | to kg
show [1 kg, 2 kg] | to g     # works on lists too
```

## Currencies and exchange rates

Currencies never convert by themselves, because the rate depends on the day. Adding two currencies keeps both amounts apart until you convert them with `to … using rates`:

```sinew
show (10 zl + 5 eur | to zl using { EUR: 4.28, PLN: 1 })
```

The rates are a record, as above, or a table with a `currency` column (ISO codes) and a `rate` column (what one unit is worth in the base currency):

```sinew
rates = read csv "data/rates.csv"
show rates
show round((100 usd | to eur using rates), 2)
```

A mixed amount can only be converted; showing it or binding it to a name is an error that tells you to convert first.

### Rates from sinew.toml

A project can set its base currency and a rates file once, in `sinew.toml`. Then `to` needs no `using`:

<!-- no-run -->
```toml
[currency]
base = "PLN"
rates = "data/rates.csv"
```

<!-- no-run -->
```sinew
show 5 eur | to zl
```

## Units in types and columns

A unit is a type, alone or with a number type after it:

```sinew
weight: g dec(0) = 1.2345 kg     # converted on the way in, then rounded
show weight                      # 1235 g
```

Declare a column's unit when you read a file. The unit then follows the column through verbs and aggregates, and charts write it on the axis:

```sinew
sales = read csv "data/sales.csv" as { amount: zl dec(2) }
show sales | group by status | summarize total = sum(amount), biggest = max(amount) | sort status as table
```

Inside verbs, a column in zl only adds to other zl values:

```sinew
show sales | derive with_fee = amount + 2.50 zl | head 3 as table
```

`to` converts whole columns too:

```sinew
show sales | derive in_eur = (amount | to eur using rates) | select id, amount, in_eur | head 3 as table
```
