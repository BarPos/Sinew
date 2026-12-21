---
title: XML reference
parent: XML
grand_parent: Plugins
nav_order: 2
---

# XML reference
{: .no_toc }

1. TOC
{:toc}

## read xml

<!-- no-run -->
```sinew
read xml "file.xml"
read xml "file.xml" with { rows: "order" }
read xml "file.xml" with { rows: "shop/orders/order" }
read xml "file.xml" as { total: dec(2) }
```

| Option | Value | Default |
| --- | --- | --- |
| `rows` | the element that is a row: a name, found anywhere, or a path of names from the top, joined with `/` | the element that repeats most |

## Which elements are rows

| `rows` | Rows are |
| --- | --- |
| not given | the children with the same name that appear most often under one parent; on a tie, the ones nearer the top |
| `"order"` | every `<order>` element, at any depth, in document order |
| `"shop/orders/order"` | the `<order>` children of `<orders>` children of the top element `<shop>` |
| `"orders/order"` | the same, when `orders` is not the top element's name: the path then starts below it |

## How a row becomes columns

| In the row element | Column |
| --- | --- |
| an attribute, `id="1"` | `id` |
| a child holding only text, `<placed>…</placed>` | `placed` |
| a child with children or attributes, `<customer><name>…` | `customer_name`, and so on for deeper levels |
| a child with attributes and text, `<total currency="EUR">12.50</total>` | `total_currency` and `total` |
| a name met more than once in a row | one column, its texts joined with `", "` |
| text directly inside a row element that has no child elements | `value` |
| an empty child, `<note/>` | an empty text, which is missing |

Namespaces are ignored: `<s:order>` is `order`, and namespace declarations are not columns. Text is trimmed. Columns appear in the order they are first met, and a row that lacks one has a missing value there.

## Types

Each column's type is guessed from all its texts, as for CSV:

| Every text in the column is | Type |
| --- | --- |
| a number, such as `12.50` or `-3` | number, exact |
| `true` or `false`, in any case | bool |
| a date, `2026-01-05` | date |
| a datetime, `2026-01-05T10:30`, `2026-01-05 10:30:00` or with seconds and fractions | datetime |
| anything else | text |

A number with more than one leading zero digit, such as `007`, is text, so codes keep their zeros. A trailing `Z` on a datetime is dropped. Declare types with `as { … }` to check them.

## Messages

| Message | Means |
| --- | --- |
| `file not found: …` | the path does not lead to a file; see [Paths](../using-plugins.md#paths) |
| `… is not well-formed XML: …` | the file is cut off or not XML; the message gives the line and position |
| `no <…> elements found; elements in the file: …` | the `rows` name is not in the file; the message lists up to 12 names that are |
| `<…> has no child elements to read as rows` | the file has only a top element, so there is nothing to repeat |
| `option 'rows' must be an element name such as "order", or a path such as "orders/order"` | `rows` must be text |
| `read xml has no option '…'; options: rows` | the option is misspelt |

## Limits

- The whole file is read into memory, so very large files (hundreds of megabytes) need that much memory.
- DTDs are ignored and external entities are never fetched.
- XPath expressions, such as conditions in `[…]`, are not supported in `rows`; filter with `where` after reading.
- Mixed content, where text and elements alternate inside one element, keeps only the text of the elements.
