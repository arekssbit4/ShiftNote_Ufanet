# -*- coding: utf-8 -*-
"""Build "Структура БД ShiftNote.docx" (v0.3) following the Team-CTRL reference
"Структура_БД_Robocode_готовый вариант.docx" (same OOXML packaging, styles, page
setup Letter, TNR 14pt paragraphs / 13pt table cells, Table Grid 'af', manual
continuation tables "Продолжение таблицы 1.6.N" with the 1|2|3|4 header row).

Usage: python build_db_structure.py
Iterates: build docx -> Word PDF export (temp) -> fitz table/section analysis ->
adjusts split points -> repeat until layout is stable and clean.
"""
import os
import math
import re
import shutil
import subprocess
import sys
import zipfile
from datetime import datetime, timezone

from lxml import etree
import pymupdf as fitz

HERE = os.path.dirname(os.path.abspath(__file__))
DELIV = os.path.dirname(HERE)                      # D:\ShiftNote\docs\deliverables
REF = r"D:\ShiftNote\docs\reference\team-ctrl\Структура_БД_Robocode_готовый вариант.docx"
OUT = os.path.join(DELIV, "Структура_БД_ShiftNote.docx")
TEMP = os.path.join(os.environ.get("TEMP", r"C:\Users\13121\AppData\Local\Temp"), "bwork", "db")
PS1 = os.path.join(HERE, "word2pdf.ps1")

W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"


def w(tag):
    return "{%s}%s" % (W, tag)


def sub(parent, tag, attrs=None, text=None):
    e = etree.SubElement(parent, w(tag))
    for k, v in (attrs or {}).items():
        e.set(w(k), v)
    if text is not None:
        e.text = text
    return e


# --------------------------------------------------------------------------
# Content (ShiftNote v0.3), verified against D:\ShiftNote\db\schema.sql
# --------------------------------------------------------------------------
TITLE = "1.6 Описание структуры базы данных"
INTRO = ("Для создания базы данных будет использована СУБД MySQL 8.4. Описание структуры "
         "базы данных ShiftNote приведено в таблицах 1.6.1–1.6.4. Все таблицы используют "
         "движок InnoDB и кодировку utf8mb4 с правилом сравнения utf8mb4_0900_ai_ci.")

HEADER = ["Содержание поля", "Имя поля", "Тип, длина", "Примечания"]
NUMS = ["1", "2", "3", "4"]

