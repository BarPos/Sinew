---
title: A live dashboard
parent: Tutorials
nav_order: 5
---

# A live dashboard

This tutorial builds a small dashboard for a clinic: errors from its log files, visits from its database and the monthly plan from an Excel workbook. It redraws by itself when a log file changes, and it writes an HTML report that says exactly which data it was drawn from.

You will use `watch`, `live`, `read sql`, `read xlsx`, `report`, `describe` and `sinew watch`. The data is in [`docs/data`](https://github.com/BarPos/Sinew/tree/main/docs/data): `logs/monday.csv`, `logs/tuesday.csv`, `clinic.db` (SQLite) and `clinic.xlsx`.

## 1. Watch the log files

Every day the clinic's system writes a CSV file of log lines into `logs/`. `watch` reads all of them into one table and remembers where they came from:

```sinew
watch "data/logs/*.csv" as logs
show logs | head 3
```

`watch` works like `read csv`, with one difference: under `sinew watch` the files are read again when one changes, and a new file that matches `*.csv` joins the table.

## 2. Live bindings

A plain binding is computed once. A `live` binding is a formula, computed again when what it uses changes:

```sinew
live errors = logs | where level == "ERROR"
live by_message = errors | group by message | summarize n = count() | sort n desc
show by_message as bars
```

When a new error is written to a log file, `errors` and then `by_message` are recomputed, and the bars are drawn again. Lines that do not use them are left alone.

## 3. Visits from the database

The visits are in a SQLite database. `read sql` takes the database and a query; values go in as parameters:

```sinew
visits = read sql "sqlite:data/clinic.db" "select day, clinic, patients, revenue from visits where day >= @since" with { since: @2026-11-01 }
show visits | group by clinic | summarize patients = sum(patients), revenue = sum(revenue) as table
```

A real server is named in `sinew.toml` so its password stays in `.env`:

```toml
[databases]
clinic = "postgres://reports:${CLINIC_PASSWORD}@db.example.com/clinic"
```

and the query becomes `read sql clinic "select …"`. To keep visits fresh too, watch the query: `watch sql clinic "select …" as visits every 5 min`.

## 4. The plan from Excel

The monthly plan is a workbook whose table starts at B3 under a title:

```sinew
plan = read xlsx "data/clinic.xlsx" sheet "March" range "B3:F7"
show plan | select date, clinic, visits as table
```

## 5. A report

A report collects text and pictures into one document. `describe` writes the sentences for you, from the numbers only:

```sinew
daily = visits | group by day | summarize revenue = sum(revenue)

live dashboard = report "Clinic dashboard" do
  text "Errors in the logs: {len(errors)}."
  show by_message as bars
  section "Visits" do
    text describe(daily.revenue, by: day)
    show chart(daily, x: day, y: revenue) + line() + points()
  end
end

dashboard | save "out/dashboard.html"
```

Open `out/dashboard.html` in a browser. At the bottom, the sources footer lists both log files, the query and the workbook, each with the first characters of its SHA-256 and the time it was read. Hover a point on the chart to see its values.

## 6. Run it live

Save steps 1 to 5 in `dashboard.snw` (with paths starting `data/` if the file sits next to the `data` folder) and run:

```sh
sinew watch dashboard.snw
```

The terminal shows everything the program shows, under a header with the time of the last update. Now add a line to `data/logs/tuesday.csv` in an editor:

```text
2026-12-14T11:05:00,ERROR,printer offline
```

Within a second, the bars redraw with the new message, and `out/dashboard.html` is written again. The visits table and the plan stay as they were, because nothing they use changed. Ctrl+C stops the dashboard.

Under `sinew run`, the same program runs once and stops, so it also works as a scheduled job.

## What you learned

- `watch` reads files (or a query) that can change; `live` binds a formula that follows them.
- `read sql` reads PostgreSQL and SQLite with parameters; connections with passwords live in `sinew.toml` and `.env`.
- `read xlsx` reads one sheet, or a range of it.
- `report`, `text`, `section` and `describe` make a document; saved as HTML it lists its sources.
- `sinew watch` keeps it all up to date.

More detail: [live data](../reference/live.md), [reading data](../reference/readers.md), [reports](../reference/reports.md).
