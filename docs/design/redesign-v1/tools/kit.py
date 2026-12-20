# -*- coding: utf-8 -*-
"""ShiftNote redesign v1 — SVG kit: tokens, self-drawn icons, primitive components.

Everything is plain SVG 1.1 markup with real <text> nodes (no HTML foreignObject,
no external fonts/images) so each frame stays editable when imported into Figma.
"""
from xml.sax.saxutils import escape

W, H, TB = 1280, 800, 40  # frame size; TB = custom titlebar height
FONT_T = "'Segoe UI Variable Text','Segoe UI',system-ui,-apple-system,sans-serif"
FONT_D = "'Segoe UI Variable Display','Segoe UI',system-ui,-apple-system,sans-serif"


def esc(s):
    return escape(str(s), {'"': '&quot;'})


def _hex(h):
    h = h.lstrip('#')
    if len(h) == 3:
        h = ''.join(c * 2 for c in h)
    return int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16)


def mix(fg, bg, a):
    """Opaque blend of fg over bg with alpha a (0..1) — keeps colours Figma-friendly (no rgba)."""
    fr, fg2, fb = _hex(fg)
    br, bg2, bb = _hex(bg)
    r = round(fr * a + br * (1 - a))
    g = round(fg2 * a + bg2 * (1 - a))
    b = round(fb * a + bb * (1 - a))
    return f'#{r:02X}{g:02X}{b:02X}'


# --------------------------------------------------------------------------- themes

def make_light():
    T = dict(
        name='light',
        window='#F3F4F8', topbar='#FFFFFF', titlebar='#FFFFFF', sidebar='#F3F4F8',
        surface='#FFFFFF', surface2='#F1F3F7', surface3='#E7EAF0',
        border='#E3E6ED', border2='#D1D6E0', border3='#B4BCCB',
        text='#131822', text2='#3A4252', text3='#69728A', text4='#99A1B3',
        accent='#F26A00', accentHover='#FF7F1C', accentPressed='#D85C00',
        accentInk='#1E1205', accentText='#BC4C00', accentSoft='#FFF1E5', accentBorder='#FFD2AD',
        green='#16A34A', greenText='#15803D', greenSoft='#E3F7EB', greenBorder='#A7E5BF',
        red='#DC2626', redText='#B42323', redSoft='#FDECEC', redBorder='#F3B3B3',
        amber='#D97706', amberText='#94570A', amberSoft='#FFF4DC', amberBorder='#F3D28B',
        blue='#2563EB', blueText='#1D4FD7', blueSoft='#E8F0FE', blueBorder='#B9D0FB',
        pink='#C026D3', pinkSoft='#FAE9FD',
        danger='#DC2626', dangerHover='#C21D1D', dangerPressed='#A61919', dangerInk='#FFFFFF',
        switchOff='#C9D0DC', knob='#FFFFFF',
        field='#FFFFFF', fieldBorder='#D1D6E0',
        backdropHex='#0E1420', backdropOp='0.36',
        shadowRGB='16,24,40', shSm='0.08', shMd='0.13', shLg='0.20',
        cardHover='#FFFFFF',
        authA='#FFF7EF', authB='#FFE4CC', authRing='#F26A00',
        tagText='#3A4252', tableHead='#F7F8FB',
    )
    T['greenOn'] = T['accent']
    return T


def make_dark():
    S = '#141821'
    T = dict(
        name='dark',
        window='#0B0D12', topbar='#10131A', titlebar='#0E1117', sidebar='#0B0D12',
        surface='#141821', surface2='#1B202B', surface3='#232937',
        border='#232937', border2='#2F3747', border3='#3F495C',
        text='#F2F4F8', text2='#C7CEDB', text3='#8892A4', text4='#636D7F',
        accent='#FF8A2B', accentHover='#FF9C4A', accentPressed='#E97512',
        accentInk='#1E1205', accentText='#FF9D4D',
        accentSoft=mix('#FF8A2B', S, 0.14), accentBorder=mix('#FF8A2B', S, 0.40),
        green='#4ADE80', greenText='#63E397', greenSoft=mix('#4ADE80', S, 0.13), greenBorder=mix('#4ADE80', S, 0.36),
        red='#F87171', redText='#FF8F8F', redSoft=mix('#F87171', S, 0.13), redBorder=mix('#F87171', S, 0.38),
        amber='#FBBF24', amberText='#FCC64A', amberSoft=mix('#FBBF24', S, 0.12), amberBorder=mix('#FBBF24', S, 0.36),
        blue='#60A5FA', blueText='#7FB6FC', blueSoft=mix('#60A5FA', S, 0.13), blueBorder=mix('#60A5FA', S, 0.36),
        pink='#E879F9', pinkSoft=mix('#E879F9', S, 0.13),
        danger='#F87171', dangerHover='#FF8F8F', dangerPressed='#E45C5C', dangerInk='#1E0B0B',
        switchOff='#3A4354', knob='#FFFFFF',
        field='#0E1219', fieldBorder='#2F3747',
        backdropHex='#04060A', backdropOp='0.62',
        shadowRGB='0,0,0', shSm='0.35', shMd='0.45', shLg='0.60',
        cardHover='#171C26',
        authA='#15110D', authB='#0E1016', authRing='#FF8A2B',
        tagText='#C7CEDB', tableHead='#181C25',
    )
    return T


LIGHT = make_light()
DARK = make_dark()