ENTITIES = [
    {
        "caption": "Таблица 1.6.1 - users (Учётные записи операторов)",
        "short": "users",
        "rows": [
            ["Идентификатор учётной записи оператора", "id", "INT",
             "Обязательное поле, первичный ключ, AUTO_INCREMENT"],
            ["Логин оператора", "login", "VARCHAR(64)",
             "Обязательное поле, уникальный ключ"],
            ["Хеш пароля оператора", "password_hash", "VARCHAR(255)",
             "Обязательное поле, хеш bcrypt"],
            ["Имя оператора", "name", "VARCHAR(128)", "Обязательное поле"],
            ["Следующий номер заявки", "next_ticket_no", "INT",
             "Обязательное поле, значение по умолчанию 1"],
            ["Начало обеда", "lunch_start", "TIME",
             "Необязательное поле (NULL), в БД DEFAULT нет; при регистрации оператора заполняется 14:00:00"],
            ["Конец обеда", "lunch_end", "TIME",
             "Необязательное поле (NULL), в БД DEFAULT нет; при регистрации оператора заполняется 15:00:00"],
            ["Громкость звука уведомлений", "sound_volume", "SMALLINT",
             "Обязательное поле, DEFAULT 40 в БД, допустимо от 0 до 100"],
            ["Дата и время регистрации", "created_at", "DATETIME(6)", "Обязательное поле"],
        ],
    },
    {
        "caption": "Таблица 1.6.2 - notes (Заметки оператора)",
        "short": "notes",
        "rows": [
            ["Идентификатор заметки", "id", "INT",
             "Обязательное поле, первичный ключ, AUTO_INCREMENT"],
            ["Идентификатор владельца заметки", "owner_id", "INT",
             "Обязательное поле, внешний ключ (к users), ON DELETE CASCADE"],
            ["Номер заявки", "ticket_no", "INT",
             "Обязательное поле, уникальный ключ (owner_id, ticket_no)"],
            ["Текст заметки", "text", "TEXT", "Обязательное поле"],
            ["Тег заметки", "tag", "VARCHAR(64)", "Обязательное поле"],
            ["Статус заметки", "status", "ENUM('open','done')",
             "Обязательное поле, индекс (owner_id, status)"],
            ["Дата и время перезвона", "remind_at", "DATETIME(6)",
             "Необязательное поле (NULL), индекс (owner_id, remind_at)"],
            ["Состояние перезвона", "cb_state", "ENUM('none','pending',\n'done','missed')",
             "Обязательное поле"],
            ["Дата и время создания", "created_at", "DATETIME(6)", "Обязательное поле"],
            ["Дата и время изменения", "updated_at", "DATETIME(6)", "Обязательное поле"],
        ],
    },
    {
        "caption": "Таблица 1.6.3 - user_tags (Пользовательские теги)",
        "short": "user_tags",
        "rows": [
            ["Идентификатор тега", "id", "INT",
             "Обязательное поле, первичный ключ, AUTO_INCREMENT"],
            ["Идентификатор владельца тега", "owner_id", "INT",
             "Обязательное поле, внешний ключ (к users), ON DELETE CASCADE"],
            ["Название тега", "name", "VARCHAR(32)",
             "Обязательное поле, уникальный ключ (owner_id, name)"],
            ["Цвет тега", "color", "CHAR(7)", "Обязательное поле, формат #RRGGBB"],
            ["Дата и время создания", "created_at", "DATETIME(6)", "Обязательное поле"],
        ],
    },
    {
        "caption": "Таблица 1.6.4 - refresh_tokens (Токены обновления)",
        "short": "refresh_tokens",
        "rows": [
            ["Идентификатор токена обновления", "id", "BIGINT",
             "Обязательное поле, первичный ключ, AUTO_INCREMENT"],
            ["Идентификатор пользователя", "user_id", "INT",
             "Обязательное поле, внешний ключ (к users), ON DELETE CASCADE, индекс (user_id)"],
            ["Хеш токена обновления", "token_hash", "VARCHAR(64)",
             "Обязательное поле, уникальный ключ"],
            ["Дата и время окончания срока действия", "expires_at", "DATETIME(6)",
             "Обязательное поле"],
            ["Дата и время выпуска токена", "created_at", "DATETIME(6)", "Обязательное поле"],
            ["Дата и время отзыва токена", "revoked_at", "DATETIME(6)",
             "Необязательное поле (NULL)"],
        ],
    },
]

# --------------------------------------------------------------------------
# Column widths: per-table, content-based.  Total table width stays 9576
# twips (479 pt, as in reference tables 1.6.3/1.6.9; the reference tables are
# wider than the 9360-twip text area).  For every entity and column the width
# is at least the longest unbreakable token (real TNR 13 pt glyph metrics from
# C:\Windows\Fonts\times.ttf x RENDER_K, because Word renders text ~4% wider
# than fitz metrics, + cell margins 2 x 108 twips + 20 twips reserve); the
# remaining width is spread in proportion to the column text volume, so each
# table gets its own grid.  "\n" inside a cell is a deliberate line break
# (only the ENUM value list is broken, and only after a comma).
# --------------------------------------------------------------------------
TOTAL_W = 9576
CELL_MARGINS = 2 * 108
SAFE_PAD = 20
RENDER_K = 1.05
TBL_FONT = r"C:\Windows\Fonts\times.ttf"
TBL_FONT_SZ = 13.0


def cell_tokens(text):
    return text.replace("\n", " ").split()


