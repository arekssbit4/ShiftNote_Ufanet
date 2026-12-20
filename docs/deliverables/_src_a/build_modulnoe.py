# -*- coding: utf-8 -*-
"""
ShiftNote modular scheme (аналог robocode_modulnoe.vsdx / robocode_modulnoe.pdf).

Строит:
  D:\\ShiftNote\\docs\\deliverables\\shiftnote_modulnoe.pdf   — векторный PDF 2448x648 pt (34x9 in)
  D:\\ShiftNote\\docs\\deliverables\\shiftnote_modulnoe.vsdx  — пакет-копия эталона с переписанным page1.xml

Координаты блоков/линий заданы в дюймах в системе Visio (PinX слева направо, PinY снизу вверх),
как в эталоне robocode_modulnoe.vsdx. В PDF: x_pt = x*72, y_pt = (9 - y)*72.
Запуск:  PYTHONIOENCODING=utf-8 python build_modulnoe.py
"""
import copy
import io
import math
import os
import sys
import zipfile
from lxml import etree

import pymupdf

HERE = os.path.dirname(os.path.abspath(__file__))
DELIV = os.path.dirname(HERE)                                   # D:\ShiftNote\docs\deliverables
REF = os.path.normpath(os.path.join(DELIV, '..', 'reference', 'team-ctrl', 'robocode_modulnoe.vsdx'))
OUT_PDF = os.path.join(DELIV, 'shiftnote_modulnoe.pdf')
OUT_VSDX = os.path.join(DELIV, 'shiftnote_modulnoe.vsdx')
FONT = r'C:\Windows\Fonts\calibri.ttf'

# ----------------------------------------------------------------------------
# 1. Геометрия (дюймы Visio)
# ----------------------------------------------------------------------------
COLS = [3.0, 6.5, 10.0, 13.5, 17.0, 20.5, 24.0, 27.5, 31.0]   # c1..c9
R1, R2, R3, R4, R5, R6, R7 = 8.15, 7.15, 6.05, 4.72, 3.35, 2.20, 1.05

