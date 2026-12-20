# -*- coding: utf-8 -*-
"""Final scan of ShiftNote deliverables (v0.3).

Checks, for each deliverable:
  * DOCX: zip parts, media count, drawings/tables/paragraphs, sectPr margins,
    docProps (creator/lastModifiedBy/company empty, title set), forbidden tokens
    across every XML part (including metadata).
  * PDF:  pages, page size, fonts+sizes, embedded images, caption numbering,
    metadata (author/title/subject/keywords empty), forbidden tokens.
  * DB doc: exported to %TEMP% via Word (word2pdf.ps1) for page/font measurement.
Output: %TEMP%\\bwork\\verify\\verify_deliverables.txt and stdout summary.
Writes only into %TEMP%\\bwork\\verify.
"""
import io
import os
import re
import subprocess
import sys
import zipfile

import fitz  # PyMuPDF

D = r"D:\ShiftNote\docs\deliverables"
SRC = os.path.join(D, "_src_b")
OUT = os.path.join(os.environ.get("TEMP", "."), "bwork", "verify")
os.makedirs(OUT, exist_ok=True)

DOCX_FILES = ["Структура_БД_ShiftNote.docx",
              "Протокол_тестирования_ShiftNote.docx",
              "Руководство_пользователя_ShiftNote.docx"]
PDF_FILES = {"Протокол_тестирования_ShiftNote.docx": "Протокол_тестирования_ShiftNote.pdf",
             "Руководство_пользователя_ShiftNote.docx": "Руководство_пользователя_ShiftNote.pdf"}

# Tokens that must NOT appear in final documents (foreign RoboCode data,
# template-specific wording, old personal/test data, v0.2-only artifacts).
FORBIDDEN = [
    "RoboCode", "robocode", "Robocode", "ROBOCODE", "Робокод", "робокод",
    "Team-CTRL", "team-ctrl", "TEAM-CTRL",
    "Вымышленный абонент", "вымышленный абонент", "Вымышленная",
    "UI-TEST", "UI_TEST", "UITEST", "Test UI",
    "000-00-00", "+7 (000", "+7(000", "+7000",
    "popup-v02", "native-evidence/v02", "native-evidence\\v02",
    "RoboCode-", "example.com", "@mail",
    "doc_operator_01",  # may legitimately appear? counted separately, not forbidden
]
# tokens counted separately (informational: login appears in screenshots' text only via images;
# it must NOT be typed into document text)
INFO_TOKENS = ["Passw0rd", "Тестовый Оператор", "doc_operator_01", "localhost:5285",
               "v0.3", "v0.2", "v0.1", "ShiftNote"]

lines = []


def out(s=""):
    lines.append(s)
    print(s)


def scan_tokens(text, where, report):
    for tok in FORBIDDEN:
        if tok == "doc_operator_01":
            continue
        c = text.count(tok)
        if c:
            report.append((where, tok, c))
    for tok in INFO_TOKENS:
        c = text.count(tok)
        if c:
            INFO.setdefault(where, []).append((tok, c))


INFO = {}


