---
title: XML
parent: Plugins
nav_order: 7
has_children: true
---

# XML

The `xml` plugin adds `read xml`, which turns the repeated elements of an XML file into a table: one row per element, one column per attribute or child. It suits the XML that business systems export, such as orders, invoices, bank statements, product feeds and RSS.

## Install

In a project:

```sh
sinew add xml
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

Given `orders.xml`:

```xml
<shop xmlns="urn:example:shop">
  <name>Corner shop</name>
  <orders>
    <order id="1" status="paid">
      <placed>2026-01-05</placed>
      <customer><name>Ada</name><city>London</city></customer>
      <total currency="EUR">12.50</total>
      <item>tea</item>
      <item>cake</item>
    </order>
    <order id="2" status="open">
      <placed>2026-02-01</placed>
      <customer><name>Grace</name><city>New York</city></customer>
      <total currency="EUR">3.25</total>
      <item>coffee</item>
    </order>
  </orders>
</shop>
```

<!-- no-run -->
```sinew
use xml

orders = read xml "data/orders.xml"
show orders
```

```text
orders · 2 rows × 8 columns · from xml:orders.xml
    id  status  placed      customer_name  customer_city  total_currency   total  item
number  text    date        text           text           text            number  text
------  ------  ----------  -------------  -------------  --------------  ------  ---------
     1  paid    2026-01-05  Ada            London         EUR              12.50  tea, cake
     2  open    2026-02-01  Grace          New York       EUR               3.25  coffee
```

`read xml` found `<order>` by itself, because it is the element that repeats most. Attributes and children became columns, nested elements were named `parent_child`, the two `<item>` elements were joined, and each column's type was guessed from its text.

## What you get

- `read xml` with one option, `rows`, to say which element is a row when the guess is wrong.
- Columns named after attributes and elements, without namespaces.
- Numbers, bools, dates and datetimes guessed from the text as for CSV.
- `as { … }` to declare column types.

## Next

- [XML guide](guide.md): choosing rows, nested and repeated elements, and reading the parts of a file separately.
- [XML reference](reference.md): the rules for rows, columns and types, and the messages.
