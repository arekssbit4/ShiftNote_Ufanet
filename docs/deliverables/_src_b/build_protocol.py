# -*- coding: utf-8 -*-
"""Build "Протокол_тестирования_ShiftNote.docx" + PDF (v0.3).

Follows the reference test-protocol geometry:
  A4 595.32x841.92 pt, margins 72 pt (1440 twips) on all sides; Times New Roman;
  caption "Таблица 1.N - Протокол тестирования на ..." 14 pt, justified,
  first line 1 cm, 6 pt after; table 2 columns (176.3 pt / 317.5 pt = 17.42 cm),
  0.5 pt black borders, cell text 13 pt, header centred; screenshot 1280x800 px
  placed 15.5 cm wide (439.37 x 274.61 pt) centred with 1.5 pt black border;
  caption "Рисунок 1.N - Фактический результат" 14 pt centred. One case per page.

All figures are derived from own real ShiftNote screenshots (prep_shots.py).
"Фактический результат" texts contain only verifiable facts: logs/api.log
(first live v0.3 run, with HTTP status lines), logs/api-reshoot.log (SQL log of
the new-UI reshoot), MANIFEST.md, tests/v04-acceptance.json, source references.
"""
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import docx_min as D

HERE = os.path.dirname(os.path.abspath(__file__))
DELIV = os.path.dirname(HERE)
PS1 = os.path.join(HERE, "word2pdf.ps1")
TMP = os.environ.get("TEMP", r"C:\Users\13121\AppData\Local\Temp")
WORK = os.path.join(TMP, "bwork", "protocol")
SHOTS = os.path.join(TMP, "bwork", "shots_doc", "full")
OUT_DOCX = os.path.join(DELIV, "Протокол_тестирования_ShiftNote.docx")
OUT_PDF = os.path.join(DELIV, "Протокол_тестирования_ShiftNote.pdf")
TMP_DOCX = os.path.join(WORK, "protocol_draft.docx")
TMP_PDF = os.path.join(WORK, "protocol_draft.pdf")

# ---------------------------------------------------------------------------
# Geometry (twips unless noted)
# ---------------------------------------------------------------------------
SECT = dict(w_=11906, h_=16838, margins=(1440, 1440, 1440, 1440))
GRID = [3516, 6347]                    # измерено по эталону: внутр. 175.34 + 316.97 pt, внешн. 66.38..560.14 pt
TABLE_W = GRID[0] + GRID[1]
CELL_MAR = 108                         # 0.19 см: по эталону текст col1 x=72.02, col2 x=247.85
BORDER_SZ = 4                          # 0.5 pt (reference stroke 0.48 pt)
CAP_FIRST_LINE = 567                   # 1 cm
CAP_AFTER = 120                        # 6 pt gap caption -> table
IMG_CX = 5580000                       # 15.5 cm = 439.37 pt
IMG_CY = 3487500                       # 9.6875 cm = 274.61 pt (1280x800)
IMG_BORDER = 19050                     # 1.5 pt
GAP_BEFORE_IMG = 40                    # extra 2 pt before the image paragraph (tuned)
CAP2_BEFORE = 140                      # gap image -> "Рисунок 1.N" caption (tuned to ref 7.66 pt)
TBL_IND = -113                         # table border 0.2 cm left of the text margin (ref x=66.38)

