# -*- coding: utf-8 -*-
"""Generates every ShiftNote redesign v1 SVG frame into ../frames/.

Usage:  python gen_frames.py
"""
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from kit import *  # noqa: F401,F403
from kit import _field_box

OUT = HERE.parent / 'frames'
OUT.mkdir(parents=True, exist_ok=True)

WRITTEN = []


def save(name, T, body, w=W, h=H, bg=None):
    p = OUT / (name + '.svg')
    p.write_text(frame(T, body, w, h, bg), encoding='utf-8')
    WRITTEN.append((p.name, p.stat().st_size))


# =========================================================================== AUTH

def auth_frame(T, mode='login', login='', name='', password_len=0, error=None, disabled=True, focus=None):
    o = [titlebar(T)]
    o.append(f'<defs><linearGradient id="authGrad" x1="0" y1="0" x2="1" y2="1">'
             f'<stop offset="0" stop-color="{T["authA"]}"/><stop offset="1" stop-color="{T["authB"]}"/></linearGradient>'
             f'<clipPath id="authClip"><rect x="0" y="{TB}" width="500" height="{H-TB}"/></clipPath></defs>')
    px, py, pw, ph = 0, TB, 500, H - TB
    o.append(rrect(px, py, pw, ph, 0, 'url(#authGrad)'))
    o.append('<g clip-path="url(#authClip)">')
    o.append(circ(432, 148, 152, 'none', stroke=T['authRing'], sw=1.5, op=0.20))
    o.append(circ(432, 148, 98, 'none', stroke=T['authRing'], sw=1.5, op=0.16))
    o.append(circ(56, 748, 196, T['authRing'], op=0.07))
    o.append(circ(430, 664, 48, T['authRing'], op=0.08))
    o.append('</g>')
    o.append(rrect(pw, py, 1, ph, 0, T['border']))
    # brand block
    o.append(logo(48, py + 168, 56, T, radius=16))
    o.append(txt(48, py + 282, 'ShiftNote', 40, 700, T['text'], family='display'))
    o.append(txt(48, py + 316, 'Журнал оператора · Уфанет', 16, 600, T['text2']))
    tl = wrap('Заметки, теги, перезвоны и обед — в одном окне.', 370, 14.5, 400)
    for i, ln in enumerate(tl):
        o.append(txt(48, py + 352 + i * 22, ln, 14.5, 400, T['text3']))
    o.append(txt(48, py + ph - 44, 'ShiftNote для АО «Уфанет»', 12.5, 400, T['text4']))

    fx = 500 + (780 - 392) / 2
    fw = 392
    heading = 'Вход' if mode == 'login' else 'Регистрация'
    hint = ('Войдите, чтобы увидеть свои заметки и перезвоны с любого рабочего места.' if mode == 'login'
            else 'Новый аккаунт оператора: логин (табельный номер или ник), пароль и имя.')
    hl = wrap(hint, fw, 14, 400)
    hint_h = len(hl) * 21
    al = None
    if error:
        el = wrap(error, fw - 60, 13.5, 500)
        al = max(44, len(el) * 18.6 + 20)
    nfields = 2 if mode == 'login' else 3
    total = 34 + 8 + hint_h + 22 + 42 + 18 + ((al + 14) if al else 0) + nfields * 60 + (nfields - 1) * 14 + 10 + 46 + 18 + 16
    y = TB + max(24, (760 - total) / 2)
    o.append(txt(fx, y + 28, heading, 27, 700, T['text'], family='display'))
    ty = y + 34 + 8
    for i, ln in enumerate(hl):
        o.append(vtxt(fx, ty + i * 21 + 10.5, ln, 14, 400, T['text3']))
    sy = ty + hint_h + 22
    o.append(segmented(T, fx, sy, fw, ['Вход', 'Регистрация'], 0 if mode == 'login' else 1, h=42))
    cy = sy + 42 + 18
    if error:
        am, ah = alert(T, fx, cy, fw, 'error', error)
        o.append(am)
        cy += ah + 14

    def plain_field(label, value, y0, placeholder=None, focus_=False):
        m = [label_row(T, fx, y0, label)]
        st = 'focus' if focus_ else 'default'
        m.append(_field_box(T, fx, y0 + 18, fw, 42, st))
        if value:
            m.append(vtxt(fx + 14, y0 + 18 + 21, value, 14, 400, T['text']))
        elif placeholder:
            m.append(vtxt(fx + 14, y0 + 18 + 21, placeholder, 14, 400, T['text4']))
        return '\n'.join(m)

    cy = cy
    o.append(plain_field('Логин', login, cy, focus_=(focus == 'login')))
    cy += 60 + 14
    if mode == 'register':
        o.append(plain_field('Имя', name, cy, focus_=(focus == 'name')))
        cy += 60 + 14
    # password
    o.append(label_row(T, fx, cy, 'Пароль'))
    o.append(_field_box(T, fx, cy + 18, fw, 42, 'focus' if focus == 'password' else 'default'))
    if password_len:
        o.append(txt(fx + 12, cy + 18 + 28, '•' * password_len, 9, 700, T['text2'], ls=3.2))
    cy += 60 + 10
    label = 'Войти' if mode == 'login' else 'Зарегистрироваться'
    o.append(btn(T, fx, cy, fw, 46, label, kind='primary', state='disabled' if disabled else 'default', fs=15))
    cy += 46 + 18
    o.append(vtxt(fx + fw / 2, cy + 8, 'ShiftNote для АО «Уфанет»', 12.5, 400, T['text4'], anchor='middle'))
    return '\n'.join(o)


# =========================================================================== MAIN

NOTE_MAIN = [
    dict(no=6, created='19.12.2026 11:05', tag='Оплата',
         text='Абонент просит уточнить сумму по счёту за декабрь.', status='open',
         remind='19.12.2026 11:56', cd='через 45:35', ck='normal'),
    dict(no=5, created='19.12.2026 10:46', tag='Авария',
         text='Нет интернета в офисе: проверить линию и роутер.', status='open',
         remind='19.12.2026 11:40', cd='через 29:29', ck='normal'),
    dict(no=4, created='19.12.2026 10:46', tag='Настройка',
         text='Настроить переадресацию на добавочный 204.', status='open'),
    dict(no=3, created='19.12.2026 10:30', tag='Жалоба',
         text='Жалоба на качество связи: абонент ждёт ответа мастера.', status='open',
         cb='Перезвон: позвонил'),
    dict(no=2, created='19.12.2026 10:12', tag='Другое',
         text='Уточнить у абонента, когда удобно провести монтаж.', status='done'),
]

