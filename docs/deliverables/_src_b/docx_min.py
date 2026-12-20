# -*- coding: utf-8 -*-
"""Minimal OOXML (DOCX) package builder shared by build_protocol.py and
build_guide.py (ShiftNote v0.3 docs, Team-CTRL reference geometry).

Produces a clean package from scratch: no leftover RoboCode/foreign metadata.
"""
import os
import zipfile
from datetime import datetime, timezone

from lxml import etree

W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
WP = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
A = "http://schemas.openxmlformats.org/drawingml/2006/main"
PIC = "http://schemas.openxmlformats.org/drawingml/2006/picture"

NSDECL = {
    "w": W,
    "r": R,
    "wp": WP,
    "a": A,
    "pic": PIC,
}


def q(ns, tag):
    return "{%s}%s" % (ns, tag)


def sub(parent, ns, tag, attrs=None, text=None):
    """attrs: key without '{' -> attribute in ns; '@name' -> unqualified attribute
    (DrawingML / WordprocessingDrawing style); '{ns}name' -> Clark-qualified."""
    e = etree.SubElement(parent, q(ns, tag))
    for k, v in (attrs or {}).items():
        if k.startswith("@"):
            e.set(k[1:], str(v))
        elif k.startswith("{"):
            e.set(k, str(v))
        else:
            e.set(q(ns, k), str(v))
    if text is not None:
        e.text = text
    return e


def wsub(parent, tag, attrs=None, text=None):
    return sub(parent, W, tag, attrs, text)


# ---------------------------------------------------------------------------
# Runs and paragraphs
# ---------------------------------------------------------------------------
def add_rpf(rpr, sz_half_pts, bold=False, italic=False, rfonts="Times New Roman", lang=True):
    wsub(rpr, "rFonts", {"ascii": rfonts, "hAnsi": rfonts, "cs": rfonts, "eastAsia": rfonts})
    if bold:
        wsub(rpr, "b")
        wsub(rpr, "bCs")
    if italic:
        wsub(rpr, "i")
        wsub(rpr, "iCs")
    wsub(rpr, "sz", {"val": sz_half_pts})
    wsub(rpr, "szCs", {"val": sz_half_pts})
    if lang:
        wsub(rpr, "lang", {"val": "ru-RU", "eastAsia": "ru-RU", "bidi": "ar-SA"})
    return rpr


def add_run(p, lines, sz_half_pts, bold=False, italic=False):
    """lines: str or list[str]; list items are joined with <w:br/>."""
    r = wsub(p, "r")
    rpr = wsub(r, "rPr")
    add_rpf(rpr, sz_half_pts, bold, italic)
    if isinstance(lines, str):
        lines = [lines]
    for i, ln in enumerate(lines):
        if i:
            wsub(r, "br")
        t = wsub(r, "t", text=ln)
        t.set("{http://www.w3.org/XML/1998/namespace}space", "preserve")
    return r


def make_p(parent, lines=None, sz=28, jc=None, first_line=None, left=None, right=None,
           line=240, line_rule="auto", before=0, after=0, keep_next=False,
           keep_lines=False, page_break_before=False, bold=False, italic=False,
           hanging=None, tabs=None):
    p = wsub(parent, "p")
    ppr = wsub(p, "pPr")
    if keep_next:
        wsub(ppr, "keepNext")
    if keep_lines:
        wsub(ppr, "keepLines")
    if page_break_before:
        wsub(ppr, "pageBreakBefore")
    if tabs:
        tabs_el = wsub(ppr, "tabs")
        for pos, val in tabs:
            wsub(tabs_el, "tab", {"val": val, "pos": pos})
    if before or after or line != 240 or line_rule != "auto":
        sa = {"after": after, "line": line, "lineRule": line_rule}
        if before:
            sa["before"] = before
        wsub(ppr, "spacing", sa)
    ind = {}
    if left is not None:
        ind["left"] = left
    if right is not None:
        ind["right"] = right
    if first_line is not None:
        ind["firstLine"] = first_line
    if hanging is not None:
        ind["hanging"] = hanging
    if ind:
        wsub(ppr, "ind", ind)
    if jc:
        wsub(ppr, "jc", {"val": jc})
    if lines is not None:
        add_run(p, lines, sz, bold=bold, italic=italic)
    return p


