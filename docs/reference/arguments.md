---
title: Arguments and questions
parent: Reference
nav_order: 10
---

# Arguments and questions
{: .no_toc }

A script can take arguments on the command line and ask the person running it for answers. Both are typed: a value that does not fit stops the run, or is asked again, before any data is read. The [scripts and tests tutorial](../tutorials/scripts-and-tests.md) builds a script step by step.

1. TOC
{:toc}

## The args block

`args do … end` declares the script's arguments. It comes first in the file. Each line is `name: type`, with an optional default after `=` or a question after `ask`; the comment at the end of the line becomes the help text.

<!-- no-run -->
```sinew
args do
  file: path                    # the export to read
  since: date = @2026-11-01     # first day to count
  top: int?                     # how many rows
  max_rows: int = 5             # written --max-rows on the command line
  verbose: bool = false         # say more
  region: text ask "Which region?"
end
```

| Declared as | Means |
| --- | --- |
| `name: type` | required |
| `name: type = value` | optional, with a default; the default can be any expression, such as `today() - 30` |
| `name: type?` | optional; `missing` when left out |
| `name: type ask "Question"` | asked at a terminal when left out ([questions](#questions)) |
| `name: bool = false` | a flag: `--verbose` alone sets it |

Arguments can be `text`, `path`, `int`, `number`, `dec(n)`, `float`, `bool`, `date` or `datetime`.

Everything after `--` on the command line goes to the script. Arguments are given by name in any order (`--top 3`, with `_` in the name written as `-`), or without names in the order they are declared. Flags are only given by name.

```sh
sinew run report.snw -- data/sales.csv --top 3 --verbose
sinew run report.snw -- --file data/sales.csv --since 2026-10-01
```

An unknown argument, a missing required one, or a value of the wrong type (`--top three`) stops the run with a message, before the rest of the script runs.

## Generated help

`--help` after the file prints help made from the `args` block:

```sh
sinew run report.snw --help
```

```text
Usage: sinew run report.snw -- <file> [--since <date>] [--top <int>] [--max-rows <int>] [--verbose] [--region <text>]

Arguments:
  --file <path>     required              the export to read
  --since <date>    default @2026-11-01   first day to count
  --top <int>       may be left out       how many rows
  --max-rows <int>  default 5             written --max-rows on the command line
  --verbose         default false         say more
  --region <text>   asks "Which region?"

Give arguments by name in any order, or without names in the order above (flags only by name).
```

## args.raw

A script without an `args` block gets its arguments unchecked, as a list of text in `args.raw`. With an `args` block, `args.raw` still holds the words exactly as they were given.

## Questions

| Function | Asks for |
| --- | --- |
| `ask("Question", type: int, default: 10)` | a value of the type; without `type:`, the type of the default, or text |
| `ask secret("Question")` | a [secret](projects.md#secrets); the typing is hidden |
| `confirm("Question", default: true)` | yes or no; Enter gives the default |
| `choose("Question", options, default: "b")` | one of a list, or of the values of a one-column table |
| `interactive()` | nothing: true when questions can be asked |

An answer that does not fit its type is explained and asked again. Enter accepts the default, shown in brackets.

<!-- no-run -->
```sinew
title  = ask("Report title", default: "Monthly sales")
rows   = ask("How many rows?", type: int, default: 10)
since  = ask("Start date", type: date)
region = choose("Region", ["North", "South", "East"])
if confirm("Save the chart?") do
  print("saving")
end
```

## Without a terminal

Questions are only asked at a terminal. In CI, when input is piped in, or with `sinew run --no-input`, nothing is asked:

| Question | Without a terminal |
| --- | --- |
| `ask`, `choose` | the default; without one, the run stops with a message naming the question |
| `confirm` | `false`, whatever the default |
| an argument with `ask` | treated as a required argument |

So a script that asks at a desk still runs unattended, and never waits for an answer that will not come. `interactive()` lets a script choose for itself, for example to print more when someone is watching.

## Piped input

`read csv stdin` reads a table piped into `sinew`:

```sh
cat data/sales.csv | sinew run totals.snw
```

<!-- no-run -->
```sinew
sales = read csv stdin
show sales | summarize total = sum(amount)
```

When input is piped, questions are not asked, since the pipe is not a person.
