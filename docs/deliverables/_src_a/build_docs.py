# -*- coding: utf-8 -*-
"""
Сборка двух итоговых документов ShiftNote (волна v0.3) по принятому образцу:
  * docs/deliverables/Описание предметной области ShiftNote.docx
  * docs/deliverables/ТЗ_ShiftNote.docx

Структура/XML воспроизводят принятую вёрстку документов: та же секция, поля,
шрифты, интервалы, отступы, нумерация списков, таблицы, врезки рисунков.

Пакет DOCX собирается из служебного «скелета» (styles, numbering, settings,
theme, fontTable, footnotes, endnotes, webSettings — без чужих текстов);
word/document.xml и картинки генерируются заново, docProps чистится.

Запуск:  python build_docs.py [domain|tz|all]
Итог:    DOCX в docs/deliverables; PDF — экспорт через Word COM (export_pdf.ps1).
"""
import io
import os
import shutil
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(r'D:\ShiftNote')
REF = ROOT / 'docs' / 'reference' / 'team-ctrl'
DELIV = ROOT / 'docs' / 'deliverables'
SHOTS = ROOT / 'docs' / 'screenshots' / 'v03'
TMP = Path(os.environ.get('TEMP', r'C:\Users\13121\AppData\Local\Temp')) / 'shiftnote_a'

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')

# ---------------------------------------------------------------------------
# Общие XML-хелперы
# ---------------------------------------------------------------------------

W_NS = ('xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" '
        'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" '
        'xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" '
        'xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" '
        'xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture"')

DOC_HEAD = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\r\n'
            '<w:document ' + W_NS + '><w:body>')
DOC_TAIL = '</w:body></w:document>'

TNR = '<w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman" w:cs="Times New Roman"/>'


def esc(s):
    return (s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;'))


def rpr(sz=28, fonts=TNR):
    return '<w:rPr>' + fonts + f'<w:sz w:val="{sz}"/><w:szCs w:val="{sz}"/></w:rPr>'


def run(text, sz=28):
    return '<w:r>' + rpr(sz) + f'<w:t xml:space="preserve">{esc(text)}</w:t></w:r>'


def run_tab(text, sz=28):
    """Ран с символом табуляции и текстом (для маркеров «Symbol + tab + текст»)."""
    return '<w:r>' + rpr(sz) + f'<w:tab/><w:t xml:space="preserve">{esc(text)}</w:t></w:r>'


def run_sym(ch='\uf02d', sz=28):
    return ('<w:r><w:rPr><w:rFonts w:ascii="Symbol" w:hAnsi="Symbol" w:hint="default"/>'
            f'<w:sz w:val="{sz}"/><w:szCs w:val="{sz}"/></w:rPr><w:t>{ch}</w:t></w:r>')


def run_br():
    return '<w:r>' + rpr(28) + '<w:br/></w:r>'


def run_space(sz=28):
    return '<w:r>' + rpr(sz) + '<w:t xml:space="preserve"> </w:t></w:r>'


def drawing_run(rid, cx, cy, pid, name):
    """Inline-рисунок (структура как в ТЗ_RoboCode.docx, block 58)."""
    return (
        '<w:r><w:rPr><w:noProof/><w:sz w:val="28"/><w:szCs w:val="28"/></w:rPr>'
        '<w:drawing><wp:inline distT="0" distB="0" distL="0" distR="0">'
        f'<wp:extent cx="{cx}" cy="{cy}"/>'
        '<wp:effectExtent l="0" t="0" r="0" b="0"/>'
        f'<wp:docPr id="{pid}" name="{esc(name)}"/>'
        '<wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect="1"/></wp:cNvGraphicFramePr>'
        '<a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture">'
        '<pic:pic>'
        f'<pic:nvPicPr><pic:cNvPr id="{pid}" name="{esc(name)}"/><pic:cNvPicPr><a:picLocks noChangeAspect="1" noChangeArrowheads="1"/></pic:cNvPicPr></pic:nvPicPr>'
        f'<pic:blipFill><a:blip r:embed="{rid}"/><a:srcRect/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>'
        f'<pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="{cx}" cy="{cy}"/></a:xfrm>'
        '<a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/><a:ln><a:noFill/></a:ln></pic:spPr>'
        '</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>'
    )


# ---------------------------------------------------------------------------
# Пакет DOCX из скелета ТЗ_RoboCode.docx
# ---------------------------------------------------------------------------

SKELETON = 'ТЗ_RoboCode.docx'


def write_docx(dst, doc_xml, images, title):
    """images: list[(name_in_media, bytes)] для image1..image6 (rId7..rId12)."""
    z = zipfile.ZipFile(REF / SKELETON)
    media = {f'word/media/image{i + 1}.png': b for i, (_, b) in enumerate(images)}
    ts = datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')
    core = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\r\n'
            '<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" '
            'xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" '
            'xmlns:dcmitype="http://purl.org/dc/dcmitype/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">'
            f'<dc:title>{esc(title)}</dc:title><dc:subject></dc:subject><dc:creator>ShiftNote</dc:creator>'
            '<cp:keywords></cp:keywords><dc:description></dc:description>'
            '<cp:lastModifiedBy></cp:lastModifiedBy><cp:revision>1</cp:revision>'
            f'<dcterms:created xsi:type="dcterms:W3CDTF">{ts}</dcterms:created>'
            f'<dcterms:modified xsi:type="dcterms:W3CDTF">{ts}</dcterms:modified>'
            '</cp:coreProperties>')
    app = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\r\n'
           '<Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties" '
           'xmlns:vt="http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes">'
           '<Template>Normal.dotm</Template><Application>Microsoft Office Word</Application>'
           '<DocSecurity>0</DocSecurity><ScaleCrop>false</ScaleCrop><Company></Company>'
           '<LinksUpToDate>false</LinksUpToDate><SharedDoc>false</SharedDoc>'
           '<HyperlinksChanged>false</HyperlinksChanged><AppVersion>16.0000</AppVersion></Properties>')
    tmp = dst.with_suffix('.docx.tmp')
    with zipfile.ZipFile(tmp, 'w', zipfile.ZIP_DEFLATED) as out:
        for name in z.namelist():
            if name == 'word/document.xml':
                data = doc_xml.encode('utf-8')
            elif name in media:
                data = media[name]
            elif name == 'docProps/core.xml':
                data = core.encode('utf-8')
            elif name == 'docProps/app.xml':
                data = app.encode('utf-8')
            else:
                data = z.read(name)
            out.writestr(name, data)
    z.close()
    os.replace(tmp, dst)