def docx_scan(path):
    out("\n=== DOCX: %s ===" % os.path.basename(path))
    data = os.path.getsize(path)
    out("bytes=%d" % data)
    z = zipfile.ZipFile(path)
    tz = z.testzip()                 # CRC check of every part; None = archive intact
    names = z.namelist()
    media = [n for n in names if n.startswith("word/media/")]
    xmls = [n for n in names if n.endswith(".xml") or n.endswith(".rels")]
    doc = z.read("word/document.xml").decode("utf-8")
    n_draw = doc.count("<w:drawing>")
    n_tbl = doc.count("<w:tbl>")
    n_p = doc.count("<w:p>") + doc.count("<w:p ")
    out("parts=%d media=%d drawings=%d tables=%d paragraphs=%d" % (len(names), len(media), n_draw, n_tbl, n_p))
    out("testzip=%r" % tz)

    # sectPr
    for m in re.finditer(r"<w:sectPr[\s\S]*?</w:sectPr>", doc):
        s = m.group(0)
        pg = re.search(r'<w:pgSz w:w="(\d+)" w:h="(\d+)"', s)
        mar = re.search(r'<w:pgMar w:top="(-?\d+)" w:right="(-?\d+)" w:bottom="(-?\d+)" w:left="(-?\d+)"', s)
        out("sectPr pgSz w=%s h=%s | pgMar top=%s right=%s bottom=%s left=%s" % (
            pg.group(1) if pg else "?", pg.group(2) if pg else "?",
            *[mar.group(i) if mar else "?" for i in range(1, 5)]))

    # fonts & sizes in document.xml (runs)
    fonts = sorted(set(re.findall(r'w:ascii="([^"]+)"', doc)))
    sizes = sorted(set(int(x) for x in re.findall(r'<w:sz w:val="(\d+)"/>', doc)))
    out("docx fonts=%s sz(half-pt)=%s" % (fonts, sizes))
    # first-line indents
    indent = sorted(set(int(x) for x in re.findall(r'w:firstLine="(\d+)"', doc)))
    out("firstLine twips=%s" % indent)

    # metadata
    core = z.read("docProps/core.xml").decode("utf-8")
    app = z.read("docProps/app.xml").decode("utf-8")
    title = re.search(r"<dc:title>([\s\S]*?)</dc:title>", core)
    creator = re.search(r"<dc:creator>([\s\S]*?)</dc:creator>", core)
    lmb = re.search(r"<cp:lastModifiedBy>([\s\S]*?)</cp:lastModifiedBy>", core)
    company = re.search(r"<Company>([\s\S]*?)</Company>", app)
    out("meta title=%r creator=%r lastModifiedBy=%r company=%r" % (
        title.group(1) if title else None, creator.group(1) if creator else None,
        lmb.group(1) if lmb else None, company.group(1) if company else None))
    meta_ok = bool(title and title.group(1).strip()) and (not creator or not creator.group(1).strip()) \
        and (not lmb or not lmb.group(1).strip()) and (not company or not company.group(1).strip())
    out("meta_ok=%s" % meta_ok)

    # forbidden tokens over every text part (incl. metadata)
    rep = []
    full_text = []
    for n in xmls:
        try:
            t = z.read(n).decode("utf-8")
        except UnicodeDecodeError:
            t = z.read(n).decode("utf-8", "replace")
        scan_tokens(t, os.path.basename(path) + ":" + n, rep)
        if n == "word/document.xml":
            # strip tags for plain text
            plain = re.sub(r"<[^>]+>", "", re.sub(r"</w:p>", "\n", t))
            full_text.append(plain)
    bad = [r for r in rep if r[1] not in ("doc_operator_01",)]
    out("forbidden_hits=%d %s" % (len(bad), bad if bad else ""))
    txt = "\n".join(full_text)
    out("plain_text_chars=%d" % len(txt))
    return dict(bytes=data, media=len(media), drawings=n_draw, tables=n_tbl, paragraphs=n_p,
                meta_ok=meta_ok, forbidden=bad, text=txt, testzip=tz)


def pdf_scan(path, label):
    out("\n=== PDF: %s ===" % os.path.basename(path))
    data = os.path.getsize(path)
    d = fitz.open(path)
    out("bytes=%d pages=%d" % (data, d.page_count))
    sizes = sorted(set((round(p.rect.width, 2), round(p.rect.height, 2)) for p in d))
    out("page_sizes_pt=%s" % sizes)
    fonts = {}
    imgs = 0
    alltext = []
    for p in d:
        for f in p.get_fonts(full=True):
            fonts.setdefault(f[3], set())
        for b in p.get_text("dict")["blocks"]:
            for l in b.get("lines", []):
                for s in l.get("spans", []):
                    fonts.setdefault(s["font"], set()).add(round(s["size"], 2))
        imgs += len([x for x in p.get_images(full=True) if x[0] not in ()]) if False else len(p.get_images(full=True))
        alltext.append(p.get_text("text"))
    fonts_s = {k: sorted(v) for k, v in sorted(fonts.items())}
    # unique image xrefs
    xrefs = set()
    for p in d:
        for im in p.get_images(full=True):
            xrefs.add(im[0])
    out("fonts=%s" % fonts_s)
    out("image_placements=%d unique_xrefs=%d" % (imgs, len(xrefs)))
    meta = d.metadata or {}
    out("meta author=%r title=%r subject=%r keywords=%r creator=%r producer=%r creationDate=%r modDate=%r" % (
        meta.get("author"), meta.get("title"), meta.get("subject"), meta.get("keywords"),
        meta.get("creator"), meta.get("producer"), meta.get("creationDate"), meta.get("modDate")))
    meta_ok = not (meta.get("author") or "").strip() and not (meta.get("title") or "").strip() \
        and not (meta.get("subject") or "").strip() and not (meta.get("keywords") or "").strip()
    out("meta_ok=%s" % meta_ok)
    text = "\n".join(alltext)
    rep = []
    scan_tokens(text, os.path.basename(path), rep)
    out("forbidden_hits=%d %s" % (len(rep), rep if rep else ""))
    # captions
    caps = re.findall(r"^Рисунок 1\.(\d+)\s*[-–—]", text, flags=re.M)
    caps = [int(x) for x in caps]
    seq_ok = caps == list(range(1, len(caps) + 1))
    out("captions=%d seq_ok=%s first=%s last=%s" % (len(caps), seq_ok, caps[:3], caps[-3:]))
    # duplicates/missing
    if not seq_ok:
        from collections import Counter
        c = Counter(caps)
        out("  dup=%s" % [k for k, v in c.items() if v > 1])
        out("  missing=%s" % [k for k in range(1, max(caps) + 1) if k not in c])
    d.close()
    return dict(bytes=data, pages=d.page_count if False else len(alltext), fonts=fonts_s,
                images=len(xrefs), captions=caps, meta_ok=meta_ok, forbidden=rep, text=text)