NOTE_OVERDUE = [
    dict(no=7, created='19.12.2026 11:09', tag='Жалоба',
         text='Жалоба на шум в линии: абонент ждёт ответа мастера.', status='open',
         remind='19.12.2026 11:11', cd='просрочен только что', ck='late', overdue=True),
] + NOTE_MAIN


def note_card(T, x, y, w, n):
    pad = 20
    lines = wrap(n['text'], w - 2 * pad - 8, 14, 400)[:2]
    L = len(lines)
    h = 14 + 24 + 6 + 21 * L + 12 + 30 + 12
    o = []
    if n.get('overdue'):
        o.append(rrect(x, y, w, h, 14, mix(T['red'], T['surface'], 0.055), stroke=mix(T['red'], T['surface'], 0.55), sw=1.5))
        o.append(rrect(x + 1.5, y + 14, 3, h - 28, 1.5, T['red']))
    else:
        o.append(rrect(x, y, w, h, 14, T['surface'], stroke=T['border'], sw=1))
    cy1 = y + 14 + 12
    ticket = f"Заявка № {n['no']}"
    o.append(vtxt(x + pad, cy1, ticket, 14.5, 700, T['text'], family='display'))
    o.append(vtxt(x + pad + tw(ticket, 14.5, 700) + 10, cy1, n['created'], 12.5, 400, T['text3']))
    # right side: countdown / cb + status
    rx = x + w - pad
    is_done = n['status'] == 'done'
    pm, pw_ = pill(T, 0, 0, 'Решено' if is_done else 'Открыто', tone='done' if is_done else 'open',
                   icon_name='check' if is_done else None, dot=None if is_done else T['amber'])
    pm_x = rx - pw_
    o.append(pm.replace('x="0.0"', f'x="{pm_x:.1f}"', 1))
    if 'cd' in n:
        cm, cw_ = countdown(T, pm_x - 8, cy1 - 13, n['cd'], kind=n['ck'])
        o.append(cm)
    elif 'cb' in n:
        cm, cw_ = pill(T, 0, 0, n['cb'], tone='neutral', icon_name='phone', h=26)
        o.append(cm.replace('x="0.0"', f'x="{pm_x - 8 - cw_:.1f}"', 1))
    ty = y + 14 + 24 + 6
    for i, ln in enumerate(lines):
        o.append(txt(x + pad, ty + 15 + i * 21, ln, 14, 400, T['text2']))
    fy = ty + 21 * L + 12
    fcy = fy + 15
    tm, twd = tag_chip(T, x + pad, fcy - 13, n['tag'])
    o.append(tm)
    mx = x + pad + twd + 14
    if n.get('remind'):
        o.append(icon('clock', mx, fcy - 7, 14, T['text3'], sw=2))
        o.append(vtxt(mx + 19, fcy, n['remind'], 12.5, 500, T['text3']))
    # actions right aligned
    is_busy = n.get('busy', False)
    acts = [('Удалить', 'danger-soft'), ('Открыть' if is_done else 'Решена', 'ok' if not is_done else 'secondary'), ('Изменить', 'ghost')]
    ax = x + w - pad
    for lab, kind in acts:
        bw = tw(lab, 12.5, 500 if kind == 'danger-soft' else 600) + 26
        ax -= bw
        o.append(btn(T, ax, fcy - 15, bw, 30, lab, kind=kind, fs=12.5, r=8))
        ax -= 4
    return '\n'.join(o), h


def empty_block(T, kind='none'):
    if kind == 'none':
        text = 'Заметок пока нет. Создайте первую — по звонку или заявке.'
        btn_label, btn_kind, ic = 'Создать заметку', 'primary', 'inbox'
    else:
        text = 'Ничего не найдено. Измените запрос или сбросьте фильтры.'
        btn_label, btn_kind, ic = 'Сбросить фильтры', 'secondary', 'search'
    w = 540
    lines = wrap(text, 420, 15, 500)
    bw = tw(btn_label, 14, 600) + 44
    h = 34 + 56 + 18 + len(lines) * 23 + 22 + 42 + 34
    x = 296 + (984 - w) / 2
    y = 112 + (688 - h) / 2
    o = [rrect(x, y, w, h, 18, T['surface'], stroke=T['border2'], sw=1.5, extra='stroke-dasharray="7 7"')]
    o.append(circ(x + w / 2, y + 34 + 28, 28, T['surface2']))
    o.append(icon(ic, x + w / 2 - 13, y + 34 + 15, 26, T['text3'], sw=1.9))
    ty = y + 34 + 56 + 18
    for i, ln in enumerate(lines):
        o.append(vtxt(x + w / 2, ty + i * 23 + 11.5, ln, 15, 500, T['text2'], anchor='middle'))
    by = ty + len(lines) * 23 + 22
    o.append(btn(T, x + (w - bw) / 2, by, bw, 42, btn_label, kind=btn_kind, fs=14))
    return '\n'.join(o)


def skeleton_card(T, x, y, w):
    h = 118
    o = [rrect(x, y, w, h, 14, T['surface'], stroke=T['border'], sw=1)]
    o.append(rrect(x + 20, y + 20, 118, 14, 7, T['surface3']))
    o.append(rrect(x + 150, y + 22, 96, 10, 5, T['surface2']))
    o.append(rrect(x + w - 150, y + 19, 130, 16, 8, T['surface2']))
    o.append(rrect(x + 20, y + 48, w - 260, 12, 6, T['surface3']))
    o.append(rrect(x + 20, y + 82, 92, 20, 10, T['surface2']))
    o.append(rrect(x + 124, y + 84, 124, 16, 8, T['surface2']))
    return '\n'.join(o)


