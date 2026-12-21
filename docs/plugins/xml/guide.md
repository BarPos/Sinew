---
title: XML guide
parent: XML
grand_parent: Plugins
nav_order: 1
---

# XML guide
{: .no_toc }

This guide shows how to get the table you want out of an XML file. It assumes the plugin is added (`sinew add xml`). The examples use [`orders.xml`](https://github.com/BarPos/SinewPackages/tree/main/sources/xml/tests), shown on the [XML page](index.md).

1. TOC
{:toc}

## Say which elements are rows

`read xml` guesses: it takes the element that repeats most under one parent. In a file with many orders and a few header fields, that is the orders. When the guess is wrong, for example when each order has more items than there are orders, name the element with `rows`:

<!-- no-run -->
```sinew
use xml
orders = read xml "data/orders.xml" with { rows: "order" }
```

A single name finds that element anywhere in the file. When the same name is used in two places, such as `<name>` for the shop and for each customer, give the path from the top instead:

<!-- no-run -->
```sinew
use xml
orders = read xml "data/orders.xml" with { rows: "shop/orders/order" }
same = read xml "data/orders.xml" with { rows: "orders/order" }      # the top element can be left out
```

A name that is not in the file stops with the names that are: `no <orderz> elements found; elements in the file: shop, name, orders, order, …`.

## Nested and repeated elements

Each row element is flattened into one record:

| In the XML | Column |
| --- | --- |
| `<order id="1">` | `id` |
| `<placed>2026-01-05</placed>` | `placed` |
| `<customer><name>Ada</name></customer>` | `customer_name` |
| `<total currency="EUR">12.50</total>` | `total_currency` and `total` |
| `<item>tea</item><item>cake</item>` | `item`, as `"tea, cake"` |
| text directly inside a row element that has no child elements | `value` |

A row that lacks an element that others have gets a missing value in that column. Columns appear in the order they are first met.

## Read the repeated parts as their own table

Joining repeated elements into one text, as `item` above, keeps one row per order. When you need one row per item instead, read the items as rows; their text goes in `value`:

<!-- no-run -->
```sinew
use xml
items = read xml "data/orders.xml" with { rows: "item" }
show items as table
```

```text
items · 3 rows × 1 column · from xml:orders.xml
value
text
------
tea
cake
coffee
```

To keep which order each item belongs to, split the joined column in Sinew instead:

<!-- no-run -->
```sinew
use xml
order_items = read xml "data/orders.xml"
  | select id, item
  | derive item = split(item, ", ")
  | unnest item
```

## Get the types right

Types are guessed from the text of each column, as for CSV: numbers, `true`/`false`, dates written `2026-01-05`, and datetimes such as `2026-01-05T10:30`. Codes with leading zeros, such as `007`, stay text, so they keep their zeros. Dates in other forms, such as `05.01.2026`, stay text; declare the type to check what you expect:

<!-- no-run -->
```sinew
use xml
orders = read xml "data/orders.xml" as { total: dec(2), placed: date }
```

## Read a header field

Fields that appear once, such as the shop's name, are not part of the rows. Read the element that holds them as a one-row table:

<!-- no-run -->
```sinew
use xml
shop = read xml "data/orders.xml" with { rows: "shop" } | select name
print(shop.name)
```

The one row also holds everything nested inside `<shop>`, joined into columns such as `orders_order_id`; `select` keeps what you need.
