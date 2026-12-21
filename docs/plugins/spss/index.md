---
title: SPSS
parent: Plugins
nav_order: 11
has_children: true
---

# SPSS (.sav, .zsav)

The `spss` plugin adds `read sav`, which reads IBM SPSS Statistics data files, compressed or not, with their value labels, variable labels and missing values. Files exported by PSPP, Qualtrics, SurveyMonkey, LimeSurvey and other survey tools in SPSS format work too. No copy of SPSS is needed.

## Install

In a project:

```sh
sinew add spss
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

<!-- no-run -->
```sinew
use spss

survey = read sav "data/survey.sav"
show survey | select id, satisfaction, income, name, born as table
```

```text
survey · 3 rows × 5 columns · from sav:survey.sav
    id  satisfaction   income  name   born
number  text?         number?  text   date?
------  ------------  -------  -----  ----------
     1  Not at all    1250.50  Ada    1990-01-05
     2  Very          missing  Grace  1985-02-01
     3  missing        980.25  Zoë    missing
```

`satisfaction` is stored as codes with value labels, so it reads as the labels. The third answer was a code the file declares as missing (such as "refused"), so it is missing. `born` has a date format, so it reads as dates.

The question text of each variable comes from `spss.labels`:

<!-- no-run -->
```sinew
use spss
print(spss.labels("data/survey.sav"))       # {satisfaction: "How satisfied are you?"}
```

## What you get

- `.sav` files, uncompressed or bytecode-compressed, and zlib-compressed `.zsav` files.
- Value labels applied, or `labels: false` for the codes.
- System-missing and user-missing values as missing.
- Date formats as dates, `DATETIME` as datetimes, and long variable names and long strings kept whole.
- `spss.labels(file)`, the variable labels as a record.

## Next

- [SPSS guide](guide.md): labels or codes, missing values, dates and a survey summary.
- [SPSS reference](reference.md): formats, the type mapping and the messages.
