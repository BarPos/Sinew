---
title: ODS reference
parent: OpenDocument spreadsheets
grand_parent: Plugins
nav_order: 2
---

# ODS reference
{: .no_toc }

1. TOC
{:toc}

## read ods

<!-- no-run -->
```sinew
read ods "file.ods"
read ods "file.ods" with { sheet: "March", range: "B3:F40", header: true }
read ods "file.ods" as { revenue: dec(2) }
```

| Option | Value | Default |
| --- | --- | --- |
| `sheet` | the sheet's name, or its number counting from 1 | the first sheet |
| `range` | the cells to read, from the top-left to the bottom-right corner, such as `"B3:F40"` | from A1 to the last filled cell |
| `header` | `true` when the first row of the range holds the column names, `false` when it is data | `true` |

With `header: false`, or where a name cell is empty, columns are named by position: `A`, `B`, `C`… counted from the first column of the range when there is no header, and `column1`, `column2`… for empty name cells. Repeated names get `_2`, `_3`.

Empty rows and columns after the last filled cell are dropped. Empty rows between filled ones are kept, as rows of missing values; remove them with `where`.

## ods.sheets

`ods.sheets(file)` returns the names of the sheets as a list of text, in the order of their tabs. Its path starts from the folder `sinew` runs in.

## Types

The plugin reads the value type the spreadsheet stores for each cell:

| Cell | Sinew value |
| --- | --- |
| number | exact number |
| percentage | exact number, as a fraction: `25 %` is `0.25` |
| currency | exact number, without the currency |
| date | date |
| date with a time | datetime |
| time | text, such as `14:30:00` |
| boolean | bool |
| text | text |
| empty | missing |
| formula | the value it last calculated, by the same rules |
| covered by a merged cell | missing; the merged cell's value is in its top-left cell |

Each column then gets one type. Numbers with dates or bools, or anything with text, make a text column; dates with datetimes make a datetime column. A column of whole numbers is still a number column: declare `as { orders: int }` to check that they are whole.

## Messages

| Message | Means |
| --- | --- |
| `file not found: …` | the path does not lead to a file; see [Paths](../using-plugins.md#paths) |
| `… is not an OpenDocument spreadsheet (.ods); a .fods or .xlsx file needs another reader` | the file is something else; read `.xlsx` files with Sinew's own `read xlsx` |
| `there is no sheet "…"; sheets: "Summary", "March"` | the sheet name is misspelt |
| `there is no sheet 9; the file has 2` | the sheet number is too big |
| `range "B3" is not a range such as "B3:F40"` | a range needs both corners |
| `option 'header' must be true or false` | write `header: false`, not `"no"` |
| `read ods has no option '…'; options: sheet, range, header` | the option is misspelt |
| `the sheet has more than 1,048,576 rows` | the same limit as the office suites |

## Limits

- Flat OpenDocument files (`.fods`) are not read. Save them as `.ods`.
- Cell formatting, comments, charts and pictures are ignored.
- Formulas are not recalculated. A file saved by a program that does not store results shows those cells as missing; open and save it in LibreOffice first.
- `.ods` files cannot be written; `save "out/table.xlsx"` writes Excel files that LibreOffice opens.
