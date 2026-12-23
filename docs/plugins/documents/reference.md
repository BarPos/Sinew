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

| Extension | Written | Notes |
| --- | --- | --- |
| `.pdf` | by the bundled Typst 0.15.1 | typeset, hyphenated, with a linked contents list and bookmarks |
| `.docx` | by the plugin | Word headings and styles, footnotes, captions, a contents field Word fills in with page numbers when you update it; maths and charts as pictures |
| `.html` | by the plugin | one self-contained page, maths as SVG, no script |
| `.typ` | by the plugin | Typst source; pictures saved next to it as `<name>-1.svg`, `<name>-2.png`…, and the bibliography as `references.bib` |

Any value can be saved this way: a report, a chart, a table or a styled table. With `use documents`, `save "x.html"` uses the plugin for every value; without it, Sinew's own HTML is used.

`sinew render notebook.snwnb --to pdf` (or `--to docx`, `--to typ`) renders a notebook with the default options; `-o` names the output. `--to html` stays Sinew's own notebook page.

## Options

Options follow `with` and can be a record held in a name.

| Option | Meaning | Default |
| --- | --- | --- |
| `template` | `"article"`, `"report"` (title page, contents, top sections on new pages), `"letter"` or `"memo"` | `"article"` |
| `title`, `subtitle` | the title, and a line under it | the report's title |
| `author` | a name or a list of names | |
| `date` | a date, a text, or `true` for today; written as `31 March 2026` | |
| `abstract` | a paragraph under the title; `*emphasis*` works | |
| `paper` | `"a4"`, `"a5"`, `"a3"`, `"us-letter"` or `"us-legal"` | `"a4"` |
| `orientation` | `"portrait"` or `"landscape"` | `"portrait"` |
| `margin` | a length such as `"2.5cm"`, `"1in"`, `"20mm"` or `"36pt"`; a bare number is millimetres; at most 100 mm | `"25mm"` |
| `columns` | 1, 2 or 3 text columns | 1 |
| `font` | the body font | New Computer Modern |
| `size` | the body size in points, from 6 to 24 | 11 |
| `lang` | a language code; hyphenation, and the words the document writes (`"en"`, `"pl"`, `"de"`, `"fr"`, `"es"` are translated) | `"en"` |
| `toc` | a table of contents at the start | `true` for reports |
| `numbering` | numbered sections | `false` for letters and memos |
| `title_page` | the title on a page of its own | `true` for reports |
| `header`, `footer` | a line of text on every page | |
| `page_numbers` | page numbers in the footer | `false` for letters and memos |
| `bibliography` | a BibTeX file | |
| `style` | citations: `"ieee"` (numbers), `"apa"`, `"chicago-author-date"` or `"harvard"` | `"ieee"` |
| `to`, `from` | a letter's or memo's addressee and sender: a text, or a list of lines | |
| `subject` | a memo's subject | |
| `signature` | the name under a letter | |
| `sources` | the list of files and queries the report read, at the end | `true` |
| `typst` | a Typst program to use instead of the bundled one | |

The bibliography is looked for from the folder `sinew` runs in, then from the output's folder and the folders above it. Fonts are the ones Typst knows: the bundled New Computer Modern, Libertinus Serif and DejaVu Sans Mono, and the fonts installed on the computer.

## Functions

| Function | Adds |
| --- | --- |
| `documents.figure(value, caption?, label?)` | a chart, picture, table or styled table as a numbered figure (charts and pictures) or table |
| `documents.math(text, label?)` | a displayed equation, numbered when it has a label |
| `documents.toc()` | the table of contents here |
| `documents.page_break()` | a new page |
| `documents.raw(format, text)` | Typst (`"typst"`) or HTML (`"html"`) written into that format only |

Use them in a report with `show`. Outside a document, they show as `<document part from documents>`.

## Markup in report text

Report `text` and notebook Markdown can hold the markup below. Markdown emphasis (`*em*`, `**strong**`, `` `code` ``) and links work in notebooks and in `abstract`, not in report `text`, where they stay as written.

| Write | For |
| --- | --- |
| `$x^2 + y^2$` | maths in [Typst's notation](https://typst.app/docs/reference/math/); a `$` followed by a digit is money, so `$5 and $6` stays text |
| `@fig:trend` | a reference to a labelled figure, table, section or equation: "Figure 1", "Table 2", "Section 3", "Equation 1", linked; an `@word` that names nothing stays as written |
| `[@cleveland79]` | a citation of a bibliography entry; `[@a; @b]` for several |
| `^[text]` | a footnote |
| `section "Method <sec:method>"` | a section label; in a notebook, `## Method <sec:method>` |

Labels use letters, digits, `_`, `-`, `:` and `.`, and start with a letter. The prefixes `fig:`, `tab:`, `sec:` and `eq:` are a habit, not a rule.

## Messages

Messages about saving start with `save .pdf:` (or the format saved); messages from functions start with the function's name.

| Message | Means |
| --- | --- |
| `documents have no option 'papr'; did you mean 'paper'?` | a misspelt option |
| `paper: "b5" is not one of "a4", "a5", "a3", "us-letter", "us-legal"` | the option takes only these words |
| `margin: must be a length such as "2.5cm", "1in" or "20mm"` | an unknown unit, or more than 100 mm |
| `size: must be between 6 and 24` | a number out of range |
| `lang: must be a two-letter language code such as "en" or "pl", not "Polish"` | write the code, not the name |
| `bibliography: there is no file …` | the BibTeX file is not where the path says |
| `[@x] cites a source, so the document needs a bibliography` | add `bibliography:` to the options |
| `the bibliography has no entry 'clevland79'; did you mean 'cleveland79'?` | a misspelt citation key |
| `'1bad' cannot be a label: use letters, digits, '_', '-', ':' and '.', starting with a letter` | a label with other characters |
| `two parts of the document have the label '…'` | each label must be used once |
| `this is already a figure` | `documents.figure` given a figure |
| `raw: the format must be "typst" or "html"` | other formats have no raw parts |
| `a … from the … plugin cannot go into a document; update that plugin` | another plugin's value has no document form yet |
| `this needs Typst, which comes with the documents plugin but was not found next to it; reinstall the plugin …` | the bundled Typst is missing; reinstall, or set `SINEW_TYPST` to a `typst` program |
| `Typst took more than three minutes and was stopped` | a very large document; split it |
| a Typst error with the line it refers to | usually maths Typst cannot read; check the notation |

## Limits

- `.rtf`, legacy `.doc` and `.odt` are not written yet.
- Word shows maths and charts as pictures, not as editable equations and charts.
- The table of contents in `.docx` is a field: Word fills in its page numbers when you update fields (F9).
