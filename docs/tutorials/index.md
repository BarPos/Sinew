---
title: Tutorials
nav_order: 4
has_children: true
---

# Tutorials

Each tutorial builds one real thing from start to finish, explaining every step. They use the small data files in [`docs/data`](https://github.com/BarPos/Sinew/tree/main/docs/data), so you can follow along: download the folder, open a terminal in the folder that contains it, and type the code into `sinew` (the REPL) or a `.snw` file.

| Tutorial | You will learn |
| --- | --- |
| [A monthly sales report](first-report.md) | reading CSV files, filtering, joining, grouping, charts, saving files |
| [Money in several currencies](currencies.md) | units, currencies, exchange rates, and how Sinew stops you mixing them |
| [Cleaning messy data](clean-data.md) | missing values, duplicates, `fill`, `skip na`, `expect`, `warn`, `explain` and `why` |
| [A script with arguments and tests](scripts-and-tests.md) | `args` blocks, `--help`, questions, and `sinew test` |
| [A live dashboard](live-dashboard.md) | `watch`, `live`, `read sql`, `read xlsx`, reports with `describe`, and `sinew watch` |
| [A project with packages](projects-and-packages.md) | `sinew new project`, `sinew add`, `sinew.lock`, `use`, tasks, secrets, CI, and publishing your own package from GitHub |

Start with the first one if you are new to Sinew; the others can be read in any order.
