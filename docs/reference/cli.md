---
title: Command line
---

# Command line

| Command | What it does |
| --- | --- |
| `sinew` or `sinew repl` | opens the REPL |
| `sinew run [file.snw] [-- arguments]` | runs a file, or the entry of the project in this folder |
| `sinew run file.snw --help` | shows the arguments a script takes |
| `sinew check <file.snw>...` | checks syntax without running |
| `sinew new <kind> <name>` | creates a solution, project, package or plugin |
| `sinew update [--check]` | updates sinew to the latest release |
| `sinew --version` | prints the version |

`sinew run --no-input` never asks questions: `ask` and `choose` use their defaults, and a question without one stops the run.

## Output

Values from `show` go to standard output. Notes, such as what `read csv` detected or which file `save` wrote, go to standard error, so `sinew run report.snw > report.txt` keeps only the report. Charts are drawn for the terminal's width, or 80 characters when output is redirected.

## Environment variables

| Variable | Effect |
| --- | --- |
| `NO_COLOR` | no colour in terminal charts |
| `SINEW_NO_UPDATE_CHECK=1` | no daily check for a newer release |
| `CI` | no update notice |

## Exit codes

| Code | Meaning |
| --- | --- |
| 0 | the script finished |
| 1 | the script stopped with an error |
| 2 | the command line was wrong |