# ---------------------------------------------------------------------------
# Cases (ShiftNote v0.3)
# ---------------------------------------------------------------------------
CASES = [
    dict(
        id="TC01_Reg_Valid",
        caption="Таблица 1.1 - Протокол тестирования на регистрацию нового оператора с валидными данными",
        priority="Высокий",
        title="Регистрация нового оператора с валидными данными",
        steps=[
            "1. Открыть ShiftNote.Client.exe",
            "2. Перейти на вкладку \"Регистрация\"",
            "3. Заполнить Логин=\"doc_operator_01\", Имя=\"Тестовый Оператор\", Пароль=\"Passw0rd!2026\"",
            "4. Нажать \"Зарегистрироваться\"",
        ],
        data="Логин = \"doc_operator_01\", Имя = \"Тестовый Оператор\", Пароль = \"Passw0rd!2026\"",
        expected="Учётная запись создана, выполнен вход оператора, открыт главный экран со списком заметок",
        actual=[
            "Регистрация выполнена: POST /api/auth/register — 201 (logs/api.log). После входа оператора "
            "без заметок (повторная съёмка, 16:32) открыт главный экран с подсказкой \"Заметок пока нет. "
            "Создайте первую — по звонку или заявке.\" и кнопкой \"Создать заметку\" (рисунок 1.1).",
        ],
        img="15-main-empty",
    ),
    dict(
        id="TC02_Login_Valid",
        caption="Таблица 1.2 - Протокол тестирования на вход оператора с валидными данными",
        priority="Высокий",
        title="Вход оператора с валидными данными",
        steps=[
            "1. Открыть ShiftNote.Client.exe",
            "2. Вкладка \"Вход\"",
            "3. Логин=\"doc_operator_01\", Пароль=\"Passw0rd!2026\"",
            "4. Нажать \"Войти\"",
        ],
        data="Логин = \"doc_operator_01\", Пароль = \"Passw0rd!2026\"",
        expected="Авторизация успешна, открыт главный экран оператора со списком заметок и индикатором обеда",
        actual=[
            "Вход выполнен: POST /api/auth/login — 200 (logs/api.log); заголовок окна \"ShiftNote — Уфанет\" "
            "(MainForm.cs); шапка главного экрана: логотип и название \"ShiftNote\", индикатор "
            "\"Обед 14:00–15:00\", имя оператора, кнопки \"Настройки\", \"Выйти\", \"+ Заметка\" "
            "(MainScreen.razor); список из 5 заметок",
        ],
        img="08-main-list",
    ),
    dict(
        id="TC03_RegThenLogin",
        caption="Таблица 1.3 - Протокол тестирования на сквозной сценарий: регистрация нового оператора и вход под ним",
        priority="Высокий",
        title="Сквозной сценарий: регистрация нового оператора и вход под ним",
        steps=[
            "1. Зарегистрировать Логин=\"doc_operator_01\", Имя=\"Тестовый Оператор\", Пароль=\"Passw0rd!2026\"",
            "2. Нажать \"Выйти\" на главном экране",
            "3. Войти под doc_operator_01 / Passw0rd!2026",
        ],
        data="Логин = \"doc_operator_01\", Пароль = \"Passw0rd!2026\"",
        expected="Новая учётная запись активна: после выхода вход под ней выполняется, открывается главный экран",
        actual=[
            "Живой прогон v0.3: POST /api/auth/register — 201, POST /api/auth/logout — 204, "
            "POST /api/auth/login — 200 (logs/api.log); открыт главный экран оператора. API-тест "
            "Register_login_refresh_rotation_and_logout — passed в прогоне 13:12 на shiftnote_test "
            "(tests/v03-acceptance.json: 273 passed / 0 skipped).",
        ],
        img="08-main-list",
    ),
    dict(
        id="TC04_Reg_Login64",
        caption="Таблица 1.4 - Протокол тестирования на регистрацию логина длиной ровно 64 символа (граница лимита)",
        priority="Низкий",
        title="Регистрация логина длиной ровно 64 символа (граница лимита)",
        steps=[
            "1. Открыть ShiftNote.Client.exe, вкладка \"Регистрация\"",
            "2. Логин из 64 символов \"a...a\", Имя=\"Граница 64\", Пароль=\"Passw0rd!2026\"",
            "3. Нажать \"Зарегистрироваться\"",
        ],
        data="Логин = 64 символа (\"a\" * 64), Имя = \"Граница 64\", Пароль = \"Passw0rd!2026\"",
        expected="Логин длиной 64 символа допускается (правило API: \"Логин — от 3 до 64 символов.\"), регистрация успешна, открыт главный экран",
        actual=[
            "Живой UI-прогон с логином из 64 символов не выполнялся; отдельного автотеста на границе "
            "64 символа нет. Проверено: правило API \"Логин — от 3 до 64 символов.\" (AuthService.cs), "
            "поле ввода ограничено maxlength=\"64\" (AuthScreen.razor); тест отклоняет логин из 2 символов "
            "(400, errors.login) — passed.",
        ],
        img="04-register-empty",
        fig_caption="Рисунок 1.4 - Форма регистрации (исходное состояние)",
    ),
    dict(
        id="TN01_EmptyFields",
        caption="Таблица 1.5 - Протокол тестирования на вход с незаполненными полями",
        priority="Средний",
        title="Вход с незаполненными полями",
        steps=[
            "1. Открыть ShiftNote.Client.exe",
            "2. Вкладка \"Вход\": оставить поля \"Логин\" и \"Пароль\" пустыми",
            "3. Нажать \"Войти\"",
        ],
        data="Логин = \"\", Пароль = \"\"",
        expected="Вход не выполняется, запрос на сервер не отправляется, кнопка \"Войти\" недоступна до заполнения полей",
        actual=[
            "Форма входа с пустыми полями: кнопка \"Войти\" неактивна (CanSubmit, AuthScreen.razor). "
            "API: POST /api/auth/login с пустыми логином и паролем → 400 problem+json, errors.login и "
            "errors.password (тест Auth_endpoints_are_anonymous_and_validate_body_before_database — passed).",
        ],
        img="01-auth-empty",
    ),
    dict(
        id="TN02_LoginTaken",
        caption="Таблица 1.6 - Протокол тестирования на регистрацию с уже занятым логином",
        priority="Высокий",
        title="Регистрация с уже занятым логином",
        steps=[
            "1. Открыть ShiftNote.Client.exe, вкладка \"Регистрация\"",
            "2. Логин=\"doc_operator_01\" (занят), Имя=\"Другой Оператор\", Пароль=\"Passw0rd!2026\"",
            "3. Нажать \"Зарегистрироваться\"",
        ],
        data="Логин = \"doc_operator_01\" (занят), Пароль = \"Passw0rd!2026\"",
        expected="Сервер отвечает ошибкой 409, интерфейс показывает \"Логин уже занят.\", дубликат не создаётся",
        actual=[
            "Живой прогон v0.3: POST /api/auth/register с занятым логином — 409 Conflict (logs/api.log); форма "
            "регистрации показывает \"Логин уже занят.\" (docs/screenshots/v03/07-register-taken.png, "
            "рисунок 1.6). Дубликат не создаётся. Интеграционный тест "
            "Register_login_refresh_rotation_and_logout — passed (tests/v03-acceptance.json, прогон 13:12 "
            "на shiftnote_test, 273 passed / 0 skipped).",
        ],
        img="07-register-taken",
    ),
    dict(
        id="TN03_WrongPassword",
        caption="Таблица 1.7 - Протокол тестирования на вход с неверным паролем",
        priority="Высокий",
        title="Вход с неверным паролем",
        steps=[
            "1. Открыть ShiftNote.Client.exe, вкладка \"Вход\"",
            "2. Логин=\"doc_operator_01\", Пароль=\"wrong_pass\"",
            "3. Нажать \"Войти\"",
        ],
        data="Логин = \"doc_operator_01\", Пароль = \"wrong_pass\"",
        expected="Вход отклонён (HTTP 401) с сообщением \"Неверный логин или пароль.\", сессия не создаётся",
        actual=[
            "Живой прогон v0.3: POST /api/auth/login с неверным паролем — 401 Unauthorized (logs/api.log); форма "
            "входа показывает \"Неверный логин или пароль.\" (docs/screenshots/v03/03-auth-error.png, "
            "рисунок 1.7). Сессия не создаётся. Интеграционный тест "
            "Register_login_refresh_rotation_and_logout — passed (tests/v03-acceptance.json, прогон 13:12 "
            "на shiftnote_test, 273 passed / 0 skipped).",
        ],
        img="03-auth-error",
    ),
    dict(
        id="TC05_CreateNote",
        caption="Таблица 1.8 - Протокол тестирования на создание заметки с тегом и перезвоном",
        priority="Высокий",
        title="Создание заметки с тегом и перезвоном",
        steps=[
            "1. Нажать \"+ Заметка\" на главном экране",
            "2. Тег \"Авария\", текст \"Не работает интернет в офисе, проверить линию и роутер.\"",
            "3. Включить \"Перезвонить себе\" и задать время перезвона",
            "4. Нажать \"Создать\"",
        ],
        data="Текст = \"Не работает интернет в офисе...\", Тег = \"Авария\", перезвон = 19.12.2026 17:07",
        expected="Заметка создана, присвоен следующий номер заявки (1, 2, 3...), она видна в списке с тегом и временем перезвона",
        actual=[
            "Живой прогон v0.3: POST /api/notes — 201 (logs/api.log); в новом интерфейсе 16:32 — "
            "5 заметок с разными тегами; у \"Заявки № 5\" тег \"Авария\", перезвон 19.12.2026 17:07 и "
            "отсчёт \"через 34:47\" (рисунок 1.8). Автонумерация 1..N — тесты passed.",
        ],
        img="08-main-list",
    ),
    dict(
        id="TC06_Reminder",
        caption="Таблица 1.9 - Протокол тестирования на всплывающее напоминание о перезвоне",
        priority="Высокий",
        title="Всплывающее напоминание о перезвоне",
        steps=[
            "1. Создать заметки № 7, № 8 и № 9 (сроки 16:42:24, 16:43:31, 16:44:29)",
            "2. № 7: нажать \"Позвонил\" в окне напоминания",
            "3. № 8: \"Отложить 5 мин\"; № 9: \"Пропустил\"",
        ],
        data="Заметки № 7, 8, 9 (сроки 16:42:24, 16:43:31, 16:44:29); кнопки \"Позвонил\", \"Отложить 5 мин\", \"Пропустил\"",
        expected="В срок — окно \"Перезвонить\" с кнопками \"Позвонил\", \"Отложить 5 мин\", \"Пропустил\"; отметка перезвона сохраняется в заметке",
        actual=[
            "Живой прогон v0.3 (logs/api-reshoot.log): № 7 — «Перезвонить» (рисунок 1.9), «Позвонил» → "
            "«Перезвон: позвонил» (кадр 23); № 8 — «Отложить 5 мин» → 16:48, «через 04:57» (кадр 24); "
            "№ 9 — «Пропустил» → «Перезвон: пропущен» (кадр 25). SQL: UPDATE notes cb_state id=7, 9, "
            "remind_at id=8.",
        ],
        img="09-main-overdue",
    ),
    dict(
        id="TC07_Settings",
        caption="Таблица 1.10 - Протокол тестирования на сохранение обеда и громкости звука в настройках",
        priority="Средний",
        title="Сохранение расписания обеда и громкости звука",
        steps=[
            "1. Нажать \"Настройки\" на главном экране",
            "2. Обед 14:00–15:00, громкость звука 40%",
            "3. Нажать \"Сохранить\"",
        ],
        data="Обед 14:00–15:00; громкость 40 (0...100, шаг 5)",
        expected="Показано \"Настройки сохранены.\", индикатор обеда в шапке, громкость 40%",
        actual=[
            "Живой прогон: PUT /api/me/schedule и /api/me/sound — 200 (logs/api.log); 16:40 — "
            "\"Настройки сохранены.\" (рисунок 1.10); \"Обед 14:00–15:00\" в шапке — рисунки 1.2, 1.8 "
            "(на 1.10 шапка под модалкой). Тесты (tests/v04-acceptance.json, 14:03, до пересъёмки): "
            "сборка 0 ошибок/0 предупреждений; client 253/253, host 235/235; API 273: 239 passed/"
            "34 skipped (без env; с env — нет). LunchScheduleTests 36, SoundSettingsTests 23, "
            "SettingsDialogSaveFlowTests 12, ThemeTests 34 — passed.",
        ],
        img="31-settings-saved",
    ),
]
assert len(CASES) == 10


