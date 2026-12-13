---
title: Live data
parent: Reference
nav_order: 14
---

# Live data

`watch` names a file, a group of files or a query whose rows can change; `live` binds a formula that is computed again when they do. `sinew watch` runs a program and keeps it up to date: a terminal dashboard that redraws, and saved reports that are written again.

```sinew
watch "data/logs/*.csv" as logs                  # read again when the files change
live errors = logs | where level == "ERROR" | group by message | summarize n = count()
show errors as bars                              # redrawn when errors changes
```

## watch

| Form | Watches |
| --- | --- |
| `watch "data/sales.csv" as sales` | one file; `.csv` and `.xlsx` are read by their extension |
| `watch "logs/*.csv" as logs` | every matching file, read into one table (they must have the same columns); a new file that matches is picked up |
| `watch read csv "x.txt" with { sep: ";" } as x` | a file read with any reader and its options |
| `watch read xlsx "book.xlsx" sheet "March" as march` | one sheet of a workbook |
| `watch sql clinic "select * from visits" as visits every 5 min` | a query, read again every 5 minutes |

Files are checked four times a second by size and modification time, and read once they look the same at two checks in a row, so a file still being written is not read half-way. A query cannot tell when its rows change, so it is read again every `every` interval: `every 30 s`, `every 5 min`, `every 1 h` (one minute when none is written). Files take `every` too, to be read again on a timer as well.

## live

`=` binds a value once. `live` binds a formula: Sinew records which names it uses, and when a watched source changes it recomputes the live bindings that use it, directly, through functions or through other live bindings.

```sinew
started = len(logs)                               # the row count when the program started
live total = len(logs)                            # the row count now
print("{total} rows now, {started} at the start")
```

After a change, Sinew runs again, in program order:

1. the `watch` lines whose files or query changed;
2. the `live` bindings that use them;
3. the lines that show, print, save, check or explain anything that changed.

Everything else keeps its value and its output. Questions (`ask`, `confirm`, `choose`) are asked once, before the first run, and their answers kept. Refreshes happen at most once a second.

## sinew watch

```sh
sinew watch dashboard.snw
sinew watch                 # the entry file of the project in this folder
```

At a terminal, `sinew watch` takes over the window: a header with the file, what it watches and when it last updated, then everything the program shows. When a source changes, the screen redraws. A line that fails, such as an `expect` the new data breaks, shows its error in place of its output and the rest keeps running; it recovers when the data is fixed. Ctrl+C stops it and leaves the last output on the screen.

When the output is redirected, as in `sinew watch app.snw > log.txt`, each update is appended after a line such as `── updated (logs changed) 14:02:31 ──`.

`sinew watch` takes the same options as `sinew run`: `--no-input`, `--env name` and arguments after `--`.

A program saved under `sinew watch` that ends with `| save "out/report.html"` writes the report again on every change, so a browser tab with the file open shows fresh numbers when reloaded.

## Under sinew run and in the REPL

Under `sinew run`, `watch` reads its source once and `live` binds once, so a dashboard program also works as a one-off report or a scheduled job.

In the REPL, watched tables and live bindings are refreshed before each input you type when their files changed, with a note saying what changed; earlier output is not printed again.

## Embedding

`SinewEngine.RunLive(code)` runs a program the way `sinew watch` does and returns a `SinewLive` object. Call its `Poll()` method a few times a second: it returns what changed (or null), and `Output` or `Blocks` give the fresh output. See [embedding](embedding.md).