def make_image_p(parent, rid, docpr_id, name, descr, cx_emu, cy_emu, border_emu,
                 sz=28, jc="center", before=0):
    """Paragraph with an inline picture and an explicit border (a:ln)."""
    p = wsub(parent, "p")
    ppr = wsub(p, "pPr")
    wsub(ppr, "keepNext")
    spac = {"after": 0, "line": 240, "lineRule": "auto"}
    if before:
        spac["before"] = before
    wsub(ppr, "spacing", spac)
    wsub(ppr, "jc", {"val": jc})
    r = wsub(p, "r")
    rpr = wsub(r, "rPr")
    add_rpf(rpr, sz)
    drawing = wsub(r, "drawing")
    inline = sub(drawing, WP, "inline", {"@distT": 0, "@distB": 0, "@distL": 0, "@distR": 0})
    sub(inline, WP, "extent", {"@cx": cx_emu, "@cy": cy_emu})
    sub(inline, WP, "effectExtent", {"@l": 0, "@t": 0, "@r": 0, "@b": 0})
    sub(inline, WP, "docPr", {"@id": docpr_id, "@name": name, "@descr": descr})
    cngf = sub(inline, WP, "cNvGraphicFramePr")
    sub(cngf, A, "graphicFrameLocks", {"@noChangeAspect": 1})
    graphic = sub(inline, A, "graphic")
    gd = sub(graphic, A, "graphicData", {"@uri": PIC})
    pic = sub(gd, PIC, "pic")
    nv = sub(pic, PIC, "nvPicPr")
    sub(nv, PIC, "cNvPr", {"@id": docpr_id, "@name": os.path.basename(name) + ".png", "@descr": descr})
    sub(nv, PIC, "cNvPicPr")
    bf = sub(pic, PIC, "blipFill")
    blip = sub(bf, A, "blip", {})
    blip.set(q(R, "embed"), rid)
    stretch = sub(bf, A, "stretch")
    sub(stretch, A, "fillRect")
    sp = sub(pic, PIC, "spPr")
    xfrm = sub(sp, A, "xfrm")
    sub(xfrm, A, "off", {"@x": 0, "@y": 0})
    sub(xfrm, A, "ext", {"@cx": cx_emu, "@cy": cy_emu})
    pg = sub(sp, A, "prstGeom", {"@prst": "rect"})
    sub(pg, A, "avLst")
    ln = sub(sp, A, "ln", {"@w": border_emu})
    sf = sub(ln, A, "solidFill")
    sub(sf, A, "srgbClr", {"@val": "000000"})
    return p


def make_sectpr(parent, w_=11906, h_=16838, margins=None, header_footer=False):
    """A4 portrait section. margins = (top, right, bottom, left, header, footer) twips."""
    margins = margins or (1440, 1440, 1440, 1440, 708, 708)
    if len(margins) == 4:
        margins = tuple(margins) + (708, 708)
    top, right, bottom, left, header, footer = margins
    sect = wsub(parent, "sectPr")
    wsub(sect, "pgSz", {"w": w_, "h": h_})
    attrs = {"top": top, "right": right, "bottom": bottom, "left": left}
    if header_footer:
        attrs.update({"header": header, "footer": footer, "gutter": 0})
    wsub(sect, "pgMar", attrs)
    wsub(sect, "cols", {"space": 708})
    wsub(sect, "docGrid", {"linePitch": 360})
    return sect


# ---------------------------------------------------------------------------
# Document root / package
# ---------------------------------------------------------------------------
def new_document():
    root = etree.Element(q(W, "document"), nsmap=NSDECL)
    body = wsub(root, "body")
    return root, body


def finish_document(root, body, sect_attrs):
    make_sectpr(body, **sect_attrs)
    return etree.tostring(root, xml_declaration=True, encoding="UTF-8", standalone=True)


CONTENT_TYPES = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Default Extension="png" ContentType="image/png"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/><Override PartName="/word/settings.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml"/><Override PartName="/word/fontTable.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.fontTable+xml"/><Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/><Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/></Types>"""

RELS = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/></Relationships>"""