# (label, light colour, dark colour)
TAG_COLORS = {
    'Авария': ('#EF4444', '#F87171'),
    'Оплата': ('#F59E0B', '#FBBF24'),
    'Настройка': ('#3B82F6', '#60A5FA'),
    'Жалоба': ('#D946EF', '#E879F9'),
    'Другое': ('#64748B', '#94A3B8'),
    'Договор': ('#14B8A6', '#2DD4BF'),
}


def tag_color(T, label):
    pair = TAG_COLORS.get(label, ('#64748B', '#94A3B8'))
    return pair[0] if T['name'] == 'light' else pair[1]


# --------------------------------------------------------------------------- icons (self-drawn, 24x24)

ICONS = {
    'search': '<circle cx="11" cy="11" r="7"/><path d="M20 20l-3.6-3.6"/>',
    'plus': '<path d="M12 5v14M5 12h14"/>',
    'gear': '<circle cx="12" cy="12" r="3.2"/><path d="M12 2.6v2.9M12 18.5v2.9M2.6 12h2.9M18.5 12h2.9M5.3 5.3l2.1 2.1M16.6 16.6l2.1 2.1M18.7 5.3l-2.1 2.1M7.4 16.6l-2.1 2.1"/>',
    'logout': '<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><path d="M16 17l5-5-5-5"/><path d="M21 12H9"/>',
    'clock': '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
    'bell': '<path d="M18 9a6 6 0 0 0-12 0c0 6-2.5 7-2.5 7h17S18 15 18 9z"/><path d="M10 20a2.2 2.2 0 0 0 4 0"/>',
    'phone': '<path d="M5 4h4l2 5-2.5 1.5a12 12 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2z"/>',
    'check-circle': '<circle cx="12" cy="12" r="9"/><path d="M8.5 12.5l2.5 2.5 4.5-5"/>',
    'circle': '<circle cx="12" cy="12" r="8"/>',
    'alert-circle': '<circle cx="12" cy="12" r="9"/><path d="M12 7.5V13"/><path d="M12 16.3v.4"/>',
    'list': '<path d="M4 6h16M4 12h16M4 18h10"/>',
    'x': '<path d="M6 6l12 12M18 6L6 18"/>',
    'chevron-down': '<path d="M6 9l6 6 6-6"/>',
    'chevron-right': '<path d="M9 6l6 6-6 6"/>',
    'check': '<path d="M5 12.5l4.5 4.5L19 7"/>',
    'calendar': '<rect x="3.5" y="5" width="17" height="15.5" rx="2.5"/><path d="M3.5 10h17M8 3v4M16 3v4"/>',
    'trash': '<path d="M4 7h16M9.5 7V4.5h5V7M6.5 7l1 13h9l1-13M10 11v5.5M14 11v5.5"/>',
    'edit': '<path d="M4 20l4.2-1 10.6-10.6a2 2 0 0 0 0-2.8l-.4-.4a2 2 0 0 0-2.8 0L5 15.8 4 20z"/><path d="M13.5 6.5l4 4"/>',
    'volume': '<path d="M4 9.5v5h3.5L12 18V6L7.5 9.5H4z"/><path d="M15.5 9a4.2 4.2 0 0 1 0 6M18 6.5a8 8 0 0 1 0 11"/>',
    'info': '<circle cx="12" cy="12" r="9"/><path d="M12 11v5"/><path d="M12 7.7v.4"/>',
    'coffee': '<path d="M4 9h13v5a5 5 0 0 1-5 5H9a5 5 0 0 1-5-5V9z"/><path d="M17 10h1.5a2.5 2.5 0 0 1 0 5H17"/><path d="M8 3.5v2.6M12 3v3"/>',
    'inbox': '<path d="M4 13l2.5-7.5h11L20 13v5.5a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 18.5V13z"/><path d="M4 13h4.5l1.2 2.2h4.6L15.5 13H20"/>',
    'arrow-right': '<path d="M5 12h14M13 6l6 6-6 6"/>',
    'minimize': '<path d="M5 12h14"/>',
    'maximize': '<rect x="5.5" y="5.5" width="13" height="13" rx="2"/>',
    'bell-ring': '<path d="M18 9a6 6 0 0 0-12 0c0 6-2.5 7-2.5 7h17S18 15 18 9z"/><path d="M10 20a2.2 2.2 0 0 0 4 0"/><path d="M2.5 6.5A9 9 0 0 1 6 4M21.5 6.5A9 9 0 0 0 18 4"/>',
    'user': '<circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/>',
    'lunch': '<path d="M4 9h13v5a5 5 0 0 1-5 5H9a5 5 0 0 1-5-5V9z"/><path d="M17 10h1.5a2.5 2.5 0 0 1 0 5H17"/><path d="M8 3.5v2.6M12 3v3"/>',
    'sort': '<path d="M7 4v16M7 20l-3-3M7 20l3-3M17 20V4M17 4l-3 3M17 4l3 3"/>',
    'refresh': '<path d="M20 11a8 8 0 0 0-14.5-4.5L4 8"/><path d="M4 4v4h4"/><path d="M4 13a8 8 0 0 0 14.5 4.5L20 16"/><path d="M20 20v-4h-4"/>',
}


def icon(name, x, y, size=16, color='#000', sw=2, opacity=None):
    s = size / 24.0
    op = f' opacity="{opacity}"' if opacity is not None else ''
    return (f'<g transform="translate({x:.2f} {y:.2f}) scale({s:.4f})" fill="none" stroke="{color}" '
            f'stroke-width="{sw}" stroke-linecap="round" stroke-linejoin="round"{op}>{ICONS[name]}</g>')