def compute_grids():
    font = fitz.Font(fontfile=TBL_FONT)

    def tw(s):
        return font.text_length(s, fontsize=TBL_FONT_SZ) * 20.0

    grids = []
    for ent in ENTITIES:
        need, mass = [], []
        for c in range(4):
            toks = list(HEADER[c].split()) + [t for r in ent["rows"] for t in cell_tokens(r[c])]
            need.append(int(math.ceil(max(tw(t) for t in toks) * RENDER_K)) + CELL_MARGINS + SAFE_PAD)
            mass.append(sum(tw(r[c].replace("\n", " ")) for r in ent["rows"]))
        rest = TOTAL_W - sum(need)
        if rest < 0:
            raise RuntimeError("table %s does not fit: %r > %d" % (ent["short"], need, TOTAL_W))
        raw = [need[i] + rest * mass[i] / sum(mass) for i in range(4)]
        grid = [int(x // 10) * 10 for x in raw]
        extra = (TOTAL_W - sum(grid)) // 10
        order = sorted(range(4), key=lambda i: -(raw[i] - grid[i]))
        for i in order[:extra]:
            grid[i] += 10
        grid[3] += TOTAL_W - sum(grid)      # 1..9 twips tail -> widest column
        grids.append(grid)
    return grids


GRIDS = compute_grids()


# --------------------------------------------------------------------------
# OOXML builders
# --------------------------------------------------------------------------
def make_rpr(parent, sz, lang=True):
    rpr = sub(parent, "rPr")
    sub(rpr, "rFonts", {"ascii": "Times New Roman", "hAnsi": "Times New Roman", "cs": "Times New Roman"})
    sub(rpr, "sz", {"val": str(sz)})
    sub(rpr, "szCs", {"val": str(sz)})
    if lang:
        sub(rpr, "lang", {"val": "ru-RU"})
    return rpr


def para(kind, text="", page_break=False):
    """kind: h (heading, line 480), b (body/caption, jc both), e (empty),
    cont (continuation caption, no jc)."""
    p = etree.Element(w("p"))
    ppr = sub(p, "pPr")
    if page_break:
        sub(ppr, "pageBreakBefore")
    if kind in ("h", "b", "cont", "e"):
        if kind in ("h", "b", "cont"):
            sub(ppr, "keepNext")
        line = "480" if kind == "h" else "360"
        sub(ppr, "spacing", {"after": "0", "line": line, "lineRule": "auto"})
        sub(ppr, "ind", {"firstLine": "567"})
        if kind in ("h", "b"):
            sub(ppr, "jc", {"val": "both"})
        if kind in ("h", "b", "cont"):
            pass
        make_rpr(ppr, 28)
    else:
        raise ValueError(kind)
    if text:
        r = sub(p, "r")
        make_rpr(r, 28)
        t = sub(r, "t", text=text)
        if text != text.strip():
            t.set("{http://www.w3.org/XML/1998/namespace}space", "preserve")
    return p


def make_cell(width, text, keep=False):
    tc = etree.Element(w("tc"))
    tcpr = sub(tc, "tcPr")
    sub(tcpr, "tcW", {"w": str(width), "type": "dxa"})
    p = sub(tc, "p")
    ppr = sub(p, "pPr")
    if keep:
        sub(ppr, "keepNext")
    sub(ppr, "jc", {"val": "center"})
    make_rpr(ppr, 26)
    for i, part in enumerate(text.split("\n")):
        r = sub(p, "r")
        make_rpr(r, 26)
        if i > 0:
            sub(r, "br")                     # deliberate break (ENUM value list)
        if part:
            t = sub(r, "t", text=part)
            if part != part.strip():
                t.set("{http://www.w3.org/XML/1998/namespace}space", "preserve")
    return tc


def make_row(grid, cells, keep=False):
    tr = etree.Element(w("tr"))
    trpr = sub(tr, "trPr")          # keep each row on one page (neatness)
    sub(trpr, "cantSplit")
    for i, cell in enumerate(cells):
        tr.append(make_cell(grid[i], cell, keep))
    return tr


def make_table(grid, rows, keep_first=0):
    tbl = etree.Element(w("tbl"))
    tblpr = sub(tbl, "tblPr")
    sub(tblpr, "tblStyle", {"val": "af"})
    sub(tblpr, "tblW", {"w": "0", "type": "auto"})
    sub(tblpr, "tblLayout", {"type": "fixed"})
    sub(tblpr, "tblLook", {"val": "04A0", "firstRow": "1", "lastRow": "0", "firstColumn": "1",
                           "lastColumn": "0", "noHBand": "0", "noVBand": "1"})
    tg = sub(tbl, "tblGrid")
    for g in grid:
        sub(tg, "gridCol", {"w": str(g)})
    for i, cells in enumerate(rows):
        tbl.append(make_row(grid, cells, keep=(i < keep_first)))
    return tbl


def build_document_xml(ref_doc_root, splits):
    """splits: list per entity of list[int] = data-row counts per part.
    [9] -> single table. [5, 4] -> part1 5 rows + continuation with 4 rows."""
    root = etree.Element(ref_doc_root.tag, attrib=dict(ref_doc_root.attrib), nsmap=ref_doc_root.nsmap)
    body = sub(root, "body")

    body.append(para("h", TITLE))
    body.append(para("b", INTRO))

    for idx, ent in enumerate(ENTITIES):
        rows = ent["rows"]
        parts = splits[idx]
        assert sum(parts) == len(rows) and all(p > 0 for p in parts), (idx, parts)
        pos = 0
        for pi, cnt in enumerate(parts):
            grid = GRIDS[idx]
            if pi == 0:
                # Notes start on a fresh page: without this Word puts the caption +
                # header at the bottom of page 1 and breaks the table without a
                # "Продолжение" caption (checked: split points oscillate A<->B).
                body.append(para("b", ent["caption"], page_break=(idx == 1)))
                trows = [HEADER]
            else:
                body.append(para("e", ""))
                body.append(para("cont", "Продолжение таблицы %s" % ent["caption"].split(" - ")[0].replace("Таблица ", "")))
                trows = []
            if len(parts) > 1:
                trows.append(NUMS)                     # 1|2|3|4 row like the reference
            n_keep = len(trows)                        # caption/header/nums stick to the first data row
            for r in rows[pos:pos + cnt]:
                trows.append(r)
            pos += cnt
            body.append(make_table(grid, trows, keep_first=n_keep))

    body.append(para("e", ""))     # like the reference: trailing empty paragraph before sectPr

    # section properties: copy the reference final sectPr verbatim
    ref_body = ref_doc_root.find(w("body"))
    sect = ref_body.find(w("sectPr"))
    body.append(etree.fromstring(etree.tostring(sect)))
    return root


# --------------------------------------------------------------------------
# docProps (cleaned: no RoboCode, no foreign authors)
# --------------------------------------------------------------------------
CORE = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:dcmitype="http://purl.org/dc/dcmitype/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><dc:title>Структура БД ShiftNote</dc:title><dc:creator></dc:creator><cp:lastModifiedBy></cp:lastModifiedBy><cp:revision>1</cp:revision><dcterms:created xsi:type="dcterms:W3CDTF">{ts}</dcterms:created><dcterms:modified xsi:type="dcterms:W3CDTF">{ts}</dcterms:modified></cp:coreProperties>"""

APP = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties" xmlns:vt="http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes"><Template>Normal.dotm</Template><Application>Microsoft Office Word</Application><DocSecurity>0</DocSecurity><ScaleCrop>false</ScaleCrop><Company></Company><LinksUpToDate>false</LinksUpToDate><SharedDoc>false</SharedDoc><HyperlinksChanged>false</HyperlinksChanged><AppVersion>16.0000</AppVersion></Properties>"""


def write_docx(ref_zip, doc_root, out_path):
    ts = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    doc_bytes = etree.tostring(doc_root, xml_declaration=True, encoding="UTF-8", standalone=True)
    replacements = {
        "word/document.xml": doc_bytes,
        "docProps/core.xml": CORE.format(ts=ts).encode("utf-8"),
        "docProps/app.xml": APP.encode("utf-8"),
    }
    with zipfile.ZipFile(ref_zip) as zin:
        names = zin.namelist()
        with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as zout:
            for n in names:
                data = replacements.get(n, zin.read(n))
                zout.writestr(n, data)


# --------------------------------------------------------------------------
# PDF export + analysis
# --------------------------------------------------------------------------
def export_pdf(docx_path, pdf_path):
    if os.path.exists(pdf_path):
        os.remove(pdf_path)
    r = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", PS1,
                        "-In", docx_path, "-Out", pdf_path],
                       capture_output=True, text=True, timeout=240)
    import time
    for _ in range(40):                       # Word may release the PDF a moment after returning
        if os.path.exists(pdf_path) and os.path.getsize(pdf_path) > 0:
            break
        time.sleep(0.25)
    if not (os.path.exists(pdf_path) and os.path.getsize(pdf_path) > 0):
        raise RuntimeError("Word export failed: %s %s" % (r.stdout, r.stderr))