STYLES = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Times New Roman" w:eastAsia="Times New Roman" w:hAnsi="Times New Roman" w:cs="Times New Roman"/><w:sz w:val="28"/><w:szCs w:val="28"/><w:lang w:val="ru-RU" w:eastAsia="ru-RU" w:bidi="ar-SA"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after="0" w:line="240" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:qFormat/><w:pPr><w:widowControl w:val="0"/><w:jc w:val="both"/></w:pPr></w:style><w:style w:type="character" w:default="1" w:styleId="DefaultParagraphFont"><w:name w:val="Default Paragraph Font"/><w:uiPriority w:val="1"/><w:semiHidden/><w:unhideWhenUsed/></w:style><w:style w:type="table" w:default="1" w:styleId="TableNormal"><w:name w:val="Normal Table"/><w:uiPriority w:val="99"/><w:semiHidden/><w:unhideWhenUsed/><w:tblPr><w:tblInd w:w="0" w:type="dxa"/><w:tblCellMar><w:top w:w="0" w:type="dxa"/><w:left w:w="108" w:type="dxa"/><w:bottom w:w="0" w:type="dxa"/><w:right w:w="108" w:type="dxa"/></w:tblCellMar></w:tblPr></w:style></w:styles>"""

SETTINGS = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:settings xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:zoom w:percent="100"/><w:defaultTabStop w:val="708"/><w:characterSpacingControl w:val="doNotCompress"/><w:compat><w:compatSetting w:name="compatibilityMode" w:uri="http://schemas.microsoft.com/office/word" w:val="15"/></w:compat></w:settings>"""

FONT_TABLE = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:fonts xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:font w:name="Times New Roman"><w:panose1 w:val="02020603050405020304"/><w:charset w:val="CC"/><w:family w:val="roman"/><w:pitch w:val="variable"/><w:sig w:usb0="E0002EFF" w:usb1="C000785B" w:usb2="00000009" w:usb3="00000000" w:csb0="000001FF" w:csb1="00000000"/></w:font></w:fonts>"""

CORE = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:dcmitype="http://purl.org/dc/dcmitype/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><dc:title>{title}</dc:title><dc:creator></dc:creator><cp:lastModifiedBy></cp:lastModifiedBy><cp:revision>1</cp:revision><dcterms:created xsi:type="dcterms:W3CDTF">{ts}</dcterms:created><dcterms:modified xsi:type="dcterms:W3CDTF">{ts}</dcterms:modified></cp:coreProperties>"""

APP = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties" xmlns:vt="http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes"><Template>Normal.dotm</Template><Application>Microsoft Office Word</Application><DocSecurity>0</DocSecurity><ScaleCrop>false</ScaleCrop><Company></Company><LinksUpToDate>false</LinksUpToDate><SharedDoc>false</SharedDoc><HyperlinksChanged>false</HyperlinksChanged><AppVersion>16.0000</AppVersion></Properties>"""


def write_package(out_path, document_bytes, images, title):
    """images: list of (rid, media_name, png_bytes)."""
    ts = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    rels = ['<?xml version="1.0" encoding="UTF-8" standalone="yes"?>',
            '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">',
            '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>',
            '<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings" Target="settings.xml"/>',
            '<Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/fontTable" Target="fontTable.xml"/>']
    for rid, name, _ in images:
        rels.append('<Relationship Id="%s" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="media/%s"/>' % (rid, name))
    rels.append('</Relationships>')
    doc_rels = "".join(rels).encode("utf-8")
    if os.path.exists(out_path):
        os.remove(out_path)
    with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("[Content_Types].xml", CONTENT_TYPES.encode("utf-8"))
        z.writestr("_rels/.rels", RELS.encode("utf-8"))
        z.writestr("word/document.xml", document_bytes)
        z.writestr("word/_rels/document.xml.rels", doc_rels)
        z.writestr("word/styles.xml", STYLES.encode("utf-8"))
        z.writestr("word/settings.xml", SETTINGS.encode("utf-8"))
        z.writestr("word/fontTable.xml", FONT_TABLE.encode("utf-8"))
        z.writestr("docProps/core.xml", CORE.format(title=title, ts=ts).encode("utf-8"))
        z.writestr("docProps/app.xml", APP.encode("utf-8"))
        for _, name, data in images:
            z.writestr("word/media/" + name, data)


# ---------------------------------------------------------------------------
# Word -> PDF (Word COM via PowerShell), shared by both builders
# ---------------------------------------------------------------------------
def export_pdf(ps1, docx_path, pdf_path):
    import subprocess
    import time
    if os.path.exists(pdf_path):
        os.remove(pdf_path)
    r = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ps1,
                        "-In", docx_path, "-Out", pdf_path],
                       capture_output=True, text=True, timeout=300)
    for _ in range(60):                       # Word may release the PDF a moment after returning
        if os.path.exists(pdf_path) and os.path.getsize(pdf_path) > 0:
            return
        time.sleep(0.25)
    raise RuntimeError("Word export failed: %s %s" % (r.stdout, r.stderr))