# ---------------------------------------------------------------------------
# OOXML builders
# ---------------------------------------------------------------------------
def make_caption(parent, text, page_break, before=0):
    # before=120 (6 pt) у первой подписи: в эталоне её первая строка стоит на y=78.23, а не 72.23
    return D.make_p(parent, text, sz=28, jc="both", first_line=CAP_FIRST_LINE, after=CAP_AFTER, before=before,
                    keep_next=True, keep_lines=True, page_break_before=page_break)


def make_cell(parent, width, lines, align, keep_next):
    tc = D.wsub(parent, "tc")
    tcpr = D.wsub(tc, "tcPr")
    D.wsub(tcpr, "tcW", {"w": width, "type": "dxa"})
    D.wsub(tcpr, "vAlign", {"val": "top"})
    p = D.wsub(tc, "p")
    ppr = D.wsub(p, "pPr")
    if keep_next:
        D.wsub(ppr, "keepNext")
    D.wsub(ppr, "spacing", {"after": 0, "line": 240, "lineRule": "auto"})
    D.wsub(ppr, "jc", {"val": align})
    D.add_run(p, lines, 26)
    return tc


def make_row(parent, cells, keep_next):
    """cells: list of (lines, align)."""
    tr = D.wsub(parent, "tr")
    trpr = D.wsub(tr, "trPr")
    D.wsub(trpr, "cantSplit")
    for width, (lines, align) in zip(GRID, cells):
        make_cell(tr, width, lines, align, keep_next)
    return tr