def norm(s):
    return re.sub(r"\s+", " ", (s or "")).strip()


# Table column boundaries on the page: table left edge 66.6 pt, width = GRID/20 pt.
# Each entity has its own grid (GRIDS), so the bands are computed per entity.
COL_X0 = 66.6


def bands_for(ei):
    b = [COL_X0]
    for g in GRIDS[ei]:
        b.append(b[-1] + g / 20.0)
    return b


def analyze(pdf_path):
    """Text-line based analysis (robust across page breaks): walks the lines of
    every page, matches column-2 cells against the expected flat row sequence,
    records on which page each row landed and where captions are."""
    doc = fitz.open(pdf_path)
    flat = []
    for ei, ent in enumerate(ENTITIES):
        for ri, r in enumerate(ent["rows"]):
            flat.append((ei, ri, r[1]))
    k = 0
    where = [[[] for _ in range(len(e["rows"]))] for e in ENTITIES]   # where[ei][ri] = [(page, y)]
    log = []
    caps = {}   # ei -> [(page, kind, y)]
    for pno, page in enumerate(doc, start=1):
        lines = []
        for b in page.get_text("dict")["blocks"]:
            if b["type"] != 0:
                continue
            for l in b["lines"]:
                txt = norm("".join(s["text"] for s in l["spans"]))
                if not txt:
                    continue
                x0, y0, x1, y1 = l["bbox"]
                lines.append((round(y0, 1), round(x0, 1), round(x1, 1), txt))
        lines.sort()
        for y0, x0, x1, txt in lines:
            m2 = re.match(r"^Продолжение таблицы 1\.6\.(\d+)", txt)
            m1 = re.match(r"^Таблица 1\.6\.(\d+)", txt)
            if m2:
                caps.setdefault(int(m2.group(1)), []).append((pno, "cont", y0))
                continue
            if m1:
                caps.setdefault(int(m1.group(1)), []).append((pno, "cap", y0))
                continue
            # column-2 band = the cell with the field name (grid of the expected entity)
            ei_k = flat[k][0] if k < len(flat) else len(ENTITIES) - 1
            bands = bands_for(ei_k)
            if x0 >= bands[1] - 1 and x1 <= bands[2] + 1 and (x1 - x0) < (bands[2] - bands[1]) - 6:
                if txt in ("Имя поля", "2"):          # header / 1|2|3|4 row artifacts
                    continue
                if k < len(flat) and txt == flat[k][2]:
                    ei, ri, _ = flat[k]
                    where[ei][ri].append((pno, y0))
                    k += 1
                else:
                    exp = flat[k][2] if k < len(flat) else None
                    log.append("page %d: unexpected col2 line %r (expected %r)" % (pno, txt, exp))
    if k != len(flat):
        log.append("matched %d of %d rows" % (k, len(flat)))
    return where, caps, log, doc.page_count