# (id, текст, cx, cy, w, h, кегль_pt, kind)
BOXES = [
    (1,  'shiftnote (MySQL 8.4)',          17.0, R1, 2.70, 0.70, 8.5, 'db'),
    (2,  'ShiftNote.Api (Program.cs)',     17.0, R2, 2.90, 0.75, 9.5, 'proc'),
    (3,  'StartupConfiguration.cs',        17.0, R3, 2.50, 0.60, 8.5, 'proc'),
    (4,  'ErrorHandlingMiddleware.cs',     20.5, R3, 2.70, 0.60, 8.5, 'proc'),
    (5,  'JwtTokenService.cs',             24.0, R3, 2.20, 0.60, 8.5, 'proc'),
    (6,  'ShiftNote.Client (WinForms)',    31.0, R3, 2.70, 0.70, 9.5, 'proc'),
    (7,  'AuthEndpoints.cs',                3.0, R4, 2.60, 0.70, 8.5, 'proc'),
    (8,  'NotesEndpoints.cs',               6.5, R4, 2.60, 0.70, 8.5, 'proc'),
    (9,  'TagsEndpoints.cs',               10.0, R4, 2.60, 0.70, 8.5, 'proc'),
    (10, 'ScheduleEndpoints.cs',           13.5, R4, 2.60, 0.70, 8.5, 'proc'),
    (11, 'SoundEndpoints.cs',              17.0, R4, 2.60, 0.70, 8.5, 'proc'),
    (12, 'ShiftNote.Shared (Contracts.cs)', 24.0, R4, 2.60, 0.65, 9.0, 'proc'),
    (13, 'ShiftNote.UI (Razor)',           27.5, R4, 2.40, 0.65, 8.5, 'proc'),
    (14, 'MainForm.cs',                    31.0, R4, 2.40, 0.65, 8.5, 'proc'),
    (15, 'AuthService.cs',                  3.0, R5, 2.60, 0.60, 8.5, 'proc'),
    (16, 'NoteRules.cs',                    6.5, R5, 2.60, 0.60, 8.5, 'proc'),
    (17, 'ShiftNoteDb.cs',                 10.0, R5, 2.60, 0.60, 8.5, 'proc'),
    (18, 'ScheduleRules.cs',               13.5, R5, 2.60, 0.60, 8.5, 'proc'),
    (19, 'SoundRules.cs',                  17.0, R5, 2.60, 0.60, 8.5, 'proc'),
    (20, 'NoteQueries.cs',                 20.5, R5, 2.60, 0.60, 8.5, 'proc'),
    (21, 'DomainConstants.cs',             24.0, R5, 2.60, 0.60, 8.5, 'proc'),
    (22, 'NativeNotifications.cs',          3.0, R6, 2.60, 0.60, 8.5, 'proc'),
    (23, 'NotificationSound.cs',            6.5, R6, 2.60, 0.60, 8.5, 'proc'),
    (24, 'AppSettingsStore.cs',            10.0, R6, 2.60, 0.60, 8.5, 'proc'),
    (25, 'IdleTracker.cs',                 13.5, R6, 2.60, 0.60, 8.5, 'proc'),
    (26, 'UiDispatcher.cs',                17.0, R6, 2.60, 0.60, 8.5, 'proc'),
    (27, 'ShiftNoteApiClient.cs',          20.5, R6, 2.60, 0.60, 8.5, 'proc'),
    (28, 'AuthScreen.razor',                3.0, R7, 2.60, 0.60, 8.5, 'proc'),
    (29, 'MainScreen.razor',                6.5, R7, 2.60, 0.60, 8.5, 'proc'),
    (30, 'NoteForm.razor',                 10.0, R7, 2.60, 0.60, 8.5, 'proc'),
    (31, 'SettingsDialog.razor',           13.5, R7, 2.60, 0.60, 8.5, 'proc'),
    (32, 'LunchSchedule.cs',               17.0, R7, 2.60, 0.60, 8.5, 'proc'),
    (33, 'SoundVolumePolicy.cs',           20.5, R7, 2.60, 0.60, 8.5, 'proc'),
    (34, 'tests/api',                      24.0, R7, 2.60, 0.60, 8.5, 'proc'),
    (35, 'tests/client',                   27.5, R7, 2.60, 0.60, 8.5, 'proc'),
    (36, 'tests/host',                     31.0, R7, 2.60, 0.60, 8.5, 'proc'),
]

# Коннекторы: (points[(x,y)...] в дюймах Visio, arrow: bool, kind: 'straight'|'elbow')
# Прямые = 1 отрезок; elbow = ломаная (первая точка Begin, последняя End).
def _v(x, y0, y1):
    return [(x, y0), (x, y1)]