def reminder_popup(T, x, y, w=600):
    pad = 16
    h = pad + 42 + 12 + 34 + pad
    o = [rrect(x, y, w, h, 16, T['surface'], filt='sh-pop')]
    o.append(rrect(x + 0.5, y + 0.5, w - 1, h - 1, 15.5, 'none', stroke=T['border2'], sw=1))
    o.append(rrect(x + pad, y + pad, 42, 42, 12, T['accent']))
    o.append(icon('bell', x + pad + 10, y + pad + 10, 22, T['accentInk'], sw=2.2))
    tx = x + pad + 42 + 12
    o.append(txt(tx, y + pad + 17, 'Перезвонить', 16.5, 700, T['text'], family='display'))
    meta = 'Заявка № 7 · Жалоба на шум в линии: абонент ждёт ответа мастера. · 11:11'
    maxw = x + w - pad - tx
    if tw(meta, 12.5, 400) > maxw:
        while meta and tw(meta + '…', 12.5, 400) > maxw:
            meta = meta[:-1]
        meta += '…'
    o.append(txt(tx, y + pad + 36, meta, 12.5, 400, T['text3']))
    ay = y + pad + 42 + 12
    ax = x + pad
    for lab, kind, ic, extra in [('Позвонил', 'primary', 'phone', 0), ('Отложить 5 мин', 'secondary', 'clock', 0), ('Пропустил', 'dim', 'x', 0)]:
        bw = tw(lab, 13, 600 if kind != 'dim' else 500) + 26 + 14 + 7
        o.append(btn(T, ax, ay, bw, 34, lab, kind=kind, icon_name=ic, fs=13))
        ax += bw + 8
    return '\n'.join(o), h


def main_frame(T, *, view='all', tag=None, search='', search_focus=False, sort='new', sort_open=False,
               counts=(5, 4, 1, 2, 0), tag_counts=None, reset=False, notes=NOTE_MAIN,
               lunch_text='Обед через 0:50', lunch_state='soon', overlay='', empty=None, loading=False,
               operator_name='Тестовый Оператор'):
    o = [titlebar(T), topbar(T, lunch_text, lunch_state, operator_name)]
    o.append(sidebar(T, 0, TB + 72, H - TB - 72, view, tag, search, search_focus, sort, sort_open,
                     counts, tag_counts, reset))
    o.append(f'<defs><clipPath id="clipNotes"><rect x="296" y="{TB+72}" width="984" height="{H-TB-72}"/></clipPath></defs>')
    o.append('<g clip-path="url(#clipNotes)">')
    cx, cw = 296 + 24, 940
    y = TB + 72 + 18
    if loading:
        o.append(vtxt(cx, y + 6, 'Загрузка заметок…', 13.5, 500, T['text3']))
        y += 24
        for _ in range(3):
            o.append(skeleton_card(T, cx, y, cw))
            y += 118 + 12
    elif empty:
        o.append(empty_block(T, empty))
    else:
        total_h = 0
        for i, n in enumerate(notes):
            nm, nh = note_card(T, cx, y, cw, n)
            o.append(nm)
            y += nh + 12
            total_h += nh + 12
        if y - 12 > H - 20:
            # thin scroll thumb proportional to visible fraction
            vis = (H - 20) - (TB + 72 + 18) - 16
            th = max(60, vis * vis / total_h)
            o.append(rrect(W - 9, TB + 72 + 16, 5, th, 2.5, T['text4'], op=0.4))
    o.append('</g>')
    o.append(overlay)
    return '\n'.join(o)


# =========================================================================== NOTE FORM / DELETE

def note_modal_frame(T, *, title, existing=False, ticket_value=None, tag='Другое',
                     text_lines=None, text_state='default', text_error=None,
                     remind=False, datetime_val='', remind_error=None, preview=None, lunch_warn=False,
                     tag_creator=False, new_tag='', tag_create_error=None, primary='Создать'):
    mw = 660
    px = (W - mw) / 2
    ix = px + 24
    iw = mw - 48
    # measure
    need = 0
    need += 18 + 40
    if not existing:
        need += 20
    need += 14
    need += 18 + 40 + 14
    if tag_creator:
        need += 10 + 40 + (22 if tag_create_error else 0) + 10
    need += 18 + 104 + (22 if text_error else 0) + 14
    box = 14 + 22 + 14
    if remind:
        box += 12 + 34 + 12 + 16 + 6 + 40 + 10 + 20
        if lunch_warn:
            box += 12 + 50
    need += box + 18
    need += 40
    mh = 56 + need + 24
    y = TB + max(8, (760 - mh) / 2)
    o = [backdrop(T), modal(T, px, y, mw, mh, 20), modal_head(T, px, y, mw, title)]
    cy = y + 56
    if not existing:
        o.append(field(T, ix, cy, iw, '№ заявки', 'Присваивается автоматически', placeholder=True, state='disabled',
                       hint='№ заявки присваивается автоматически: 1, 2, 3…'))
        cy += 18 + 40 + 20 + 14
    else:
        o.append(field(T, ix, cy, iw, '№ заявки', ticket_value or title, state='readonly'))
        cy += 18 + 40 + 14
    # tag row
    o.append(label_row(T, ix, cy, 'Тег'))
    o.append(field(T, ix, cy + 18, iw - 140, None, tag, dot=tag_color(T, tag), trailing='chevron-down', h=40))
    o.append(btn(T, ix + iw - 130, cy + 18, 130, 40, 'Скрыть' if tag_creator else '+ Свой тег', kind='secondary', fs=13.5))
    cy += 18 + 40 + 14
    if tag_creator:
        cy += 10
        o.append(field(T, ix, cy, iw - 118, None, new_tag, placeholder='Название своего тега',
                       state='focus' if new_tag else 'default', h=40))
        o.append(btn(T, ix + iw - 108, cy, 108, 40, 'Создать', kind='primary', fs=13.5))
        cy += 40
        if tag_create_error:
            o.append(icon('alert-circle', ix, cy + 6, 14, T['redText'], sw=2.1))
            o.append(txt(ix + 19, cy + 17, tag_create_error, 12.5, 500, T['redText']))
            cy += 22
        cy += 10
    # text
    o.append(textarea(T, ix, cy, iw, 'Текст заметки', text_lines, placeholder='О чём звонок или заявка: что случилось и что сделать…',
                      state=text_state, error=text_error, h=104))
    cy += 18 + 104 + (22 if text_error else 0) + 14
    # reminder box
    bx, by = ix, cy
    o.append(rrect(bx, by, iw, box, 14, T['surface2'], stroke=T['border'], sw=1))
    bcy = by + 14 + 11
    sm, _ = switch_row(T, bx + 16, bcy - 11, remind, 'Перезвонить себе', h=22)
    o.append(sm)
    if remind:
        qy = by + 14 + 22 + 12
        qx = bx + 16
        for lab in ['+5 мин', '+15 мин', '+30 мин', '+60 мин']:
            bw = tw(lab, 13, 600) + 28
            o.append(btn(T, qx, qy, bw, 34, lab, kind='secondary', fs=13))
            qx += bw + 8
        ly = qy + 34 + 12
        o.append(label_row(T, bx + 16, ly, 'Или конкретные дата и время', 12.5, T['text2'], 600))
        dy = ly + 18
        o.append(field(T, bx + 16, dy, 250, None, datetime_val, placeholder='дд.мм.гггг --:--',
                       state='error' if remind_error else 'default', trailing='calendar', h=40, fs_val=13.5))
        my = dy + 40 + 10
        if remind_error:
            o.append(icon('alert-circle', bx + 16, my + 1, 14, T['redText'], sw=2.1))
            o.append(vtxt(bx + 35, my + 8, remind_error, 12.5, 500, T['redText']))
        elif preview:
            o.append(icon('clock', bx + 16, my + 1, 14, T['accentText'], sw=2.1))
            o.append(vtxt(bx + 35, my + 8, preview, 13, 600, T['accentText']))
        if lunch_warn:
            wy = my + 20 + 12
            am, _ = alert(T, bx + 16, wy, iw - 32, 'warn', 'Перезвон попадает на обед (14:00–15:00).', action='Перенести на 15:00')
            o.append(am)
    cy += box + 18
    # footer
    pw_ = max(120, tw(primary, 14, 600) + 44)
    sx = ix + iw - pw_
    o.append(btn(T, sx, cy, pw_, 40, primary, kind='primary'))
    o.append(btn(T, sx - 8 - 108, cy, 108, 40, 'Отмена', kind='secondary'))
    return '\n'.join(o)


