---
title: Documents
parent: Plugins
nav_order: 14
has_children: true
---

# Documents

The `documents` plugin typesets Sinew reports and notebooks as PDF, Word (`.docx`), HTML and Typst, with templates, maths, numbered figures and tables, cross-references, citations, footnotes and a table of contents. A report you already show in the terminal becomes a document you can send.

## Install

In a project:

```sh
sinew add documents
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)). It needs Sinew 2026.12.22 or later, the first release with plugin contract 3.

PDF goes through [Typst](https://typst.app), which comes inside the plugin (version 0.15.1, Apache-2.0 licence), so nothing else needs installing and nothing is downloaded when a document is made. Word, HTML and Typst files are written by the plugin itself.

## Five-minute start

<!-- no-run -->
```sinew
use documents

sales = read csv "data/sales.csv"
totals = sales | group by region | summarize total = sum(total), orders = sum(orders)

review = report "Quarterly review" do
  text "Revenue by month is in @fig:trend, and the totals in @tab:totals."
  show documents.figure(chart(sales, x: month, y: total) + line(color: region), caption: "Revenue by month", label: "fig:trend")
  show documents.figure(totals, caption: "Totals by region", label: "tab:totals")
end

review | save "out/review.pdf" with { author: "Analytics team" }
review | save "out/review.docx" with { author: "Analytics team" }
```

```text
note: saved out/review.pdf
note: saved out/review.docx
```

`@fig:trend` becomes "Figure 1", linked to the chart; the table becomes "Table 1". The same report saves as `.html` and `.typ` too.

## What you get

| Saved as | Written |
| --- | --- |
| `.pdf` | by the bundled Typst: real typesetting, hyphenation, numbered equations, a linked contents list and bookmarks |
| `.docx` | Word headings and styles you can change, footnotes, captions, a contents field, maths and charts as pictures |
| `.html` | one self-contained page with numbered sections, figures, tables and equations, linked references and citations, maths as SVG, and no script |
| `.typ` | the Typst source, with each picture next to it, to edit and typeset yourself |

- Templates: `article`, `report` (title page, contents, chapters), `letter` and `memo`.
- Maths in Typst's notation, `$x^2$` inline or `documents.math(…)` displayed and numbered.
- Citations from a BibTeX file in IEEE, APA, Chicago author-date or Harvard style.
- `sinew render notebook.snwnb --to pdf` (or `--to docx`) for notebooks.
- [Styled tables](../tables/index.md) go in as real tables, and [chart marks](../charts/index.md) as any chart.

## Next

- [Documents guide](guide.md): writing, figures, maths, citations, templates, letters and notebooks.
- [Documents reference](reference.md): every function, option and markup, and the messages.
