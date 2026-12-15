---
title: The language
parent: Reference
nav_order: 1
---

# The language
{: .no_toc }

The parts of Sinew that every program uses: values, names, operators, functions and the pipe. Tables, charts and the rest build on these.

1. TOC
{:toc}

## Values

| Value | Written as | Notes |
| --- | --- | --- |
| number | `42`, `3.14`, `1_000_000` | an exact decimal, so `0.1 + 0.2 == 0.3` |
| number with a unit | `2 kg`, `19.99 zl` | see [units](units.md) |
| float | `float(2)` | a binary float, only when you ask for one |
| text | `"North"` | double quotes only; `{…}` fills in a value |
| bool | `true`, `false` | |
| date | `@2026-11-03` | |
| datetime | `@2026-11-03T14:05` | |
| duration | `90 min`, `3 h`, `2 days` | a span of time ([more](#durations)) |
| list | `[1, 2, 3]` | items of any kind |
| record | `{name: "Ada", age: 36}` | named fields |
| missing | `missing` | a value that is not there, such as a blank cell ([more](checks.md#missing-values)) |
| number with an error margin | `12.0 ± 0.4`, `12.0 +/- 0.4` | a measurement and its uncertainty ([more](#error-margins)) |
| function | `x => x * 2` | a function without a name ([more](#lambdas)) |

Tables, charts, reports, functions, units and secrets are values too: they can be bound to names, passed to functions and returned from them.

```sinew
xs = [10, 20, 30]
person = {name: "Ada", age: 36}
print(xs[1], xs[-1], len(xs))
print(person.name, person["age"])
print(20 in xs)
print(@2026-12-24 - @2026-12-13)
```

List positions start at 1, and `[-1]` is the last item. A record's fields are read with `.name`, or with `["name"]` when the name is in a variable.

### Text

Text interpolates anything in braces, and `\` starts an escape: `\n` (new line), `\t` (tab), `\"`, `\\`, `\{` and `\}`.

```sinew
name = "Ada"
print("Hello, {name}! Your name has {len(name)} letters.")
print("A brace: \{ and a quote: \"")
```

`+` does not join text and numbers; use interpolation instead: `"total: {x}"`.

## Names

`=` binds a name to a value. A name is bound once in a program: binding it again is an error, so a value never changes under you. Pick a new name instead (`sales`, then `paid`, then `monthly`). In the REPL a name can be bound again. A name you bind never hides a built-in function: after `|` and when called, as in `count = 3` and then `count(xs)`, a name that is not a function still means the built-in, and inside table verbs `sum()`, `count()` and the other aggregates are always the built-ins, even next to a function of your own with that name. `sinew check` and `sinew run` warn when a binding takes the name of a verb or an aggregate, such as `count = …`, since the code reads better with another name.

A type after the name converts the value and checks it:

```sinew
price: dec(2) = 10.005
copies: int = 3
print(price, copies)
```

| Type | Holds |
| --- | --- |
| `number` (or `decimal`) | an exact decimal |
| `dec(places)`, `dec(places, round: mode)` | a decimal rounded to `places`; modes are `nearest`, `even`, `up`, `down` and `zero` |
| `int` | a whole number |
| `float` | a binary float |
| `text`, `bool`, `date`, `datetime`, `duration` | the value of that kind |
| `list`, `record`, `function`, `secret` | the value of that kind |
| `path` | text that names a file, for [arguments](arguments.md) |
| `column` | a column name, for parameters of [your own verbs](verbs.md#your-own-verbs) |
| `any` | anything |

A `?` after a type, as in `text?`, allows a missing value. A unit before a number type gives it a unit: `kg dec(1)`.

Inside a table verb such as `where` or `derive`, a bare name means a column of the table. To use a variable there, write `$name`:

```sinew
sales = read csv "data/sales.csv" as { amount: dec(2), date: date }
amount = 500
show sales | where amount > $amount | summarize orders = count()
```

## Operators

| Operators | Meaning |
| --- | --- |
| `+ - * / %` | arithmetic; `/` never truncates (`7 / 2` is `3.5`); `%` is the remainder |
| `±` or `+/-` | a value with an error margin: `12.0 ± 0.4` |
| `== != < <= > >=` | comparisons; numbers, text, dates and periods compare in their natural order |
| `in` | is in a list |
| `and`, `or`, `not` | logic |
| `is missing`, `is not missing` | tests for a missing value |
| `\|` | the pipe |

From loosest to tightest: `|`, `or`, `and`, `not`, comparisons and `in`, `+ - ±`, `* / %`, unary `-`, then member access, indexing and calls. `not` binds looser than comparisons, so `not a == b` means `not (a == b)`.

Adding a number to a date adds days, and subtracting two dates gives the days between them. Subtracting two datetimes gives a [duration](#durations).

## if

`if` chooses between two values. It is an expression, so its result can be bound:

```sinew
n = 7
size = if n > 5 do "big" else "small" end
print(size)

if n % 2 == 1 do
  print("odd")
end
```

A block (`do … end`) can hold several lines; its value is the value of the last one. `else if` chains another test. Sinew has no loops: work on many values with table verbs, or with [`map` and `filter`](#lambdas) on a list.

## case

`case` chooses between many values: the first `when` whose condition is true gives the result, and `else` covers the rest. It replaces a long chain of `else if`:

```sinew
fn band(amount) = case
  when amount > 1000 do "big"
  when amount > 100 do "mid"
  else "small"
end

print(band(5), band(500), band(5000))
```

A branch can hold several lines, like a block. Without `else`, a `case` that matches nothing gives nothing, or a missing value inside a table verb, where `case` works per row:

```sinew
show sales | derive size = case when amount > 500 do "big" when amount > 100 do "mid" else "small" end
  | group by size
  | summarize orders = count() as table
```

`case` and `when` mean this only together, so both still work as names.

## Functions

`fn` defines a function, on one line with `=` or as a block:

```sinew
fn net(x) = x * 0.77

fn gross(x, rate = 23) do
  tax = x * rate / 100
  x + tax
end

print(net(100), gross(100), gross(100, rate: 8))
```

Parameters can have defaults (`rate = 23`) and types (`x: dec(2)`); a typed parameter rejects a value of another kind before the body runs. Arguments are given in order or by name (`rate: 8`). A function is defined before the lines that call it.

### Lambdas

`x => x * 2` is a function without a name; with several parameters, put them in parentheses: `(a, b) => a + b`. Lambdas are values, so they are passed to other functions, bound to names and returned from functions. They see the names around them.

`map` gives a list of each item passed through a function, and `filter` keeps the items for which a function gives `true`:

```sinew
xs = [1, 2, 3, 4, 5]
print(xs | map(x => x * 2))
print(xs | filter(x => x % 2 == 1))
print(xs | map(net))

fn adder(n) = x => x + n
print([1, 2] | map(adder(10)))
```

Written without parentheses after `|`, a lambda's body ends at the next `|`: `xs | map x => x * 2 | sum`. For tables, use `derive` and `where` instead.

## Error margins

`±` (or `+/-`, for keyboards without it) gives a number an error margin, such as the precision of a measurement. Arithmetic carries the margin along, treating the errors of different values as independent: for `+` and `-` the margins add in quadrature (`√(da² + db²)`), and for `*` and `/` their relative sizes do.

```sinew
unit kg
a = 12.0 ± 0.4
b = 3.0 ± 0.1
print(a + b, a * b, a / b)
print(2.5 kg ± 0.1 kg, (12.0 ± 0.4) * 2)
print(a.value, a.error)
```

A value prints with its margin rounded to two significant digits and the value to the same place, so `24.0 ± 0.5657` prints as `24.00 ± 0.57`. The margin takes the value's unit (`12 ± 0.4 kg` is in kilograms). Comparisons and sorting use the central value; `.value` and `.error` give the two parts.

In a table, `sum` and `mean` of a column with margins carry them too, and a [chart](charts.md) draws them as error bars. Other aggregates, such as `median`, need the central values: `median(x.value)`. Saved as [.xlsx](charts.md#saving), such a column becomes two: the value and its margin.

Because the errors are taken as independent, `a - a` is `0 ± 0.57`, not exactly zero: compute with each measurement once where you can.

## Durations

A number followed by a unit of time is a duration: `ms`, `s` (or `sec`, `second`, `seconds`), `min` (`minute`, `minutes`), `h` (`hour`, `hours`), `d` (`day`, `days`) and `week` (`weeks`). Durations add to datetimes and dates, and the difference of two datetimes is one:

```sinew
took = 90 min
print(took, took + 1 h, took * 2, 3 h > took)
start = @2026-12-14T09:00
print(start + took, @2026-12-14T17:30 - start, @2026-12-14 + 2 days)
print(took / 1 h, took / 1 min)
```

Dividing by a unit of time gives a plain number: `took / 1 h` is `1.5` hours. Adding whole days to a date gives a date; adding hours gives a datetime. A duration prints in its largest parts, such as `1 h 30 min` or `2 d 4 h`.

`sum`, `mean`, `median`, `min` and `max` work on durations, and a CSV column declared `duration` reads `1:30` (hours and minutes), `1:30:15`, `90 min` or `1 h 30 min`. `parse_duration(t)` reads the same forms from text.

When a program declares a unit with the same name, such as `unit h`, the name means that unit in the program and `3 h` is a quantity, as before.

## The pipe

`x | f(a, b)` is `f(x, a, b)`: the value on the left becomes the first argument. Pipelines read from top to bottom, which is how table code is written:

```sinew
print(100 | net)
print(split("a, b, c", ", ") | join(" / "))
```

`show`, `print`, `save`, `title` and every table verb take their input from the pipe the same way.

## Comments

`#` starts a comment, to the end of the line.

## Keywords

These words have a meaning of their own and cannot be used as names: `and`, `args`, `as`, `by`, `do`, `else`, `end`, `expect`, `false`, `fn`, `if`, `in`, `is`, `live`, `not`, `or`, `report`, `show`, `true`, `unit`, `use`, `warn`, `watch`, `where`.

Names can use letters from any language, digits and `_`, and start with a letter or `_`. `case`, `when`, `fill`, `from` and `to` have a meaning only in their places (`case when …`, and after `complete`), so they also work as names.