# ---------------------------------------------------------------------------
# Скриншоты (только собственные реальные снимки клиента ShiftNote v0.3)
# ---------------------------------------------------------------------------
# Порядок = порядок рисунков 1.3.2..1.3.7 (домен) / 1.6.2..1.6.7 (ТЗ).
# period — «Периодичность выдачи документа» для таблиц 1.3.1 / 1.6.1.
FIGURES = [
    dict(shot='08-main-list.png', name='Журнал заметок оператора',
         period='При открытии главного окна'),
    dict(shot='11-search-results.png', name='Результаты поиска по заметкам',
         period='По запросу оператора'),
    dict(shot='12-filter-status.png', name='Выборка заметок по статусу «Открытые»',
         period='По запросу оператора'),
    dict(shot='13-filter-tag.png', name='Выборка заметок по тегу «Оплата»',
         period='По запросу оператора'),
    dict(shot='22-reminder-popup.png',
         name='Уведомление о перезвоне абоненту в назначенное время',
         period='В назначенное время перезвона',
         globs=['*reminder-popup*.png', '2[0-9]-*reminder*.png', '3[0-9]-*reminder*.png',
                '3[0-9]-*popup*.png', '4[0-9]-*reminder*.png']),
    dict(shot='29-settings-lunch.png',
         name='Диалог настроек оператора: обед, тема оформления, „О приложении“',
         period='По запросу оператора'),
]


def resolve_shot(f):
    """Имя файла скриншота: точное, иначе поиск по маске, иначе alt (для черновой сборки)."""
    if (SHOTS / f['shot']).exists():
        return f['shot']
    import glob as _glob
    for pat in f.get('globs', []):
        hits = sorted(_glob.glob(str(SHOTS / pat)))
        if hits:
            return Path(hits[-1]).name
    if f.get('alt') and (SHOTS / f['alt']).exists():
        print(f'  !! {f["name"]}: нет {f["shot"]}, черновая замена {f["alt"]}')
        return f['alt']
    raise SystemExit(f'нет скриншота для «{f["name"]}»: {f["shot"]}')


def load_figures():
    imgs = []
    for f in FIGURES:
        p = SHOTS / resolve_shot(f)
        imgs.append(p.read_bytes())
    return imgs


# ---------------------------------------------------------------------------
# Документ 1: «Описание предметной области ShiftNote»
# ---------------------------------------------------------------------------
# Геометрия по эталону (PDF, 8 стр.): A4 595.2x841.92, left 85.05 (1701 tw),
# right 556.4 (right margin 778 tw), top/bottom 56.7 (1134 tw), TNR 14,
# 1.5 интервала (line=360), firstLine 567, маркер Symbol U+F02D (x=113.3),
# текст после табуляции на 127.5 (tab stop 850 tw), продолжение строк с 85.0,
# таблица 1.3.1: 7x4, 9570 tw (2392/2392/2393/2393), ячейки 13 pt (sz=26),
# line=312, по центру; подписи рисунков 14 pt без красной строки (x=85.0).

DOM_H = dict(line=360, after=160, first=567, jc='both')          # заголовки: 24.2 + 8
DOM_P = dict(line=360, after=40, first=567, jc='both')           # абзацы: 24.2 + 2
DOM_B = dict(line=360, after=40, first=567, jc='both', tabs=(850,))  # пункты списка
DOM_CAP = dict(line=360, after=0, first=None, jc='both')         # подпись рисунка (без отступа)


