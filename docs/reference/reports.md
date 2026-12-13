---
title: Reports
parent: Reference
nav_order: 13
---

# Reports

A report puts paragraphs, pictures and tables into one document. Inside `report "Title" do … end`, `show` adds a picture to the report instead of printing it, `text` adds a paragraph, and `section` adds a heading with its own contents. The report is a value: show it in the terminal, or save it as one HTML page or as Markdown.

```sinew
unit zl = currency "PLN"
sales   = read csv "data/sales.csv" as { amount: zl dec(2), date: date }
regions = read csv "data/regions.csv"

monthly =
  sales
  | where status == "paid"
  | join regions on region_id
  | group by month(date), region
  | summarize total = sum(amount)

november = report "Revenue, November 2026" do
  text describe(monthly.total, by: month)
  show chart(monthly, x: month, y: total) + line(color: region)
  section "Largest totals" do
    text "The five largest monthly totals of any region."
    show monthly | top 5 by total
  end
end

november | save "out/november.html"
```

Anything can run inside a report: bindings, functions and checks. Names bound inside it stay inside it.

## text

`text` takes any value and adds it as a paragraph; text with `{…}` fills in values, and a blank line inside the text starts a new paragraph. `text` outside a report is an error (use `print` to write a line).

## section

`section "Title" do … end` adds a heading and what follows it. Sections can be nested; in HTML a report's sections are `<h2>`, theirs `<h3>`, and so on.

## describe

`describe(column, by: period)` writes plain sentences about a column of numbers, computed from the data and nothing else: the latest value and its change from the previous period, the range over all periods, and the largest rise and fall across a category. It never interprets: there is no "strong growth", only numbers.

```sinew
print(describe(monthly.total, by: month))
```

| Argument | Meaning |
| --- | --- |
| the column | the numbers to describe, written as `table.column` |
| `by:` | the column that orders the values, usually a date or a period; values with the same key are added up |
| `across:` | the category for the largest rise and fall; without it, the first text column of the table |

Without `by:`, `describe` states how many values the column has, their range and the change from the second-to-last value to the last.

## Saving

| Format | What is written |
| --- | --- |
| `save "x.html"` | one self-contained HTML page: charts as inline SVG (hover a mark to see its values), tables, and a sources footer |
| `save "x.md"` | Markdown: text, headings and tables; each chart is saved next to it as `x-1.svg`, `x-2.svg` … and linked |

Showing a report in the terminal prints its title, paragraphs, terminal charts and tables, and the list of sources.

## The sources footer

Every HTML report ends with its sources: each file or query the report's tables were read from, with the first characters of its SHA-256, when it was read and how many rows it had. A reader can see which file, and which version of it, each number was drawn from; `explain` on any table in the report gives the full lineage. HTML pages of a single chart or table saved with `save "x.html"` have the same footer.

Under `sinew watch`, a report saved from [live values](live.md) is written again whenever its data changes.
