---
title: A project with packages
parent: Tutorials
nav_order: 6
---

# A project with packages
{: .no_toc }

A single `.snw` file is enough for one report. When a report grows into something a team runs every month, make it a project: it gets a `sinew.toml` with its settings, packages that are pinned to exact versions, secrets kept out of the code, and tasks that CI can run. At the end you publish code of your own as a package that anyone can add.

1. TOC
{:toc}

## Create the project

```sh
sinew new project sales-report
cd sales-report
```

```text
Created project 'sales-report':
  sales-report/sinew.toml
  sales-report/src/main.snw
  sales-report/.gitignore
  sales-report/.env.example
Run it with: cd sales-report && sinew run
```

`sinew.toml` names the project and the file `sinew run` runs:

```toml
[project]
name    = "sales-report"
version = "0.1.0"
entry   = "src/main.snw"

[dependencies]

[tasks]
```

`.gitignore` already keeps out `.sinew/` (installed packages and build output) and `.env` files (secrets). Run the sample program to check that everything works:

```sh
sinew run
```

```text
Hello, Sinew!
true
```

Copy `sales.csv` from [`docs/data`](https://github.com/BarPos/Sinew/tree/main/docs/data) into a `data/` folder in the project.

## Add a package

The report needs VAT. Rather than write the arithmetic yourself, add `money-tools` from the [registry](https://github.com/BarPos/SinewPackages):

```sh
sinew add money-tools
```

```text
Adding money-tools
  downloading money-tools 0.1.0
  + money-tools 0.1.0
Use it with: use money_tools
```

Three things happened. `sinew.toml` gained a dependency with a version range:

```toml
[dependencies]
money-tools = "^0.1.0"
```

The package was unpacked into `.sinew/packages/money-tools/0.1.0/`, after its SHA-256 was checked. And `sinew.lock` was written, pinning the exact version and its hash:

```toml
# sinew.lock: written by sinew add, install and upgrade. Commit it; do not edit it by hand.
version = 1

[[package]]
name = "money-tools"
version = "0.1.0"
kind = "sinew"
url = "https://github.com/BarPos/SinewPackages/releases/download/money-tools-0.1.0/money-tools-0.1.0.zip"
sha256 = "6bdf5fe0c291c0906b0f8815203ecaae2a18f696817950cb4cfd1d6ff5f6ec26"
```

Commit `sinew.toml` and `sinew.lock`, never `.sinew/`.

## Use it

Replace `src/main.snw` with the report. `use` brings the package in; the list in brackets picks the names to use without the package's name in front:

<!-- no-run -->
```sinew
use money_tools (split_vat)

unit zl = currency "PLN"
sales = read csv "data/sales.csv" as { amount: zl dec(2), date: date }

expect sales.id is unique

monthly =
  sales
  | where status == "paid"
  | split_vat(amount)
  | group by month(date)
  | summarize gross = sum(amount), vat: zl dec(2) = sum(vat)

show monthly as table
monthly | save "out/monthly.csv"
```

```text
monthly · 3 rows × 3 columns · from sales.csv
month      gross        vat
month         zl  zl dec(2)
-------  -------  ---------
2026-09  2819.51     527.23
2026-10  3104.41     580.50
2026-11  4081.50     763.21
```

`split_vat` is an ordinary Sinew function that takes a table and a column, so it fits in the pipeline like any verb. Without the import list you would write `use money_tools` and `money_tools.split_vat(amount)`; `use money_tools as mt` gives a shorter name. `sinew check` reads the package too, so a misspelt package function is found before any data is read.

## Test it

Put tests in a `tests/` folder. A test file passes when every `expect` in it holds:

<!-- no-run -->
```sinew
# tests/vat.snw
use money_tools

expect money_tools.gross(100) == 123
expect money_tools.vat(123) == 23
```

A test that prints can also have a `.out` file with the expected output next to it; see [sinew test](../reference/checks.md#sinew-test).

## Add tasks

Name the commands you run often in `[tasks]`:

```toml
[tasks]
ci     = "check && test"
report = "run"
```

```sh
sinew task ci
```

```text
> sinew check
src/main.snw: ok
> sinew test
ok    tests/vat.snw

1 test passed
```

`sinew task` alone lists them.

## Keep secrets out of the code

Sooner or later the report reads a database or calls a service that needs a password. Name the database in `sinew.toml`, with the password left as a placeholder:

```toml
[databases]
warehouse = "${WAREHOUSE_URL}"
```

and put the value in `.env`, which is never committed:

```sh
# .env
WAREHOUSE_URL=postgres://reports:s3cret@db.example.com/warehouse
```

Code reads `read sql warehouse "select …"`, or `secret("NAME")` for any other secret. A secret's value is never printed, saved or shown by `explain`: it appears as `****`. List the names, without values, in `.env.example`, so a teammate knows what to set. `sinew secrets check` says what is missing, and where each secret is used:

```text
$ sinew secrets check
  WAREHOUSE_URL  MISSING                         used in [databases] warehouse
1 secret is missing: add it to .env (see .env.example) or set the environment variable.
```

In CI, set secrets as environment variables; they win over `.env` files.

## On another computer, and in CI

A teammate clones the repository and runs:

```sh
sinew install
sinew run
```

`sinew install` downloads exactly what `sinew.lock` lists, and checks every archive against its SHA-256. Without it, `sinew run` stops at the `use` line with a hint to run `sinew install`.

In CI, use `--locked`, which fails if `sinew.lock` is missing or does not match `sinew.toml`, so nothing changes behind your back. A GitHub Actions workflow:

```yaml
name: report
on: [push, pull_request]
jobs:
  check:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - name: Install sinew
        run: |
          curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh -s -- --user --no-modify-path
          echo "$HOME/.local/bin" >> "$GITHUB_PATH"
      - run: sinew install --locked --yes
      - run: sinew task ci
```

When a new version of a package comes out, `sinew upgrade` moves to the newest version the range in `sinew.toml` allows and rewrites the lock. Review the change and commit it.

## Publish a package of your own

Say the team has functions every report needs. Make them a package that any project can add with `sinew add`. The quickest way is the template at [github.com/BarPos/SinewCustomPackage](https://github.com/BarPos/SinewCustomPackage):

1. Click **Use this template** on GitHub and create a repository, say `your-name/sales-helpers`.
2. In its `sinew.toml`, set `name = "sales-helpers"`, a `description` and a `licence`.
3. Put your functions in `src/lib.snw`. Everything at top level is public, except names that start with `_`.
4. In `tests/`, change `use my_package` to `use sales_helpers` and test your functions. Run `sinew test`.
5. Tag a version and push the tag:

   ```sh
   git tag v0.1.0
   git push origin v0.1.0
   ```

The template's release workflow runs the tests, packs the package with `sinew pack`, and creates a GitHub release with the archive attached. Now any project can use it:

```sh
sinew add your-name/sales-helpers
```

In `sinew.toml` the dependency names its repository: `sales-helpers = { github = "your-name/sales-helpers", version = "^0.1.0" }`. The lock records the archive's SHA-256, which GitHub publishes for every release asset.

While you work on the package, a project next to it can use it from the folder, without publishing:

```sh
sinew add sales-helpers --path ../sales-helpers
```

A package that many people would find useful can go into the registry instead, so that `sinew add sales-helpers` works without the owner's name: run `sinew pack` and open a pull request on [SinewPackages](https://github.com/BarPos/SinewPackages) with its entry. See [Publishing](../reference/packages.md#publishing).

## What you learned

- `sinew new project` makes a project; `sinew.toml` names its entry, dependencies, tasks and databases.
- `sinew add` adds a package and pins it in `sinew.lock`; commit the lock, and run `sinew install --locked` in CI.
- `use pkg`, `use pkg as p` and `use pkg (a, b as c)` bring a package's names in.
- Secrets live in `.env` or environment variables, never in code, and always print as `****`.
- A package of your own can live in its own GitHub repository, started from the SinewCustomPackage template, and be added with `sinew add owner/repo`.

More: [Projects and settings](../reference/projects.md), [Packages and plugins](../reference/packages.md).