def dom_ppr(line=360, after=0, before=None, first=None, jc=None, tabs=None,
            page_break_before=False, sz=28):
    s = '<w:pPr>'
    if page_break_before:
        s += '<w:pageBreakBefore/>'
    if tabs:
        s += '<w:tabs>' + ''.join(f'<w:tab w:val="left" w:pos="{t}"/>' for t in tabs) + '</w:tabs>'
    sp = ''
    if before is not None:
        sp += f' w:before="{before}"'
    if after is not None:
        sp += f' w:after="{after}"'
    sp += f' w:line="{line}" w:lineRule="auto"'
    s += f'<w:spacing{sp}/>'
    ind = ''
    if first is not None:
        ind += f' w:firstLine="{first}"'
    if ind:
        s += f'<w:ind{ind}/>'
    if jc:
        s += f'<w:jc w:val="{jc}"/>'
    s += rpr(sz)
    s += '</w:pPr>'
    return s


def dom_p(kind, text, **kw):
    params = dict(DOM_H if kind == 'h' else DOM_P if kind == 'p' else DOM_B)
    params.update(kw)
    ppr = dom_ppr(**params)
    if kind == 'b':
        runs = run_sym() + run_tab(text)
    else:
        runs = run(text)
    return '<w:p>' + ppr + runs + '</w:p>'


def dom_cap(text):
    return '<w:p>' + dom_ppr(**DOM_CAP) + run(text) + '</w:p>'


def dom_empty():
    """Пустой абзац с пробелом и красной строкой (как в эталоне после таблицы)."""
    return '<w:p>' + dom_ppr(line=360, after=0, first=567, jc='both') + run_space() + '</w:p>'


def cell_para(text, sz=26, line=312):
    return ('<w:p><w:pPr>'
            f'<w:spacing w:after="0" w:line="{line}" w:lineRule="auto"/><w:jc w:val="center"/>'
            + rpr(sz) + '</w:pPr>' + run(text, sz) + '</w:p>')


def dom_table(rows, grid=(2392, 2392, 2393, 2393), total=9570, line=312):
    out = ['<w:tbl><w:tblPr><w:tblStyle w:val="a4"/>'
           f'<w:tblW w:w="{total}" w:type="dxa"/><w:tblLayout w:type="fixed"/>'
           '<w:tblLook w:val="04A0" w:firstRow="1" w:lastRow="0" w:firstColumn="1" w:lastColumn="0" w:noHBand="0" w:noVBand="1"/>'
           '</w:tblPr><w:tblGrid>' + ''.join(f'<w:gridCol w:w="{g}"/>' for g in grid) + '</w:tblGrid>']
    for row in rows:
        out.append('<w:tr>')
        for g, text in zip(grid, row):
            out.append(f'<w:tc><w:tcPr><w:tcW w:w="{g}" w:type="dxa"/></w:tcPr>' + cell_para(text, 26, line) + '</w:tc>')
        out.append('</w:tr>')
    out.append('</w:tbl>')
    return ''.join(out)


def dom_img_para(rid, cx_emu, cy_emu, pid, indent, page_break_before=False):
    ppr = dom_ppr(line=360, after=0, first=(567 if indent else None), jc='both',
                  page_break_before=page_break_before)
    return ('<w:p>' + ppr + drawing_run(rid, cx_emu, cy_emu, pid, f'Рисунок {pid}') + run_space() + '</w:p>')


# --------------------------- текст домена (v0.3) ---------------------------

