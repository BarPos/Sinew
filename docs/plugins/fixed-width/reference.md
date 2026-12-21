---
title: Fixed-width reference
parent: Fixed-width text
grand_parent: Plugins
nav_order: 2
---

# Fixed-width reference
{: .no_toc }

1. TOC
{:toc}

## read fwf

<!-- no-run -->
```sinew
use fixed_width
read fwf "file.txt"
read fwf "file.txt" with { skip: 2, decimal: ",", encoding: "windows-1250" }
read fwf "file.txt" with { widths: [10, 8, 12], names: ["account", "amount", "booked"] }
read fwf "file.txt" with { columns: { account: "1-10", amount: "11-18", booked: "19-30" } }
```

| Option | Value | Default |
| --- | --- | --- |
| `widths` | a list of column widths, in characters, taken from the start of the line | found from the gutters |
| `names` | a list of names for the columns of `widths` or the gutters | the first line |
| `columns` | a record of name → positions: `"11-18"` (from 1, both ends included) or `"7"` for one character | |
| `header` | `true` when the first line (after `skip`) holds the names | `true`, unless `names` or `columns` are given |
| `skip` | the number of lines to drop before the table | `0` |
| `decimal` | `"."` or `","`, the mark between whole and fraction | `"."` |
| `encoding` | the file's encoding, such as `"utf-8"`, `"windows-1250"`, `"iso-8859-2"`, `"ibm852"` | UTF-8 |

Give `columns`, or `widths` with or without `names`, but not both. `names` must have one name per column.

## How columns are found

Without `widths` or `columns`, a character position that is blank on every line (after `skip`, without empty lines) is a gutter, and the text between gutters is a column. Each column is then widened to reach the column on either side, so right-aligned and left-aligned values keep every character. A line shorter than the others has missing values at the end.

With `widths`, columns follow each other from the first character; characters after the last width are ignored. With `columns`, only the positions given are read, in any order, and may overlap.

Every value is trimmed of spaces. Empty lines are skipped everywhere, and a line with only spaces counts as empty.

## Names

Names come from `names`, the keys of `columns`, or the header line, sliced at the same positions as the data and trimmed. An empty name becomes `column1`, `column2`… by position, and a repeated name gets `_2`. Without any of these (`header: false` and no `names`), columns are `column1`, `column2`….

## Types

Each column's type is guessed from all its values:

| Every value in the column is | Type |
| --- | --- |
| a number: digits, an optional sign and one decimal mark | number, exact |
| `true` or `false`, in any case | bool |
| a date, `2026-01-05` | date |
| a datetime, `2026-01-05 10:30` or `2026-01-05T10:30:00` | datetime |
| anything else | text |

A number with more than one digit that starts with `0`, such as `00042`, is text, so codes and zero-padded fields keep their zeros; convert them with `parse_number`. Thousands separators make a value text too. Blank values are missing and do not count against a type.

## Messages

| Message | Means |
| --- | --- |
| `file not found: …` | the path does not lead to a file; see [Paths](../using-plugins.md#paths) |
| `names has 1 names for 2 columns` | `names` and `widths`, or `names` and the gutters, do not match |
| `widths must be whole numbers of characters, at least 1` | a width is 0, negative or a fraction |
| `column a: positions must be text such as "1-10", counted from 1` | a position in `columns` is not `"from-to"` or `"n"` |
| `give columns, or widths (with names), not both` | pick one way to give the columns |
| `decimal must be "." or ","` | other marks are not supported |
| `unknown encoding '…'; try "utf-8" or "windows-1250"` | the encoding's name is wrong |
| `read fwf has no option '…'; options: widths, names, columns, header, skip, decimal, encoding` | the option is misspelt |

## Limits

- Positions count characters, not bytes. In a UTF-8 file written by a system that counts bytes, a line with letters such as `ł` shifts the columns after it; read such files with their single-byte encoding instead.
- Tabs count as one character. Replace them with spaces first when a file mixes the two.
- Files with several kinds of record (a header record, detail records, a trailer) are read as one table; give `columns` for the detail records, then keep them with `where`.