def logo(x, y, size, T, radius=None):
    r = size * 0.28 if radius is None else radius
    gs = size * 0.60
    out = rrect(x, y, size, size, r, T['accent'])
    out += (f'<rect x="{x:.1f}" y="{y:.1f}" width="{size:.1f}" height="{size*0.5:.1f}" rx="{r:.1f}" '
            f'fill="#FFFFFF" fill-opacity="0.12"/>')
    gx, gy = x + (size - gs) / 2, y + (size - gs) / 2
    out += (f'<g transform="translate({gx:.2f} {gy:.2f}) scale({gs/24:.4f})" fill="none" stroke="{T["accentInk"]}" '
            f'stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round">'
            f'<path d="M4 13a8 8 0 0 1 16 0"/><rect x="3" y="13" width="4" height="7" rx="1.5"/>'
            f'<rect x="17" y="13" width="4" height="7" rx="1.5"/><path d="M12 6l-2 4h3l-2 4"/></g>')
    return out


# --------------------------------------------------------------------------- primitives

def rrect(x, y, w, h, r=0, fill='none', stroke=None, sw=1, op=None, sop=None, filt=None, extra=''):
    a = f'<rect x="{x:.1f}" y="{y:.1f}" width="{max(w,0):.1f}" height="{max(h,0):.1f}"'
    if r:
        a += f' rx="{r:.1f}"'
    a += f' fill="{fill}"'
    if op is not None:
        a += f' fill-opacity="{op}"'
    if stroke:
        a += f' stroke="{stroke}" stroke-width="{sw}"'
    if sop is not None:
        a += f' stroke-opacity="{sop}"'
    if filt:
        a += f' filter="url(#{filt})"'
    if extra:
        a += ' ' + extra
    return a + '/>'


def circ(cx, cy, r, fill='none', stroke=None, sw=1, op=None, filt=None):
    a = f'<circle cx="{cx:.1f}" cy="{cy:.1f}" r="{r:.1f}" fill="{fill}"'
    if op is not None:
        a += f' fill-opacity="{op}"'
    if stroke:
        a += f' stroke="{stroke}" stroke-width="{sw}"'
    if filt:
        a += f' filter="url(#{filt})"'
    return a + '/>'


def txt(x, y, s, fs=14, weight=400, fill='#111', anchor='start', opacity=None, ls=None, family='text', extra=''):
    ff = FONT_D if family == 'display' else FONT_T
    a = (f'<text x="{x:.1f}" y="{y:.1f}" font-family="{ff}" font-size="{fs}" font-weight="{weight}" '
         f'fill="{fill}"')
    if anchor != 'start':
        a += f' text-anchor="{anchor}"'
    if opacity is not None:
        a += f' opacity="{opacity}"'
    if ls is not None:
        a += f' letter-spacing="{ls}"'
    if extra:
        a += ' ' + extra
    return a + f'>{esc(s)}</text>'


def vtxt(x, cy, s, fs=14, weight=400, fill='#111', anchor='start', **kw):
    """Text vertically centred on cy."""
    return txt(x, cy + fs * 0.355, s, fs, weight, fill, anchor, **kw)


def tw(s, fs=14, weight=400):
    w = 0.0
    for ch in s:
        if ch == ' ':
            w += 0.30
        elif ch in '.,:;!|\'`':
            w += 0.28
        elif ch in '·—–-/+()':
            w += 0.40
        elif ch.isdigit():
            w += 0.565
        elif ch.isupper():
            w += 0.68
        elif ch.isalpha():
            w += 0.565
        elif ch == '%':
            w += 0.74
        else:
            w += 0.55
    mult = {400: 1.0, 500: 1.02, 600: 1.05, 650: 1.06, 700: 1.08}.get(weight, 1.0)
    return w * fs * mult


def wrap(s, max_w, fs=14, weight=400):
    words = s.split(' ')
    lines, cur = [], ''
    for wd in words:
        cand = (cur + ' ' + wd).strip()
        if tw(cand, fs, weight) <= max_w or not cur:
            cur = cand
        else:
            lines.append(cur)
            cur = wd
    if cur:
        lines.append(cur)
    return lines


def shadow_defs(T):
    c = T['shadowRGB']
    return (
        f'<filter id="sh-sm" x="-30%" y="-30%" width="160%" height="180%"><feDropShadow dx="0" dy="1.5" stdDeviation="1.4" flood-color="rgb({c})" flood-opacity="{T["shSm"]}"/></filter>'
        f'<filter id="sh-md" x="-40%" y="-40%" width="180%" height="200%"><feDropShadow dx="0" dy="8" stdDeviation="12" flood-color="rgb({c})" flood-opacity="{T["shMd"]}"/></filter>'
        f'<filter id="sh-lg" x="-50%" y="-50%" width="200%" height="220%"><feDropShadow dx="0" dy="24" stdDeviation="26" flood-color="rgb({c})" flood-opacity="{T["shLg"]}"/></filter>'
        f'<filter id="sh-pop" x="-50%" y="-50%" width="200%" height="230%"><feDropShadow dx="0" dy="14" stdDeviation="18" flood-color="rgb({c})" flood-opacity="{T["shMd"]}"/></filter>'
    )


def frame(T, body, w=W, h=H, bg=None):
    bgc = bg or T['window']
    return (
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">'
        f'<defs>{shadow_defs(T)}</defs>'
        f'<rect x="0" y="0" width="{w}" height="{h}" fill="{bgc}"/>'
        f'{body}</svg>'
    )


