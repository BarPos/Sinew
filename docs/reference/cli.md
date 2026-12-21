---
title: Command line
parent: Reference
nav_order: 14
---

# Command line

| Command | What it does |
| --- | --- |
| `sinew` or `sinew repl` | opens the REPL |
| `sinew run [file.snw] [-- arguments]` | runs a file, or the entry of the project in this folder |
| `sinew file.snw [-- arguments]` | the same as `sinew run file.snw` |
| `sinew run file.snw --help` | shows the arguments a script takes ([more](arguments.md#generated-help)) |
| `sinew run --env prod` | also reads secrets from `.env.prod` ([more](projects.md#secrets)) |
| `sinew run --snapshot [file.snw]` | runs a file and keeps a copy of everything it read, to replay later ([more](#snapshots-and-replay)) |
| `sinew run --replay <folder> [file.snw]` | runs a file on the inputs of a snapshot instead of the real files and databases ([more](#snapshots-and-replay)) |
| `sinew snapshots [--json]` / `sinew snapshots remove <folder>` | lists the snapshots of the project, newest first, or deletes one ([more](#snapshots-and-replay)) |
| `sinew sql [--json]` / `sinew sql tables <name> [--json]` / `sinew sql cache [--json]` / `sinew sql cache clear` | lists the databases under `[databases]`, the tables and columns of one, or the queries `read sql … cache` keeps ([more](#databases)) |
| `sinew run --refresh` | runs `read sql … cache` queries again instead of using their kept rows ([more](readers.md#caching-slow-queries)) |
| `sinew watch [file.snw] [-- arguments]` | runs a file, then redraws whenever a file or query it watches changes ([more](live.md#sinew-watch)) |
| `sinew serve [file.snw] [--port 4747] [--open]` | shows the file as a report in the browser at `http://localhost:4747`, and runs it again and reloads the page when it or a file next to it changes ([more](#sinew-serve)) |
| `sinew check [file.snw]...` | checks syntax, types and units without running; reads only the first lines of CSV files, for their column names. Without files, checks every file in the project's `src/` |
| `sinew fmt [file or folder]... [--check]` | lays out files in the standard style; `--check` changes nothing and fails when a file is not formatted ([more](#sinew-fmt)) |
| `sinew render notebook.snwnb [--to html\|md\|format] [-o file]` | runs a notebook and saves its text, code and outputs as one HTML or Markdown page, or in a format a plugin writes, such as PDF ([more](notebooks.md#running-a-notebook)) |
| `sinew lsp` | the language server, for editors: errors as you type, completion, hover, formatting, find references and rename ([more](../editors.md#language-server)) |
| `sinew mcp` | an MCP server for AI agents: run and check code in one session, look at names and tables, read the reference ([more](../editors.md#ai-agents)) |
| `sinew test [folder or file]... [--update]` | runs the tests in `tests/`: golden outputs and `expect` checks ([more](checks.md#sinew-test)) |
| `sinew new <kind> <name>` | creates a solution, project, package or plugin ([more](projects.md)) |
| `sinew task [name]` | runs a task from `[tasks]`, or lists them ([more](projects.md#tasks)) |
| `sinew build` | checks every file of the project and records them in `.sinew/build` |
| `sinew add <package>[@range]` | adds a dependency; `--path <folder>` for a project next to this one ([more](packages.md)) |
| `sinew add <owner/repo>[@range]` | adds a package from the releases of a GitHub repository, outside the registry ([more](packages.md#packages-from-github)) |
| `sinew remove <package>` | removes a dependency |
| `sinew install [--locked]` | installs exactly what `sinew.lock` lists |
| `sinew upgrade [package]...` | moves packages to the newest versions their ranges allow |
| `sinew packages [--offline] [--json]` | lists the dependencies with their pinned and newest versions ([more](packages.md#seeing-what-you-have)) |
| `sinew search [text] [--json]` | lists the packages in the registry, by name or description |
| `sinew pack [--registry folder] [--url address]` | builds a package archive and its registry entry ([more](packages.md#publishing)) |
| `sinew secrets check [--env name] [--json]` | lists the secrets the code uses and which are missing |
| `sinew secrets set NAME [--env name]` / `sinew secrets remove NAME [--env name]` | keeps a secret in the OS keychain for this project, or takes it out ([more](projects.md#in-the-keychain)) |
| `sinew update [--check]` | updates sinew itself to the latest release ([more](../install.md#update)) |
| `sinew --version`, `-v` | prints the version |
| `sinew --help`, `-h`, `sinew help` | lists the commands |

`add`, `install` and `upgrade` take `--yes` to allow plugins without asking, for CI.

`sinew watch` takes the same options as `sinew run`. At a terminal it shows a dashboard that redraws in place; with output redirected it appends each update. Ctrl+C stops it.

`sinew run --no-input` never asks questions: `ask` and `choose` use their defaults, `confirm` is false, and a question without a default stops the run ([more](arguments.md#without-a-terminal)).

`sinew run --help` and `sinew watch --help`, without a file, describe the command's own options.

## sinew serve

`sinew serve report.snw` runs the script as one report: what it shows, prints and writes with `text` becomes a page, with charts drawn as pictures and tables as tables. A script that shows a report of its own serves that report. The page is at `http://localhost:4747` (`--port` picks another port; `--open` opens it in the browser). When the script or any file in its folder changes, Sinew runs it again, and the page reloads by itself; when the run stops with an error, the page shows the error until the next save.

The server listens only on this computer. Questions take their defaults, as with `--no-input`, and `--env` and `-- arguments` work as with `sinew run`. Ctrl+C stops it.

## sinew fmt

`sinew fmt` rewrites `.snw` files in one layout, so that a diff shows only real changes:

- two spaces of indentation inside `do … end`, `case … end` and brackets that span lines; a line that starts with `|` and the lines after a line ending in `=` go one level in;
- one space around operators, after commas and colons, and inside `{ … }`; none inside `(…)` and `[…]`;
- `*`, `/` and `%` stay tight when they were written tight, as in `kg*m` or `zl/kg`;
- one blank line at most, none at the start or end, a newline at the end, and two spaces before a comment at the end of a line, unless the comments of a run of lines were lined up, which keeps them lined up.

Text inside strings and comments is never changed. A file with a syntax error is left alone, and the error is shown.

Without files, `sinew fmt` formats every `.snw` file of the project in this folder (or of this folder, outside a project), skipping `.sinew`. A folder argument formats the files under it. `sinew fmt --check` changes nothing: it lists the files it would change and exits with 1, for CI. `sinew fmt -` reads a script on standard input and writes it formatted to standard output, for editors.

## Snapshots and replay

`sinew run --snapshot report.snw` runs the report and keeps its inputs in `.sinew/snapshots/<date>-<time>-report` in the project (or in the current folder outside one):

- a copy of every file it read, stored by the SHA-256 of its content;
- the rows of every `read sql` query;
- piped input;
- the script's arguments and the time it ran.

`sinew run --replay .sinew/snapshots/20261215-091500-report` runs the report again on exactly that data. Reads come from the copies, no query is sent, and `today()` and `now()` return the time of the snapshot. The run gets the snapshot's arguments unless new ones follow `--`. Without a file, it runs the script the snapshot was taken of. Give a file to run a changed report on the old data, which is how you check that a fix changes only what it should.

`sinew snapshots` lists the snapshots of the project, newest first, with the script, the time, how many files and queries each kept and its size. `--json` gives the same as JSON (the folder, the script, `takenAt`, the arguments, the files read, the number of queries and piped inputs, and the size in bytes), for editors such as Sinew Studio. `sinew snapshots remove .sinew/snapshots/20261215-091500-report` deletes one; it refuses any folder that is not a snapshot in a `snapshots` folder.

A replay stops with an error when the script reads a file that the snapshotted run did not read, or sends a query (or parameters) that it did not send. Secrets and connection strings are never stored. The query is stored with the database as the script names it, so a replay needs no database and no secrets. `.sinew/` is in the `.gitignore` of new projects. Snapshots can hold real data, so share them as carefully as the data itself.

## Databases

`sinew sql` lists the databases the project names under `[databases]` in `sinew.toml`: the name, what it is (`postgres`, `sqlite`, or the scheme of the plugin that reads it, such as `duckdb`) and the connection as written there, with secrets left as `${NAME}`. A database whose secrets are not set says which ones are missing. Nothing is connected to.

`sinew sql tables clinic` connects to `clinic` and lists its tables and views with their columns and the database's own type names. It works for PostgreSQL (every schema but the system ones) and SQLite; for a database a plugin reads it says so, and you can still query it with `read sql`.

`sinew sql cache` lists the queries `read sql … cache` keeps in `.sinew/cache/sql`, newest first, with the database, the query, when and how many rows, and `sinew sql cache clear` deletes them. Rows kept by an older Sinew show no database or query.

With `--json`, each command writes the same as JSON, for editors such as Sinew Studio: `databases` (`name`, `kind`, `connection`, `missingSecrets`, `error`), `tables` (`schema`, `name`, `kind`, `columns` with `name` and `type`), and `queries` (`file`, `database`, `query`, `cachedAt`, `rows`, `bytes`).

## Output

Values from `show` go to standard output. Notes, such as what `read csv` detected or which file `save` wrote, go to standard error, so `sinew run report.snw > report.txt` keeps only the report. Charts are drawn for the terminal's width, or 80 characters when output is redirected.

## Environment variables

| Variable | Effect |
| --- | --- |
| `NO_COLOR` | no colour in terminal charts |
| `SINEW_GRAPHICS` | how charts are drawn at a terminal: `auto` (the default), `blocks`, `kitty` or `sixel`; see [pictures in the terminal](show.md#pictures-in-the-terminal) |
| `SINEW_NO_UPDATE_CHECK=1` | no daily check for a newer release |
| `CI` | no update notice |
| `SINEW_REGISTRY` | another package registry: an address, or a local folder |
| `GITHUB_TOKEN` or `GH_TOKEN` | a token for GitHub's API, used when Sinew lists the releases of a [GitHub package](packages.md#packages-from-github); without one GitHub allows 60 requests an hour |
| `TERM=dumb` | no colour in terminal charts, as with `NO_COLOR` |

The install scripts read `SINEW_INSTALL_SCOPE` and `SINEW_VERSION`; see [Install](../install.md).

## Exit codes

| Code | Meaning |
| --- | --- |
| 0 | the script finished |
| 1 | the script stopped with an error, a check failed, or a test failed |
| 2 | the command line was wrong |

A script can choose its own code with `exit(code)`: `if len(errors) > 0 do exit(3) end` stops it there, and `sinew run` exits with 3.
