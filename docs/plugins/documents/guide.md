---
title: Documents guide
parent: Documents
grand_parent: Plugins
nav_order: 1
---

# Documents guide
{: .no_toc }

This guide writes a quarterly review as a PDF and a Word file, then a letter, invoices and a mail merge. It assumes the plugin is added (`sinew add documents`); the sample files, including bibliography files and templates, are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/documents/tests). Reports themselves are explained in [Reports](../../reference/reports.md).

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

In a `.docx`, line, bar, area and point charts are Word's own: click one to restyle it, and choose Edit Data to change its numbers in the workbook inside the document. Charts that Word has no match for, such as small multiples, stay sharp pictures. `charts: "pictures"` keeps every chart exactly as Sinew draws it.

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

`$5 and $6` stays text: a dollar sign followed by a digit is money, not maths. In PDF, maths is typeset; in HTML it is MathML, which browsers and screen readers understand; in `.docx` and `.odt` it is an equation you can edit. For a program that shows no equations, `maths: "pictures"` draws them instead.

## Footnotes and citations

`^[text]` makes a footnote. `[@key]` cites an entry of a BibTeX (`.bib`) or [Hayagriva](https://github.com/typst/hayagriva) (`.yml`) file, and the document ends with a bibliography of what it cites:

<!-- no-run -->
```sinew
use documents

review = report "Quarterly review" do
  text "Refunds are left out.^[They are reported separately.] The trend is smoothed as in [@cleveland79] and drawn as [@tufte83] suggests."
end
review | save "out/review.pdf" with { bibliography: "data/references.bib", style: "apa" }
```

`style` is `"ieee"` (numbers, the default), `"apa"`, `"chicago-fullnotes"` (footnotes), `"vancouver"` or another style Typst knows, or a `.csl` file, such as one from the [CSL style repository](https://github.com/citation-style-language/styles): `style: "styles/my-journal.csl"`. Several sources are cited together as `[@a; @b]`. A key that is not in the file stops with the nearest one: `the bibliography has no entry 'clevland79'; did you mean 'cleveland79'?`.

The document ends with the reference list; `show documents.bibliography()` puts it elsewhere. The path is looked for from the folder `sinew` runs in, then from the output's folder upwards.

## Longer documents

The `report` template puts the title on its own page, adds a table of contents, and starts each top section on a new page:

<!-- no-run -->
```sinew
use documents
review | save "out/book.pdf" with { template: "report", author: "Analytics team", header: "Quarterly review", footer: "Internal" }
```

Within any document, `show documents.toc()` places a table of contents where you want it, `show documents.list_of_figures()` and `documents.list_of_tables()` list what is numbered, and `show documents.page_break()` starts a new page. `toc`, `list_of_figures`, `title_page` and `numbering` turn those parts on and off for any template. Sections after `show documents.appendix()` are numbered A, B, C:

<!-- no-run -->
```sinew
use documents

study = report "Study" do
  show documents.list_of_figures()
  section "Results" do
    show documents.figure(chart(sales, x: month, y: total) + line(), caption: "Revenue", label: "fig:trend")
    text "The code is in @lst:load, and more in @app:data."
  end
  show documents.appendix()
  section "The data <app:data>" do
    show documents.code("sales = read csv \"data/sales.csv\"", "sinew", caption: "Reading the data", label: "lst:load")
  end
end
study | save "out/study.pdf" with { template: "report" }
```

## Web pages and e-books

`.html` is one page with everything in it, to send or put on a server. `toc: "side"` keeps the contents beside the text on wide screens, and `interactive: true` lets readers sort tables by a click and search long ones; only then does the page hold a script. `.epub` is the same document for e-readers.

<!-- no-run -->
```sinew
use documents
review | save "out/review.html" with { toc: "side", interactive: true }
review | save "out/review.epub" with { author: "Analytics team" }
```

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

## Invoices

`template: "invoice"` turns a table of lines into an invoice, with the amounts, the tax for each rate and the total worked out in exact decimals:

<!-- no-run -->
```sinew
use documents

unit eur = currency "EUR"
lines = read csv "data/lines.csv" as { price: eur dec(2) }   # description, quantity, price, vat
lines | save "out/invoice.pdf" with {
  template: "invoice",
  number: "2026/17",
  date: @2026-03-01,
  due: @2026-03-31,
  from: ["Sinew Ltd", "9 High Street"],
  to: ["Ana Nowak", "1 Main Street"],
  payment: "Account 12 3456"
}
```

Column names are recognised in several languages ([Reference](reference.md#invoices)), and `lang: "pl"` writes a *Faktura*.

## Mail merge

`documents.merge` writes one document for each row of a table, or for each group of rows with `by`. The name has a column in braces, so every document gets its own file; in a Sinew text those braces need a backslash:

<!-- no-run -->
```sinew
use documents

seller = { from: ["Sinew Ltd", "9 High Street"], to: ["\{client\}", "\{address\}"], number: "2026/\{client\}", due: "\{due\}" }
files = documents.merge("invoice", lines, "out/\{client\}.pdf", by: "client", options: seller)
print(files)
```

The template can also be a file. In a Markdown file such as `reminder.md`, plain braces hold the columns, and `{rows}` is the table of the group's rows:

```markdown
Dear {client},

please pay by **{due}**. Your items:

{rows}
```

<!-- no-run -->
```sinew
use documents
documents.merge("reminder.md", lines, "out/reminder-\{client\}.docx", by: "client", options: { template: "letter", to: "\{client\}" })
```

A Word file works the same way: write `{client}` where it belongs, in Word, and merge `"letter.docx"` into `.docx` files. A table row with columns in braces is repeated for each row of the group. For certificates and labels with a design of their own, a [Typst file](reference.md#mail-merge) gets the row as data.

## Your own templates

A house style lives in the project's `templates` folder. `template: "house"` uses `templates/house.docx` for Word files, `templates/house.typ` for PDF and `templates/house.css` for web pages, whichever you have.

For Word, save any document whose styles, page setup, header and footer you like; its text is ignored. (`reference: "company.docx"` names such a file directly.) For PDF, write a Typst function:

```typst
#let template(info, body) = {
  set text(font: "Lato")
  align(center, text(2em, fill: maroon)[#info.title])
  align(center)[#info.authors.join(" & ") · #info.data.department]
  body
}
```

<!-- no-run -->
```sinew
use documents
review | save "out/review.pdf" with { template: "house", author: "Ana Nowak", data: { department: "Finance" } }
```

Fonts in the project's `fonts` folder are found without installing them.

## Notebooks

A notebook renders straight to a document, with the options in its front matter:

```sh
sinew render analysis.snwnb --to pdf
sinew render analysis.snwnb --to docx -o out/analysis.docx
```

```markdown
---
title: Sales analysis
template: report
author: Ana Nowak
bibliography: references.bib
---
```

The notebook does not need `use documents`, but its project must have the plugin; otherwise `render` stops with `no plugin of this project writes .pdf files`. In the notebook's Markdown, `## Method <sec:method>` labels a section, and the same markup for maths, references, citations and footnotes works.

## Edit the Typst or LaTeX yourself

When you want full control over a PDF, save the Typst source, change it, and typeset it with Typst:

<!-- no-run -->
```sinew
use documents
review | save "out/review.typ"
```

Pictures are saved next to it as `review-1.svg`, `review-2.png` and so on, and the bibliography as `references.bib`. `.tex` gives LaTeX source the same way, for journals that ask for it. For a piece of Typst, HTML or LaTeX in one format only, write `show documents.raw("typst", "#v(2cm)")`.
