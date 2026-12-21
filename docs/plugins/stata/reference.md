---
title: Stata reference
parent: Stata
grand_parent: Plugins
nav_order: 2
---

# Stata reference
{: .no_toc }

1. TOC
{:toc}

## read dta

<!-- no-run -->
```sinew
use stata
read dta "file.dta"
read dta "file.dta" with { labels: false }
read dta "file.dta" with { encoding: "windows-1250" }
read dta "file.dta" as { id: int }
```

| Option | Value | Default |
| --- | --- | --- |
| `labels` | `true` to read labelled values as their labels, `false` for the stored codes | `true` |
| `encoding` | the encoding of text in files from Stata 13 and earlier | Windows-1252 |

Files from Stata 14 and later (formats 118 and 119) are always UTF-8, and `encoding` does not change them.

## stata.labels

`stata.labels(file)` returns the variable labels as a record of name → label, such as `{age: "Age in years"}`. Variables without a label are left out. Its path starts from the folder `sinew` runs in.

## Formats

| Format | Written by |
| --- | --- |
| 113 | Stata 8 and 9 |
| 114 | Stata 10 and 11 |
| 115 | Stata 12 |
| 117 | Stata 13 |
| 118 | Stata 14 to 18 |
| 119 | Stata 15 to 18, for more than 32,767 variables |

Both byte orders are read.

## Types

| Stata storage | Sinew value |
| --- | --- |
| `byte`, `int`, `long` | number, exact |
| `float`, `double` | float |
| `str1` to `str2045` | text |
| `strL` | text |
| a `%td` or `%d` format | date |
| a `%tc` or `%tC` format | datetime (leap seconds of `%tC` are not counted) |
| other `%t` formats (`%tm`, `%tq`, `%tw`, `%th`, `%ty`) | the stored number |
| `.`, `.a` to `.z` | missing |
| an empty string | missing |

With labels on, every value in a variable with a value label set is replaced by its label; values without one are written as their number in text. The column is then text.

## Messages

| Message | Means |
| --- | --- |
| `file not found: …` | the path does not lead to a file; see [Paths](../using-plugins.md#paths) |
| `Stata format 112 (before Stata 8) is not supported; save the file again in a newer Stata` | the file is too old |
| `Stata format … is not supported; this reader knows 113 to 119` | the file is from a newer Stata than the plugin knows |
| `this is not a Stata .dta file` | the file is something else |
| `… ends early; the file may be cut off` | the file was not copied whole |
| `the file is not a valid .dta file: expected <…> at byte …` | the file is damaged |
| `option 'labels' must be true or false` | write `labels: false` |
| `read dta has no option '…'; options: labels, encoding` | the option is misspelt |

## Limits

- `.dta` files cannot be written.
- Notes, characteristics and the sort order stored in the file are ignored.
- Value labels apply to whole numbers only, as in Stata.
