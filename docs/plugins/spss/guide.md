---
title: SPSS guide
parent: SPSS
grand_parent: Plugins
nav_order: 1
---

# SPSS guide
{: .no_toc }

This guide turns a survey saved as SPSS into a summary. It assumes the plugin is added (`sinew add spss`); sample files are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/spss/tests).

1. TOC
{:toc}

## Labels or codes

Survey answers are stored as codes (1, 2, 3…) with value labels ("Not at all", "Somewhat", "Very"). `read sav` gives you the labels, so tables and charts read naturally:

<!-- no-run -->
```sinew
use spss
survey = read sav "data/survey.sav"
show survey | count by satisfaction as table
```

For averages, or to keep the order of a scale, read the codes:

<!-- no-run -->
```sinew
use spss
codes = read sav "data/survey.sav" with { labels: false }
show codes | summarize mean_satisfaction = mean(satisfaction, skip na)
```

A value with no label in its variable's labels is written as its number, in text, because a column holds one type.

## Question texts

Variable labels usually hold the question. Use them for headings:

<!-- no-run -->
```sinew
use spss
questions = spss.labels("data/survey.sav")
print(questions.satisfaction)            # How satisfied are you?
```

Variables without a label are left out of the record. The path starts from the folder `sinew` runs in.

## Missing values

SPSS has two kinds of missing value, and both become missing:

- **System-missing**: an empty cell, shown as `.` in SPSS.
- **User-missing**: codes the file declares as missing for a variable, such as 98 "Don't know" and 99 "Refused", given as single values or as a range.

Sinew never leaves missing values out silently: `mean(satisfaction)` stops and asks, and `mean(satisfaction, skip na)` leaves them out, as SPSS does. When you need to count refusals, read the file in SPSS or PSPP and clear the user-missing setting for that variable before saving; then they are ordinary values with labels.

## Dates

SPSS stores dates as seconds since 14 October 1582 and gives them meaning with a format. Variables with a date format (`DATE`, `ADATE`, `EDATE`, `SDATE`, `JDATE`, `MOYR`, `QYR`, `WKYR`) become dates; `DATETIME` and `YMDHMS` become datetimes. `TIME` and `DTIME` stay numbers of seconds.

## Numbers

Every SPSS number is stored as a double. The plugin turns them into exact numbers with up to 15 significant digits, so `1250.5` stays `1250.5` rather than becoming `1250.4999…`. Declare a scale for money:

<!-- no-run -->
```sinew
use spss
survey = read sav "data/survey.sav" as { income: dec(2) }
```

## A survey summary

<!-- no-run -->
```sinew
use spss

survey = read sav "data/survey.sav"
questions = spss.labels("data/survey.sav")

answers = survey
  | where satisfaction is not missing
  | count by satisfaction

show answers as table
chart(answers, x: satisfaction, y: n) + bars() | title questions.satisfaction | save "out/satisfaction.svg"
```

## Text in other languages

Files from SPSS 16 and later record their encoding, and the plugin uses it. Older files, and files from some other tools, may name a code page or none; text then reads as Windows-1252 or UTF-8. When letters come out wrong, give the encoding:

<!-- no-run -->
```sinew
use spss
old = read sav "data/survey-2005.sav" with { encoding: "windows-1250" }
```