DOMAIN_BLOCKS = [
    ('h', '1 Постановка задачи'),
    ('h', '1.1 Описание предметной области'),
    ('p', 'Требуется разработать информационную систему — личную напоминалку оператора службы поддержки '
          'АО «Уфанет» «ShiftNote». Система должна обеспечивать регистрацию и авторизацию операторов, '
          'ведение учётной записи оператора, создание и редактирование заметок о заявках с автоматической '
          'нумерацией, присвоение тегов, контроль статуса заметки («открыта», «решена»), назначение '
          'перезвонов по заявкам, выдачу всплывающих уведомлений о перезвоне со звуковым сигналом, '
          'учёт личного обеда оператора, настройку громкости звука уведомлений и выбор темы оформления.'),
    ('p', 'Каждый оператор системы имеет учётную запись для доступа к журналу заметок и настройкам. '
          'Атрибуты оператора:'),
    ('b', 'код пользователя;'),
    ('b', 'логин;'),
    ('b', 'хеш пароля;'),
    ('b', 'имя;'),
    ('b', 'дата регистрации;'),
    ('b', 'время начала личного обеда;'),
    ('b', 'время окончания личного обеда;'),
    ('b', 'громкость звука уведомлений;'),
    ('b', 'следующий номер заявки.'),
    ('p', 'Заметка фиксирует обращение абонента, которое оператор должен обработать. Заметка '
          'характеризуется следующими параметрами:'),
    ('b', 'код заметки;'),
    ('b', 'код пользователя;'),
    ('b', 'номер заявки;'),
    ('b', 'текст заметки;'),
    ('b', 'тег;'),
    ('b', 'статус («открыта», «решена»);'),
    ('b', 'срок перезвона;'),
    ('b', 'состояние перезвона («нет», «ожидается», «выполнен», «пропущен»);'),
    ('b', 'дата и время создания;'),
    ('b', 'дата и время изменения.'),
    ('p', 'Тег служит для быстрой фильтрации заметок. Тег имеет следующие характеристики:'),
    ('b', 'код тега;'),
    ('b', 'код пользователя (владельца);'),
    ('b', 'название;'),
    ('b', 'цвет.'),
    ('p', 'Системные теги «Авария», «Оплата», «Настройка», «Жалоба», «Другое» доступны каждому '
          'оператору изначально, а собственные теги оператор создаёт сам; для собственного тега '
          'указываются название и цвет в формате #RRGGBB.'),
    ('p', 'Токен обновления используется для продления сессии оператора без повторного ввода пароля. '
          'Запись токена содержит:'),
    ('b', 'код токена;'),
    ('b', 'код пользователя;'),
    ('b', 'хеш токена;'),
    ('b', 'срок действия;'),
    ('b', 'дата создания;'),
    ('b', 'дата отзыва.'),
    ('p', 'Перезвон — это отложенное действие по заметке: оператор указывает дату и время, когда нужно '
          'позвонить абоненту, и в назначенный момент система показывает всплывающее уведомление '
          'с действиями «Позвонил», «Отложить 5 мин» и «Пропустил». Перезвон можно назначить быстрой '
          'кнопкой (+5, +15, +30 или +60 минут) или на точное время; если время перезвона попадает на '
          'личный обед оператора, система предупреждает об этом и предлагает перенести перезвон на '
          'время окончания обеда.'),
    ('p', 'Личный обед и громкость звука хранятся в учётной записи оператора. Обед задаётся парой '
          '«начало — конец» в формате «ЧЧ:мм» и по умолчанию составляет 14:00–15:00; если оба поля '
          'пусты, обед не учитывается. Громкость звука уведомлений задаётся целым числом от 0 до 100 '
          '(по умолчанию 40), значение 0 означает работу без звука.'),
    ('p', 'Тема оформления («светлая», «тёмная» или «как в системе») хранится в локальных настройках '
          'рабочего места и по умолчанию следует теме оформления Windows.'),
    ('p', 'Ограничения в системе предусмотрены следующие:'),
    ('b', 'текст заметки не может быть пустым или длиннее 4000 символов;'),
    ('b', 'статус заметки может принимать только значения «открыта» или «решена», при переводе заметки '
          'в статус «решена» активный перезвон снимается;'),
    ('b', 'перезвон нельзя назначить решённой заметке, а время нового перезвона должно быть в будущем;'),
    ('b', 'отложить перезвон можно только у заметки с активным перезвоном, отсчёт пяти минут идёт от '
          'текущего момента;'),
    ('b', 'тег заметки должен быть системным или созданным самим оператором, название собственного тега — '
          'не длиннее 32 символов;'),
    ('b', 'логин — от 3 до 64 символов, пароль — не короче 8 символов, имя — не длиннее 128 символов;'),
    ('b', 'время обеда задаётся только парой: либо указаны и начало, и конец, либо оба поля пусты, '
          'при этом конец должен быть позже начала;'),
    ('b', 'громкость звука уведомлений — целое число от 0 до 100.'),
    ('p', 'Пользователями данной системы будут являться:'),
    ('b', 'операторы;'),
    ('b', 'неавторизованные пользователи.'),
    ('p', 'Операторы в данной системе могут выполнять следующие действия:'),
    ('b', 'регистрироваться, входить в систему, обновлять сессию и выходить;'),
    ('b', 'создавать, просматривать, редактировать и удалять заметки;'),
    ('b', 'отмечать заметки решёнными и возвращать им статус «открыта»;'),
    ('b', 'назначать перезвоны и выбирать действие в уведомлении: «Позвонил», «Отложить 5 мин» или '
          '«Пропустил»;'),
    ('b', 'искать заметки по тексту и номеру заявки, фильтровать их по статусу и тегу, сортировать по '
          'новизне и сроку перезвона;'),
    ('b', 'создавать собственные теги и настраивать личный обед, громкость звука, тему оформления, '
          'автозапуск и авто-выход по бездействию.'),
    ('p', 'Неавторизованные пользователи в данной системе могут выполнять следующие действия:'),
    ('b', 'регистрироваться в системе, задавая логин, пароль и имя;'),
    ('b', 'входить в систему по логину и паролю.'),
    ('h', '1.2 Описание входной информации'),
    ('p', 'Входные данные – это информация, поступающая в систему, чтобы она могла с ними работать.'),
    ('p', 'К входной информации относятся:'),
    ('b', 'данные о пользователях системы (логин, пароль, имя);'),
    ('b', 'данные о заметках: текст, тег, срок перезвона;'),
    ('b', 'параметры личного обеда оператора (начало и конец);'),
    ('b', 'громкость звука уведомлений;'),
    ('b', 'выбранная тема оформления;'),
    ('b', 'действия оператора с перезвоном («Позвонил», «Отложить 5 мин», «Пропустил»);'),
    ('b', 'поисковые запросы, фильтры и параметры сортировки заметок.'),
    ('h', '1.3 Описание выходной информации'),
    ('p', 'В процессе работы системы выходной информацией будут являться: журнал заметок оператора, '
          'результаты поиска по заметкам, выборка заметок по статусу, выборка заметок по тегу, '
          'уведомление о перезвоне, диалог настроек оператора. Описание выходных документов '
          'представлено в таблице 1.3.1.'),
]

