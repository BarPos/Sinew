---
title: Documents guide
parent: Documents
grand_parent: Plugins
nav_order: 1
---

# Documents guide
{: .no_toc }

This guide writes a quarterly review as a PDF and a Word file, then a letter and a memo. It assumes the plugin is added (`sinew add documents`); the sample files, including a BibTeX file, are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/documents/tests). Reports themselves are explained in [Reports](../../reference/reports.md).

1. TOC
{:toc}

## From report to document

A report is written with `report … do … end`, using `text`, `section` and `show`. Saving it with an extension the plugin writes makes a document:

<!-- no-run -->
```sinew
use documents

unit zl = currency "PLN"
sales = read csv "data/sales.csv" as { total: zl dec(2) }

review = report "Quarterly review" do
  text "This review covers paid orders only."
  section "Results" do
    show sales | group by region | summarize total = sum(total)
  end
end

review | save "out/review.pdf"
review | save "out/review.docx"
review | save "out/review.html"
```

The title becomes the document's title, sections become numbered headings, tables become tables and charts become figures. At the end, the document lists the files the report read, as reports do; `sources: false` leaves the list out.

With `use documents`, `save "x.html"` uses the plugin's page for every value, including charts and tables. Without it, Sinew's own HTML is used.

## Options

Everything about the page goes after `with`:

<!-- no-run -->
```sinew
use documents

review | save "out/review.pdf" with {
  author: ["Ana Nowak", "Jan Kowalski"],
  date: @2026-03-31,
  abstract: "A short look at *paid* revenue.",
  paper: "a4",
  margin: "2cm",
  lang: "pl"
}
```

A record of options is a value, so a house style is a name you reuse:

<!-- no-run -->
```sinew
use documents

house = { author: "Analytics team", date: true, header: "Internal", font: "Libertinus Serif" }
review | save "out/review.pdf" with house
review | save "out/review.docx" with house
```

`date: true` is today. `lang` sets hyphenation and the words the document writes itself, such as "Figure" and "Contents": `"en"`, `"pl"`, `"de"`, `"fr"` and `"es"` are translated. The [reference](reference.md#options) lists every option.

## Figures, tables and references

`documents.figure` numbers a chart, picture or table and gives it a caption. A label lets the text refer to it:

<!-- no-run -->
```sinew
use documents

review = report "Quarterly review" do
  text "Revenue by month is in @fig:trend; the totals are in @tab:totals."
  show documents.figure(chart(sales, x: month, y: total) + line(color: region), caption: "Revenue by month", label: "fig:trend")
  show documents.figure(totals, caption: "Totals by region", label: "tab:totals")
end
```

Charts are numbered as figures and tables as tables. `@fig:trend` is written "Figure 1", linked in PDF and HTML. A section gets a label in angle brackets after its title, `section "Method <sec:method>"`, and `@sec:method` then reads "Section 1". Labels use letters, digits, `_`, `-`, `:` and `.`, start with a letter, and must be different from each other. An `@word` that names no label stays as written, so `@sales` in an e-mail address is safe.

A [styled table](../tables/index.md) keeps its title, spanners, formats, colours, notes and source in every format.

## Maths

Maths uses [Typst's notation](https://typst.app/docs/reference/math/). Inline, between dollar signs; displayed and numbered, with `documents.math`:

<!-- no-run -->
```sinew
use documents

method = report "Method" do
  text "The trend is $y = a + b x$, fitted by least squares."
  show documents.math("hat(y)_i = sum_(j=1)^n w_(i j) y_j", label: "eq:loess")
  text "@eq:loess gives nearer points more weight."
end
method | save "out/method.pdf"
```

`$5 and $6` stays text: a dollar sign followed by a digit is money, not maths. In PDF, maths is typeset; in HTML it is SVG; in Word it is a picture.

## Footnotes and citations

`^[text]` makes a footnote. `[@key]` cites an entry of a BibTeX file, and the document ends with a bibliography of what it cites:

<!-- no-run -->
```sinew
use documents

review = report "Quarterly review" do
  text "Refunds are left out.^[They are reported separately.] The trend is smoothed as in [@cleveland79] and drawn as [@tufte83] suggests."
end
review | save "out/review.pdf" with { bibliography: "data/references.bib", style: "apa" }
```

`style` is `"ieee"` (numbers, the default), `"apa"`, `"chicago-author-date"` or `"harvard"`. Several sources are cited together as `[@a; @b]`. A key that is not in the file stops with the nearest one: `the bibliography has no entry 'clevland79'; did you mean 'cleveland79'?`.

The bibliography path is looked for from the folder `sinew` runs in, then from the output's folder upwards.

## Longer documents

The `report` template puts the title on its own page, adds a table of contents, and starts each top section on a new page:

<!-- no-run -->
```sinew
use documents
review | save "out/book.pdf" with { template: "report", author: "Analytics team", header: "Quarterly review", footer: "Internal" }
```

Within any document, `show documents.toc()` places a table of contents where you want it, and `show documents.page_break()` starts a new page. `toc`, `title_page` and `numbering` turn those parts on and off for any template.

## Letters and memos

<!-- no-run -->
```sinew
use documents

letter = report "Price change" do
  text "Dear customer,"
  text "From 1 April our prices change as the table shows."
  show totals
  text "Kind regards,"
end

letter | save "out/letter.pdf" with { template: "letter", from: ["Sinew Ltd", "1 Main Street"], to: ["Ana Nowak", "2 Side Road"], date: @2026-03-01, signature: "Jan Kowalski" }
letter | save "out/memo.docx" with { template: "memo", to: "All staff", from: "Finance", subject: "Price change", date: @2026-03-01 }
```

Letters and memos have no section numbers or page numbers unless you ask for them.

## Notebooks

A notebook renders straight to a document, with the plugin's default options:

```sh
sinew render analysis.snwnb --to pdf
sinew render analysis.snwnb --to docx -o out/analysis.docx
```

The notebook does not need `use documents`, but its project must have the plugin; otherwise `render` stops with `no plugin of this project writes .pdf files`. In the notebook's Markdown, `## Method <sec:method>` labels a section, and the same markup for maths, references, citations and footnotes works.

## Edit the Typst yourself

When you want full control over a PDF, save the Typst source, change it, and typeset it with Typst:

<!-- no-run -->
```sinew
use documents
review | save "out/review.typ"
```

Pictures are saved next to it as `review-1.svg`, `review-2.png` and so on, and the bibliography as `references.bib`. For a piece of Typst or HTML in one format only, write `show documents.raw("typst", "#v(2cm)")`.