def delete_modal_frame(T, ticket_no=4):
    mw, mh = 440, 192
    px = (W - mw) / 2
    y = TB + (760 - mh) / 2
    o = [backdrop(T), modal(T, px, y, mw, mh, 20)]
    o.append(circ(px + 24 + 22, y + 24 + 22, 22, T['redSoft']))
    o.append(icon('trash', px + 24 + 12, y + 24 + 12, 20, T['redText'], sw=2))
    o.append(txt(px + 24 + 44 + 14, y + 24 + 28, 'Удалить заметку?', 18, 700, T['text'], family='display'))
    o.append(txt(px + 24, y + 24 + 44 + 26, f'Заметка по заявке № {ticket_no} будет удалена безвозвратно.', 14, 400, T['text2']))
    fy = y + mh - 24 - 40
    o.append(btn(T, px + mw - 24 - 112, fy, 112, 40, 'Удалить', kind='danger'))
    o.append(btn(T, px + mw - 24 - 112 - 8 - 104, fy, 104, 40, 'Отмена', kind='secondary'))
    return '\n'.join(o)


# =========================================================================== SETTINGS

def settings_modal_frame(T, *, alerts=(), sound_on=True, volume=40, toast_on=True, autostart_on=False,
                         tray_on=True, idle='10 минут', lunch_start='14:00', lunch_end='15:00',
                         lunch_start_err=None, lunch_end_err=None, load_error=None, save_label='Сохранить'):
    mw = 640
    px = (W - mw) / 2
    ix = px + 24
    iw = mw - 48
    if load_error:
        mh = 56 + 44 + 24
        y = TB + (760 - mh) / 2
        o = [backdrop(T), modal(T, px, y, mw, mh, 20), modal_head(T, px, y, mw, 'Настройки')]
        am, _ = alert(T, ix, y + 56, iw, 'error', load_error, action='Повторить')
        o.append(am)
        return '\n'.join(o)
    # measure
    alert_h = 0
    for kind, text in alerts:
        lines = wrap(text, iw - 56, 13.5, 500)
        alert_h += max(44, len(lines) * 18.63 + 20) + 8
    g1 = 44 + 1 + 82 + 1 + 44 + 1 + 44 + 1 + 44 + 1 + 50
    lerr = 22 if (lunch_start_err or lunch_end_err) else 0
    g2 = 14 + 22 + 18 + 40 + lerr + 8 + 16 + 14
    about = 68
    mh = 56 + alert_h + g1 + 10 + g2 + 10 + about + 12 + 40 + 12
    y = TB + max(6, (760 - mh) / 2)
    o = [backdrop(T), modal(T, px, y, mw, mh, 20), modal_head(T, px, y, mw, 'Настройки')]
    cy = y + 56
    for kind, text in alerts:
        am, ah = alert(T, ix, cy, iw, kind, text)
        o.append(am)
        cy += ah + 8
    # ---- group 1
    o.append(rrect(ix, cy, iw, g1, 14, T['surface2'], stroke=T['border'], sw=1))
    gy = cy
    # sound row
    sm, _ = switch_row(T, ix + 16, gy, sound_on, 'Звук уведомлений', h=44)
    o.append(sm)
    o.append(btn(T, ix + iw - 16 - 136, gy + 6, 136, 32, 'Проверить звук', kind='secondary', fs=12.5))
    gy += 44
    o.append(rrect(ix + 16, gy, iw - 32, 1, 0, T['border']))
    gy += 1
    # volume block
    o.append(label_row(T, ix + 18, gy + 8, 'Громкость звука', 12.5, T['text2'], 600))
    sw_ = iw - 32 - 16 - 62
    o.append(slider(T, ix + 18, gy + 30, sw_, volume))
    o.append(rrect(ix + iw - 16 - 52, gy + 28, 52, 28, 8, T['surface'], stroke=T['border2'], sw=1))
    o.append(vtxt(ix + iw - 16 - 26, gy + 42, f'{volume}%', 13, 600, T['text'], anchor='middle'))
    o.append(txt(ix + 18, gy + 70, '0 — без звука, 100 — полный уровень', 12, 400, T['text3']))
    gy += 82
    o.append(rrect(ix + 16, gy, iw - 32, 1, 0, T['border']))
    gy += 1
    for lab, on in [('Уведомления Windows', toast_on), ('Автозапуск при входе в Windows', autostart_on),
                    ('Сворачивать в трей при закрытии окна', tray_on)]:
        sm, _ = switch_row(T, ix + 16, gy, on, lab, h=44)
        o.append(sm)
        gy += 44
        o.append(rrect(ix + 16, gy, iw - 32, 1, 0, T['border']))
        gy += 1
    # idle row
    o.append(vtxt(ix + 18, gy + 25, 'Авто-выход по бездействию', 13.5, 500, T['text']))
    o.append(field(T, ix + iw - 16 - 170, gy + 7, 170, None, idle, trailing='chevron-down', h=36, fs_val=13))
    gy += 50
    cy += g1 + 10
    # ---- group 2 (lunch)
    o.append(rrect(ix, cy, iw, g2, 14, T['surface2'], stroke=T['border'], sw=1))
    o.append(txt(ix + 16, cy + 24, 'ОБЕД', 10.5, 650, T['text4'], ls=1.1))
    colw = (iw - 32 - 12) / 2
    fy = cy + 14 + 22
    o.append(field(T, ix + 16, fy, colw, 'Начало обеда', lunch_start, state='error' if lunch_start_err else 'default',
                   error=lunch_start_err, trailing='clock', h=40, fs_val=13.5))
    o.append(field(T, ix + 16 + colw + 12, fy, colw, 'Конец обеда', lunch_end, state='error' if lunch_end_err else 'default',
                   error=lunch_end_err, trailing='clock', h=40, fs_val=13.5))
    hy = fy + 18 + 40 + lerr + 16
    o.append(txt(ix + 16, hy, 'Пусто — обед не учитывается', 12, 400, T['text3']))
    cy += g2 + 10
    # ---- about
    o.append(rrect(ix, cy, iw, about, 14, T['surface2'], stroke=T['border'], sw=1))
    o.append(txt(ix + 16, cy + 20, 'О ПРИЛОЖЕНИИ', 10.5, 650, T['text4'], ls=1.1))
    o.append(txt(ix + 16, cy + 40, 'ShiftNote · Уфанет', 14, 600, T['text']))
    o.append(txt(ix + 16, cy + 57, 'Журнал оператора · Версия 0.3.0', 12.5, 400, T['text3']))
    cy += about + 12
    # ---- footer
    o.append(btn(T, ix + iw - 128, cy, 128, 40, save_label, kind='primary'))
    o.append(btn(T, ix + iw - 128 - 8 - 108, cy, 108, 40, 'Отмена', kind='secondary'))
    return '\n'.join(o)


