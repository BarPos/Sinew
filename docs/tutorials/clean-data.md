---
title: Cleaning messy data
parent: Tutorials
nav_order: 3
---

# Cleaning messy data
{: .no_toc }

Real exports have blanks, duplicates and surprises. `survey.csv` is a small team survey with all three. You will find the problems, decide what to do with each, and make the script check that they stay fixed.

1. TOC
{:toc}

## Look first

```sinew
survey = read csv "data/survey.csv" as { submitted: date }
show survey
```

```text
survey · 9 rows × 6 columns · from survey.csv
    id  name  team       score    hours  submitted
number  text  text?    number?  number?  date
------  ----  -------  -------  -------  ----------
     1  Ada   red            8     12.5  2026-11-03
     2  Ben   blue     missing      9.0  2026-11-04
     3  Cleo  red            6  missing  2026-11-04
     4  Dev   green          9     14.0  2026-11-05
     5  Eve   blue     missing      7.5  2026-11-06
     6  Finn  green          7     10.0  2026-11-06
     6  Finn  green          7     10.0  2026-11-06
     7  Gus   red            5      8.0  2026-11-07
     8  Hana  missing        8     11.0  2026-11-08
```

Blank cells become `missing`, and the column's type gets a `?`: `number?` means "a number, or missing". Row 6 appears twice.

## Count what is missing

`count()` counts rows; `count(column)` counts the values that are there:

```sinew
show survey
  | summarize rows = count(), scores = count(score), hours = count(hours), teams = count(team) as table
```

```text
  rows  scores   hours   teams
number  number  number  number
------  ------  ------  ------
     9       7       8       8
```

Find the rows themselves with `is missing`:

```sinew
show survey | where score is missing | select id, name as table
```

```text
    id  name
number  text
------  ----
     2  Ben
     5  Eve
```

## Sinew will not guess

Try to average the scores:

<!-- no-run -->
```sinew
show mean(survey.score)
```

```text
error: the list has 2 missing values, so mean() needs to be told what to do with them
 --> clean.snw:1:11
  |
1 | show mean(survey.score)
  |           ^^^^^^^^^^^^ leave them out with mean(x, skip na), or fill them first: derive x = x | fill 0
```

Many tools silently skip blanks, or silently count them as zero, and the two give different answers. Sinew makes you choose:

- `skip na` leaves the missing values out: `mean(score, skip na)` is the average of the answers given.
- `fill` replaces them: `fill score = 0` treats a blank as a zero.

```sinew
show mean(survey.score, skip na)
show survey | fill score = 0 | summarize average = mean(score) as table
```

Which is right depends on what a blank means. Here a blank score means "did not answer", so skipping is right; a blank `hours` means "logged nothing", so zero is right.

## Find duplicates

```sinew
show survey
  | group by id
  | summarize copies = count()
  | where copies > 1 as table
```

```text
    id  copies
number  number
------  ------
     6       2
```

`distinct` removes rows that are exactly the same, keeping the first.

## Clean it

```sinew
clean = survey
  | distinct
  | fill team = "unknown", hours = 0

teams = clean
  | group by team
  | summarize people = count(), average = round(mean(score, skip na), 1), hours = sum(hours)
  | sort team
show teams as table
```

```text
team     people  average   hours
text     number  number?  number
-------  ------  -------  ------
blue          2  missing    16.5
green         2      8.0    24.0
red           3      6.3    20.5
unknown       1      8.0    11.0
```

The blue team's average is missing because neither of its members answered: there is nothing to average.

## Make the checks permanent

Once the data is clean, state what must stay true. Next month's export goes through the same script, and if it has the same problems the script says so:

```sinew
expect clean.id is unique
expect no missing in clean.team
warn no missing in clean.score
warn clean.submitted within last 12 months
```

`expect` stops the run (exit code 1) and lists the rows that break the rule. `warn` lists them on standard error and carries on. On the raw data, the first check fails like this:

<!-- no-run -->
```sinew
expect survey.id is unique
```

```text
expect failed: 2 of 9 rows of survey share a value with another row
 --> clean.snw:1:8
  |
1 | expect survey.id is unique
  |        ^^^^^^^^^^^^^^^^^^^
survey · 2 rows × 6 columns · from survey.csv
    id  name  team    score   hours  submitted
number  text  text   number  number  date
------  ----  -----  ------  ------  ----------
     6  Finn  green       7    10.0  2026-11-06
     6  Finn  green       7    10.0  2026-11-06
```

## Declare what may be missing

If a column must never be blank, say so when you read the file. A column declared without `?` stops the read at the first blank cell, with its line number:

<!-- no-run -->
```sinew
survey = read csv "data/survey.csv" as { score: number }
```

```text
error: survey.csv line 3: column 'score' is blank, but it is declared number, which is never missing
 --> clean.snw:1:42
  |
1 | survey = read csv "data/survey.csv" as { score: number }
  |                                          ^^^^^^^^^^^^^ declare it as number? to allow missing values
```

Declare it `number?` to allow blanks.

## Where did that number come from?

`explain` prints the history of a value: the file it came from (with a fingerprint of its content and when it was read) and every step on the way:

```sinew
explain clean.hours
```

```text
survey.csv  (sha256 534ee1ff8bc4…, read 2026-12-13 19:18, 9 rows)
  → distinct                               9 → 8 rows
  → fill team = "unknown", hours = 0       8 rows
  → column hours
```

`why` goes the other way: it finds the input rows behind one row of a result, with their line numbers in the file.

```sinew
why teams[3]
```

```text
3 input rows from survey.csv: lines 2, 4, 9 (of 9)
see them with: why teams[3] | show
```

Next: [A script with arguments and tests](scripts-and-tests.md).
