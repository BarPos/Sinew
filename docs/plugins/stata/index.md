---
title: Stata
parent: Plugins
nav_order: 10
has_children: true
---

# Stata (.dta)

The `stata` plugin adds `read dta`, which reads Stata data files from Stata 8 to Stata 18, with their value labels and variable labels. No copy of Stata is needed.

## Install

In a project:

```sh
sinew add stata
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

<!-- no-run -->
```sinew
use stata

people = read dta "data/people.dta"
show people | select id, age, name, region, born as table
```

```text
people · 3 rows × 5 columns · from dta:people.dta
    id      age  name   region  born
number   float?  text   text    date?
------  -------  -----  ------  ----------
     1     34.0  Ada    north   1990-01-05
     2  missing  Grace  south   1985-02-01
     3     51.0  Zoë    north   missing
```

`region` is stored as numbers with a value label, so it reads as the labels. `born` has a `%td` format, so it reads as dates. Stata's missing values (`.`, `.a` to `.z`) are missing.

The labels describing each variable come from `stata.labels`:

<!-- no-run -->
```sinew
use stata
print(stata.labels("data/people.dta"))      # {age: "Age in years"}
```

## What you get

- `.dta` formats 113 to 119: Stata 8 to 18, including `strL` long strings and files with more than 32,767 variables.
- `labels: false` to get the codes behind the value labels.
- `stata.labels(file)`, the variable labels as a record.
- `%td` variables as dates, `%tc` and `%tC` variables as datetimes.
- `as { … }` to declare column types.

## Next

- [Stata guide](guide.md): labels or codes, dates, missing values and older files.
- [Stata reference](reference.md): formats, the type mapping and the messages.