# =========================================================================== COMPONENT SHEETS

def foundations_frame(T, subtitle):
    o = [titlebar(T)]
    o.append(txt(32, 86, 'ShiftNote — дизайн-система v1', 24, 700, T['text'], family='display'))
    o.append(txt(32, 108, 'Foundations · ' + subtitle, 13, 400, T['text3']))
    o.append(vtxt(W - 32, 88, '1280×800 · v1 · 19.12.2026', 12, 500, T['text4'], anchor='end'))
    # ---------- colours
    y = 136
    o.append(txt(32, y, 'ЦВЕТОВЫЕ ТОКЕНЫ', 10.5, 650, T['text4'], ls=1.1))
    y += 10
    row1 = [('window', T['window']), ('topbar', T['topbar']), ('surface', T['surface']), ('surface2', T['surface2']),
            ('surface3', T['surface3']), ('border', T['border']), ('border2', T['border2']), ('text', T['text']),
            ('text2', T['text2']), ('text3', T['text3']), ('accent', T['accent']), ('accentText', T['accentText'])]
    row2 = [('accentHover', T['accentHover']), ('accentSoft', T['accentSoft']), ('green', T['green']), ('red', T['red']),
            ('amber', T['amber']), ('blue', T['blue']), ('greenSoft', T['greenSoft']), ('redSoft', T['redSoft']),
            ('amberSoft', T['amberSoft']), ('blueSoft', T['blueSoft']), ('danger', T['danger']), ('backdrop', T['backdropHex'])]
    for ri, row in enumerate((row1, row2)):
        for i, (nm, val) in enumerate(row):
            cx = 32 + i * 101.3
            o.append(rrect(cx, y, 93, 34, 8, val, stroke=T['border2'], sw=1))
            o.append(txt(cx + 1, y + 50, nm, 10.5, 600, T['text2']))
            o.append(txt(cx + 1, y + 63, val, 10.5, 400, T['text3']))
        y += 80
    # tag colours row
    ty = y - 2
    tx = 32
    for nm in ['Авария', 'Оплата', 'Настройка', 'Жалоба', 'Другое', 'Договор']:
        m, wd = tag_chip(T, tx, ty, nm)
        o.append(m)
        tx += wd + 8
    o.append(txt(tx + 12, ty + 17, 'Теги: цветовая пара light/dark · фон 11% · активный 30%', 11.5, 400, T['text4']))
    # ---------- typography (left) + icons (right)
    y = 366
    o.append(txt(32, y, 'ТИПОГРАФИКА · Segoe UI Variable → Segoe UI (системные, офлайн)', 10.5, 650, T['text4'], ls=1.1))
    y += 14
    specs = [
        ('ShiftNote', 28, 700, 'display', 'Display · 28/34 · 700'),
        ('Заголовок экрана', 22, 700, 'display', 'H1 · 22/28 · 700'),
        ('Заголовок модалки', 18, 700, 'display', 'H2 · 18/24 · 700'),
        ('Текст заметки и основной интерфейс', 14, 400, 'text', 'Body · 14/21 · 400'),
        ('Подпись поля и вторичный текст', 13, 500, 'text', 'Small · 13/18 · 500'),
        ('Дата, счётчики, подсказки', 12.5, 400, 'text', 'Caption · 12.5/16 · 400'),
        ('РАЗДЕЛ · ОБЕД · СТАТУС', 10.5, 650, 'text', 'Overline · 10.5/14 · 650 · ls 1.1'),
        ('через 29:29 · 19.12.2026 11:34', 13, 600, 'text', 'Tabular · 13/18 · 600 · tabular-nums'),
    ]
    for sample, fs, wt, fam, note in specs:
        o.append(txt(32, y + fs * 0.82, sample, fs, wt, T['text'], family=fam))
        o.append(vtxt(420, y + fs * 0.5, note, 11, 400, T['text4']))
        y += fs + 14
    # icons grid (right column)
    ix = 648
    iy = 366
    o.append(txt(ix, iy, 'ИКОНКИ · свои SVG 24×24 · stroke 2 · round', 10.5, 650, T['text4'], ls=1.1))
    names = list(ICONS.keys())[:27]
    for i, nm in enumerate(names):
        col_i, row_i = i % 9, i // 9
        cx = ix + col_i * 68
        cy = iy + 18 + row_i * 62
        o.append(rrect(cx, cy, 44, 40, 10, T['surface'], stroke=T['border'], sw=1))
        o.append(icon(nm, cx + 12, cy + 8, 20, T['text2'], sw=1.9))
        o.append(vtxt(cx + 22, cy + 52, nm, 9.5, 500, T['text4'], anchor='middle'))
    my = iy + 18 + 3 * 62 + 8
    o.append(txt(ix, my, 'Motion · 120 / 180 / 240 ms · cubic-bezier(.2,.8,.2,1)', 11.5, 500, T['text2']))
    o.append(txt(ix, my + 16, 'hover 120 мс · модалка fade + scale .98→1 · попап slide 12px', 11.5, 400, T['text4']))
    o.append(txt(ix, my + 32, 'prefers-reduced-motion: анимации отключаются', 11.5, 400, T['text4']))
    # ---------- spacing / radii / elevation
    by = 664
    o.append(rrect(32, by - 14, W - 64, 1, 0, T['border']))
    o.append(txt(32, by + 2, 'ОТСТУПЫ · шкала 4', 10.5, 650, T['text4'], ls=1.1))
    sx = 32
    for v in [4, 8, 12, 16, 24, 32, 48]:
        o.append(rrect(sx, by + 14, max(4, v), 22, 3, T['accent'], op=0.85))
        o.append(txt(sx, by + 52, str(v), 10.5, 600, T['text3']))
        sx += max(4, v) + 14
    rx = 470
    o.append(txt(rx, by + 2, 'РАДИУСЫ', 10.5, 650, T['text4'], ls=1.1))
    rx2 = rx
    for lab, r in [('6', 6), ('10', 10), ('14', 14), ('20', 20)]:
        o.append(rrect(rx2, by + 14, 46, 30, r, T['surface'], stroke=T['border3'], sw=1))
        o.append(vtxt(rx2 + 23, by + 29, lab, 11, 600, T['text3'], anchor='middle'))
        rx2 += 54
    o.append(rrect(rx2, by + 14, 74, 30, 15, T['accentSoft'], stroke=T['accentBorder'], sw=1))
    o.append(vtxt(rx2 + 37, by + 29, 'pill', 11, 600, T['accentText'], anchor='middle'))
    ex = 870
    o.append(txt(ex, by + 2, 'ТЕНИ · sm / md / lg', 10.5, 650, T['text4'], ls=1.1))
    ex2 = ex
    for lab, f in [('sm', 'sh-sm'), ('md', 'sh-md'), ('lg', 'sh-lg')]:
        o.append(rrect(ex2, by + 12, 92, 36, 10, T['surface'], stroke=T['border'], sw=1, filt=f))
        o.append(vtxt(ex2 + 46, by + 30, lab, 11.5, 600, T['text3'], anchor='middle'))
        ex2 += 104
    is_dark = T['window'].lower() == '#0b0d12'
    sh_note = ('dark: 0 2 3 / 0 8 24 / 0 24 52 (alpha .35/.45/.60)' if is_dark
               else 'light: 0 1 2 / 0 10 28 / 0 28 72 (alpha .08/.13/.20)')
    o.append(txt(ex, by + 64, sh_note, 10.5, 400, T['text4'], opacity=1))
    return '\n'.join(o)


