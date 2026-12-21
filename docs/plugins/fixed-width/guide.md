---
title: Fixed-width guide
parent: Fixed-width text
grand_parent: Plugins
nav_order: 1
---

# Fixed-width guide
{: .no_toc }

Fixed-width files come in two kinds: ones made for people, with spaces between the columns, and ones made for machines, where the columns touch. This guide covers both. It assumes the plugin is added (`sinew add fixed-width`); the sample files are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/fixed-width/tests).

1. TOC
{:toc}

## Files with gutters

When at least one blank character separates every pair of columns on every line, `read fwf` finds the columns by itself, as on the [first page](index.md):

<!-- no-run -->
```sinew
use fixed_width
bank = read fwf "data/bank.txt" with { skip: 1 }
```

Each column reaches from the end of the column before it to the start of the next, so right-aligned numbers and left-aligned text both keep all their characters. Values are trimmed.

If one line breaks the pattern, for example a name that runs into the next column, the two columns merge. Give the widths instead.

## Files without gutters

Machine files are described by a record layout, usually a table from the system that wrote them:

| Field | Positions | Meaning |
| --- | --- | --- |
| account | 1–4 | account number |
| cents | 5–12 | amount in cents, zero-padded |
| month | 13–18 | year and month, `YYYYMM` |

```text
A00100001250202601
A00200000325202602
```

Copy the positions into `columns`. They are counted from 1 and include both ends, as layouts write them:

<!-- no-run -->
```sinew
use fixed_width

packed = read fwf "data/packed.txt" with { columns: { account: "1-4", cents: "5-12", month: "13-18" } }
  | derive amount = parse_number(cents) / 100

show packed as table
```

```text
packed · 2 rows × 4 columns · from fwf:packed.txt
account  cents      month  amount
text     text      number  number
-------  --------  ------  ------
A001     00001250  202601   12.50
A002     00000325  202602    3.25
```

`cents` stays text because it is zero-padded; `parse_number` turns it into a number. Positions can skip parts of a line you do not need, and a one-character field is written `"7"`.

When the layout gives lengths instead of positions, use `widths` and `names`. The fields are taken one after the other from the start of the line, and anything after the last one is ignored:

<!-- no-run -->
```sinew
use fixed_width
packed = read fwf "data/packed.txt" with { widths: [4, 8, 6], names: ["account", "cents", "month"] }
```

With `columns`, or with `names`, the first line is data. Add `header: true` when the file still has a line of names to skip.

## Numbers with a decimal comma

Files from much of Europe write `1250,00`. Say so with `decimal`:

<!-- no-run -->
```sinew
use fixed_width
pl = read fwf "data/wyciag.txt" with { decimal: "," }
```

Thousands separators are not part of a number, so `1 250,00` or `1.250,00` stays text. Read such a column as text and convert it with `parse_number(x, "pl")` or `parse_number(x, "de-DE")`.

## Dates in other forms

Only dates written `2026-01-05` are recognised as dates. A date written `20260105` is read as a number, and `05.01.2026` as text. Convert them after reading; interpolation turns a number back into its digits:

<!-- no-run -->
```sinew
use fixed_width
pl = read fwf "data/wyciag.txt" with { decimal: "," }
  | derive day = parse_date("{DAY}", "yyyyMMdd")
```

## Encodings

Files are read as UTF-8 unless you say otherwise. Exports from older Windows or DOS systems often use a code page; give it with `encoding`:

<!-- no-run -->
```sinew
use fixed_width
old = read fwf "data/export.txt" with { encoding: "windows-1250" }    # Central European Windows
dos = read fwf "data/dos.txt" with { encoding: "ibm852" }              # Central European DOS
```

When letters such as `ł` or `é` come out as `�` or two odd characters, the encoding is wrong.
