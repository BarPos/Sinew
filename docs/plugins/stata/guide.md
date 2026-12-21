---
title: Stata guide
parent: Stata
grand_parent: Plugins
nav_order: 1
---

# Stata guide
{: .no_toc }

This guide covers what changes when a Stata dataset becomes a Sinew table: labels, dates and missing values. It assumes the plugin is added (`sinew add stata`); sample files are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/stata/tests).

1. TOC
{:toc}

## Labels or codes

In Stata, a categorical variable is usually stored as numbers with a value label that names each number. `read dta` gives you the names, which is what a report shows:

<!-- no-run -->
```sinew
use stata
people = read dta "data/people.dta"
print(people.region)                     # ["north", "south", "north"]
```

When you need the numbers, for a model or to match a codebook, turn the labels off:

<!-- no-run -->
```sinew
use stata
codes = read dta "data/people.dta" with { labels: false }
print(codes.region)                      # [0, 1, 0]
```

A value that has no label in its variable's label set is kept as its number, written as text, because a column holds one type. Reading both and joining them by row is the easiest way to keep both:

<!-- no-run -->
```sinew
use stata
named = read dta "data/people.dta" | select id, region
codes = read dta "data/people.dta" with { labels: false } | select id, region_code = region
both = named | join codes on id
```

## Variable labels

Variable labels are the longer descriptions Stata shows next to each name. `stata.labels` returns them as a record, for headings and a data dictionary:

<!-- no-run -->
```sinew
use stata
labels = stata.labels("data/people.dta")
print(labels.age)                        # Age in years
```

Variables without a label are left out of the record. The path starts from the folder `sinew` runs in.

## Dates

Stata stores dates as numbers and gives them meaning with a display format. The plugin turns the two common ones into Sinew values:

| Format | Stored as | Becomes |
| --- | --- | --- |
| `%td` (and the old `%d`) | days since 1 January 1960 | date |
| `%tc`, `%tC` | milliseconds since 1 January 1960 | datetime |

Other formats, such as `%tm` (months), `%tq` (quarters) and `%tw` (weeks), stay numbers, counted from 1960. Convert a monthly variable with date arithmetic, or generate a `%td` variable in Stata before saving.

## Missing values

Stata has 27 missing values: `.` and the extended ones `.a` to `.z`. All of them become missing in Sinew. When the difference matters, for example `.r` for "refused" and `.d` for "don't know", recode them in Stata to ordinary values with labels before exporting.

## Numbers

`byte`, `int` and `long` variables are exact numbers. `float` and `double` variables are floats, because that is how Stata stores them; Sinew shows them as floats and does not pretend they are exact. Round them, or declare a type, when you need exact sums:

<!-- no-run -->
```sinew
use stata
people = read dta "data/people.dta" | derive score = round(score, 2)
```

## Files from older Stata

Files saved by Stata 14 and later are UTF-8. Files from Stata 13 and earlier have no encoding of their own, and the plugin reads them as Windows-1252, which suits Western European data. For other languages, give the encoding the data was typed in:

<!-- no-run -->
```sinew
use stata
old = read dta "data/survey-2012.dta" with { encoding: "windows-1250" }
```

Files from before Stata 8 (format 112 and older) are not read. Open them in a current Stata and save them again, or `saveold` them as version 13.