CONNECTORS = [
    # --- API: дерево ---
    ([(17.0, 7.80), (17.0, 7.525)], True,  'straight'),   # 37  DB -> API
    ([(17.0, 6.775), (17.0, 6.35)], True,  'straight'),   # 38  API -> StartupConfiguration
    ([(18.25, 6.05), (19.15, 6.05)], True, 'straight'),   # 39  Startup -> ErrorHandlingMiddleware
    ([(21.85, 6.05), (22.90, 6.05)], True, 'straight'),   # 40  ErrorHandlingMiddleware -> JwtTokenService
    ([(17.0, 5.75), (17.0, 5.35)], False, 'straight'),    # 41  Startup -> шина (без стрелки)
    ([(3.0, 5.35), (24.0, 5.35)], False, 'straight'),     # 42  шина endpoints + Shared
    ([(3.0, 5.35), (3.0, 5.07)], True, 'straight'),       # 43  bus -> AuthEndpoints
    ([(6.5, 5.35), (6.5, 5.07)], True, 'straight'),       # 44  bus -> NotesEndpoints
    ([(10.0, 5.35), (10.0, 5.07)], True, 'straight'),     # 45  bus -> TagsEndpoints
    ([(13.5, 5.35), (13.5, 5.07)], True, 'straight'),     # 46  bus -> ScheduleEndpoints
    ([(17.0, 5.35), (17.0, 5.07)], True, 'straight'),     # 47  bus -> SoundEndpoints
    ([(24.0, 5.35), (24.0, 5.045)], True, 'straight'),    # 48  bus -> ShiftNote.Shared
    ([(3.0, 4.37), (3.0, 3.65)], True, 'straight'),       # 49  AuthEndpoints -> AuthService
    ([(6.5, 4.37), (6.5, 3.65)], True, 'straight'),       # 50  NotesEndpoints -> NoteRules
    ([(10.0, 4.37), (10.0, 3.65)], True, 'straight'),     # 51  TagsEndpoints -> ShiftNoteDb
    ([(13.5, 4.37), (13.5, 3.65)], True, 'straight'),     # 52  ScheduleEndpoints -> ScheduleRules
    ([(17.0, 4.37), (17.0, 3.65)], True, 'straight'),     # 53  SoundEndpoints -> SoundRules
    ([(7.6, 4.37), (7.6, 4.02), (20.5, 4.02), (20.5, 3.65)], True, 'elbow'),  # 54 NotesEndpoints -> NoteQueries
    # --- Клиент ---
    ([(18.45, 7.15), (31.0, 7.15), (31.0, 6.40)], True, 'elbow'),   # 55 API -> ShiftNote.Client (динамический)
    ([(31.0, 5.70), (31.0, 5.045)], True, 'straight'),               # 56 Client -> MainForm
    ([(29.80, 4.72), (28.70, 4.72)], True, 'straight'),              # 57 MainForm -> ShiftNote.UI
    ([(31.0, 4.395), (31.0, 1.80)], False, 'straight'),              # 58 ствол вниз от MainForm (без стрелки)
    ([(3.0, 2.85), (31.0, 2.85)], False, 'straight'),                # 59 шина host-модулей
    ([(3.0, 2.85), (3.0, 2.50)], True, 'straight'),                  # 60 -> NativeNotifications
    ([(6.5, 2.85), (6.5, 2.50)], True, 'straight'),                  # 61 -> NotificationSound
    ([(10.0, 2.85), (10.0, 2.50)], True, 'straight'),                # 62 -> AppSettingsStore
    ([(13.5, 2.85), (13.5, 2.50)], True, 'straight'),                # 63 -> IdleTracker
    ([(17.0, 2.85), (17.0, 2.50)], True, 'straight'),                # 64 -> UiDispatcher
    ([(20.5, 2.85), (20.5, 2.50)], True, 'straight'),                # 65 -> ShiftNoteApiClient
    ([(3.0, 1.80), (31.0, 1.80)], False, 'straight'),                # 66 нижняя шина (экраны, политики, tests)
    ([(3.0, 1.80), (3.0, 1.35)], True, 'straight'),                  # 67 -> AuthScreen.razor
    ([(6.5, 1.80), (6.5, 1.35)], True, 'straight'),                  # 68 -> MainScreen.razor
    ([(10.0, 1.80), (10.0, 1.35)], True, 'straight'),                # 69 -> NoteForm.razor
    ([(13.5, 1.80), (13.5, 1.35)], True, 'straight'),                # 70 -> SettingsDialog.razor
    ([(17.0, 1.80), (17.0, 1.35)], True, 'straight'),                # 71 -> LunchSchedule.cs
    ([(20.5, 1.80), (20.5, 1.35)], True, 'straight'),                # 72 -> SoundVolumePolicy.cs
    ([(24.0, 1.80), (24.0, 1.35)], True, 'straight'),                # 73 -> tests/api
    ([(27.5, 1.80), (27.5, 1.35)], True, 'straight'),                # 74 -> tests/client
    ([(31.0, 1.80), (31.0, 1.35)], True, 'straight'),                # 75 -> tests/host
]