# Геометрия рисунков домена: (ширина pt, красная строка?, разрыв страницы перед?)
# Подобрано по эталону: стр. 6 — рис. 1.3.2 (с отступом) + 1.3.3 (без),
# стр. 7 — 1.3.4 (с отступом) + 1.3.5 (без), стр. 8 — 1.3.6 + 1.3.7 (без отступа).
DOM_FIG_GEOM = [
    (441.0, True, True),
    (444.0, False, False),
    (441.0, True, True),
    (448.0, False, False),
    (448.0, False, True),
    (450.0, False, False),
]


def build_domain():
    figs = load_figures()
    from PIL import Image
    parts = []
    # 1) текстовые блоки до таблицы
    for kind, text in DOMAIN_BLOCKS:
        parts.append(dom_p(kind, text))

    # 2) таблица 1.3.1
    parts.append(dom_p('h', 'Таблица 1.3.1 – Описание выходных документов', after=0))
    rows = [('Наименование документа', 'Периодичность выдачи документа', 'Кол-во экз.', 'Куда передаются')]
    for f in FIGURES:
        rows.append((f['name'], f['period'], '1', 'Оператору'))
    assert len(rows) == 7
    parts.append(dom_table(rows))
    parts.append(dom_empty())
    parts.append(dom_p('p', 'Шаблоны выходных документов представлены на рисунках 1.3.2 – 1.3.7.'))

    # 3) рисунки 1.3.2..1.3.7 + подписи
    for i, (f, (w_pt, indent, pbb)) in enumerate(zip(FIGURES, DOM_FIG_GEOM)):
        raw = figs[i]
        im = Image.open(io.BytesIO(raw))
        px_w, px_h = im.size
        h_pt = w_pt * px_h / px_w
        cx = int(round(w_pt * 12700))
        cy = int(round(h_pt * 12700))
        rid = f'rId{7 + i}'
        parts.append(dom_img_para(rid, cx, cy, i + 1, indent, pbb))
        parts.append(dom_cap(f'Рисунок 1.3.{2 + i} – Шаблон выходного документа – {f["name"]}'))

    sect = ('<w:sectPr><w:pgSz w:w="11906" w:h="16838"/>'
            '<w:pgMar w:top="1134" w:right="778" w:bottom="1134" w:left="1701" w:header="708" w:footer="708" w:gutter="0"/>'
            '<w:cols w:space="708"/><w:docGrid w:linePitch="360"/></w:sectPr>')
    doc_xml = DOC_HEAD + ''.join(parts) + sect + DOC_TAIL
    dst = DELIV / 'Описание предметной области ShiftNote.docx'
    write_docx(dst, doc_xml, [(f'shot{i + 1}.png', b) for i, b in enumerate(figs)],
               'Описание предметной области ShiftNote')
    print('written', dst, dst.stat().st_size)


# ---------------------------------------------------------------------------
# Документ 2: «ТЗ_ShiftNote» (структура 1:1 с ТЗ_RoboCode.docx)
# ---------------------------------------------------------------------------
# Секция: pgSz 11906x16838, поля 1440, header/footer 708, cols 708, docGrid 360.
# Заголовки: line=480; текст: line=360; all firstLine=567; jc=both; TNR 14 (sz 28).
# Списки: pStyle a3 + numPr (numId 2..5, Symbol U+F02D, ind 1287/hanging 360), tabs 851,
#         ind left=0 firstLine=567.
# Таблица 1.4.1: 13x3, tblStyle a4, 3005/3005/3006, ячейки sz 26 line=360 center.
# Таблица 1.6.1: 6x4 + 3x4 (плавающая, tblW 9570, 2392/2392/2393/2393, sz 26, line=312).
# Рисунки: inline, по центру, firstLine 567; подписи: center, firstLine 567, tabs 851.

TZ_SECT = ('<w:sectPr><w:pgSz w:w="11906" w:h="16838"/>'
           '<w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="708" w:footer="708" w:gutter="0"/>'
           '<w:cols w:space="708"/><w:docGrid w:linePitch="360"/></w:sectPr>')


def tz_ppr(pstyle=None, tabs=False, line=360, ind_first=567, ind_left=None, jc='both', numid=None, sz=28):
    s = '<w:pPr>'
    if pstyle:
        s += f'<w:pStyle w:val="{pstyle}"/>'
    if numid is not None:
        s += f'<w:numPr><w:ilvl w:val="0"/><w:numId w:val="{numid}"/></w:numPr>'
    if tabs:
        s += '<w:tabs><w:tab w:val="left" w:pos="851"/></w:tabs>'
    s += f'<w:spacing w:after="0" w:line="{line}" w:lineRule="auto"/>'
    ind = ''
    if ind_left is not None:
        ind += f' w:left="{ind_left}"'
    if ind_first is not None:
        ind += f' w:firstLine="{ind_first}"'
    if ind:
        s += f'<w:ind{ind}/>'
    if jc:
        s += f'<w:jc w:val="{jc}"/>'
    s += rpr(sz)
    return s + '</w:pPr>'