# --------------------------------------------------------------------------- components

def btn(T, x, y, w, h, label, kind='primary', icon_name=None, state='default', fs=None, r=None, sw=None):
    fs = fs or (13 if h <= 34 else 14)
    r = r or (9 if h <= 34 else 10)
    weight = 500 if kind in ('ghost', 'dim') else 600
    ic = None
    ic_s = 14 if h <= 34 else 16
    if kind == 'primary':
        fill = {'default': T['accent'], 'hover': T['accentHover'], 'pressed': T['accentPressed'],
                'focus': T['accent'], 'disabled': mix(T['accent'], T['surface'], 0.42),
                'loading': T['accent']}[state]
        col = T['accentInk'] if state != 'disabled' else mix(T['accentInk'], T['surface'], 0.42)
        stroke = None
        ic = col
    elif kind == 'secondary':
        fill = {'default': T['surface'], 'hover': T['surface2'], 'pressed': T['surface3'],
                'focus': T['surface'], 'disabled': T['surface'], 'loading': T['surface']}[state]
        stroke = {'default': T['border2'], 'hover': T['border3'], 'pressed': T['border3'],
                  'focus': T['accent'], 'disabled': T['border'], 'loading': T['border2']}[state]
        col = T['text'] if state != 'disabled' else T['text4']
        ic = col
    elif kind == 'ghost':
        fill = {'default': 'none', 'hover': T['surface2'], 'pressed': T['surface3'],
                'focus': 'none', 'disabled': 'none', 'loading': 'none'}[state]
        stroke = None
        col = {'default': T['text2'], 'hover': T['text'], 'pressed': T['text'],
               'focus': T['text2'], 'disabled': T['text4'], 'loading': T['text3']}[state]
        ic = col
    elif kind == 'dim':
        fill = {'default': 'none', 'hover': T['surface2'], 'pressed': T['surface3'],
                'focus': 'none', 'disabled': 'none', 'loading': 'none'}[state]
        stroke = None
        col = {'default': T['text3'], 'hover': T['text2'], 'pressed': T['text2'],
               'focus': T['text3'], 'disabled': T['text4'], 'loading': T['text3']}[state]
        ic = col
    elif kind == 'danger':
        fill = {'default': T['danger'], 'hover': T['dangerHover'], 'pressed': T['dangerPressed'],
                'focus': T['danger'], 'disabled': mix(T['danger'], T['surface'], 0.42),
                'loading': T['danger']}[state]
        stroke = None
        col = T['dangerInk'] if state != 'disabled' else mix(T['dangerInk'], T['surface'], 0.42)
        ic = col
    elif kind == 'ok':
        fill = {'default': T['greenSoft'], 'hover': mix(T['green'], T['surface'], 0.20), 'pressed': mix(T['green'], T['surface'], 0.26),
                'focus': T['greenSoft'], 'disabled': T['surface2'], 'loading': T['greenSoft']}[state]
        stroke = T['greenBorder'] if state != 'disabled' else T['border']
        col = T['greenText'] if state != 'disabled' else T['text4']
        ic = col
    elif kind == 'danger-soft':
        fill = {'default': 'none', 'hover': T['redSoft'], 'pressed': T['redSoft'],
                'focus': 'none', 'disabled': 'none', 'loading': 'none'}[state]
        stroke = None
        col = {'default': T['text3'], 'hover': T['redText'], 'pressed': T['redText'],
               'focus': T['text3'], 'disabled': T['text4'], 'loading': T['text3']}[state]
        ic = col
    else:
        raise ValueError(kind)

    if kind == 'danger-soft':
        weight = 500

    o = []
    if state == 'focus':
        ringc = T['accent'] if kind not in ('danger',) else T['red']
        o.append(rrect(x - 3, y - 3, w + 6, h + 6, r + 3, 'none', stroke=ringc, sw=2.5, sop=0.35))
    o.append(rrect(x, y, w, h, r, fill, stroke=stroke, sw=1))
    if state == 'default' and kind in ('secondary', 'ghost'):
        pass
    cy = y + h / 2
    lw = tw(label, fs, weight) if label else 0
    gap = 7 if icon_name else 0
    iw = ic_s if icon_name else 0
    gx = x + (w - (iw + gap + lw)) / 2
    if icon_name:
        o.append(icon(icon_name, gx, cy - ic_s / 2, ic_s, ic, sw=sw or (2.3 if kind == 'primary' else 2)))
        gx += iw + gap
    if label:
        o.append(vtxt(gx, cy, label, fs, weight, col))
    if state == 'loading':
        # tiny spinner ring at right side of label
        cx = x + w - 16
        o.append(f'<circle cx="{cx:.1f}" cy="{cy:.1f}" r="5" fill="none" stroke="{col}" stroke-opacity="0.25" stroke-width="2"/>')
        o.append(f'<path d="M{cx:.1f} {cy-5:.1f}a5 5 0 0 1 5 5" fill="none" stroke="{col}" stroke-width="2" stroke-linecap="round"/>')
    return '\n'.join(o)


def label_row(T, x, y, s, fs=12.5, color=None, weight=600):
    return txt(x, y + fs * 0.9, s, fs, weight, color or T['text2'])