PAGE_W_IN, PAGE_H_IN = 34.0, 9.0
PAGE_W_PT, PAGE_H_PT = 2448.0, 648.0
# Кегли в PDF: 8.5 -> 8.52, 9.5 -> 9.48, 9.0 -> 9.0 (как измерено в эталонном PDF)
PDF_SIZE = {8.5: 8.52, 9.5: 9.48, 9.0: 9.0}


def to_pt(x, y):
    """дюймы Visio -> пункты PDF (y вниз)."""
    return x * 72.0, (PAGE_H_IN - y) * 72.0


# ----------------------------------------------------------------------------
# 2. PDF
# ----------------------------------------------------------------------------
def build_pdf():
    doc = pymupdf.open()
    page = doc.new_page(width=PAGE_W_PT, height=PAGE_H_PT)
    font = pymupdf.Font(fontfile=FONT)

    def finish(shape, fill):
        shape.finish(color=(0, 0, 0), fill=fill, width=0.75, closePath=False,
                     lineCap=1, lineJoin=1)

    # рамка страницы (в эталонном PDF — первый штрих по всему листу)
    sh = page.new_shape()
    sh.draw_rect(pymupdf.Rect(0.375, 0.375, PAGE_W_PT - 0.375, PAGE_H_PT - 0.375))
    finish(sh, None)
    sh.commit()

    # блоки
    for (bid, text, cx, cy, w, h, size, kind) in BOXES:
        x0, y0 = to_pt(cx - w / 2.0, cy + h / 2.0)
        x1, y1 = to_pt(cx + w / 2.0, cy - h / 2.0)
        sh = page.new_shape()
        if kind == 'db':
            # горизонтальный цилиндр как в эталоне (Database master):
            # верхняя/нижняя линии + полуэллипсы-крышки + внутренняя дуга правой крышки
            rx = 8.4
            xl = x0 + 0.0875 * 72.0          # центр левой крышки
            xr = x1                          # центр правой крышки
            ry = (y1 - y0) / 2.0
            yc = (y0 + y1) / 2.0
            k = 0.625
            sh.draw_line((xl, y0), (xr, y0))
            sh.draw_bezier((xr, y0), (xr + rx, y0 + k * ry), (xr + rx, y1 - k * ry), (xr, y1))
            sh.draw_line((xr, y1), (xl, y1))
            sh.draw_bezier((xl, y1), (xl - rx, y1 - k * ry), (xl - rx, y0 + k * ry), (xl, y0))
            finish(sh, (1, 1, 1))
            sh.draw_bezier((xr, y0), (xr - rx, y0 + k * ry), (xr - rx, y1 - k * ry), (xr, y1))
            finish(sh, None)
        else:
            sh.draw_rect(pymupdf.Rect(x0, y0, x1, y1))
            finish(sh, (1, 1, 1))
        sh.commit()

        # текст по центру
        fs = PDF_SIZE[size]
        tw = font.text_length(text, fontsize=fs)
        tx = (x0 + x1) / 2.0 - tw / 2.0
        ty = (y0 + y1) / 2.0 + 0.32 * fs
        page.insert_text((tx, ty), text, fontname='Calibri', fontfile=FONT,
                         fontsize=fs, color=(0, 0, 0))

    # коннекторы
    for (pts, arrow, kind) in CONNECTORS:
        p = [to_pt(x, y) for (x, y) in pts]
        # при стрелке укорачиваем последний отрезок под основание треугольного наконечника (5.1 pt)
        if arrow:
            (xa, ya), (xb, yb) = p[-2], p[-1]
            d = math.hypot(xb - xa, yb - ya)
            ux, uy = (xb - xa) / d, (yb - ya) / d
            basex, basey = xb - 5.1 * ux, yb - 5.1 * uy
            drawpts = p[:-1] + [(basex + 0.6 * ux, basey + 0.6 * uy)]
        else:
            drawpts = p
        sh = page.new_shape()
        sh.draw_polyline(drawpts)
        finish(sh, None)
        sh.commit()
        if arrow:
            (xa, ya), (xb, yb) = p[-2], p[-1]
            d = math.hypot(xb - xa, yb - ya)
            ux, uy = (xb - xa) / d, (yb - ya) / d
            bx, by = xb - 5.1 * ux, yb - 5.1 * uy
            px, py = -uy, ux
            sh = page.new_shape()
            sh.draw_polyline([(xb, yb), (bx + 2.55 * px, by + 2.55 * py), (bx - 2.55 * px, by - 2.55 * py)])
            sh.finish(color=None, fill=(0, 0, 0), width=0, closePath=True)
            sh.commit()

    doc.subset_fonts()
    doc.set_metadata({
        'title': 'Модульная схема ShiftNote',
        'author': '',
        'subject': '',
        'keywords': '',
        'creator': '',
        'producer': '',
    })
    doc.save(OUT_PDF, garbage=3, deflate=True)
    doc.close()