def controls_frame(T, subtitle):
    o = [titlebar(T)]
    o.append(txt(32, 98, 'Компоненты · ' + subtitle, 13, 400, T['text3']))

    def panel(x, y, w, h, title, sub=''):
        m = [rrect(x, y, w, h, 16, T['surface'], stroke=T['border'], sw=1)]
        m.append(txt(x + 16, y + 26, title, 15, 700, T['text'], family='display'))
        if sub:
            m.append(txt(x + 16, y + 43, sub, 11.5, 400, T['text3']))
        return m

    # ---- 1. buttons
    x, y, w, h = 32, 64, 704, 310
    o += panel(x, y, w, h, 'Кнопки', 'Высота 40 (md) / 34 (sm) · радиус 10 / 9 · 600; ghost и dim — 500')
    states = [('default', 'Обычная'), ('hover', 'Hover'), ('pressed', 'Active'), ('focus', 'Focus'), ('disabled', 'Отключена'), ('loading', 'Загрузка')]
    for i, (st, lab) in enumerate(states):
        o.append(txt(108 + i * 102, y + 68, lab, 10, 600, T['text4']))
    rows = [('primary', 'Создать'), ('secondary', 'Отмена'), ('ghost', 'Изменить'), ('danger', 'Удалить'), ('ok', 'Решена'), ('dim', 'Пропустил')]
    for ri, (kind, lab) in enumerate(rows):
        ry = y + 78 + ri * 36
        o.append(vtxt(48, ry + 15, kind, 11.5, 600, T['text2']))
        for ci, (st, _) in enumerate(states):
            o.append(btn(T, 108 + ci * 102, ry, 90, 30, lab, kind=kind, state=st, fs=12, r=8))
    # ---- 2. inputs
    x, y, w, h = 752, 64, 496, 310
    o += panel(x, y, w, h, 'Поля ввода', 'Высота 40 · радиус 10 · подпись 12.5/600 · focus ring 3px')
    cw_ = 222
    c1, c2 = x + 16, x + 16 + cw_ + 20
    o.append(field(T, c1, y + 62, cw_, 'Обычное', '', placeholder='Логин или ник', h=40))
    o.append(field(T, c2, y + 62, cw_, 'Фокус', 'operator_01', state='focus', h=40))
    o.append(field(T, c1, y + 136, cw_, 'Ошибка', '', placeholder='Текст заметки', state='error', error='Добавьте текст заметки.', h=40))
    o.append(field(T, c2, y + 136, cw_, 'Недоступно', 'Присваивается автоматически', placeholder=True, state='disabled', h=40))
    o.append(field(T, c1, y + 222, cw_, 'Только чтение', 'Заявка № 4', state='readonly', h=40))
    o.append(field(T, c2, y + 222, cw_, 'Список + цвет тега', 'Настройка', dot=tag_color(T, 'Настройка'), trailing='chevron-down', h=40))
    # ---- 3. chips & tags
    x, y, w, h = 32, 390, 704, 206
    o += panel(x, y, w, h, 'Теги, статусы, чипы', 'Тег: pill 26 · dot 7 · фон 11% · активный 30%')
    tx = x + 16
    for nm in ['Авария', 'Оплата', 'Настройка', 'Жалоба', 'Другое', 'Договор']:
        m, wd = tag_chip(T, tx, y + 56, nm)
        o.append(m)
        tx += wd + 8
    tx = x + 16
    for nm in ['Оплата', 'Авария']:
        m, wd = tag_chip(T, tx, y + 92, nm, active=True)
        o.append(m)
        tx += wd + 8
    for lab, tone, ic, dot in [('Открыто', 'open', None, T['amber']), ('Решено', 'done', 'check', None),
                               ('Перезвон: позвонил', 'neutral', 'phone', None)]:
        m, wd = pill(T, tx, y + 91, lab, tone=tone, icon_name=ic, dot=dot, h=26)
        o.append(m)
        tx += wd + 8
    tx = x + 16
    for lab, kd in [('через 29:29', 'normal'), ('через 3 ч 20 мин', 'normal'), ('просрочен только что', 'late')]:
        cw_cd = 11 + 14 + 6 + tw(lab, 12.5, 600) + 12
        m, _ = countdown(T, tx + cw_cd, y + 130, lab, kind=kd)
        o.append(m)
        tx += cw_cd + 10
    tx = x + 16
    for lab, st in [('Обед через 0:50', 'soon'), ('Обед до 15:00', 'now'), ('Обед 14:00–15:00', 'past')]:
        m, wd = lunch_chip(T, tx, y + 164, lab, st)
        o.append(m)
        tx += wd + 8
    m, wd = pill(T, tx + 4, y + 164, 'Перезвон: пропущен', tone='danger', icon_name='phone', h=26)
    o.append(m)
    # ---- 4. controls
    x, y, w, h = 752, 390, 496, 206
    o += panel(x, y, w, h, 'Переключатели, слайдер, табы', 'Switch 38×22 · Slider 5px + thumb 18 · Segmented 42')
    for i, (on, lab) in enumerate([(True, 'Включено'), (False, 'Выключено')]):
        m, _ = switch_row(T, x + 16 + i * 150, y + 56, on, lab, h=32)
        o.append(m)
    s = switch(T, x + 16 + 300, y + 56 + 5, True, disabled=True)
    o.append(s)
    o.append(vtxt(x + 16 + 300 + 50, y + 72, 'Недоступно', 14, 500, T['text4']))
    for i, (val, foc) in enumerate([(0, False), (40, False), (75, True), (100, False)]):
        sx = x + 16 + i * 118
        o.append(slider(T, sx, y + 106, 96, val, focused=foc))
        o.append(vtxt(sx + 48, y + 130, f'{val}%' + (' · focus' if foc else ''), 10.5, 500, T['text3'], anchor='middle'))
    o.append(segmented(T, x + 16, y + 152, 250, ['Вход', 'Регистрация'], 0, h=40))
    o.append(btn(T, x + 286, y + 152, 190, 40, 'Зарегистрироваться', kind='primary', state='hover'))
    # ---- 5. alerts
    x, y, w, h = 32, 612, 704, 160
    o += panel(x, y, w, h, 'Алерты и состояния', 'Радиус 12 · иконка 16 · текст 13.5/500 · действие — кнопка sm справа')
    am, _ = alert(T, x + 16, y + 56, 330, 'success', 'Настройки сохранены.')
    o.append(am)
    am, _ = alert(T, x + 16 + 330 + 10, y + 56, 332, 'error', 'Неверный логин или пароль.')
    o.append(am)
    am, _ = alert(T, x + 16, y + 104, w - 32, 'warn', 'Перезвон попадает на обед (14:00–15:00).', action='Перенести на 15:00')
    o.append(am)
    # ---- 6. icons + motion
    x, y, w, h = 752, 612, 496, 160
    o += panel(x, y, w, h, 'Иконки и движение', 'Свои SVG 24×24 · stroke 2 · round · 20px в интерфейсе')
    names = list(ICONS.keys())
    for i, nm in enumerate(names[:24]):
        ci, ri = i % 12, i // 12
        ix_ = x + 16 + ci * 39
        iy_ = y + 56 + ri * 34
        o.append(rrect(ix_, iy_, 32, 30, 8, T['surface2']))
        o.append(icon(nm, ix_ + 7, iy_ + 6, 18, T['text2'], sw=1.9))
    o.append(txt(x + 16, y + 136, 'Motion 120 / 180 / 240 ms · cubic-bezier(.2,.8,.2,1) · reduced-motion', 11, 500, T['text3']))
    return '\n'.join(o)


