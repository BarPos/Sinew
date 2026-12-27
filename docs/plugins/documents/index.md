---
title: Documents
parent: Plugins
nav_order: 14
has_children: true
---

# Documents

The `documents` plugin typesets Sinew reports, notebooks and Markdown as PDF, Word (`.docx` and `.doc`), RTF, OpenDocument, EPUB, LaTeX, HTML and Typst, with templates, invoices, mail merge, maths, numbered figures and tables, cross-references, citations, footnotes and appendices. A report you already show in the terminal becomes a document you can send.

## Install

In a project:

```sh
sinew add documents
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)). It needs Sinew 2026.12.22 or later, the first release with plugin contract 3.

PDF goes through [Typst](https://typst.app), which comes inside the plugin (version 0.15.1, Apache-2.0 licence), so nothing else needs installing and nothing is downloaded when a document is made. The other files are written by the plugin itself; Typst helps with their formulas, code colours and citations.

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

`@fig:trend` becomes "Figure 1", linked to the chart; the table becomes "Table 1". The same report saves as `.html`, `.odt`, `.epub` and the other formats below too.

## What you get

| Saved as | Written |
| --- | --- |
| `.pdf` | by the bundled Typst: real typesetting, hyphenation, numbered equations, a linked contents list and bookmarks; PDF/A with `pdf_standard` |
| `.docx` | Word headings and styles you can change, or your own from a reference document; footnotes, captions, contents and lists Word updates, equations Word can edit, line, bar, area and point charts Word can edit (their data too), other charts as sharp vector pictures |
| `.doc`, `.rtf` | the same document for Word 97 to 2003 and for programs that read only these; equations are pictures |
| `.odt` | the same for LibreOffice and other OpenDocument programs, with editable equations |
| `.html` | one self-contained page with numbered sections, figures, tables and equations, linked references and citations, and maths as MathML; no script unless `interactive` asks for one |
| `.epub` | an e-book (EPUB 3), one chapter per top section |
| `.tex` | LaTeX source, with its pictures and bibliography next to it, for journals that ask for it |
| `.typ` | the Typst source, with each picture next to it, to edit and typeset yourself |

- Templates: `article`, `report` (title page, contents, chapters), `letter`, `memo` and `invoice`, or your own in Typst, Word or CSS.
- [Mail merge](guide.md#mail-merge): one letter, invoice or certificate per row of a table.
- Maths in Typst's notation, `$x^2$` inline or `documents.math(…)` displayed and numbered.
- Citations from BibTeX or Hayagriva files in any of Typst's styles, or in your own from a CSL file.
- Code coloured by language, lists of figures, tables and listings, and appendices.
- `sinew render notebook.snwnb --to pdf` (or another of these formats) for notebooks.
- [Styled tables](../tables/index.md) go in as real tables, and [chart marks](../charts/index.md) as any chart.

## Next

- [Documents guide](guide.md): writing, figures, maths, citations, templates, invoices, mail merge and notebooks.
- [Documents reference](reference.md): every function, option and markup, and the messages.