# ----------------------------------------------------------------------------
# 3. VSDX (копия пакета эталона с новым page1.xml и очищенными метаданными)
# ----------------------------------------------------------------------------
NS = 'http://schemas.microsoft.com/office/visio/2012/main'
RNS = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
NSMAP = {'v': NS, 'r': RNS}


def q(tag):
    return '{%s}%s' % (NS, tag)


def set_cell(shape, name, val, drop_f=False):
    for c in shape.findall(q('Cell')):
        if c.get('N') == name:
            c.set('V', val)
            if drop_f and 'F' in c.attrib:
                del c.attrib['F']
            return c
    raise KeyError(name)


def fmt(v):
    """число -> компактная строка без хвостовых нулей."""
    s = ('%.10f' % v).rstrip('0').rstrip('.')
    return '0' if s in ('-0', '') else s


def build_page1(ref_page_root, text_override=None):
    """Собирает новый <PageContents> по шаблонам эталонного page1.xml."""
    src = ref_page_root.find(q('Shapes'))
    by_id = {s.get('ID'): s for s in src.findall(q('Shape'))}
    tmpl_db = by_id['1']
    tmpl_proc85 = by_id['52']   # Process 2.6x0.7, кегль 8.5
    tmpl_proc95 = by_id['2']    # Process 2.9x0.8, кегль 9.5
    tmpl_arrow = by_id['3']     # прямая стрелка (EndArrow=4)
    tmpl_line = by_id['11']     # прямая линия без стрелки
    tmpl_dyn = by_id['80']      # динамический коннектор с 2 сегментами (Master=9)

    root = etree.Element(q('PageContents'), nsmap={None: NS, 'r': RNS})
    root.set('{http://www.w3.org/XML/1998/namespace}space', 'preserve')
    shapes_el = etree.SubElement(root, q('Shapes'))

    # ---- блоки ----
    for (bid, text, cx, cy, w, h, size, kind) in BOXES:
        if kind == 'db':
            el = copy.deepcopy(tmpl_db)
            el.set('ID', str(bid))
            # координаты/размеры эталонного DB совпадают (17, 8.15, 2.7x0.7) — меняем только текст
        else:
            tmpl = tmpl_proc95 if size == 9.5 else tmpl_proc85
            el = copy.deepcopy(tmpl)
            el.set('ID', str(bid))
            el.attrib.pop('NameU', None)
            el.attrib.pop('Name', None)
            set_cell(el, 'PinX', fmt(cx))
            set_cell(el, 'PinY', fmt(cy))
            set_cell(el, 'Width', fmt(w))
            set_cell(el, 'Height', fmt(h))
            set_cell(el, 'LocPinX', fmt(w / 2.0))
            set_cell(el, 'LocPinY', fmt(h / 2.0))
            set_cell(el, 'TxtPinX', fmt(w / 2.0))
            set_cell(el, 'TxtPinY', fmt(h / 2.0))
            set_cell(el, 'TxtWidth', fmt(w))
            set_cell(el, 'TxtHeight', fmt(h))
            set_cell(el, 'TxtLocPinX', fmt(w / 2.0))
            set_cell(el, 'TxtLocPinY', fmt(h / 2.0))
            # Connection: IX0=(0,H/2) IX1=(W,H/2) IX2=(W/2,0) IX3=(W/2,H)
            conn = el.find(q('Section[@N="Connection"]'))
            rows = conn.findall(q('Row'))
            for r in rows:
                ix = r.get('IX')
                cells = {c.get('N'): c for c in r.findall(q('Cell'))}
                if ix == '0':
                    cells['Y'].set('V', fmt(h / 2.0))
                elif ix == '1':
                    cells['X'].set('V', fmt(w)); cells['Y'].set('V', fmt(h / 2.0))
                elif ix == '2':
                    cells['X'].set('V', fmt(w / 2.0))
                elif ix == '3':
                    cells['X'].set('V', fmt(w / 2.0)); cells['Y'].set('V', fmt(h))
            # Character: Size в дюймах (Visio PT значит дюймы: 8.5/72)
            chr_sec = el.find(q('Section[@N="Character"]'))
            chr_sec.find(q('Row')).find(q('Cell[@N="Size"]')).set('V', repr(size / 72.0))
            # Geometry: прямоугольник W x H
            geo = el.find(q('Section[@N="Geometry"]'))
            grows = geo.findall(q('Row'))
            xs = [(0.0, 0.0), (w, 0.0), (w, h), (0.0, h), (0.0, 0.0)]
            for r, (gx, gy) in zip(grows, xs):
                rc = {c.get('N'): c for c in r.findall(q('Cell'))}
                if 'X' in rc: rc['X'].set('V', fmt(gx))
                if 'Y' in rc: rc['Y'].set('V', fmt(gy))
        # текст
        tel = el.find(q('Text'))
        if tel is None:
            tel = etree.SubElement(el, q('Text'))
        for ch in list(tel):
            tel.remove(ch)
        tel.text = None
        cp = etree.SubElement(tel, q('cp'))
        cp.set('IX', '0')
        cp.tail = text + '\n'
        shapes_el.append(el)

    # ---- коннекторы ----
    connects = []
    next_id = 37
    for idx, (pts, arrow, kind) in enumerate(CONNECTORS):
        cid = next_id
        next_id += 1
        (bx, by), (ex, ey) = pts[0], pts[-1]
        if kind == 'straight':
            dx, dy = ex - bx, ey - by
            L = math.hypot(dx, dy)
            ang = math.atan2(dy, dx)
            el = copy.deepcopy(tmpl_arrow if arrow else tmpl_line)
            el.set('ID', str(cid))
            set_cell(el, 'PinX', fmt((bx + ex) / 2.0))
            set_cell(el, 'PinY', fmt((by + ey) / 2.0))
            set_cell(el, 'Width', fmt(L))
            set_cell(el, 'LocPinX', fmt(L / 2.0))
            set_cell(el, 'Angle', fmt(ang))
            set_cell(el, 'BeginX', fmt(bx))
            set_cell(el, 'BeginY', fmt(by))
            set_cell(el, 'EndX', fmt(ex))
            set_cell(el, 'EndY', fmt(ey))
            geo = el.find(q('Section[@N="Geometry"]'))
            lrow = [r for r in geo.findall(q('Row')) if r.get('T') == 'LineTo'][0]
            lrow.find(q('Cell[@N="X"]')).set('V', fmt(L))
            shapes_el.append(el)
        else:
            # ломаная: копия динамического коннектора (Master=9), геометрия — по точкам
            el = copy.deepcopy(tmpl_dyn)
            el.set('ID', str(cid))
            el.attrib.pop('OriginalID', None)
            dx, dy = ex - bx, ey - by
            set_cell(el, 'Width', fmt(dx), drop_f=True)
            set_cell(el, 'Height', fmt(dy), drop_f=True)
            set_cell(el, 'PinX', fmt(bx + dx / 2.0), drop_f=True)
            set_cell(el, 'PinY', fmt(by + dy / 2.0), drop_f=True)
            set_cell(el, 'LocPinX', fmt(dx / 2.0), drop_f=True)
            set_cell(el, 'LocPinY', fmt(dy / 2.0), drop_f=True)
            if idx == 18:   # c20: API -> Client, привязка к точкам соединения (как в эталоне)
                # Begin: правый край API (shape 2, Connections.X2); End: верх Client (shape 6, X4)
                for nm, val, formula in (
                        ('BeginX', fmt(bx), 'PAR(PNT(Sheet.2!Connections.X2,Sheet.2!Connections.Y2))'),
                        ('BeginY', fmt(by), 'PAR(PNT(Sheet.2!Connections.X2,Sheet.2!Connections.Y2))'),
                        ('EndX', fmt(ex), 'PAR(PNT(Sheet.6!Connections.X4,Sheet.6!Connections.Y4))'),
                        ('EndY', fmt(ey), 'PAR(PNT(Sheet.6!Connections.X4,Sheet.6!Connections.Y4))')):
                    c = None
                    for cc in el.findall(q('Cell')):
                        if cc.get('N') == nm:
                            c = cc; break
                    c.set('V', val); c.set('F', formula); c.set('U', 'IN')
                for nm, f in (('BegTrigger', '_XFTRIGGER(Sheet.2!EventXFMod)'),
                              ('EndTrigger', '_XFTRIGGER(Sheet.6!EventXFMod)')):
                    for cc in el.findall(q('Cell')):
                        if cc.get('N') == nm:
                            cc.set('F', f)
                connects.append((cid, 'BeginX', 9, 2, 'Connections.X2', 101))
                connects.append((cid, 'EndX', 12, 6, 'Connections.X4', 103))
            else:
                for nm, val in (('BeginX', fmt(bx)), ('BeginY', fmt(by)),
                                ('EndX', fmt(ex)), ('EndY', fmt(ey))):
                    set_cell(el, nm, val, drop_f=True)
                for nm in ('BegTrigger', 'EndTrigger'):
                    for cc in el.findall(q('Cell')):
                        if cc.get('N') == nm and 'F' in cc.attrib:
                            del cc.attrib['F']
            set_cell(el, 'TxtPinX', fmt(dx / 2.0), drop_f=True)
            set_cell(el, 'TxtPinY', '0', drop_f=True)
            ctrl = el.find(q('Section[@N="Control"]'))
            if ctrl is not None:
                row = ctrl.find(q('Row'))
                if row is not None:
                    for cc in row.findall(q('Cell')):
                        if cc.get('N') in ('X', 'XDyn'):
                            cc.set('V', fmt(dx / 2.0)); cc.attrib.pop('F', None)
                        elif cc.get('N') in ('Y', 'YDyn'):
                            cc.set('V', '0'); cc.attrib.pop('F', None)
            geo = el.find(q('Section[@N="Geometry"]'))
            for r in list(geo.findall(q('Row'))):
                geo.remove(r)
            for i, (px, py) in enumerate(pts[1:]):
                r = etree.SubElement(geo, q('Row'))
                r.set('T', 'LineTo')
                r.set('IX', str(i + 2))
                cx_ = etree.SubElement(r, q('Cell')); cx_.set('N', 'X'); cx_.set('V', fmt(px - bx))
                cy_ = etree.SubElement(r, q('Cell')); cy_.set('N', 'Y'); cy_.set('V', fmt(py - by))
            shapes_el.append(el)

    conns_el = etree.SubElement(root, q('Connects'))
    for (fs, fc, fp, ts, tc, tp) in connects:
        c = etree.SubElement(conns_el, q('Connect'))
        c.set('FromSheet', str(fs)); c.set('FromCell', fc); c.set('FromPart', str(fp))
        c.set('ToSheet', str(ts)); c.set('ToCell', tc); c.set('ToPart', str(tp))
    return root