# =========================================================================== BUILD ALL

def build():
    L, D = LIGHT, DARK
    # ---------------- light: auth
    save('01-auth-login-empty-light', L, auth_frame(L, 'login'))
    save('02-auth-login-filled-light', L, auth_frame(L, 'login', login='operator_01', password_len=12, disabled=False))
    save('03-auth-login-error-light', L, auth_frame(L, 'login', login='operator_01', password_len=12, error='Неверный логин или пароль.'))
    save('04-auth-register-filled-light', L, auth_frame(L, 'register', login='operator_02', name='Тестовый Оператор', password_len=12, disabled=False))
    save('05-auth-register-error-light', L, auth_frame(L, 'register', login='operator_02', name='Тестовый Оператор', password_len=5, error='Пароль — не короче 8 символов.'))
    save('06-auth-register-taken-light', L, auth_frame(L, 'register', login='operator_01', name='Тестовый Оператор', password_len=12, error='Логин уже занят.'))
    # ---------------- light: main
    save('07-main-list-light', L, main_frame(L))
    popup_overlay = reminder_popup(L, W - 20 - 600, H - 20 - 120)[0]
    save('08-main-overdue-light', L, main_frame(
        L, counts=(6, 5, 1, 3, 1),
        tag_counts={'Авария': 1, 'Оплата': 1, 'Настройка': 1, 'Жалоба': 2, 'Другое': 1},
        notes=NOTE_OVERDUE, lunch_text='Обед через 0:50', overlay=popup_overlay))
    save('09-main-empty-light', L, main_frame(
        L, counts=(0, 0, 0, 0, 0), tag_counts={}, notes=[], empty='none'))
    note_search = [
        dict(no=5, created='19.12.2026 10:46', tag='Авария',
             text='Нет интернета в офисе: проверить линию и роутер.', status='open',
             remind='19.12.2026 11:40', cd='через 29:29', ck='normal'),
        dict(no=4, created='19.12.2026 10:46', tag='Настройка',
             text='После смены тарифа не поднялся интернет: проверить настройки роутера.', status='open'),
    ]
    save('10-main-search-light', L, main_frame(
        L, search='интернет', search_focus=True, reset=True, notes=note_search))
    save('11-main-search-empty-light', L, main_frame(
        L, search='монтаж антенны', reset=True, notes=[], empty='filtered'))
    save('12-main-filters-light', L, main_frame(
        L, view='open', tag='Оплата', reset=True, sort='new', sort_open=False,
        notes=[NOTE_MAIN[0]]))
    save('12b-main-sort-open-light', L, main_frame(
        L, view='all', reset=False, sort='remind', sort_open=True, notes=NOTE_MAIN))
    save('13-main-loading-light', L, main_frame(L, loading=True, notes=[]))
    # ---------------- light: note form
    save('14-note-new-empty-light', L, note_modal_frame(L, title='Новая заметка'))
    save('15-note-new-filled-light', L, note_modal_frame(
        L, title='Новая заметка', tag='Настройка',
        text_lines=['Перезвонить абоненту: уточнить время подключения тарифа.'],
        remind=True, datetime_val='19.12.2026 11:34', preview='Напомнить: 19.12.2026 11:34 · через 29 мин'))
    save('16-note-new-error-light', L, note_modal_frame(
        L, title='Новая заметка', tag='Другое', text_state='error', text_error='Добавьте текст заметки.',
        remind=True, datetime_val='', remind_error='Выберите время перезвона или нажмите быструю кнопку.'))
    save('17-note-lunch-warning-light', L, note_modal_frame(
        L, title='Новая заметка', tag='Настройка',
        text_lines=['Перезвонить абоненту: уточнить время подключения тарифа.'],
        remind=True, datetime_val='19.12.2026 14:30', preview='Напомнить: 19.12.2026 14:30 · через 3 ч 20 мин',
        lunch_warn=True))
    save('18-note-edit-light', L, note_modal_frame(
        L, title='Заявка № 4', existing=True, ticket_value='Заявка № 4', tag='Настройка',
        text_lines=['Настроить переадресацию на добавочный 204.'], primary='Сохранить'))
    save('19-note-tag-custom-light', L, note_modal_frame(
        L, title='Новая заметка', tag='Настройка',
        text_lines=['Перезвонить абоненту: уточнить время подключения тарифа.'],
        tag_creator=True, new_tag='Договор'))
    save('20-note-delete-confirm-light', L, delete_modal_frame(L, 4))
    # ---------------- light: settings
    save('21-settings-general-light', L, settings_modal_frame(L))
    save('22-settings-saved-light', L, settings_modal_frame(
        L, alerts=[('success', 'Настройки сохранены.')], volume=55, idle='30 минут'))
    save('23-settings-partial-error-light', L, settings_modal_frame(
        L, alerts=[('error', 'Локальные настройки сохранены, но громкость звука сохранить не удалось: Нет связи с сервером. Проверьте подключение и попробуйте ещё раз.')]))
    save('24-settings-lunch-validation-light', L, settings_modal_frame(
        L, lunch_start='15:00', lunch_end='14:00', lunch_end_err='Конец обеда должен быть позже начала.'))
    save('25-settings-load-error-light', L, settings_modal_frame(
        L, load_error='Не удалось загрузить настройки: Нет связи с сервером. Проверьте подключение и попробуйте ещё раз.'))
    # ---------------- light: popup + sheets
    pm, ph = reminder_popup(L, 40, (260 - 120) / 2, w=720)
    save('26-reminder-popup-light', L, txt(40, 34, 'Попап напоминания · оверлей поверх окна, правый нижний угол · 720×120', 11.5, 500, L['text4']) + pm, w=800, h=260)
    save('27-components-foundations-light', L, foundations_frame(L, 'светлая тема'))
    save('28-components-controls-light', L, controls_frame(L, 'светлая тема'))

    # ---------------- dark key screens
    body_dark = auth_frame(D, 'login', login='operator_01', password_len=12, error='Неверный логин или пароль.')
    save('d01-auth-login-error-dark', D, body_dark)
    save('d02-main-list-dark', D, main_frame(D))
    popup_overlay_d = reminder_popup(D, W - 20 - 600, H - 20 - 120)[0]
    save('d03-main-overdue-dark', D, main_frame(
        D, counts=(6, 5, 1, 3, 1),
        tag_counts={'Авария': 1, 'Оплата': 1, 'Настройка': 1, 'Жалоба': 2, 'Другое': 1},
        notes=NOTE_OVERDUE, overlay=popup_overlay_d))
    save('d04-note-lunch-warning-dark', D, note_modal_frame(
        D, title='Новая заметка', tag='Настройка',
        text_lines=['Перезвонить абоненту: уточнить время подключения тарифа.'],
        remind=True, datetime_val='19.12.2026 14:30', preview='Напомнить: 19.12.2026 14:30 · через 3 ч 20 мин',
        lunch_warn=True))
    save('d05-note-delete-confirm-dark', D, delete_modal_frame(D, 4))
    save('d06-settings-general-dark', D, settings_modal_frame(D))
    pm_d, _ = reminder_popup(D, 40, (260 - 120) / 2, w=720)
    save('d07-reminder-popup-dark', D, txt(40, 34, 'Попап напоминания · тёмная тема · 720×120', 11.5, 500, D['text4']) + pm_d, w=800, h=260)
    save('d08-components-foundations-dark', D, foundations_frame(D, 'тёмная тема'))
    save('d09-components-controls-dark', D, controls_frame(D, 'тёмная тема'))


if __name__ == '__main__':
    build()
    total = sum(sz for _, sz in WRITTEN)
    print(f'\n{len(WRITTEN)} frames, {total} bytes')
