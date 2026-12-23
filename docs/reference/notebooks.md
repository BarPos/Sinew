---
title: Notebooks
parent: Reference
nav_order: 12
---

# Notebooks

A notebook (`.snwnb`) is a Markdown file whose ` ```sinew ` blocks are code. The text around the code says what the analysis is about; running the notebook shows what each block printed, showed or ended with, right under it. Because it is plain text, a notebook diffs and merges like any other file, and the outputs are never kept in it.

````markdown
---
title: Paid sales by region
---
Sales from `data/sales.csv`, paid orders only.

```sinew
sales = read csv "data/sales.csv" | where status == "paid"
sales | count
```

## By region

```sinew
by_region = sales | group by region_id | summarize total = sum(amount)
show by_region | top 3 by total
chart(by_region, x: region_id, y: total)
```
````

## The format

- An optional front matter block, between `---` lines at the very top, may set `title:`. Without it the title is the file name. Other `key: value` lines become the options of a plugin writer when `sinew render` writes a format a plugin makes, as if written after `save … with`: for example `template: report` and `toc: true` for a PDF from the documents plugin. Values may be text (quoted or not), `true` and `false`, numbers, dates such as `2026-12-23`, and lists, either `[a, b]` or one `- item` line each under the key. Sinew's own .html and .md output ignore them.
- A code cell starts with a line of three backticks and `sinew`, and ends at the next line of three backticks. A word after `sinew` names the cell, as in ` ```sinew load `; editors show it, and it has no other meaning.
- Everything else is Markdown text: headings, paragraphs, lists, quotes, links, `code` and code blocks in other languages, which stay text.
- All code cells share one set of names, as if they were one script, in the order they appear.

Errors point at the notebook's own lines, so `notebook.snwnb:12:5` is line 12 of the file.

## Running a notebook

| Command | What it does |
|---|---|
| `sinew notebook.snwnb` or `sinew run notebook.snwnb` | runs the code cells from top to bottom as one script; text cells are skipped |
| `sinew check notebook.snwnb` | checks the code cells without running them |
| `sinew test` | also runs the `.snwnb` files under `tests/`, against a `notebook.out` golden file when there is one ([more](checks.md#sinew-test)) |
| `sinew render notebook.snwnb` | runs the notebook and saves it as one page, `notebook.html`, next to it |
| `sinew render notebook.snwnb --to md` | saves Markdown instead, with charts as SVG files beside it |
| `sinew render notebook.snwnb -o out/page.html` | saves to another file |
| `sinew render notebook.snwnb --to pdf` | saves in a format a plugin of the project writes, such as PDF or Word from the `documents` plugin |

`sinew render` puts the text, each cell's code and what the cell showed into the page, in order. Each cell shows what it printed, what it showed with `show`, and the value of its last line, like the REPL. A report shown in a cell becomes a section of the page. A cell that fails shows its error and the cells after it still run; `sinew render` then exits with 1. The page ends with the same sources footer as a [report](reports.md).

In [editors](../editors.md) with the language server, a `.snwnb` file gets errors as you type and completion inside its code cells. `sinew fmt` leaves notebooks alone.