def _field_box(T, x, y, w, h, state, r=10):
    o = []
    if state == 'focus':
        o.append(rrect(x - 3, y - 3, w + 6, h + 6, r + 3, 'none', stroke=T['accent'], sw=2.5, sop=0.30))
        o.append(rrect(x, y, w, h, r, T['field'], stroke=T['accent'], sw=1.5))
    elif state == 'error':
        o.append(rrect(x - 3, y - 3, w + 6, h + 6, r + 3, 'none', stroke=T['red'], sw=2.5, sop=0.20))
        o.append(rrect(x, y, w, h, r, T['field'], stroke=T['red'], sw=1.5))
    elif state in ('disabled', 'readonly'):
        o.append(rrect(x, y, w, h, r, T['surface2'], stroke=T['border'], sw=1))
    else:
        o.append(rrect(x, y, w, h, r, T['field'], stroke=T['fieldBorder'], sw=1))
    return '\n'.join(o)


def field(T, x, y, w, label, value='', placeholder=None, state='default', hint=None, error=None,
          icon_name=None, trailing=None, h=40, dot=None, mono_value=False, fs_val=14, r=10):
    o = []
    if label:
        o.append(label_row(T, x, y, label))
    by = y + (18 if label else 0)
    o.append(_field_box(T, x, by, w, h, state, r))
    cy = by + h / 2
    tx = x + 14
    if dot:
        o.append(circ(tx + 4, cy, 4, dot))
        tx += 16
    if icon_name:
        icol = T['accent'] if state == 'focus' else T['text3']
        o.append(icon(icon_name, tx, cy - 8, 16, icol))
        tx += 23
    if value:
        col = T['text4'] if state == 'disabled' else (T['text3'] if state == 'readonly' else T['text'])
        if placeholder:
            col = T['text4']
        o.append(vtxt(tx, cy, value, fs_val, 400, col))
    elif placeholder:
        o.append(vtxt(tx, cy, placeholder, fs_val, 400, T['text4']))
    if trailing:
        icol = T['accent'] if state == 'focus' else T['text3']
        o.append(icon(trailing, x + w - 30, cy - 8, 16, icol, sw=1.9))
    bottom = by + h
    if error:
        o.append(icon('alert-circle', x, bottom + 6, 14, T['redText'], sw=2.1))
        o.append(txt(x + 19, bottom + 17, error, 12.5, 500, T['redText']))
        bottom += 22
    elif hint:
        o.append(txt(x, bottom + 17, hint, 12, 400, T['text3']))
        bottom += 20
    return '\n'.join(o)


def textarea(T, x, y, w, label, lines, placeholder=None, state='default', error=None, h=108, show_resize=True):
    o = []
    if label:
        o.append(label_row(T, x, y, label))
    by = y + 18
    o.append(_field_box(T, x, by, w, h, state, 10))
    ty = by + 14
    if lines:
        for i, ln in enumerate(lines):
            o.append(txt(x + 14, ty + 14 + i * 21, ln, 14, 400, T['text']))
    else:
        o.append(txt(x + 14, ty + 14, placeholder or '', 14, 400, T['text4']))
    if show_resize:
        gx, gy = x + w - 15, by + h - 15
        o.append(f'<path d="M{gx} {gy+7}l7-7M{gx+4} {gy+7}l3-3" stroke="{T["text4"]}" stroke-width="1.4" stroke-linecap="round" fill="none"/>')
    bottom = by + h
    if error:
        o.append(icon('alert-circle', x, bottom + 6, 14, T['redText'], sw=2.1))
        o.append(txt(x + 19, bottom + 17, error, 12.5, 500, T['redText']))
        bottom += 22
    return '\n'.join(o)


def switch(T, x, y, on, disabled=False):
    w, h = 38, 22
    bg = T['accent'] if on else T['switchOff']
    if disabled:
        bg = mix(bg, T['surface'], 0.45)
    o = [rrect(x, y, w, h, 11, bg)]
    kx = x + (w - 11) if on else x + 11
    o.append(circ(kx, y + 11, 8, T['knob'], filt='sh-sm'))
    return '\n'.join(o)


def switch_row(T, x, y, on, label, disabled=False, h=44):
    """Switch + label; returns (markup, width). Switch top aligns to row centre."""
    cy = y + h / 2
    o = [switch(T, x, cy - 11, on, disabled)]
    col = T['text4'] if disabled else T['text']
    o.append(vtxt(x + 38 + 12, cy, label, 14, 500, col))
    return '\n'.join(o), 38 + 12 + tw(label, 14, 500)


def slider(T, x, y, w, value, disabled=False, focused=False):
    cy = y + 10
    o = []
    if focused:
        o.append(rrect(x - 3, cy - 3, w + 6, 6, 3, 'none', stroke=T['accent'], sw=2, sop=0.28))
    o.append(rrect(x, cy - 2.5, w, 5, 2.5, T['surface3']))
    fillw = max(5, w * value / 100.0)
    o.append(rrect(x, cy - 2.5, fillw, 5, 2.5, T['accent'] if not disabled else T['text4']))
    kx = x + w * value / 100.0
    if focused:
        o.append(circ(kx, cy, 13, T['accent'], op=0.18))
    o.append(circ(kx, cy, 9, T['surface'], stroke=T['accent'], sw=4, filt='sh-sm'))
    return '\n'.join(o)


def segmented(T, x, y, w, options, active_idx, h=40, disabled=False):
    o = [rrect(x, y, w, h, 12, T['surface2'], stroke=T['border'], sw=1)]
    n = len(options)
    tw_ = (w - 8) / n
    for i, op in enumerate(options):
        sx = x + 4 + i * tw_
        if i == active_idx:
            o.append(rrect(sx, y + 4, tw_, h - 8, 9, T['surface'], stroke=T['border'], sw=1, filt='sh-sm'))
        col = T['accentText'] if i == active_idx else T['text3']
        o.append(vtxt(sx + tw_ / 2, y + h / 2, op, 14, 600 if i == active_idx else 500, col, anchor='middle'))
    return '\n'.join(o)