def splits_from_where(where):
    out = []
    for ei, ent in enumerate(ENTITIES):
        pages_order = []
        for ri in range(len(ent["rows"])):
            pgs = where[ei][ri]
            if len(pgs) != 1:
                raise RuntimeError("entity %d row %d appears on pages %r" % (ei + 1, ri, pgs))
            if not pages_order or pages_order[-1][0] != pgs[0][0]:
                pages_order.append([pgs[0][0], 1])
            else:
                pages_order[-1][1] += 1
        out.append([c for _, c in pages_order])
    return out


def check_captions(where, caps):
    """Every caption (first/continuation) must sit on the same page and above
    the first row of the part it introduces."""
    problems = []
    for ei, ent in enumerate(ENTITIES):
        parts = []      # [page, first_row_y]
        for ri in range(len(ent["rows"])):
            pgs = where[ei][ri]
            if len(pgs) != 1:
                problems.append("entity %d row %d: pages %r" % (ei + 1, ri, pgs))
                continue
            if not parts or parts[-1][0] != pgs[0][0]:
                parts.append([pgs[0][0], pgs[0][1]])
        cl = caps.get(ei + 1, [])
        cap = [(p, y) for p, kind, y in cl if kind == "cap"]
        cont = [(p, y) for p, kind, y in cl if kind == "cont"]
        if [p for p, _ in cap] != [p for p, _ in parts[:1]]:
            problems.append("entity %d: caption pages %r vs first part page %r" % (ei + 1, cap, parts[:1]))
        elif cap and cap[0][1] > parts[0][1]:
            problems.append("entity %d: caption below its table" % (ei + 1))
        if [p for p, _ in cont] != [p for p, _ in parts[1:]]:
            problems.append("entity %d: continuation pages %r vs parts pages %r" % (ei + 1, cont, parts[1:]))
        elif len(cont) == len(parts[1:]) and any(c[1] > p[1] for c, p in zip(cont, parts[1:])):
            problems.append("entity %d: continuation caption below its rows" % (ei + 1))
    return problems