def main():
    out("verify_deliverables.py  (ShiftNote v0.3 deliverables final scan)")
    res = {}
    for f in DOCX_FILES:
        res[f] = docx_scan(os.path.join(D, f))

    # DB doc -> temp PDF via Word
    db_docx = os.path.join(D, "Структура_БД_ShiftNote.docx")
    db_pdf = os.path.join(OUT, "db_verify.pdf")
    if os.path.exists(db_pdf):
        os.remove(db_pdf)
    ps = os.path.join(SRC, "word2pdf.ps1")
    p = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ps,
                        "-In", db_docx, "-Out", db_pdf], capture_output=True, text=True)
    out("\nDB export: rc=%d %s %s" % (p.returncode, p.stdout.strip(), p.stderr.strip()))
    PDF_FILES["Структура_БД_ShiftNote.docx"] = db_pdf

    for f, pdf in PDF_FILES.items():
        if not os.path.isabs(pdf):
            pdf = os.path.join(D, pdf)
        res[f]["pdf"] = pdf_scan(pdf, f)

    # info tokens summary
    out("\n=== INFO TOKENS (document text) ===")
    for k, v in INFO.items():
        out("%s: %s" % (k, v))

    # summary table
    out("\n=== SUMMARY ===")
    for f in DOCX_FILES:
        r = res[f]
        pr = r["pdf"]
        out("%-44s docx=%8d pdf=%8d pages=%2d media=%2d images=%2d captions=%2d tables=%2d meta_ok=%s/%s forb=%d testzip=%r" % (
            f, r["bytes"], pr["bytes"], pr["pages"], r["media"], pr["images"], len(pr["captions"]),
            r["tables"], r["meta_ok"], pr["meta_ok"], len(r["forbidden"]) + len(pr["forbidden"]), r["testzip"]))

    # final file stats for the delivered copies (new mtime / size / sha256 / md5)
    import hashlib
    from datetime import datetime
    out("\n=== FILES (deliverables) ===")
    files = [os.path.join(D, f) for f in DOCX_FILES]
    files += [os.path.join(D, "Протокол_тестирования_ShiftNote.pdf"),
              os.path.join(D, "Руководство_пользователя_ShiftNote.pdf")]
    for fp in files:
        if not os.path.exists(fp):
            out("%s MISSING" % fp)
            continue
        b = open(fp, "rb").read()
        mt = datetime.fromtimestamp(os.path.getmtime(fp)).strftime("%Y-%m-%d %H:%M:%S.%f")
        out("%s\n   size=%d mtime=%s\n   sha256=%s\n   md5=%s" % (
            os.path.basename(fp), len(b), mt, hashlib.sha256(b).hexdigest(), hashlib.md5(b).hexdigest()))

    dst = os.path.join(OUT, "verify_deliverables.txt")
    with io.open(dst, "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")
    print("\nwritten", dst, os.path.getsize(dst))


if __name__ == "__main__":
    main()
