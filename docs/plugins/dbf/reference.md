---
title: dbf reference
parent: dBase and FoxPro
grand_parent: Plugins
nav_order: 2
---

# dbf reference
{: .no_toc }

1. TOC
{:toc}

## read dbf

<!-- no-run -->
```sinew
use dbf
read dbf "file.dbf"
read dbf "file.dbf" with { encoding: "cp852", deleted: true }
read dbf "file.dbf" as { balance: dec(2) }
```

| Option | Value | Default |
| --- | --- | --- |
| `encoding` | the code page of character and memo fields, such as `"cp852"` or `"windows-1250"` | the code page the header names, else Windows-1252 |
| `deleted` | `true` to keep rows marked deleted and add a `deleted` column | `false` |

## Files

| File | Holds | Needed |
| --- | --- | --- |
| `name.dbf` | the table | yes |
| `name.dbt` | memo text, dBase | for memo fields |
| `name.fpt` | memo text, FoxPro and Visual FoxPro | for memo fields |
| `.ndx`, `.mdx`, `.cdx`, `.ntx` | indexes | no |

The memo file is found next to the table, with the same name, in either case (`.fpt` or `.FPT`).

## Field types

| Code | Field | Sinew value |
| --- | --- | --- |
| `C` | character | text, trailing spaces removed; blank is missing |
| `N`, `F` | numeric, float (stored as text) | number, exact; blank or `***` is missing |
| `D` | date | date; blank or `00000000` is missing |
| `L` | logical | bool: `T`, `t`, `Y`, `y` true, `F`, `f`, `N`, `n` false, `?` or blank missing |
| `I` | integer | number |
| `+` | autoincrement (dBase 7) | number |
| `Y` | currency (FoxPro) | number, exact, four decimals |
| `B` | double (Visual FoxPro) | float; exact number rounded to the field's decimals when it has some |
| `O` | double (dBase 7) | the same as `B` |
| `T`, `@` | datetime | datetime; empty is missing |
| `M` | memo | text from the memo file; missing when the memo file is not there |
| `G`, `P`, `W`, and `B` in dBase files | general, picture, blob, binary memo | text such as `<2048 bytes>`, the size of the data |
| `0` | Visual FoxPro null flags | not shown |
| anything else | | text |

Field names are lower case. Character fields longer than 255 characters, as Clipper and FoxPro write them, are read whole.

## Code pages

The header's language driver byte names the code page. These are recognised:

| Byte | Code page | Byte | Code page |
| --- | --- | --- | --- |
| `0x01` | 437 (US DOS) | `0x78` | 950 (Traditional Chinese) |
| `0x02` | 850 (Western DOS) | `0x79` | 949 (Korean) |
| `0x03` | 1252 (Western Windows) | `0x7A` | 936 (Simplified Chinese) |
| `0x04` | 10000 (Mac Roman) | `0x7B` | 932 (Japanese) |
| `0x64` | 852 (Central European DOS) | `0x7C` | 874 (Thai) |
| `0x65` | 866 (Russian DOS) | `0x7D` | 1255 (Hebrew) |
| `0x66` | 865 (Nordic DOS) | `0x7E` | 1256 (Arabic) |
| `0x67` | 861 (Icelandic DOS) | `0xC8` | 1250 (Central European Windows) |
| `0x6A` | 737 (Greek DOS) | `0xC9` | 1251 (Cyrillic Windows) |
| `0x6B` | 857 (Turkish DOS) | `0xCA` | 1254 (Turkish Windows) |
| `0x96` | 10007 (Mac Cyrillic) | `0xCB` | 1253 (Greek Windows) |
| `0x97` | 10029 (Mac Central European) | `0xCC` | 1257 (Baltic Windows) |
| `0x98` | 10006 (Mac Greek) | other | 1252 |

`encoding` overrides the header. Any name .NET knows works, such as `"cp852"`, `"ibm852"`, `"windows-1250"` or `"iso-8859-2"`.

## Messages

| Message | Means |
| --- | --- |
| `file not found: …` | the path does not lead to a file; see [Paths](../using-plugins.md#paths) |
| `… is too short to be a .dbf table` | the file is empty or cut off |
| `… does not look like a .dbf table` | the header makes no sense: the file is something else, or damaged |
| `option 'deleted' must be true or false` | write `deleted: true` |
| `unknown encoding '…'; try "utf-8" or "windows-1250"` | the encoding's name is wrong |
| `read dbf has no option '…'; options: encoding, deleted` | the option is misspelt |

A table whose header promises more rows than the file holds is read up to where the file ends.

## Limits

- `.dbf` files cannot be written.
- Indexes are not used; rows come in the order they are stored.
- Binary memo fields (pictures, OLE objects) are not read, only their size.
