---
title: Fixed-width text
parent: Plugins
nav_order: 8
has_children: true
---

# Fixed-width text

The `fixed-width` plugin adds `read fwf`, which reads text files whose columns are lined up by position instead of separated by commas: bank statements, payroll exports, mainframe and COBOL extracts, and reports printed to a file.

## Install

In a project:

```sh
sinew add fixed-width
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)). In scripts it is used as `fixed_width`, with `_`.

## Five-minute start

Given `bank.txt`, with a title line and columns lined up with spaces:

```text
BANK EXPORT 2026-03

ACCOUNT   AMOUNT  BOOKED      NAME
A001       12.50  2026-01-05  Ada Lovelace
A002     1250.00  2026-01-06  Grace Hopper
A003       -3.25  2026-01-07  Alan Turing
```

<!-- no-run -->
```sinew
use fixed_width

bank = read fwf "data/bank.txt" with { skip: 1 }
show bank
```

```text
bank · 3 rows × 4 columns · from fwf:bank.txt
ACCOUNT   AMOUNT  BOOKED      NAME
text      number  date        text
-------  -------  ----------  ------------
A001       12.50  2026-01-05  Ada Lovelace
A002     1250.00  2026-01-06  Grace Hopper
A003       -3.25  2026-01-07  Alan Turing
```

`skip: 1` drops the title. The plugin found the columns by itself, from the blank gutters that run down every line, and took the names from the first line. The empty line was ignored.

## What you get

- Columns found from the gutters, or given by `widths` or by exact `columns` positions.
- `skip` for title lines, `header` for files without names, `decimal: ","` for numbers written `12,50`.
- `encoding` for files from older systems, such as `"windows-1250"` or `"ibm852"`.
- Types guessed as for CSV, with codes such as `00042` kept as text.

## Next

- [Fixed-width guide](guide.md): files with and without gutters, record layouts, decimal commas and encodings.
- [Fixed-width reference](reference.md): every option, the rules for types and the messages.