PILL = {
    'open': ('amberSoft', 'amberBorder', 'amberText', 'amber'),
    'done': ('greenSoft', 'greenBorder', 'greenText', 'green'),
    'danger': ('redSoft', 'redBorder', 'redText', 'red'),
    'neutral': ('surface2', 'border', 'text3', None),
    'accent': ('accentSoft', 'accentBorder', 'accentText', None),
    'blue': ('blueSoft', 'blueBorder', 'blueText', 'blue'),
}


def pill(T, x, y, label, tone='neutral', icon_name=None, dot=None, h=24, active=False):
    bgs, brd, txs, dt = PILL[tone]
    bg = T[bgs] if not active else mix(T[dt or T['accent']], T['surface'], 0.18)
    border = T[brd]
    tcol = T[txs]
    fs = 12 if h <= 24 else 12.5
    ix = 10
    extra = 0
    if dot:
        extra = 6 + 6
    if icon_name:
        extra = 6 + 13
    w = ix + extra + tw(label, fs, 600) + ix
    o = [rrect(x, y, w, h, h / 2, bg, stroke=border, sw=1)]
    cx = x + ix
    if dot:
        o.append(circ(cx + 3, y + h / 2, 3.2, dot))
        cx += 10
    if icon_name:
        o.append(icon(icon_name, cx - 1, y + h / 2 - 6.5, 13, tcol, sw=2.2))
        cx += 17
    o.append(vtxt(cx, y + h / 2, label, fs, 600, tcol))
    return '\n'.join(o), w


def tag_chip(T, x, y, label, color=None, active=False, h=26):
    color = color or tag_color(T, label)
    fs = 12.5
    w = 11 + 8 + 6 + tw(label, fs, 600) + 12
    base = T['surface'] if not active else mix(color, T['surface'], 0.16)
    bg = mix(color, base, 0.30 if active else 0.11)
    border = mix(color, base, 0.55 if active else 0.30)
    o = [rrect(x, y, w, h, h / 2, bg, stroke=border, sw=1)]
    o.append(circ(x + 15, y + h / 2, 3.6, color))
    o.append(vtxt(x + 25, y + h / 2, label, fs, 600, T['text2']))
    return '\n'.join(o), w


def countdown(T, xr, y, text, kind='normal', h=26):
    fs = 12.5
    w = 11 + 14 + 6 + tw(text, fs, 600) + 12
    x = xr - w
    if kind == 'late':
        bg, border, col = T['redSoft'], T['redBorder'], T['redText']
        ic = 'alert-circle'
    elif kind == 'done':
        bg, border, col = 'none', None, T['text4']
        ic = 'check-circle'
    else:
        bg, border, col = T['surface2'], T['border'], T['text2']
        ic = 'clock'
    o = []
    if bg != 'none':
        o.append(rrect(x, y, w, h, h / 2, bg, stroke=border, sw=1))
    o.append(icon(ic, x + 11, y + h / 2 - 7, 14, col, sw=2.1))
    o.append(vtxt(x + 29, y + h / 2, text, fs, 600, col))
    return '\n'.join(o), w


def alert(T, x, y, w, kind, text, action=None, close=False, icon_name=None, fs=13.5):
    K = {
        'error': ('redSoft', 'redBorder', 'redText', 'alert-circle'),
        'success': ('greenSoft', 'greenBorder', 'greenText', 'check-circle'),
        'warn': ('amberSoft', 'amberBorder', 'amberText', 'alert-circle'),
        'info': ('blueSoft', 'blueBorder', 'blueText', 'info'),
    }
    bgs, brd, txs, dic = K[kind]
    ic = icon_name or dic
    col = T[txs]
    # reserve right side for action
    act_w = 0
    if action:
        act_w = tw(action, 13, 600) + 28 + 8
    maxw = w - 14 - 20 - 8 - act_w - 14
    lines = wrap(text, maxw, fs, 500)
    lh = fs * 1.38
    h = max(44, len(lines) * lh + 20)
    o = [rrect(x, y, w, h, 12, T[bgs], stroke=T[brd], sw=1)]
    o.append(icon(ic, x + 14, y + 14 if len(lines) > 1 else y + h / 2 - 8, 16, col, sw=2.1))
    ty = y + h / 2 - (len(lines) - 1) * lh / 2
    for i, ln in enumerate(lines):
        o.append(vtxt(x + 38, ty + i * lh, ln, fs, 500, col))
    if action:
        bw = tw(action, 13, 600) + 28
        bx = x + w - bw - 10
        by = y + h / 2 - 15
        o.append(rrect(bx, by, bw, 30, 8, T['surface'], stroke=T[brd], sw=1))
        o.append(vtxt(bx + bw / 2, by + 15, action, 13, 600, col, anchor='middle'))
    if close:
        o.append(icon('x', x + w - 28, y + h / 2 - 7, 14, col, sw=2))
    return '\n'.join(o), h


def icon_btn(T, x, y, icon_name, size=32, color=None, bg=None, hover=False, border=None):
    col = color or T['text3']
    if hover:
        bg = bg or T['surface2']
        col = T['text']
    o = []
    if bg:
        o.append(rrect(x, y, size, size, 9, bg, stroke=border))
    o.append(icon(icon_name, x + (size - 16) / 2, y + (size - 16) / 2, 16, col, sw=2))
    return '\n'.join(o)