def make_table(parent, rows):
    """rows: list of [(lines, align)] x2 ; all rows keepNext (case block is glued)."""
    tbl = D.wsub(parent, "tbl")
    tblpr = D.wsub(tbl, "tblPr")
    D.wsub(tblpr, "tblW", {"w": TABLE_W, "type": "dxa"})
    D.wsub(tblpr, "tblInd", {"w": TBL_IND, "type": "dxa"})
    borders = D.wsub(tblpr, "tblBorders")
    for side in ("top", "left", "bottom", "right", "insideH", "insideV"):
        D.wsub(borders, side, {"val": "single", "sz": BORDER_SZ, "space": 0, "color": "000000"})
    D.wsub(tblpr, "tblLayout", {"type": "fixed"})
    mar = D.wsub(tblpr, "tblCellMar")
    D.wsub(mar, "top", {"w": 0, "type": "dxa"})
    D.wsub(mar, "left", {"w": CELL_MAR, "type": "dxa"})
    D.wsub(mar, "bottom", {"w": 0, "type": "dxa"})
    D.wsub(mar, "right", {"w": CELL_MAR, "type": "dxa"})
    D.wsub(tblpr, "tblLook", {"val": "04A0", "firstRow": 1, "lastRow": 0, "firstColumn": 1,
                              "lastColumn": 0, "noHBand": 0, "noVBand": 1})
    grid = D.wsub(tbl, "tblGrid")
    for g in GRID:
        D.wsub(grid, "gridCol", {"w": g})
    for cells in rows:
        make_row(tbl, cells, keep_next=True)
    return tbl


