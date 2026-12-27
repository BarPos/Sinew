---
title: Documents reference
parent: Documents
grand_parent: Plugins
nav_order: 2
---

# Documents reference
{: .no_toc }

1. TOC
{:toc}

## Saving

<!-- no-run -->
```sinew
use documents
review | save "out/review.pdf"
review | save "out/review.docx" with { template: "report", author: "Analytics team" }
totals | save "out/totals.pdf"
```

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

Pictures of `.typ` and `.tex` files are saved next to them, as `review-1.svg` or `review-1.png`, and the bibliography as `references.bib` or `.yml`.

Any value can be saved this way: a report, a chart, a table, a styled table, or a text, which is read as Markdown. With `use documents`, `save "x.html"` uses the plugin for every value; without it, Sinew's own HTML is used.

`sinew render notebook.snwnb --to pdf` (or `docx`, `odt` and so on) renders a notebook with the options in its front matter; `-o` names the output. `--to html` stays Sinew's own notebook page.

## Options

Options follow `with` and can be a record held in a name.

| Option | Meaning | Default |
| --- | --- | --- |
| `template` | `"article"`, `"report"` (title page, contents, top sections on new pages), `"letter"`, `"memo"`, `"invoice"`, or your own: `"house"` is `templates/house.typ` for PDF, `.docx` for Word and `.css` for HTML; a path works too | `"article"` |
| `reference` | a Word document whose styles, page setup, header and footer `.docx` files take | |
| `data` | any value your own Typst template reads as `info.data` | |
| `title`, `subtitle` | the title, and a line under it | the report's title |
| `author` | a name or a list of names | |
| `date` | a date, a text, or `true` for today; written as `31 March 2026` | |
| `abstract` | a paragraph under the title; `*emphasis*` works | |
| `paper` | `"a4"`, `"a5"`, `"a3"`, `"us-letter"` or `"us-legal"` | `"a4"` |
| `orientation` | `"portrait"` or `"landscape"` | `"portrait"` |
| `margin` | a length such as `"2.5cm"`, `"1in"`, `"20mm"` or `"36pt"`; a bare number is millimetres; at most 100 mm | `"25mm"` |
| `columns` | 1, 2 or 3 text columns | 1 |
| `font` | the body font | New Computer Modern; Cambria in Word formats |
| `fonts` | a folder, or a list of folders, with font files (`.ttf`, `.otf`) | the project's `fonts` folder |
| `size` | the body size in points, from 6 to 24 | 11 |
| `lang` | a language code; hyphenation, and the words the document writes (`"en"`, `"pl"`, `"de"`, `"fr"`, `"es"` are translated) | `"en"` |
| `toc` | a table of contents at the start; `"side"` keeps it beside the text on web pages | `true` for reports |
| `list_of_figures`, `list_of_tables`, `list_of_listings` | those lists after the contents | `false` |
| `numbering` | numbered sections | `false` for letters, memos and invoices |
| `title_page` | the title on a page of its own | `true` for reports |
| `header`, `footer` | a line of text on every page | |
| `page_numbers` | page numbers in the footer | `false` for letters, memos and invoices |
| `bibliography` | a BibTeX file (`.bib`) or a [Hayagriva](https://github.com/typst/hayagriva) file (`.yml`), or a list of them | |
| `style` | how citations look: `"ieee"`, `"apa"`, `"chicago-author-date"`, `"chicago-fullnotes"`, `"vancouver"`, `"harvard-cite-them-right"` or another of [Typst's styles](https://typst.app/docs/reference/model/bibliography/#parameters-style), or a `.csl` file | `"ieee"` |
| `to`, `from` | the addressee and sender of a letter, memo or invoice: a text, or a list of lines | |
| `subject` | a memo's or letter's subject | |
| `signature` | the name under a letter | |
| `number`, `due`, `tax`, `payment` | an invoice's number, due date, tax in percent for lines without their own, and how to pay | |
| `maths` | `"native"`, or `"pictures"` for programs that do not show equations | `"native"` |
| `charts` | in `.docx` files: `"native"` for charts Word can edit, or `"pictures"` to keep every chart exactly as Sinew draws it | `"native"` |
| `interactive` | on web pages, sort tables by a click and search long ones; adds a small script to the page | `false` |
| `pdf_standard` | keep to a PDF standard, such as `"a-2b"` or `"a-3b"` for archives or `"ua-1"` for accessibility | |
| `sources` | the list of files and queries the report read, at the end | `true` |
| `typst` | a Typst program to use instead of the bundled one | |

Files that options name are looked for from the folder `sinew` runs in, then from the output's folder and the folders above it. Fonts are the ones Typst knows: the bundled New Computer Modern, Libertinus Serif and DejaVu Sans Mono, those in the project's `fonts` folder or in `fonts:`, and the fonts installed on the computer. A web page or e-book carries a font from the project's folder with it; the other formats name the font, so the reader's computer needs it.

## Functions

| Function | Adds |
| --- | --- |
| `documents.figure(value, caption?, label?)` | a chart, picture, table, styled table or code as a numbered figure, table or listing |
| `documents.math(text, label?)` | a displayed equation, numbered when it has a label |
| `documents.code(text, language?, caption?, label?)` | code, coloured by language; a numbered listing when it has a caption or label |
| `documents.toc()` | the table of contents here |
| `documents.list_of_figures()`, `list_of_tables()`, `list_of_listings()` | a list of the numbered figures, tables or listings |
| `documents.appendix()` | makes the sections after it appendices: A, B, C |
| `documents.bibliography(files?)` | the reference list here instead of at the end; `files` adds bibliography files |
| `documents.cite(key)`, `documents.ref(label)` | `[@key]` and `@label` as text, for keys and labels kept in names |
| `documents.page_break()` | a new page |
| `documents.raw(format, text)` | `"typst"`, `"html"` or `"latex"` written into that format only |
| `documents.merge(template, rows, name, by?, options?)` | writes one document for each row or group and returns a table of the files (see [Mail merge](#mail-merge)) |

Use them in a report with `show`. Outside a document, they show as `<document part from documents>`.

## Mail merge

`documents.merge(template, rows, name, by?, options?)` writes the documents and returns a table with a row for each: its `file`, and how many `rows` went into it.

| Argument | What it is |
| --- | --- |
| `template` | one of the kinds below |
| `rows` | a table, or a list of records |
| `name` | the files' names, such as `"out/\{client\}.pdf"`; the extension chooses the format, and folders are made as needed |
| `by` | a column; rows with the same value go into one document |
| `options` | the options after `save … with`; their texts can hold `{column}` too |

| Template | Writes | How it is filled |
| --- | --- | --- |
| a built-in layout, such as `"invoice"` | every format | the document's rows are its table |
| a `.md` or `.txt` file, or the text itself | every format | `{column}` is the value in the first of its rows; `{rows}` on a line of its own is the table of its rows |
| a `.docx` file | `.docx` | `{column}` anywhere, also in headers and footers; with `by`, a table row that holds a `{column}` is repeated for each row |
| a `.typ` file | `.pdf` | `json(bytes(read(sys.inputs.data)))` is a dictionary of the first row's values, with `rows` (all of them) and `options` |

In a Sinew text, write the braces as `\{` and `\}`, since `{…}` puts a Sinew value in. In a document, dates are written out and numbers have their column's places and unit; in a file name, dates are `2026-04-01` and characters such as `/` become `-`. Two documents with the same name are an error, and nothing is written.

## Invoices

`template: "invoice"` makes an invoice of the first table in the document that has a description and a price or an amount. Columns are found by name, in English, Polish, German, French or Spanish:

| Column | Names, for example |
| --- | --- |
| description | `description`, `item`, `product`, `nazwa`; else the first text column |
| quantity | `quantity`, `qty`, `hours`, `ilosc`; 1 when there is none |
| price | `price`, `unit_price`, `rate`, `cena` |
| tax, in percent | `tax`, `vat`, `stawka`; else the `tax` option |
| amount | `amount`, `net`, `kwota`; else quantity × price, rounded to two places |

The sums are exact decimal arithmetic: a net total, the tax for each rate on its own line, and the total. Text before and after the table stays in place.

## Your own templates

`template: "house"` takes the files that exist of these; a format without one uses the article layout.

| File | For | What it is |
| --- | --- | --- |
| `templates/house.typ` | `.pdf`, `.typ` | Typst with `#let template(info, body) = { … }`; `info` has `title`, `subtitle`, `authors`, `date`, `abstract`, `lang`, `data` and the other texts given |
| `templates/house.docx` | `.docx` | a Word document whose styles, page setup, header and footer are used; its text is not |
| `templates/house.css` | `.html` | CSS added after the page's own |

## Markup in text

A report's `text` reads maths, references, citations and footnotes. Notebook Markdown, `abstract` and a text saved as a document (`"# Title …" | save "out/x.pdf"`) can hold all of the markup below and Markdown's own: emphasis, links, lists, quotes, tables and headings.

| Write | For |
| --- | --- |
| `$x^2 + y^2$` | maths in [Typst's notation](https://typst.app/docs/reference/math/); a `$` followed by a digit is money, so `$5 and $6` stays text |
| `@fig:trend` | a reference to a labelled figure, table, listing, section, appendix or equation: "Figure 1", "Table 2", "Section 3", "Equation 1"; an `@word` that names nothing stays as written |
| `[@cleveland79]` | a citation of a bibliography entry; `[@a; @b]` for several |
| `^[text]` | a footnote |
| `section "Method <sec:method>"` | a section label; in Markdown, `## Method <sec:method>` |
| `![Caption](picture.png) <fig:p>` | in Markdown, on a line of its own: a `.png`, `.jpg` or `.svg` file as a figure; the label is optional |
| <code>```py</code> … <code>```</code> | in Markdown: code, coloured by language, Sinew included |

Labels use letters, digits, `_`, `-`, `:` and `.`, and start with a letter. The prefixes `fig:`, `tab:`, `lst:`, `sec:` and `eq:` are a habit, not a rule.

## Messages

Messages about saving start with `save .pdf:` (or the format saved); messages from functions start with the function's name.

| Message | Means |
| --- | --- |
| `documents have no option 'papr'; did you mean 'paper'?` | a misspelt option |
| `paper: "b5" is not one of "a4", "a5", "a3", "us-letter", "us-legal"` | the option takes only these words |
| `margin: must be a length such as "2.5cm", "1in" or "20mm"` | an unknown unit, or more than 100 mm |
| `size: must be between 6 and 24` | a number out of range |
| `lang: must be a two-letter language code such as "en" or "pl", not "Polish"` | write the code, not the name |
| `bibliography: there is no file …` | the file is not where the path says |
| `[@x] cites a source, so the document needs a bibliography` | add `bibliography:` to the options |
| `the bibliography has no entry 'clevland79'; did you mean 'cleveland79'?` | a misspelt citation key |
| `'1bad' cannot be a label: use letters, digits, '_', '-', ':' and '.', starting with a letter` | a label with other characters |
| `two parts of the document have the label '…'` | each label must be used once |
| `this is already a figure` | `documents.figure` given a figure |
| `raw: the format must be …` | other formats have no raw parts |
| `template: "invoce" is not one of …; did you mean "invoice"?` | a misspelt layout, or a template file that is not there |
| `template: an invoice needs a table with its lines: …` | no table has a description and a price or an amount |
| `there is no citation style "aap"; did you mean "apa"?` | a misspelt style |
| `template: the rows have no column 'clent'; did you mean 'client'?` | a `{column}` in a merge template that the rows lack |
| `name: 2 documents would all be out/Ana.pdf; …` | the name does not differ for each document; add a column to it, or use `by:` |
| `a … from the … plugin cannot go into a document; update that plugin` | another plugin's value has no document form yet |
| `this needs Typst, which comes with the documents plugin but was not found next to it; reinstall the plugin …` | the bundled Typst is missing; reinstall, or set `SINEW_TYPST` to a `typst` program |
| `Typst took more than three minutes and was stopped` | a very large document; split it |
| a Typst error with the line it refers to | usually maths Typst cannot read; check the notation |

## Limits

- Formulas, code colours and citations need Typst in every format; it comes with the plugin.
- In `.docx` files, charts Word has no match for are pictures: small multiples, plugin marks, rules, text labels, heat maps, points sized or coloured by a number, error margins, highlighted rows, animations, and more than 5,000 values. In `.doc`, `.rtf` and `.odt` files every chart is a picture.
- Charts Word can edit need version 0.3.0 of the plugin and a Sinew newer than 2026.12.27.22.
- `.doc` and `.rtf` files hold formulas as pictures.
- The table of contents and lists in `.docx`, `.doc`, `.rtf` and `.odt` are fields: update them (F9 in Word) after you edit the document.
- LaTeX files are written, not typeset: they need a LaTeX program, and `biber` for the citations.