def lunch_chip(T, x, y, text, state='soon'):
    h = 32
    fs = 12.5
    w = 12 + 15 + 6 + tw(text, fs, 600) + 13
    if state == 'now':
        bg, border, col = T['amberSoft'], T['amberBorder'], T['amberText']
        ic = 'lunch'
    elif state == 'past':
        bg, border, col = T['surface2'], T['border'], T['text3']
        ic = 'lunch'
    else:
        bg, border, col = T['surface2'], T['border'], T['text2']
        ic = 'lunch'
    o = [rrect(x, y, w, h, 16, bg, stroke=border, sw=1)]
    o.append(icon(ic, x + 12, y + 8, 16, col, sw=1.9))
    o.append(vtxt(x + 33, y + h / 2, text, fs, 600, col))
    return '\n'.join(o), w


def sidebar(T, x, y, h, view='all', tag=None, search='', search_focus=False, sort='new', sort_open=False,
            counts=(5, 4, 1, 2, 0), tag_counts=None, reset_filters=False, dim=False):
    w = 296
    tag_counts = tag_counts if tag_counts is not None else {'Авария': 1, 'Оплата': 1, 'Настройка': 1, 'Жалоба': 1, 'Другое': 1}
    o = [rrect(x, y, w, h, 0, T['sidebar'])]
    # right hairline
    o.append(rrect(x + w - 1, y, 1, h, 0, T['border']))
    px = x + 16
    pw = w - 32
    cy = y + 16
    # search box
    sb_state = 'focus' if search_focus else 'default'
    o.append(_field_box(T, px, cy, pw, 38, sb_state))
    o.append(icon('search', px + 12, cy + 11, 15, T['accent'] if search_focus else T['text3'], sw=2))
    if search:
        o.append(vtxt(px + 35, cy + 19, search, 13.5, 400, T['text']))
        o.append(icon('x', px + pw - 26, cy + 12, 14, T['text3'], sw=2))
    else:
        o.append(vtxt(px + 35, cy + 19, 'Поиск по номеру заявки или тексту…', 12.5, 400, T['text4']))
    cy += 38 + 18
    # status section
    o.append(txt(px + 4, cy + 9, 'СТАТУС', 10.5, 650, T['text4'], ls=1.1))
    cy += 20
    rows = [('all', 'Все', 'list', counts[0], T['accent'] if False else T['text2']),
            ('open', 'Открытые', 'circle', counts[1], T['text3']),
            ('done', 'Решённые', 'check-circle', counts[2], T['green']),
            ('callbacks', 'Перезвоны', 'phone', counts[3], T['text3']),
            ('overdue', 'Просрочено', 'alert-circle', counts[4], T['red'])]
    for key, lab, ic, cnt, icol in rows:
        active = (view == key)
        rh = 36
        if active:
            o.append(rrect(px, cy, pw, rh, 9, T['surface'], stroke=T['border'], sw=1, filt='sh-sm'))
            o.append(rrect(px, cy + 9, 3, rh - 18, 1.5, T['accent']))
        elif key == 'overdue' and cnt > 0:
            pass
        o.append(icon(ic, px + 12, cy + 10, 16, icol if not active else (T['red'] if key == 'overdue' else T['accent'] if key == 'all' else icol), sw=2))
        o.append(vtxt(px + 38, cy + rh / 2, lab, 13.5, 600 if active else 500, T['text'] if active else T['text2']))
        ccol = T['accentText'] if active else (T['redText'] if key == 'overdue' and cnt > 0 else T['text3'])
        if active:
            o.append(rrect(px + pw - 32, cy + 8, 24, 20, 6, T['accentSoft']))
            o.append(vtxt(px + pw - 20, cy + rh / 2, str(cnt), 11.5, 700, T['accentText'], anchor='middle'))
        else:
            o.append(vtxt(px + pw - 8, cy + rh / 2, str(cnt), 12, 600, ccol, anchor='end'))
        cy += rh + 2
    cy += 10
    o.append(rrect(px, cy, pw, 1, 0, T['border']))
    cy += 14
    o.append(txt(px + 4, cy + 9, 'ТЕГИ', 10.5, 650, T['text4'], ls=1.1))
    cy += 20
    for name in ['Авария', 'Оплата', 'Настройка', 'Жалоба', 'Другое']:
        active = (tag == name)
        col = tag_color(T, name)
        rh = 32
        if active:
            o.append(rrect(px, cy, pw, rh, 9, mix(col, T['surface'], 0.16), stroke=mix(col, T['surface'], 0.5), sw=1))
        o.append(circ(px + 15, cy + rh / 2, 3.8, col))
        o.append(vtxt(px + 30, cy + rh / 2, name, 13.5, 600 if active else 500, T['text'] if active else T['text2']))
        o.append(vtxt(px + pw - 8, cy + rh / 2, str(tag_counts.get(name, 0)), 12, 600, T['text3'], anchor='end'))
        cy += rh + 1
    cy += 10
    o.append(rrect(px, cy, pw, 1, 0, T['border']))
    cy += 14
    # sort
    o.append(label_row(T, px + 2, cy, 'Сортировка', 12, T['text3'], 500))
    cy += 18
    sort_labels = {'new': 'Сначала новые', 'old': 'Сначала старые', 'remind': 'По времени перезвона'}
    o.append(rrect(px, cy, pw, 36, 9, T['surface'], stroke=T['border'] if not sort_open else T['accent'], sw=1))
    o.append(vtxt(px + 12, cy + 18, sort_labels[sort], 13, 500, T['text']))
    o.append(icon('chevron-down', px + pw - 26, cy + 11, 14, T['text3'], sw=2))
    sort_y = cy
    cy += 36 + 10
    if reset_filters:
        bw = tw('Сбросить фильтры', 13, 600) + 28
        o.append(btn(T, px, cy, pw, 34, 'Сбросить фильтры', kind='secondary'))
        cy += 34 + 10
    if sort_open:
        items = ['Сначала новые', 'Сначала старые', 'По времени перезвона']
        oy = sort_y + 40
        oh = len(items) * 34 + 8
        o.append(rrect(px, oy, pw, oh, 12, T['surface'], stroke=T['border2'], sw=1, filt='sh-md'))
        for i, it in enumerate(items):
            iy = oy + 4 + i * 34
            if i == list(sort_labels.keys()).index(sort):
                o.append(rrect(px + 4, iy, pw - 8, 34, 8, T['surface2']))
                o.append(vtxt(px + 14, iy + 17, it, 13, 600, T['text']))
                o.append(icon('check', px + pw - 28, iy + 9, 15, T['accent'], sw=2.4))
            else:
                o.append(vtxt(px + 14, iy + 17, it, 13, 500, T['text2']))
    return '\n'.join(o)