def tz_p(text, *, h=False, pstyle=False, tabs=False, line=None, ind_first=567, ind_left=None,
         jc='both', numid=None, prefix_br=False, empty=False):
    if line is None:
        line = 480 if h else 360
    ppr = tz_ppr(pstyle='a3' if (pstyle or numid is not None) else None, tabs=tabs, line=line,
                 ind_first=ind_first, ind_left=ind_left, jc=jc, numid=numid)
    runs = ''
    if prefix_br:
        runs += run_br()
    if not empty:
        runs += run(text)
    return '<w:p>' + ppr + runs + '</w:p>'


def tz_h(text, a3=False):
    # обычные заголовки: line=480, ind firstLine=567, jc both
    # «1.2.2 …» и «1.6 …» в эталоне имеют pStyle a3 + tabs 851 + ind left=567
    if a3:
        return '<w:p>' + tz_ppr(pstyle='a3', tabs=True, line=480, ind_first=None, ind_left=567, jc='both') + run(text) + '</w:p>'
    return tz_p(text, h=True)


def tz_body(text, tabs=False, pstyle=False):
    if pstyle:
        return '<w:p>' + tz_ppr(pstyle='a3', tabs=True, line=360, ind_first=567, ind_left=0, jc='both') + run(text) + '</w:p>'
    return tz_p(text, tabs=tabs)


def tz_item(text, numid):
    return tz_p(text, numid=numid)


def tz_img_para(rid, cx, cy, pid):
    ppr = tz_ppr(line=360, ind_first=567, jc='center')
    return '<w:p>' + ppr + drawing_run(rid, cx, cy, pid, f'Рисунок {pid}') + '</w:p>'


def tz_figcap(text):
    return '<w:p>' + tz_ppr(tabs=True, line=360, ind_first=567, jc='center') + run(text) + '</w:p>'


def tz_cont(text):
    # абзац с <w:br/> перед текстом (как «Продолжение таблицы 1.6.1» в эталоне)
    return ('<w:p>' + tz_ppr(line=360, ind_first=567, jc=None) + run_br() + run(text) + '</w:p>')


def tz_caption(text):
    return '<w:p>' + tz_ppr(line=360, ind_first=567, jc=None) + run(text) + '</w:p>'


def tz_table_141(rows):
    grid = (3005, 3005, 3006)
    out = ['<w:tbl><w:tblPr><w:tblStyle w:val="a4"/><w:tblW w:w="0" w:type="auto"/>'
           '<w:tblLook w:val="04A0" w:firstRow="1" w:lastRow="0" w:firstColumn="1" w:lastColumn="0" w:noHBand="0" w:noVBand="1"/>'
           '</w:tblPr><w:tblGrid>' + ''.join(f'<w:gridCol w:w="{g}"/>' for g in grid) + '</w:tblGrid>']
    for row in rows:
        out.append('<w:tr>')
        for g, text in zip(grid, row):
            out.append(f'<w:tc><w:tcPr><w:tcW w:w="{g}" w:type="dxa"/></w:tcPr>' +
                       cell_para(text, 26, 360) + '</w:tc>')
        out.append('</w:tr>')
    out.append('</w:tbl>')
    return ''.join(out)


def tz_table_161(rows):
    grid = (2392, 2392, 2393, 2393)
    out = ['<w:tbl><w:tblPr>'
           '<w:tblpPr w:leftFromText="180" w:rightFromText="180" w:vertAnchor="text" w:horzAnchor="margin" w:tblpY="17"/>'
           '<w:tblW w:w="9570" w:type="dxa"/>'
           '<w:tblBorders>'
           '<w:top w:val="single" w:sz="4" w:space="0" w:color="000000"/>'
           '<w:left w:val="single" w:sz="4" w:space="0" w:color="000000"/>'
           '<w:bottom w:val="single" w:sz="4" w:space="0" w:color="000000"/>'
           '<w:right w:val="single" w:sz="4" w:space="0" w:color="000000"/>'
           '<w:insideH w:val="single" w:sz="4" w:space="0" w:color="000000"/>'
           '<w:insideV w:val="single" w:sz="4" w:space="0" w:color="000000"/>'
           '</w:tblBorders><w:tblLayout w:type="fixed"/>'
           '<w:tblLook w:val="0400" w:firstRow="0" w:lastRow="0" w:firstColumn="0" w:lastColumn="0" w:noHBand="0" w:noVBand="1"/>'
           '</w:tblPr><w:tblGrid>' + ''.join(f'<w:gridCol w:w="{g}"/>' for g in grid) + '</w:tblGrid>']
    for row in rows:
        out.append('<w:tr><w:trPr><w:trHeight w:val="20"/></w:trPr>')
        for g, text in zip(grid, row):
            out.append(f'<w:tc><w:tcPr><w:tcW w:w="{g}" w:type="dxa"/></w:tcPr>' +
                       cell_para(text, 26, 312) + '</w:tc>')
        out.append('</w:tr>')
    out.append('</w:tbl>')
    return ''.join(out)


