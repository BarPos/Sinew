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
| list | `[1, 2, 3]` | items of any kind |
| record | `{name: "Ada", age: 36}` | named fields |
| missing | `missing` | a value that is not there, such as a blank cell ([more](checks.md#missing-values)) |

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

`=` binds a name to a value. A name is bound once in a program: binding it again is an error, so a value never changes under you. Pick a new name instead (`sales`, then `paid`, then `monthly`). In the REPL a name can be bound again. A name you bind hides a built-in function with the same name, such as `count` or `sum`, so pick names that are not functions.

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
| `text`, `bool`, `date`, `datetime` | the value of that kind |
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
| `== != < <= > >=` | comparisons; numbers, text, dates and periods compare in their natural order |
| `in` | is in a list |
| `and`, `or`, `not` | logic |
| `is missing`, `is not missing` | tests for a missing value |
| `\|` | the pipe |

From loosest to tightest: `|`, `or`, `and`, `not`, comparisons and `in`, `+ -`, `* / %`, unary `-`, then member access, indexing and calls. `not` binds looser than comparisons, so `not a == b` means `not (a == b)`.

Adding a number to a date adds days, and subtracting two dates gives the days between them.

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

A block (`do … end`) can hold several lines; its value is the value of the last one. `else if` chains another test. Sinew has no loops: work on many values with table verbs, or with a function piped over a list.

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

Names can use letters from any language, digits and `_`, and start with a letter or `_`.