def topbar(T, lunch_text='Обед через 0:50', lunch_state='soon', operator='Тестовый Оператор', y=TB, dim=False):
    h = 72
    o = [rrect(0, y, W, h, 0, T['topbar']), rrect(0, y + h - 1, W, 1, 0, T['border'])]
    cy = y + h / 2
    o.append(logo(24, cy - 20, 40, T, radius=12))
    o.append(txt(76, cy - 3, 'ShiftNote', 19.5, 700, T['text'], family='display'))
    o.append(txt(76, cy + 14, 'Журнал оператора · Уфанет', 12.5, 400, T['text3']))
    lx = 76 + 202
    if lunch_text:
        lm, lw = lunch_chip(T, lx, cy - 16, lunch_text, lunch_state)
        o.append(lm)
    # right side
    rx = W - 24
    w_new, w_out, w_set = 128, 104, 130
    x_new = rx - w_new
    o.append(btn(T, x_new, cy - 20, w_new, 40, 'Заметка', kind='primary', icon_name='plus'))
    x_out = x_new - 8 - w_out
    o.append(btn(T, x_out, cy - 20, w_out, 40, 'Выйти', kind='ghost', icon_name='logout'))
    x_set = x_out - 4 - w_set
    o.append(btn(T, x_set, cy - 20, w_set, 40, 'Настройки', kind='ghost', icon_name='gear'))
    # operator
    opw = 32 + 10 + tw(operator, 13.5, 600)
    ox = x_set - 20 - opw
    o.append(rrect(ox - 22, cy - 16, 1, 32, 0, T['border']))
    o.append(circ(ox + 16, cy, 16, T['accentSoft'], stroke=T['accentBorder'], sw=1))
    o.append(vtxt(ox + 16, cy, operator[:1], 13.5, 700, T['accentText'], anchor='middle'))
    o.append(circ(ox + 27, cy + 10.5, 5.2, T['topbar']))
    o.append(circ(ox + 27, cy + 10.5, 3.8, T['green']))
    o.append(vtxt(ox + 42, cy, operator, 13.5, 600, T['text']))
    return '\n'.join(o)


def titlebar(T, w=W, title='ShiftNote — Уфанет', active=True, close_hover=False):
    o = [rrect(0, 0, w, TB, 0, T['titlebar']), rrect(0, TB - 1, w, 1, 0, T['border'])]
    o.append(logo(14, 10, 20, T, radius=6))
    o.append(vtxt(42, TB / 2, 'ShiftNote', 12, 600, T['text2']))
    o.append(vtxt(42 + tw('ShiftNote', 12, 600) + 9, TB / 2, '— Уфанет', 12, 400, T['text4']))
    bx = w - 3 * 46
    o.append(icon('minimize', bx + 15, TB / 2 - 8, 16, T['text3'] if active else T['text4'], sw=1.7))
    o.append(icon('maximize', bx + 46 + 15, TB / 2 - 8, 16, T['text3'] if active else T['text4'], sw=1.7))
    ccol = '#FFFFFF' if close_hover else (T['text2'] if active else T['text4'])
    if close_hover:
        o.append(rrect(bx + 92, 0, 46, TB, 0, '#E5484D'))
    o.append(icon('x', bx + 92 + 15, TB / 2 - 8, 16, ccol, sw=1.8))
    return '\n'.join(o)


def backdrop(T, y0=TB, h=None, w=W):
    h = H - y0 if h is None else h
    return rrect(0, y0, w, h, 0, T['backdropHex'], op=T['backdropOp'])


def modal(T, x, y, w, h, r=20):
    return (rrect(x, y, w, h, r, T['surface'], filt='sh-lg') +
            rrect(x + 0.5, y + 0.5, w - 1, h - 1, r - 0.5, 'none', stroke=T['border2'], sw=1))


def modal_head(T, x, y, w, title, close_hover=False):
    o = [txt(x + 24, y + 38, title, 18, 700, T['text'], family='display')]
    o.append(icon_btn(T, x + w - 52, y + 16, 'x', 32, hover=close_hover))
    return '\n'.join(o)