def build_vsdx():
    zin = zipfile.ZipFile(REF)
    page_root = etree.fromstring(zin.read('visio/pages/page1.xml'))
    new_page = build_page1(page_root)

    def ser(root, standalone=False):
        return etree.tostring(root, xml_declaration=True, encoding='utf-8', standalone=standalone)

    # pages.xml: имя страницы
    pages = etree.fromstring(zin.read('visio/pages/pages.xml'))
    for pg in pages.findall(q('Page')):
        for a in ('NameU', 'Name'):
            if pg.get(a):
                pg.set(a, pg.get(a).replace('RoboCode', 'ShiftNote'))
    pages.set('{http://www.w3.org/XML/1998/namespace}space', 'preserve')

    # app.xml: TitlesOfParts
    app = etree.fromstring(zin.read('docProps/app.xml'))
    for el in app.iter():
        if el.text and 'RoboCode' in el.text:
            el.text = el.text.replace('RoboCode', 'ShiftNote')

    # core.xml: вычистить автора/даты
    core = etree.fromstring(zin.read('docProps/core.xml'))
    CP = 'http://schemas.openxmlformats.org/package/2006/metadata/core-properties'
    DC = 'http://purl.org/dc/elements/1.1/'
    DCT = 'http://purl.org/dc/terms/'
    core.find('{%s}title' % DC).text = 'Модульная схема ShiftNote'
    core.find('{%s}creator' % DC).text = ''
    core.find('{%s}lastModifiedBy' % CP).text = ''
    for tag in ('created', 'modified'):
        el = core.find('{%s}%s' % (DCT, tag))
        if el is not None:
            el.text = '2026-12-19T08:00:00Z' if tag == 'created' else '2026-12-19T08:30:00Z'
    lp = core.find('{%s}lastPrinted' % CP)
    if lp is not None:
        core.remove(lp)

    # custom.xml: TimeEdited
    custom = etree.fromstring(zin.read('docProps/custom.xml'))
    for el in custom.iter():
        if el.text and '2026-10-31' in el.text:
            el.text = '2026-12-19T08:30:00Z'

    # .rels: убрать thumbnail (эталонная миниатюра RoboCode в EMF)
    rels = etree.fromstring(zin.read('_rels/.rels'))
    for r in list(rels):
        if r.get('Target') == 'docProps/thumbnail.emf':
            rels.remove(r)

    zout = zipfile.ZipFile(OUT_VSDX, 'w', zipfile.ZIP_DEFLATED)
    for item in zin.infolist():
        name = item.filename
        if name == 'docProps/thumbnail.emf':
            continue
        if name == 'visio/pages/page1.xml':
            data = ser(new_page)
        elif name == 'visio/pages/pages.xml':
            data = ser(pages, True)
        elif name == 'docProps/app.xml':
            data = ser(app, True)
        elif name == 'docProps/core.xml':
            data = ser(core, True)
        elif name == 'docProps/custom.xml':
            data = ser(custom, True)
        elif name == '_rels/.rels':
            data = ser(rels, True)
        else:
            data = zin.read(name)
        zout.writestr(name, data)
    zout.close()
    zin.close()


def main():
    build_pdf()
    build_vsdx()
    print('PDF :', OUT_PDF, os.path.getsize(OUT_PDF), 'bytes')
    print('VSDX:', OUT_VSDX, os.path.getsize(OUT_VSDX), 'bytes')
    print('boxes:', len(BOXES), 'connectors:', len(CONNECTORS),
          'arrows:', sum(1 for c in CONNECTORS if c[1]))


if __name__ == '__main__':
    main()
