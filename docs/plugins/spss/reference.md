---
title: SPSS reference
parent: SPSS
grand_parent: Plugins
nav_order: 2
---

# SPSS reference
{: .no_toc }

1. TOC
{:toc}

## read sav

<!-- no-run -->
```sinew
use spss
read sav "file.sav"
read sav "file.zsav"
read sav "file.sav" with { labels: false }
read sav "file.sav" with { encoding: "windows-1250" }
read sav "file.sav" as { income: dec(2) }
```

| Option | Value | Default |
| --- | --- | --- |
| `labels` | `true` to read labelled values as their labels, `false` for the stored codes | `true` |
| `encoding` | the encoding of names, labels and text | the encoding the file records, else its code page, else UTF-8 |

## spss.labels

`spss.labels(file)` returns the variable labels as a record of name → label, such as `{satisfaction: "How satisfied are you?"}`. Variables without a label are left out. Its path starts from the folder `sinew` runs in.

## Files

| File | Read |
| --- | --- |
| `.sav`, uncompressed | yes |
| `.sav`, bytecode-compressed (the default in SPSS) | yes |
| `.zsav`, zlib-compressed | yes |
| big-endian files from old Unix and mainframe SPSS | yes |
| SPSS portable files (`.por`) | no |

## Types

| SPSS variable | Sinew value |
| --- | --- |
| numeric | number, exact, up to 15 significant digits |
| string, any length (long strings over 255 bytes are joined back together) | text, trailing spaces removed |
| a date format: `DATE`, `ADATE`, `EDATE`, `SDATE`, `JDATE`, `MOYR`, `QYR`, `WKYR` | date |
| `DATETIME`, `YMDHMS` | datetime |
| `TIME`, `DTIME`, `WKDAY`, `MONTH` | the stored number |
| system-missing | missing |
| a user-missing value or range declared for the variable | missing |
| an empty string, or a user-missing string | missing |

Variable names are the long names (up to 64 characters), not the eight-character short names of old files. With labels on, every value of a variable that has value labels is replaced by its label; values without one are written as their number in text, and the column is then text.

## Messages

| Message | Means |
| --- | --- |
| `file not found: …` | the path does not lead to a file; see [Paths](../using-plugins.md#paths) |
| `this is not an SPSS .sav file` | the file is something else, such as a `.por` portable file or an Excel export |
| `this SPSS file format is not supported` | the file starts like an SPSS file but is a kind the plugin does not know |
| `… ends early; the file may be cut off` | the file was not copied whole |
| `the data ends in the middle of a case; the file may be cut off` | the same, found in the data |
| `the file's value labels are damaged` | the labels part of the file cannot be read |
| `the file has an unknown record type … at byte …` | the file is damaged, or from a tool that writes non-standard files |
| `option 'labels' must be true or false` | write `labels: false` |
| `read sav has no option '…'; options: labels, encoding` | the option is misspelt |

## Limits

- `.sav` files cannot be written.
- Portable files (`.por`) are not read; open them in SPSS or PSPP and save them as `.sav`.
- Weights, splits, filters, documents and multiple response sets stored in the file are ignored; apply them in Sinew.