def build():
    root, body = D.new_document()
    images = []          # (rid, media_name, bytes)
    for i, c in enumerate(CASES):
        # 1. table caption (1 paragraph, keepNext -> table)
        make_caption(body, c["caption"], page_break=(i > 0), before=(120 if i == 0 else 0))
        rows = [
            [(["Поле"], "center"), (["Описание"], "center")],
            [(["Test Case #"], "left"), ([c["id"]], "left")],
            [(["Приоритет тестирования (Малый/Средний/Высокий)"], "left"), ([c["priority"]], "left")],
            [(["Название тестирования / Резюме испытания"], "left"), ([c["title"]], "left")],
            [(["Шаги тестирования"], "left"), (c["steps"], "left")],
            [(["Данные тестирования"], "left"), ([c["data"]], "left")],
            [(["Ожидаемый результат"], "left"), ([c["expected"]], "left")],
            [(["Фактический результат"], "left"), (c["actual"], "left")],
        ]
        make_table(body, rows)
        # 2. spacer paragraph + screenshot + caption
        D.make_p(body, None, sz=28, keep_next=True)       # empty line (like the reference)
        img_path = os.path.join(SHOTS, c["img"] + ".png")
        with open(img_path, "rb") as fh:
            data = fh.read()
        med = "image%d.png" % (i + 1)
        rid = "rId%d" % (100 + i)
        images.append((rid, med, data))
        fig_cap = c.get("fig_caption", "Рисунок 1.%d - Фактический результат" % (i + 1))
        D.make_image_p(body, rid, 100 + i, "Рисунок 1.%d" % (i + 1),
                       fig_cap,
                       IMG_CX, IMG_CY, IMG_BORDER, before=GAP_BEFORE_IMG)   # keepNext -> caption below
        D.make_p(body, fig_cap, sz=28, jc="center",
                 before=CAP2_BEFORE)
    doc_bytes = D.finish_document(root, body, SECT)
    D.write_package(TMP_DOCX, doc_bytes, images, "Протокол тестирования ShiftNote")
    return len(images)


