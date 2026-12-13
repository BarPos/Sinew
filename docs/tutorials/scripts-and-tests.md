---
title: A script with arguments and tests
parent: Tutorials
nav_order: 4
---

# A script with arguments and tests
{: .no_toc }

A report that only works on one file is a one-off. In this tutorial you turn it into a tool: it takes the file and options on the command line, explains itself with `--help`, asks when something is missing, and has tests that run with `sinew test`.

1. TOC
{:toc}

## Start from a working report

`best.snw` lists the best customers of the paid orders:

```sinew
unit zl = currency "PLN"
sales = read csv "data/sales.csv" as { amount: zl dec(2), date: date }

best =
  sales
  | where status == "paid"
  | group by customer
  | summarize total = sum(amount), orders = count()
  | top 3 by total

show best as table
```

```text
customer    total  orders
text           zl  number
--------  -------  ------
Ben       2613.29       7
Eve       2202.90       3
Dev       1703.53       4
```

## Add arguments

The file name, the status and the number of customers are choices the person running the script should make. Declare them in an `args` block, which must come first:

```sinew
args do
  file: path = "data/sales.csv"   # the sales export to read
  status: text = "paid"           # which orders to count
  top: int = 3                    # how many customers to list
end

unit zl = currency "PLN"
sales = read csv file as { amount: zl dec(2), date: date }

best =
  sales
  | where status == $status
  | group by customer
  | summarize total = sum(amount), orders = count()
  | top top by total

show best as table
```

Each line is `name: type = default`, and the comment becomes the help text. Inside a verb a bare name is a column, so `status == $status` compares the column with the argument: `$` always means a variable.

Run it with arguments after `--`:

```sh
sinew run best.snw -- --top 2 --status refunded
sinew run best.snw -- data/archive.csv          # positional, in the order declared
```

Arguments are converted and checked before anything runs: `--top two` stops with an error that says `top` is an `int`.

## Help for free

```sh
sinew run best.snw --help
```

```text
Usage: sinew run best.snw -- [--file <path>] [--status <text>] [--top <int>]

Arguments:
  --file <path>    default "data/sales.csv"  the sales export to read
  --status <text>  default "paid"            which orders to count
  --top <int>      default 3                 how many customers to list

Give arguments by name in any order, or without names in the order above (flags only by name).
```

## Ask when something is missing

An argument without a default is required. It can instead ask the person running the script:

<!-- no-run -->
```sinew
args do
  file: path ask "Which export?"
  since: date = today() - 30      # only orders after this date
end
```

`ask`, `confirm` and `choose` also work anywhere in a script:

<!-- no-run -->
```sinew
if confirm("Save the chart?") do
  chart(best, x: customer, y: total) + bars() | save "out/best.svg"
end
```

Questions are only asked at a terminal. In CI, with piped input, or with `sinew run --no-input`, `ask` uses its default and `confirm` is false, so the same script runs unattended.

## Check before running

`sinew check` reads the script without running it. It finds syntax errors, misspelt names and columns, and units that do not fit, reading only the first lines of each CSV file for its column names:

```sh
sinew check best.snw
```

```text
best.snw: ok
```

## Write tests

`sinew test` runs every `.snw` file in the `tests/` folder of your project. There are two kinds of test, and you can mix them.

**Checks.** A test file without a `.out` file passes when it runs without an error. Write it with `expect`:

```sinew
unit zl = currency "PLN"
sales = read csv "data/sales.csv" as { amount: zl dec(2) }

paid = sales | where status == "paid"
expect count(paid) == 20
expect sum(paid.amount) == 10005.42 zl
expect paid.id is unique
```

**Golden tests.** A test file with a `.out` file next to it passes when it prints exactly what the `.out` file holds. Write the test, then let Sinew record its output:

```sh
sinew test --update      # writes tests/best-customers.out from the current output
sinew test               # from now on, compares against it
```

```text
ok    tests/best-customers.snw
ok    tests/paid-totals.snw

2 tests passed
```

When the output changes, the test fails and shows the first line that differs:

```text
FAIL  tests/best-customers.snw
      output differs from best-customers.out at line 5
      expected: Ben       2613.29
      actual:   Ben       2600.00
      if the new output is right: sinew test --update
```

Read the difference: if it is a bug, fix it; if the new output is right, run `sinew test --update` and commit the new `.out` file.

A test reads files relative to its own folder, so keep small sample files in `tests/data/`. Files next to a test feed it: `name.args` holds arguments (one per line), `name.input` answers to questions, and `name.stdin` piped input.

## Run it in CI

`sinew test` exits with code 1 when a test fails, so it works in any CI system. In GitHub Actions:

<!-- no-run -->
```yaml
- run: curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh -s -- --user
- run: ~/.local/bin/sinew test
```

That's the end of the tutorials. The [examples](../examples.md) have short answers to common questions, and the [reference](../reference/index.md) lists everything.