STAGES = [
    ('Название этапа', 'Срок', 'Отчётность'),
    ('Описание предметной области', '01.09.26 - 09.09.26', 'Предметная область'),
    ('Описание входной и выходной информации', '09.09.26 - 10.09.26', 'Входные и выходные данные/документы'),
    ('Разработка wireframe-прототипа', '10.09.26 - 22.09.26', 'Wireframe интерфейса'),
    ('Написание технического задания', '22.09.26 - 01.10.26', 'ТЗ'),
    ('Проектирование базы данных и структуры', '01.10.26 - 06.10.26', 'База данных + структура'),
    ('Разработка серверной части (API)', '06.10.26 - 15.10.26', 'Серверная часть (API)'),
    ('Разработка клиентского приложения', '15.10.26 - 25.10.26', 'Приложение (клиент)'),
    ('Разработка модульной схемы', '25.10.26 - 02.11.26', 'Модульная схема'),
    ('Тестирование и протокол тестирования', '02.11.26 - 11.11.26', 'Протокол тестирования'),
    ('Написание руководства пользователя', '11.11.26 - 17.11.26', 'Руководство пользователя'),
    ('Подготовка презентации', '17.11.26 - 24.11.26', 'Презентация работы'),
    ('Оформление отчёта по производственной практике', '24.11.26 - 26.11.26', 'Отчёт по ПП'),
]

# Размеры картинок ТЗ (EMU): cx взят из эталонной вёрстки ТЗ (extent), cy — по пропорции
# реального скриншота (см. build_tz).
TZ_CX = [3948111, 3929308, 3976334, 3969778, 3965883, 4320840]

TZ_BLOCKS = [
    ('h', 'Техническое задание', dict(h=True)),
    ('h', '1. Общие сведения'),
    ('b', 'Наименование проекта: приложение «ShiftNote» — личная напоминалка оператора службы поддержки.'),
    ('b', 'Заказчик: АО «Уфанет».'),
    ('b', 'Исполнитель: команда разработки ShiftNote:'),
    ('l', 'разработчик серверной части и базы данных;', 3),
    ('l', 'разработчик клиентского приложения;', 3),
    ('l', 'тестировщик и технический писатель.', 3),
    ('h', '1.1 Назначение и цели создания системы'),
    ('b', 'Система предназначена для ведения оператором службы поддержки личного журнала заметок о заявках '
          'абонентов. Приложение позволяет фиксировать обращения, назначать перезвоны, получать '
          'уведомления о них и учитывать личный обед оператора.'),
    ('h', '1.2 Требования к программе'),
    ('h', '1.2.1 Требования к интерфейсу (UX/UI)'),
    ('b', 'Общие принципы:'),
    ('l', 'светлая и тёмная темы оформления с фирменным оранжевым цветом АО «Уфанет» (по умолчанию — «Как в системе»);', 2),
    ('l', 'экран входа и регистрации с проверкой полей и сообщениями об ошибках;', 2),
    ('l', 'главное окно с журналом заметок, поиском, фильтрами по статусу и тегам, сортировкой и счётчиками;', 2),
    ('l', 'карточка заметки с номером заявки, текстом, тегом, сроком перезвона и предупреждением об обеде;', 2),
    ('l', 'всплывающее уведомление о перезвоне с действиями «Позвонил», «Отложить 5 мин», «Пропустил» и диалог настроек.', 2),
    ('h', '1.2.2 Требования к реализации', dict(a3=True)),
    ('b', 'Язык программирования: C#. Технологии и фреймворки: .NET 8 (ASP.NET Core Minimal API, '
          'Entity Framework Core, Pomelo MySQL), Blazor Hybrid (BlazorWebView), WinForms-хост, WebView2. '
          'СУБД: MySQL 8.4. Среда разработки: Visual Studio 2022. Дополнительное ПО: Git, MySQL Workbench.',
     dict(pstyle=True)),
    ('h', '1.3 Функциональные требования'),
    ('h', '1.3.1 Требования к роли «Оператор»'),
    ('l', 'регистрация, вход в систему, обновление сессии и выход;', 4),
    ('l', 'создание, редактирование и удаление заметок с автоматическим номером заявки;', 4),
    ('l', 'назначение перезвона на точное время или быстрым интервалом (+5, +15, +30, +60 минут) и выбор действия в уведомлении: «Позвонил», «Отложить 5 мин» или «Пропустил»;', 4),
    ('l', 'поиск по тексту и номеру заявки, фильтрация по статусу и тегу, сортировка по новизне и сроку перезвона;', 4),
    ('l', 'перевод заметки в статус «решена» и создание собственных тегов с выбором названия и цвета;', 4),
    ('l', 'настройка личного обеда (с предупреждением о пересечении с перезвоном), громкости звука, темы оформления, проверки звука, автозапуска и авто-выхода по бездействию.', 4),
    ('h', '1.3.2 Требования к роли «Неавторизованный пользователь»:'),
    ('l', 'переход к форме регистрации с экрана входа;', 4),
    ('l', 'регистрация с указанием логина, пароля и имени;', 4),
    ('l', 'вход в систему по логину и паролю.', 4),
    ('h', '1.4 Стадии и этапы разработки'),
    ('b', 'Стадии и этапы разработки представлены в таблице 1.4.1.'),
    ('e',),
    ('cap', 'Таблица 1.4.1 – Стадии и этапы разработки'),
    ('tbl141',),
    ('e',), ('e',), ('e',),
    ('h', '1.5 Описание входной информации'),
    ('b', 'Входные данные – это информация, поступающая в систему, чтобы она могла с ними работать.'),
    ('b', 'К входной информации относятся:', dict(tabs=True)),
    ('l', 'данные о пользователях: логин, пароль, имя;', 5),
    ('l', 'данные о заметках: текст, тег, статус, срок перезвона;', 5),
    ('l', 'параметры личного обеда: начало и конец;', 5),
    ('l', 'настройки громкости звука уведомлений и темы оформления;', 5),
    ('l', 'действия оператора с перезвоном: «Позвонил», «Отложить 5 мин», «Пропустил».', 5),
    ('h', '1.6 Описание выходной информации', dict(a3=True)),
    ('b', 'В процессе работы системы выходной информацией будут являться: журнал заметок оператора, '
          'результаты поиска по заметкам, выборки по статусу и тегу, уведомление о перезвоне, диалог '
          'настроек оператора. Описание выходных документов представлено в таблице 1.6.1', dict(tabs=True)),
    ('e_tabs',),
    ('cap', 'Таблица 1.6.1 – Описание выходных документов'),
    ('tbl161a',),
    ('cont', 'Продолжение таблицы 1.6.1'),
    ('tbl161b',),
    ('e',),
    ('b', 'Шаблоны выходных документов представлены на рисунках 1.6.2 - 1.6.7.'),
    ('e',),
    ('img', 0), ('figcap', 'Рисунок 1.6.2 - Журнал заметок оператора'),
    ('e',), ('e',),
    ('img', 1), ('figcap', 'Рисунок 1.6.3 - Результаты поиска по заметкам'),
    ('e',),
    ('img', 2), ('figcap', 'Рисунок 1.6.4 - Выборка заметок по статусу «Открытые»'),
    ('e',),
    ('img', 3), ('figcap', 'Рисунок 1.6.5 - Выборка заметок по тегу «Оплата»'),
    ('e',),
    ('img', 4), ('figcap', 'Рисунок 1.6.6 - Уведомление о перезвоне абоненту в назначенное время'),
    ('e',), ('e',), ('e',), ('e',), ('e',), ('e',), ('e',),
    ('img', 5), ('figcap', 'Рисунок 1.6.7 - Диалог настроек оператора: обед, тема оформления, „О приложении“'),
    ('e',), ('e',), ('e',),
]


