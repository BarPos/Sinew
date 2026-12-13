"""Writes clinic.xlsx and clinic.db, the test data for the live golden cases.

Run it with python3 from this folder. It uses only the standard library, so the bytes are the same on
every machine (the zip entries carry a fixed date).
"""
import sqlite3
import zipfile
from pathlib import Path

HERE = Path(__file__).parent
FIXED = (2026, 12, 13, 11, 40, 0)


def xlsx():
    shared = ["Clinic visits, March 2026", "date", "clinic", "visits", "revenue", "North", "South", "note", "total"]
    rows = [
        # (row, [(cell, kind, value, style)])
        (1, [("A1", "s", 0, 0)]),
        (3, [("B3", "s", 1, 0), ("C3", "s", 2, 0), ("D3", "s", 3, 0), ("E3", "s", 4, 0), ("F3", "s", 7, 0)]),
        (4, [("B4", "n", 46082, 1), ("C4", "s", 5, 0), ("D4", "n", 12, 0), ("E4", "n", "1840.5", 2), ("F4", "inlineStr", "first day", 0)]),
        (5, [("B5", "n", 46082, 1), ("C5", "s", 6, 0), ("D5", "n", 9, 0), ("E5", "n", "1210", 2)]),
        (6, [("B6", "n", 46083, 1), ("C6", "s", 5, 0), ("D6", "n", 15, 0), ("E6", "n", "2290.25", 2), ("F6", "e", "#N/A", 0)]),
        (7, [("B7", "n", 46083, 1), ("C7", "s", 6, 0), ("D7", "n", 11, 0), ("E7", "n", "1595", 2)]),
        (8, [("B8", "s", 8, 0), ("D8", "f", 47, 0), ("E8", "f", "6935.75", 2)]),
    ]

    def cell(ref, kind, value, style):
        s = f' s="{style}"' if style else ""
        if kind == "s":
            return f'<c r="{ref}" t="s"{s}><v>{value}</v></c>'
        if kind == "inlineStr":
            return f'<c r="{ref}" t="inlineStr"{s}><is><t>{value}</t></is></c>'
        if kind == "e":
            return f'<c r="{ref}" t="e"{s}><v>{value}</v></c>'
        if kind == "f":
            return f'<c r="{ref}"{s}><f>SUM({ref[0]}4:{ref[0]}7)</f><v>{value}</v></c>'
        return f'<c r="{ref}"{s}><v>{value}</v></c>'

    ns = 'xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"'
    rel = 'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"'
    march = (f'<?xml version="1.0" encoding="UTF-8"?><worksheet {ns}><sheetData>'
             + "".join(f'<row r="{r}">' + "".join(cell(*c) for c in cells) + "</row>" for r, cells in rows)
             + "</sheetData></worksheet>")
    summary = (f'<?xml version="1.0" encoding="UTF-8"?><worksheet {ns}><sheetData>'
               '<row r="1"><c r="A1" t="inlineStr"><is><t>month</t></is></c><c r="B1" t="inlineStr"><is><t>visits</t></is></c></row>'
               '<row r="2"><c r="A2" t="inlineStr"><is><t>March</t></is></c><c r="B2"><v>47</v></c></row>'
               "</sheetData></worksheet>")
    sst = (f'<?xml version="1.0" encoding="UTF-8"?><sst {ns} count="{len(shared)}" uniqueCount="{len(shared)}">'
           + "".join(f"<si><t>{s}</t></si>" for s in shared) + "</sst>")
    styles = (f'<?xml version="1.0" encoding="UTF-8"?><styleSheet {ns}>'
              '<numFmts count="1"><numFmt numFmtId="164" formatCode="#,##0.00\\ &quot;zl&quot;"/></numFmts>'
              '<cellXfs count="3"><xf numFmtId="0"/><xf numFmtId="14"/><xf numFmtId="164"/></cellXfs></styleSheet>')
    workbook = (f'<?xml version="1.0" encoding="UTF-8"?><workbook {ns} {rel}><sheets>'
                '<sheet name="Summary" sheetId="1" r:id="rId1"/><sheet name="March" sheetId="2" r:id="rId2"/></sheets></workbook>')
    workbook_rels = ('<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                     '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>'
                     '<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>'
                     '<Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>'
                     '<Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>'
                     "</Relationships>")
    content_types = ('<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                     '<Default Extension="xml" ContentType="application/xml"/>'
                     '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
                     '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
                     "</Types>")
    root_rels = ('<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                 '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>'
                 "</Relationships>")
    parts = {
        "[Content_Types].xml": content_types,
        "_rels/.rels": root_rels,
        "xl/workbook.xml": workbook,
        "xl/_rels/workbook.xml.rels": workbook_rels,
        "xl/worksheets/sheet1.xml": summary,
        "xl/worksheets/sheet2.xml": march,
        "xl/sharedStrings.xml": sst,
        "xl/styles.xml": styles,
    }
    with zipfile.ZipFile(HERE / "clinic.xlsx", "w", zipfile.ZIP_DEFLATED) as z:
        for name, text in parts.items():
            info = zipfile.ZipInfo(name, FIXED)
            info.compress_type = zipfile.ZIP_DEFLATED
            z.writestr(info, text)


def database():
    path = HERE / "clinic.db"
    path.unlink(missing_ok=True)
    db = sqlite3.connect(path)
    db.executescript("""
        create table visits (id integer primary key, day date, clinic text, patients integer, revenue numeric, wait_minutes real);
        insert into visits (day, clinic, patients, revenue, wait_minutes) values
          ('2026-11-01', 'North', 12, 1840.50, 14.5),
          ('2026-11-01', 'South',  9, 1210.00, 22.0),
          ('2026-11-02', 'North', 15, 2290.25, 11.0),
          ('2026-11-02', 'South', 11, 1595.00, 18.5),
          ('2026-11-03', 'North', 14, 2105.75, 12.5);
    """)
    db.commit()
    db.close()


xlsx()
database()
