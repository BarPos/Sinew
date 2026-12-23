---
title: Home
nav_order: 1
permalink: /
---

# Sinew

Sinew is a small interpreted language for data analysis and for drawing the results: it loads tabular data, shapes it with pipelines, and turns it into charts, tables and text summaries.

It is for people who live between spreadsheets and scripts: analysts, admins and engineers who have CSV exports, database queries and logs, and need a report out of them.

```sinew
sales = read csv "data/sales.csv" as { amount: dec(2), date: date }

sales
  | where status == "paid"
  | group by month(date)
  | summarize total = sum(amount)
  | chart(x: month, y: total) + bars()
  | save "out/monthly.svg"
```

![A line chart of paid revenue by region, made with Sinew](images/revenue.svg)

## Where to start

| If you want to | Read |
| --- | --- |
| install or update Sinew | [Install and update](install.md) |
| try Sinew in five minutes | [Getting started](getting-started.md) |
| build something real, step by step | the [tutorials](tutorials/index.md): a monthly report, money in several currencies, cleaning messy data, scripts and tests, a live dashboard |
| copy a solution to a common task | the [examples](examples.md): top N, shares, running totals, pivots, dates, charts and more |
| look up a verb, function or command | the [reference](reference/index.md) |
| read SQL Server, MySQL, Oracle, DuckDB, .ods, XML, fixed-width, .dbf, Stata or SPSS data, style tables, draw box plots and candlesticks, or write PDF and Word | the [plugins](plugins/index.md) |

Press `/` or use the search box at the top of any page to search the whole site.

## Install

On macOS or Linux:

```sh
curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh
```

On Windows, in PowerShell:

```powershell
irm https://github.com/BarPos/Sinew/releases/latest/download/install.ps1 | iex
```

Builds exist for Windows, Linux and macOS, each on x64 (Intel and AMD) and Arm64 (including Apple silicon), and the script picks the one that fits your computer. Update later with `sinew update`. [Install and update](install.md) has the options, the platforms, uninstalling and building from source.

Next: [Getting started](getting-started.md), then the [tutorials](tutorials/index.md).