def build_tz():
    figs = load_figures()
    from PIL import Image
    parts = []
    for blk in TZ_BLOCKS:
        kind = blk[0]
        if kind == 'h':
            text = blk[1]
            opts = blk[2] if len(blk) > 2 else {}
            parts.append(tz_h(text, a3=opts.get('a3', False)))
        elif kind == 'b':
            text = blk[1]
            opts = blk[2] if len(blk) > 2 else {}
            parts.append(tz_body(text, tabs=opts.get('tabs', False), pstyle=opts.get('pstyle', False)))
        elif kind == 'l':
            parts.append(tz_item(blk[1], blk[2]))
        elif kind == 'e':
            parts.append(tz_p('', empty=True))
        elif kind == 'e_tabs':
            ppr = tz_ppr(tabs=True, line=360, ind_first=567, jc='both')
            parts.append('<w:p>' + ppr + '</w:p>')
        elif kind == 'cap':
            parts.append(tz_caption(blk[1]))
        elif kind == 'cont':
            parts.append(tz_cont(blk[1]))
        elif kind == 'tbl141':
            parts.append(tz_table_141(STAGES))
        elif kind == 'tbl161a':
            rows = [('Наименование документа', 'Периодичность выдачи документа', 'Кол-во экз.', 'Куда передаются'),
                    ('1', '2', '3', '4')]
            for f in FIGURES[:4]:
                rows.append((f['name'], f['period'], '1', 'Оператору'))
            parts.append(tz_table_161(rows))
        elif kind == 'tbl161b':
            rows = [('1', '2', '3', '4')]
            for f in FIGURES[4:]:
                rows.append((f['name'], f['period'], '1', 'Оператору'))
            parts.append(tz_table_161(rows))
        elif kind == 'img':
            i = blk[1]
            im = Image.open(io.BytesIO(figs[i]))
            px_w, px_h = im.size
            cx = TZ_CX[i]
            cy = int(round(cx * px_h / px_w))
            parts.append(tz_img_para(f'rId{7 + i}', cx, cy, i + 1))
        elif kind == 'figcap':
            parts.append(tz_figcap(blk[1]))
        else:
            raise ValueError(kind)

    doc_xml = DOC_HEAD + ''.join(parts) + TZ_SECT + DOC_TAIL
    dst = DELIV / 'ТЗ_ShiftNote.docx'
    write_docx(dst, doc_xml, [(f'shot{i + 1}.png', b) for i, b in enumerate(figs)],
               'Техническое задание — ShiftNote')
    print('written', dst, dst.stat().st_size)


def main():
    what = sys.argv[1] if len(sys.argv) > 1 else 'all'
    TMP.mkdir(parents=True, exist_ok=True)
    if what in ('domain', 'all'):
        build_domain()
    if what in ('tz', 'all'):
        build_tz()


if __name__ == '__main__':
    main()