def main():
    os.makedirs(TEMP, exist_ok=True)
    with zipfile.ZipFile(REF) as z:
        ref_root = etree.fromstring(z.read("word/document.xml"))
    splits = [[len(e["rows"])] for e in ENTITIES]
    tmp_docx = os.path.join(TEMP, "db_draft.docx")
    tmp_pdf = os.path.join(TEMP, "db_draft.pdf")
    history = []
    ok = False
    for it in range(1, 15):
        root = build_document_xml(ref_root, splits)
        write_docx(REF, root, tmp_docx)
        export_pdf(tmp_docx, tmp_pdf)
        where, caps, log, npages = analyze(tmp_pdf)
        problems = check_captions(where, caps)
        new_splits = splits_from_where(where)
        print("iter %d: pages=%d splits=%r -> new=%r problems=%r log=%r" % (it, npages, splits, new_splits, problems, log))
        history.append((it, splits, npages))
        if new_splits == splits and not problems and not log:
            ok = True
            break
        if new_splits == splits:
            raise RuntimeError("layouts do not settle: splits=%r problems=%r log=%r" % (splits, problems, log))
        if new_splits in [h[1] for h in history[:-1]]:
            print("WARNING cycle detected at iter", it, new_splits)
        splits = new_splits
    if not ok:
        raise RuntimeError("no convergence in 14 iterations")
    shutil.copyfile(tmp_docx, OUT)
    shutil.copyfile(tmp_pdf, os.path.join(TEMP, "db_final.pdf"))
    print("written", OUT, os.path.getsize(OUT), "bytes; final splits:", splits)


if __name__ == "__main__":
    main()