def verify(pdf_path):
    import pymupdf as fitz
    doc = fitz.open(pdf_path)
    out = []
    problems = []
    out.append("pages: %d (expect 10)" % doc.page_count)
    if doc.page_count != 10:
        problems.append("page count %d != 10" % doc.page_count)
    fonts = {}
    for pno, page in enumerate(doc, start=1):
        W, H = page.rect.width, page.rect.height
        if abs(W - 595.32) > 0.2 or abs(H - 841.92) > 0.2:
            problems.append("page %d size %.2fx%.2f" % (pno, W, H))
        d = page.get_text("dict")
        lines = []
        for b in d["blocks"]:
            if b["type"] != 0:
                continue
            for l in b["lines"]:
                txt = "".join(s["text"] for s in l["spans"])
                sp = l["spans"][0]
                fonts.setdefault(sp["font"], set()).add(round(sp["size"], 2))
                lines.append((round(l["bbox"][1], 2), round(l["bbox"][0], 2), round(l["bbox"][2], 2), round(l["bbox"][3], 2), sp["size"], txt))
                for s in l["spans"]:
                    if abs(s["size"] - 14.0) > 0.05 and abs(s["size"] - 13.0) > 0.05:
                        problems.append("page %d unexpected font size %.2f (%r)" % (pno, s["size"], txt[:30]))
        lines.sort()
        cap = [l for l in lines if l[5].strip().startswith("Таблица 1.")]
        figcap = [l for l in lines if l[5].strip().startswith("Рисунок 1.")]
        if len(cap) != 1 or len(figcap) != 1:
            problems.append("page %d: captions: table=%d figure=%d" % (pno, len(cap), len(figcap)))
            continue
        if not cap[0][5].strip().startswith("Таблица 1.%d " % pno):
            problems.append("page %d wrong table caption %r" % (pno, cap[0][5][:40]))
        exp_figcap = CASES[pno - 1].get("fig_caption", "Рисунок 1.%d - Фактический результат" % pno)
        if figcap[0][5].strip() != exp_figcap:
            problems.append("page %d wrong figure caption %r" % (pno, figcap[0][5]))
        # drawings: table bbox = union of rects in upper half; image border stroke
        dr = page.get_drawings()
        img_info0 = page.get_image_info()
        ylim = img_info0[0]["bbox"][1] if img_info0 else 420
        tab_rects = [g["rect"] for g in dr if g["type"] == "f" and g["rect"].y1 < ylim]
        tab = None
        if tab_rects:
            tab = fitz.Rect(min(r.x0 for r in tab_rects), min(r.y0 for r in tab_rects),
                            max(r.x1 for r in tab_rects), max(r.y1 for r in tab_rects))
        strokes = [g for g in dr if g["type"] == "s" and g.get("width") and g["width"] > 1.0]
        img_info = page.get_image_info()
        if len(img_info) != 1:
            problems.append("page %d: images %d" % (pno, len(img_info)))
            continue
        ib = fitz.Rect(img_info[0]["bbox"])
        iw, ih = img_info[0]["width"], img_info[0]["height"]
        sb = strokes[0]["rect"] if strokes else None
        out.append("  p%-2d cap.y=%7.2f  table x=%.2f..%.2f y=%.2f..%.2f  img %dx%d x=%.2f..%.2f y=%.2f..%.2f  stroke=%s w=%s  figcap.y=%.2f x=%.2f..%.2f" % (
            pno, cap[0][0], tab.x0 if tab else -1, tab.x1 if tab else -1, tab.y0 if tab else -1, tab.y1 if tab else -1,
            iw, ih, ib.x0, ib.x1, ib.y0, ib.y1,
            ("%.2f..%.2f/%.2f..%.2f" % (sb.x0, sb.x1, sb.y0, sb.y1)) if sb else None,
            ("%.2f" % strokes[0]["width"]) if strokes else None,
            figcap[0][0], figcap[0][1], figcap[0][2]))
        if (iw, ih) != (1280, 800):
            problems.append("page %d image pixel size %dx%d" % (pno, iw, ih))
        if abs(ib.width - 439.37) > 0.3 or abs(ib.height - 274.61) > 0.3:
            problems.append("page %d image bbox %.2fx%.2f" % (pno, ib.width, ib.height))
        if not sb or abs(strokes[0]["width"] - 1.5) > 0.05:
            problems.append("page %d image border missing/width %r" % (pno, strokes[0]["width"] if strokes else None))
        if tab and not (abs(tab.x0 - 66.38) < 0.3 and abs(tab.x1 - 560.14) < 0.3):
            problems.append("page %d table x %.2f..%.2f (ref 66.38..560.14)" % (pno, tab.x0, tab.x1))
        # текст ячеек: col1 x0=72.02, col2 x0=247.85 (эталон); проверяем по строкам внутри таблицы
        if tab:
            cell_lines = [l for l in lines if tab.y0 < l[0] < tab.y1 - 2 and l[5].strip()]
            c1x = [l[1] for l in cell_lines if l[1] < 240]
            c2x = [l[1] for l in cell_lines if 240 <= l[1] < 260]
            out.append("       text x: col1 min=%.2f (n=%d)  col2=%s (n=%d)" % (
                min(c1x) if c1x else -1, len(c1x), sorted(set(c2x))[:3], len(c2x)))
            if not c1x or abs(min(c1x) - 72.02) > 0.25:
                problems.append("page %d col1 text x %r (ref 72.02)" % (pno, c1x[:3]))
            if not c2x or any(abs(x - 247.85) > 0.25 for x in c2x):
                problems.append("page %d col2 text x %r (ref 247.85)" % (pno, sorted(set(c2x))[:4]))
        if figcap[0][0] - ib.y1 < 4 or figcap[0][0] - ib.y1 > 12:
            problems.append("page %d gap image->caption %.2f" % (pno, figcap[0][0] - ib.y1))
        if ib.y1 > 770:
            problems.append("page %d image bottom %.2f beyond bottom margin" % (pno, ib.y1))
        if tab and cap[0][3] > tab.y0:
            problems.append("page %d caption overlaps table" % pno)
    out.append("fonts: " + "; ".join("%s %s" % (k, sorted(v)) for k, v in sorted(fonts.items())))
    for f in fonts:
        if "TimesNewRoman" not in f.replace(" ", ""):
            problems.append("non-TNR font %s" % f)
    out.append("PROBLEMS: %s" % (problems if problems else "none"))
    return "\n".join(out), problems


def main():
    os.makedirs(WORK, exist_ok=True)
    n = build()
    D.export_pdf(PS1, TMP_DOCX, TMP_PDF)
    report, problems = verify(TMP_PDF)
    with open(os.path.join(WORK, "verify_protocol.txt"), "w", encoding="utf-8") as fh:
        fh.write(report + "\n")
    print(report.encode("ascii", "replace").decode("ascii"))
    if problems:
        print("NOT PUBLISHED: problems found (%d)" % len(problems))
        return 1
    import shutil
    shutil.copyfile(TMP_DOCX, OUT_DOCX)
    shutil.copyfile(TMP_PDF, OUT_PDF)
    print("written %s %d bytes; %s %d bytes; images=%d" % (OUT_DOCX, os.path.getsize(OUT_DOCX), OUT_PDF, os.path.getsize(OUT_PDF), n))
    return 0


if __name__ == "__main__":
    sys.exit(main())
