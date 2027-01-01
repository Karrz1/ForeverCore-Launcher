#!/usr/bin/env python3
# Draws the launcher's artwork (window background, logo, buttons, tabs, icons, check boxes) as SVG and renders it to PNG
# with headless Chromium (playwright, shot.js). Everything here is our own drawing: no game or Battle.net files are used.
# The look follows the game's own interface: dark stone, gold-trimmed frames with corner studs, red panel buttons with a
# gold rim, gold Friz-like lettering. Fonts are SIL Open Font License (fonts/OFL-*.txt).
#   python3 gen_art.py            -> writes the PNGs into src/WowForeverLauncher.App/Assets/Art (they are built into the launcher)
import os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.path.join(HERE, '_work')
ART = os.path.normpath(os.path.join(HERE, '..', '..', 'src', 'WowForeverLauncher.App', 'Assets', 'Art'))
os.makedirs(WORK, exist_ok=True)

FONTS = '''<style>
@font-face{font-family:CD;src:url(../fonts/CinzelDecorative-Black.ttf)}
@font-face{font-family:CB;src:url(../fonts/Cinzel-Bold.ttf)}
@font-face{font-family:MA;src:url(../fonts/Marcellus-Regular.ttf)}
html,body{margin:0;background:transparent;overflow:hidden}
</style>'''

# window layout (must match WoWForeverLauncher.cs)
W, H = 840, 652
CONTENT = (180, 160, 438, 398)
STATUS = (632, 160, 194, 122)
SERVER = (632, 292, 194, 78)
DISCORD = (632, 380, 194, 98)
AIBOX = (632, 488, 194, 70)   # AI bots on/off, seen from every tab
BOTTOM = (6, 568, 828, 78)
PANEL_INK = '#0e0a08'   # flat inside of the content panel; the text boxes use the same colour

DEFS = '''
<linearGradient id="gold" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#fff3c4"/><stop offset=".35" stop-color="#f1c65a"/><stop offset=".55" stop-color="#9c6a1c"/>
  <stop offset=".78" stop-color="#e2b04c"/><stop offset="1" stop-color="#7a4c12"/></linearGradient>
<linearGradient id="goldH" x1="0" y1="0" x2="1" y2="0">
  <stop offset="0" stop-color="#7a4c12"/><stop offset=".25" stop-color="#e9bd57"/><stop offset=".5" stop-color="#fff0b8"/>
  <stop offset=".75" stop-color="#c8923a"/><stop offset="1" stop-color="#6a400e"/></linearGradient>
<linearGradient id="goldD" x1="0" y1="0" x2="1" y2="1">
  <stop offset="0" stop-color="#fbe7a6"/><stop offset=".3" stop-color="#c99536"/><stop offset=".5" stop-color="#f3d27a"/>
  <stop offset=".72" stop-color="#7d5216"/><stop offset="1" stop-color="#d8a648"/></linearGradient>
<linearGradient id="iron" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#5d5852"/><stop offset=".5" stop-color="#2e2a27"/><stop offset="1" stop-color="#141210"/></linearGradient>
<radialGradient id="disc" cx=".5" cy=".38" r=".7">
  <stop offset="0" stop-color="#3a2a22"/><stop offset=".7" stop-color="#150d0a"/><stop offset="1" stop-color="#070403"/></radialGradient>
<linearGradient id="ribbon" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#c3281c"/><stop offset=".45" stop-color="#8e140c"/><stop offset="1" stop-color="#4a0805"/></linearGradient>
<filter id="bev" x="-10%" y="-30%" width="120%" height="160%">
  <feGaussianBlur in="SourceAlpha" stdDeviation="1.4" result="b"/>
  <feSpecularLighting in="b" surfaceScale="4" specularConstant="1.1" specularExponent="20" lighting-color="#fff4cc" result="s">
    <fePointLight x="-80" y="-120" z="160"/></feSpecularLighting>
  <feComposite in="s" in2="SourceAlpha" operator="in" result="s2"/>
  <feComposite in="SourceGraphic" in2="s2" operator="arithmetic" k1="0" k2="1" k3="1" k4="0"/></filter>
<filter id="soft" x="-20%" y="-40%" width="140%" height="180%"><feGaussianBlur stdDeviation="2"/></filter>
<filter id="glow" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="6"/></filter>
<filter id="stone" x="0" y="0" width="100%" height="100%">
  <feTurbulence type="fractalNoise" baseFrequency="0.018 0.03" numOctaves="5" seed="11" result="n"/>
  <feColorMatrix in="n" type="matrix" values="0 0 0 0 0.10  0 0 0 0 0.085  0 0 0 0 0.075  0 0 0 -1.1 1.15" result="tint"/>
  <feDiffuseLighting in="n" surfaceScale="2.2" lighting-color="#d8c8b4" result="lit"><feDistantLight azimuth="235" elevation="55"/></feDiffuseLighting>
  <feComposite in="lit" in2="tint" operator="arithmetic" k1="0.32" k2="0.05" k3="0.75" k4="-0.04"/></filter>
<filter id="grain" x="0" y="0" width="100%" height="100%">
  <feTurbulence type="fractalNoise" baseFrequency="0.9" numOctaves="2" seed="3"/>
  <feColorMatrix type="matrix" values="0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  0 0 0 0.10 0"/></filter>
'''

def svg(w, h, body):
    return f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}"><defs>{DEFS}</defs>{body}</svg>'

def render(name, w, h, body, transparent=True):
    page = os.path.join(WORK, name + '.html')
    with open(page, 'w', encoding='utf-8') as f:
        f.write('<!doctype html><meta charset="utf-8">' + FONTS + svg(w, h, body))
    out = os.path.join(ART, name + '.png')
    subprocess.run(['node', os.path.join(HERE, 'shot.js'), page, out, str(w), str(h), '1' if transparent else '0'], check=True)
    print('wrote', name, w, h)

# ------------------------------------------------------------------------------------------------ pieces
def lettering(txt, x, y, size, font='CD', anchor='middle', ls=0, ow=6, fill='url(#gold)', extra=''):
    a = f'font-family="{font}" font-size="{size}" x="{x}" y="{y}" text-anchor="{anchor}" letter-spacing="{ls}" {extra}'
    return (f'<text {a} fill="#000" opacity=".75" transform="translate(1 3)" filter="url(#soft)">{txt}</text>'
            f'<text {a} fill="none" stroke="#060302" stroke-width="{ow}" stroke-linejoin="round">{txt}</text>'
            f'<text {a} fill="none" stroke="#5a3a10" stroke-width="{ow * 0.45}" stroke-linejoin="round">{txt}</text>'
            f'<text {a} fill="{fill}" filter="url(#bev)">{txt}</text>')

def stud(cx, cy, r=4.5):
    return (f'<circle cx="{cx}" cy="{cy}" r="{r + 1.2}" fill="#000"/>'
            f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="url(#goldD)"/>'
            f'<circle cx="{cx - r * .3}" cy="{cy - r * .35}" r="{r * .35}" fill="#fff8dc" opacity=".8"/>')

def corner(x, y, sx, sy, s=1.0):
    # a gold corner piece: an L of metal with a curl and a stud, like the corner knots on the game's dialog frames
    def P(px, py): return f'{x + sx * px * s:.1f},{y + sy * py * s:.1f}'
    path = f'M{P(0,0)} L{P(30,0)} Q{P(34,0)} {P(34,4)} L{P(34,7)} L{P(12,7)} Q{P(7,7)} {P(7,12)} L{P(7,34)} L{P(4,34)} Q{P(0,34)} {P(0,30)} Z'
    curl = f'M{P(12,12)} Q{P(20,8)} {P(24,14)} Q{P(26,20)} {P(19,21)}'
    return (f'<path d="{path}" fill="url(#goldD)" stroke="#000" stroke-width="1.4"/>'
            f'<path d="{curl}" fill="none" stroke="#000" stroke-width="3.4" stroke-linecap="round"/>'
            f'<path d="{curl}" fill="none" stroke="#e8bd5a" stroke-width="1.8" stroke-linecap="round"/>'
            + stud(x + sx * 9 * s, y + sy * 9 * s, 4.2 * s))

def frame(x, y, w, h, inner='#120d0a', border=6, studs=True, header=None, cs=1.0):
    # dark panel with a stone-grey outer edge and a gold inner rim, gold corner pieces
    b = border
    s = (f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="5" fill="#000" opacity=".55" transform="translate(2 3)" filter="url(#soft)"/>'
         f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="5" fill="url(#iron)" stroke="#000" stroke-width="1.5"/>'
         f'<rect x="{x + 2}" y="{y + 2}" width="{w - 4}" height="{h - 4}" rx="4" fill="none" stroke="#8a8378" stroke-opacity=".55" stroke-width="1"/>'
         f'<rect x="{x + b - 2}" y="{y + b - 2}" width="{w - 2 * b + 4}" height="{h - 2 * b + 4}" rx="3" fill="url(#gold)" stroke="#000" stroke-width="1"/>'
         f'<rect x="{x + b}" y="{y + b}" width="{w - 2 * b}" height="{h - 2 * b}" rx="2" fill="{inner}" stroke="#000" stroke-width="1.2"/>')
    if header:
        hx, hw = x + b, w - 2 * b
        s += (f'<rect x="{hx}" y="{y + b}" width="{hw}" height="{header}" fill="url(#hdr)"/>'
              f'<rect x="{hx}" y="{y + b + header - 2}" width="{hw}" height="2" fill="url(#goldH)"/>'
              f'<rect x="{hx}" y="{y + b + header}" width="{hw}" height="1" fill="#000"/>')
    if studs:
        s += corner(x - 3, y - 3, 1, 1, cs) + corner(x + w + 3, y - 3, -1, 1, cs) + corner(x - 3, y + h + 3, 1, -1, cs) + corner(x + w + 3, y + h + 3, -1, -1, cs)
    return s

HDR = '''<linearGradient id="hdr" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#3b1410"/><stop offset=".55" stop-color="#22100c"/><stop offset="1" stop-color="#140a08"/></linearGradient>'''
DEFS += HDR

# ------------------------------------------------------------------------------------------------ logo
def logo():
    import math
    w, h = 460, 136
    cx, my = w / 2, 44
    body = f'<ellipse cx="{cx}" cy="84" rx="190" ry="40" fill="#ff8a30" opacity=".14" filter="url(#glow)"/>'
    # medallion: iron disc with a gold rim and spikes, "WoW" on it
    for i in range(16):
        a = math.pi * 2 * i / 16 - math.pi / 2
        r1, r2 = 36, (44 if i % 2 == 0 else 40.5)
        da = math.pi / 20
        pts = [(cx + r1 * math.cos(a - da), my + r1 * math.sin(a - da)), (cx + r2 * math.cos(a), my + r2 * math.sin(a)),
               (cx + r1 * math.cos(a + da), my + r1 * math.sin(a + da))]
        body += '<polygon points="' + ' '.join(f'{px:.1f},{py:.1f}' for px, py in pts) + '" fill="url(#goldD)" stroke="#000" stroke-width="1.1"/>'
    body += f'<circle cx="{cx}" cy="{my}" r="38" fill="url(#gold)" stroke="#000" stroke-width="2"/>'
    body += f'<circle cx="{cx}" cy="{my}" r="32" fill="url(#disc)" stroke="#000" stroke-width="1.5"/>'
    body += f'<circle cx="{cx}" cy="{my}" r="28.5" fill="none" stroke="#c8963c" stroke-width="1" stroke-dasharray="2 3" opacity=".75"/>'
    body += lettering('WoW', cx, my + 10, 27, ow=4)
    # the big word, with the larger first and last letters of the game's own logo
    body += lettering('<tspan font-size="66">F</tspan>OREVE<tspan font-size="66">R</tspan>', cx, 106, 50, ls=2, ow=7)
    # ribbon with BOTS
    rw, ry, rh = 132, 108, 21
    rl, rr = cx - rw / 2, cx + rw / 2
    ribbon = (f'M{rl - 20},{ry + 4} L{rl + 4},{ry + 4} L{rl + 4},{ry + rh + 3} L{rl - 20},{ry + rh + 3} L{rl - 11},{ry + 13} Z '
              f'M{rr + 20},{ry + 4} L{rr - 4},{ry + 4} L{rr - 4},{ry + rh + 3} L{rr + 20},{ry + rh + 3} L{rr + 11},{ry + 13} Z')
    body += f'<path d="{ribbon}" fill="#5a0a06" stroke="#000" stroke-width="1.4"/>'
    body += f'<rect x="{rl}" y="{ry}" width="{rw}" height="{rh}" rx="2" fill="url(#ribbon)" stroke="#000" stroke-width="1.4"/>'
    body += f'<rect x="{rl + 2}" y="{ry + 2}" width="{rw - 4}" height="1.5" fill="url(#goldH)"/>'
    body += f'<rect x="{rl + 2}" y="{ry + rh - 3.5}" width="{rw - 4}" height="1.5" fill="url(#goldH)"/>'
    body += lettering('BOTS', cx, ry + 16.5, 15, font='CB', ls=7, ow=3)
    render('logo', w, h, body)

# ------------------------------------------------------------------------------------------------ window background
def background(name, W, H, rails, bottom, panels):
    body = f'<rect width="{W}" height="{H}" fill="#191310"/>'
    body += f'<rect width="{W}" height="{H}" filter="url(#stone)"/>'
    # vignette
    body += f'''<radialGradient id="vig" cx=".5" cy=".45" r=".75"><stop offset=".55" stop-color="#000" stop-opacity="0"/>
      <stop offset="1" stop-color="#000" stop-opacity=".65"/></radialGradient><rect width="{W}" height="{H}" fill="url(#vig)"/>'''
    # banner: darker, with a warm glow where the logo sits
    body += f'''<linearGradient id="ban" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#000" stop-opacity=".55"/>
      <stop offset="1" stop-color="#000" stop-opacity=".2"/></linearGradient><rect x="6" y="6" width="{W - 12}" height="140" fill="url(#ban)"/>'''
    body += f'<ellipse cx="{W / 2}" cy="84" rx="210" ry="46" fill="#b0501c" opacity=".2" filter="url(#glow)"/>'
    # gold flourishes on both sides of the logo
    for sx in (1, -1):
        def X(v): return W / 2 + sx * v
        d = (f'M{X(175)},86 C{X(225)},86 {X(255)},76 {X(295)},76 L{X(317)},76 '
             f'M{X(175)},92 C{X(235)},92 {X(265)},102 {X(313)},102 '
             f'M{X(317)},76 C{X(327)},76 {X(331)},86 {X(323)},90 C{X(317)},93 {X(311)},88 {X(315)},84')
        body += f'<path d="{d}" fill="none" stroke="#000" stroke-width="5" stroke-linecap="round"/>'
        body += f'<path d="{d}" fill="none" stroke="url(#goldH)" stroke-width="2.6" stroke-linecap="round"/>'
        body += stud(X(313), 102, 3.4)
    # gold rails under the banner and above the bottom bar
    for y in rails:
        body += (f'<rect x="6" y="{y}" width="{W - 12}" height="6" fill="url(#gold)" stroke="#000" stroke-width="1"/>'
                 + stud(16, y + 3, 4) + stud(W - 16, y + 3, 4) + stud(W / 2, y + 3, 4.5))
    # bottom bar: dark
    if bottom:
        x, y, w, h = bottom
        body += f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="#000" opacity=".45"/>'
    # outer window border: thick iron edge with a gold rim and big corners
    body += (f'<rect x="1.5" y="1.5" width="{W - 3}" height="{H - 3}" rx="6" fill="none" stroke="url(#iron)" stroke-width="7"/>'
             f'<rect x="0.5" y="0.5" width="{W - 1}" height="{H - 1}" rx="7" fill="none" stroke="#000" stroke-width="1.5"/>'
             f'<rect x="5" y="5" width="{W - 10}" height="{H - 10}" rx="4" fill="none" stroke="url(#gold)" stroke-width="2"/>'
             f'<rect x="6.5" y="6.5" width="{W - 13}" height="{H - 13}" rx="3" fill="none" stroke="#000" stroke-width="1"/>')
    body += corner(2, 2, 1, 1, 1.3) + corner(W - 2, 2, -1, 1, 1.3) + corner(2, H - 2, 1, -1, 1.3) + corner(W - 2, H - 2, -1, -1, 1.3)
    # panels
    for rect, header, inner in panels:
        body += frame(*rect, inner=inner, header=header, cs=1.0 if rect[2] > 300 else 0.68)
    body += f'<rect width="{W}" height="{H}" filter="url(#grain)"/>'
    render(name, W, H, body, transparent=False)

def window():
    background('window', W, H, (144, 562), BOTTOM,
               [(CONTENT, 34, PANEL_INK), (STATUS, 26, '#120d0a'), (SERVER, 26, '#120d0a'), (DISCORD, None, '#120d0a'), (AIBOX, 26, '#120d0a')])

# the first-run setup window (Setup.cs): 680 x 520, one body panel
def setup():
    background('setup', 680, 520, (144,), (6, 452, 668, 62), [((24, 164, 632, 276), 30, PANEL_INK)])

# ------------------------------------------------------------------------------------------------ buttons
# red (Horde) and blue (Alliance) panel buttons; four states stacked: normal, hover, pressed, disabled. 9-slice, caps 8 px.
def buttons():
    bw, bh = 96, 32
    for name, top, mid, bot in (('btn_red', '#d4381f', '#94180c', '#4e0805'), ('btn_blue', '#3a6fd0', '#1c3e8c', '#0a1a46')):
        body = ''
        for i, state in enumerate(('normal', 'hover', 'pressed', 'disabled')):
            y = i * bh
            t, m, b = (top, mid, bot)
            if state == 'disabled': t, m, b = '#4a4642', '#2c2926', '#161412'
            gid = f'{name}{i}'
            body += (f'<linearGradient id="{gid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{t}"/>'
                     f'<stop offset=".5" stop-color="{m}"/><stop offset="1" stop-color="{b}"/></linearGradient>')
            off = 1 if state == 'pressed' else 0
            rim = 'url(#gold)' if state != 'disabled' else '#8a847c'
            body += f'<rect x="0.5" y="{y + 0.5}" width="{bw - 1}" height="{bh - 1}" rx="4" fill="#000"/>'
            body += f'<rect x="1.5" y="{y + 1.5}" width="{bw - 3}" height="{bh - 3}" rx="3.5" fill="{rim}"/>'
            body += f'<rect x="3" y="{y + 3 + off}" width="{bw - 6}" height="{bh - 6 - off}" rx="2.5" fill="url(#{gid})" stroke="#000" stroke-width="1"/>'
            if state != 'pressed':
                body += f'<rect x="4.5" y="{y + 4}" width="{bw - 9}" height="{(bh - 8) / 2}" rx="2" fill="#fff" opacity="{".22" if state == "hover" else ".12"}"/>'
            else:
                body += f'<rect x="3.5" y="{y + 4}" width="{bw - 7}" height="3" fill="#000" opacity=".35"/>'
            if state == 'hover':
                body += f'<rect x="3" y="{y + 3}" width="{bw - 6}" height="{bh - 6}" rx="2.5" fill="none" stroke="#ffe680" stroke-width="1.6" opacity=".9"/>'
        render(name, bw, bh * 4, body)

# the big play button: ornate gold frame, three states + disabled, red and blue
def play():
    pw, ph = 264, 82
    for name, top, mid, bot in (('play_red', '#e0442a', '#9c1a0e', '#4a0704'), ('play_blue', '#4a82e0', '#1f4aa0', '#0a1a4c')):
        body = ''
        for i, state in enumerate(('normal', 'hover', 'pressed', 'disabled')):
            y = i * ph
            t, m, b = (top, mid, bot)
            if state == 'disabled': t, m, b = '#6a6560', '#3e3a36', '#1e1c1a'
            if state == 'hover': t = '#ff6a40' if name == 'play_red' else '#70a4ff'
            gid = f'{name}{i}'
            body += (f'<linearGradient id="{gid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{t}"/>'
                     f'<stop offset=".55" stop-color="{m}"/><stop offset="1" stop-color="{b}"/></linearGradient>')
            if state == 'hover':
                body += f'<rect x="10" y="{y + 10}" width="{pw - 20}" height="{ph - 20}" rx="12" fill="#ffcf5a" opacity=".55" filter="url(#glow)"/>'
            rim = 'url(#goldD)' if state != 'disabled' else '#7a746c'
            # outer plate with notched ends
            body += f'<rect x="8" y="{y + 9}" width="{pw - 16}" height="{ph - 18}" rx="13" fill="#000"/>'
            body += f'<rect x="9.5" y="{y + 10.5}" width="{pw - 19}" height="{ph - 21}" rx="12" fill="{rim}"/>'
            body += f'<rect x="12" y="{y + 13}" width="{pw - 24}" height="{ph - 26}" rx="10" fill="#000"/>'
            off = 2 if state == 'pressed' else 0
            body += f'<rect x="14.5" y="{y + 15.5 + off}" width="{pw - 29}" height="{ph - 31 - off}" rx="8" fill="url(#{gid})"/>'
            body += f'<rect x="14.5" y="{y + 15.5 + off}" width="{pw - 29}" height="{ph - 31 - off}" rx="8" filter="url(#grain)"/>'
            if state != 'pressed':
                body += f'<rect x="17" y="{y + 17}" width="{pw - 34}" height="{(ph - 34) / 2}" rx="6" fill="#fff" opacity=".18"/>'
            # gold end caps with a gem
            for cx in (12, pw - 12):
                body += f'<circle cx="{cx}" cy="{y + ph / 2}" r="12" fill="#000"/><circle cx="{cx}" cy="{y + ph / 2}" r="10.5" fill="{rim}"/>'
                gem = '#e8321c' if name == 'play_red' else '#2a8cf0'
                if state == 'disabled': gem = '#55504b'
                body += (f'<circle cx="{cx}" cy="{y + ph / 2}" r="6.5" fill="{gem}" stroke="#000" stroke-width="1"/>'
                         f'<circle cx="{cx - 2}" cy="{y + ph / 2 - 2}" r="2.2" fill="#fff" opacity=".8"/>')
            # small top and bottom gold tabs
            for yy in (y + 6, y + ph - 12):
                body += f'<rect x="{pw / 2 - 26}" y="{yy}" width="52" height="6" rx="2" fill="{rim}" stroke="#000" stroke-width="1"/>'
        render(name, pw, ph * 4, body)

# ------------------------------------------------------------------------------------------------ side tabs
def tabs():
    tw, th = 150, 72
    body = ''
    for i, state in enumerate(('normal', 'hover', 'selected')):
        y = i * th
        if state == 'selected':
            body += f'<rect x="4" y="{y + 4}" width="{tw - 8}" height="{th - 8}" rx="6" fill="#ffd34a" opacity=".55" filter="url(#glow)"/>'
        body += f'<rect x="3" y="{y + 3}" width="{tw - 6}" height="{th - 6}" rx="5" fill="url(#iron)" stroke="#000" stroke-width="1.4"/>'
        rim = 'url(#gold)' if state != 'normal' else '#8a6a34'
        body += f'<rect x="7" y="{y + 7}" width="{tw - 14}" height="{th - 14}" rx="3" fill="{rim}" stroke="#000" stroke-width="1"/>'
        fill = {'normal': '#1a120e', 'hover': '#2a1a12', 'selected': '#3c1a10'}[state]
        body += f'<rect x="9" y="{y + 9}" width="{tw - 18}" height="{th - 18}" rx="2" fill="{fill}" stroke="#000" stroke-width="1"/>'
        body += f'<rect x="9" y="{y + 9}" width="{tw - 18}" height="{th - 18}" rx="2" filter="url(#grain)"/>'
        if state == 'selected':
            body += f'<rect x="9" y="{y + 9}" width="{tw - 18}" height="{(th - 18) / 2}" fill="#ffcf6a" opacity=".1"/>'
    render('tabs', tw, th * 3, body)

# square icons in a gold icon border, like the action-bar icons: news (scroll), notes (notice board), server (globe), settings (gear),
# AI bots (two speech bubbles)
def icons():
    s = 40
    body = ''
    def iconframe(x, inner):
        return (f'<rect x="{x + 1}" y="1" width="{s - 2}" height="{s - 2}" rx="3" fill="#000"/>'
                f'<rect x="{x + 2}" y="2" width="{s - 4}" height="{s - 4}" rx="2" fill="url(#gold)"/>'
                f'<rect x="{x + 4.5}" y="4.5" width="{s - 9}" height="{s - 9}" fill="#1a1410" stroke="#000" stroke-width="1"/>'
                f'<g clip-path="url(#ic{x})">{inner}</g>'
                f'<clipPath id="ic{x}"><rect x="{x + 5}" y="5" width="{s - 10}" height="{s - 10}"/></clipPath>'
                f'<rect x="{x + 5}" y="5" width="{s - 10}" height="{(s - 10) / 2}" fill="#fff" opacity=".1"/>')
    def P(x, d): return d.replace('X', str(x))
    # scroll
    x = 0
    sc = (f'<rect x="{x + 5}" y="5" width="30" height="30" fill="#3a2a1a"/>'
          f'<rect x="{x + 11}" y="10" width="18" height="20" fill="#e8d4a0" stroke="#000" stroke-width="1"/>'
          f'<rect x="{x + 8}" y="8" width="24" height="5" rx="2.5" fill="#c8a868" stroke="#000" stroke-width="1"/>'
          f'<rect x="{x + 8}" y="27" width="24" height="5" rx="2.5" fill="#c8a868" stroke="#000" stroke-width="1"/>'
          + ''.join(f'<rect x="{x + 14}" y="{15 + k * 3.5}" width="{12 - (k % 2) * 4}" height="1.4" fill="#6a4a20"/>' for k in range(3))
          + f'<circle cx="{x + 26}" cy="24" r="3" fill="#b0201a" stroke="#000" stroke-width=".8"/>')
    body += iconframe(x, sc)
    # notice board
    x = 40
    nb = (f'<rect x="{x + 5}" y="5" width="30" height="30" fill="#2a3a22"/>'
          f'<rect x="{x + 8}" y="9" width="24" height="20" fill="#6b4524" stroke="#000" stroke-width="1"/>'
          f'<rect x="{x + 18}" y="29" width="4" height="7" fill="#4a2e14"/>'
          f'<rect x="{x + 10}" y="11" width="9" height="8" fill="#ead6a2"/><rect x="{x + 21}" y="12" width="9" height="7" fill="#ead6a2"/>'
          f'<rect x="{x + 12}" y="21" width="15" height="6" fill="#ead6a2"/>'
          f'<circle cx="{x + 14.5}" cy="12" r="1.3" fill="#c02a1a"/><circle cx="{x + 25.5}" cy="13" r="1.3" fill="#c02a1a"/>'
          f'<path d="M{x + 18},6 L{x + 20},2 L{x + 22},6 Z" fill="#ffd100"/>')
    body += iconframe(x, nb)
    # globe
    x = 80
    gl = (f'<rect x="{x + 5}" y="5" width="30" height="30" fill="#0e1a24"/>'
          f'<circle cx="{x + 20}" cy="20" r="12" fill="#1c4a6a" stroke="#000" stroke-width="1"/>'
          f'<path d="M{x + 12},15 q4,-4 8,-1 q2,4 -3,6 q-4,1 -5,-5 Z M{x + 21},21 q5,-2 8,2 q-1,5 -5,5 q-3,-2 -3,-7 Z" fill="#4a8a4a"/>'
          f'<ellipse cx="{x + 20}" cy="20" rx="5" ry="12" fill="none" stroke="#a8d0e8" stroke-opacity=".45" stroke-width=".8"/>'
          f'<circle cx="{x + 20}" cy="20" r="12" fill="none" stroke="url(#goldD)" stroke-width="2.2"/>'
          f'<circle cx="{x + 16}" cy="15" r="4" fill="#fff" opacity=".18"/>')
    body += iconframe(x, gl)
    # gear
    x = 120
    import math
    pts = []
    for i in range(24):
        r = 12.5 if i % 3 != 2 else 9
        a = math.pi * 2 * i / 24
        pts.append(f'{x + 20 + r * math.cos(a):.1f},{20 + r * math.sin(a):.1f}')
    ge = (f'<rect x="{x + 5}" y="5" width="30" height="30" fill="#24180e"/>'
          f'<polygon points="{" ".join(pts)}" fill="url(#goldD)" stroke="#000" stroke-width="1"/>'
          f'<circle cx="{x + 20}" cy="20" r="4.5" fill="#1a0e08" stroke="#000"/>'
          f'<circle cx="{x + 20}" cy="20" r="2.6" fill="#d8321c"/>')
    body += iconframe(x, ge)
    # two speech bubbles: bots that talk back
    x = 160
    sb = (f'<rect x="{x + 5}" y="5" width="30" height="30" fill="#1a1a2a"/>'
          f'<path d="M{x + 8},9 h16 a3,3 0 0 1 3,3 v8 a3,3 0 0 1 -3,3 h-9 l-5,5 v-5 h-2 a3,3 0 0 1 -3,-3 v-8 a3,3 0 0 1 3,-3 Z" '
          f'fill="#ead6a2" stroke="#000" stroke-width="1"/>'
          + ''.join(f'<circle cx="{x + 11 + k * 5}" cy="16" r="1.6" fill="#6a4a20"/>' for k in range(3))
          + f'<path d="M{x + 22},20 h8 a3,3 0 0 1 3,3 v5 a3,3 0 0 1 -3,3 h-1 v4 l-4,-4 h-3 a3,3 0 0 1 -3,-3 v-5 a3,3 0 0 1 3,-3 Z" '
          f'fill="url(#goldD)" stroke="#000" stroke-width="1"/>'
          f'<circle cx="{x + 26}" cy="25.5" r="1.3" fill="#d8321c"/>')
    body += iconframe(x, sb)
    render('icons', 200, 40, body)

# check box: off, on, hover (the game's square gold-rimmed box with a yellow tick)
def checks():
    s = 24
    body = ''
    for i, state in enumerate(('off', 'on', 'hover')):
        x = i * s
        body += f'<rect x="{x + 2}" y="2" width="{s - 4}" height="{s - 4}" rx="3" fill="#000"/>'
        body += f'<rect x="{x + 3}" y="3" width="{s - 6}" height="{s - 6}" rx="2.5" fill="url(#gold)"/>'
        body += f'<rect x="{x + 5}" y="5" width="{s - 10}" height="{s - 10}" rx="1.5" fill="#120c08" stroke="#000"/>'
        if state == 'hover':
            body += f'<rect x="{x + 5}" y="5" width="{s - 10}" height="{s - 10}" rx="1.5" fill="none" stroke="#ffe680" stroke-width="1.5"/>'
        if state == 'on':
            tick = f'M{x + 6},12 L{x + 10},17 L{x + 20},4'
            body += (f'<path d="{tick}" fill="none" stroke="#000" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/>'
                     f'<path d="{tick}" fill="none" stroke="#ffd100" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>')
    render('checks', s * 3, s, body)

# close and minimise: small red square buttons with a gold rim; normal, hover, pressed
def winbtns():
    s = 26
    body = ''
    for row, glyph in enumerate(('x', '_')):
        for i, state in enumerate(('normal', 'hover', 'pressed')):
            x, y = i * s, row * s
            top = {'normal': '#b8281a', 'hover': '#e8402a', 'pressed': '#6a0c06'}[state]
            gid = f'w{row}{i}'
            body += (f'<linearGradient id="{gid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{top}"/>'
                     f'<stop offset="1" stop-color="#3a0604"/></linearGradient>')
            body += f'<rect x="{x + 1}" y="{y + 1}" width="{s - 2}" height="{s - 2}" rx="5" fill="#000"/>'
            body += f'<rect x="{x + 2}" y="{y + 2}" width="{s - 4}" height="{s - 4}" rx="4" fill="url(#gold)"/>'
            body += f'<rect x="{x + 4}" y="{y + 4}" width="{s - 8}" height="{s - 8}" rx="3" fill="url(#{gid})" stroke="#000"/>'
            c = s / 2
            if glyph == 'x':
                d = f'M{x + c - 4.5},{y + c - 4.5} L{x + c + 4.5},{y + c + 4.5} M{x + c + 4.5},{y + c - 4.5} L{x + c - 4.5},{y + c + 4.5}'
            else:
                d = f'M{x + c - 5},{y + c + 4} L{x + c + 5},{y + c + 4}'
            body += (f'<path d="{d}" stroke="#000" stroke-width="4.4" stroke-linecap="round"/>'
                     f'<path d="{d}" stroke="#ffd100" stroke-width="2.4" stroke-linecap="round"/>')
    render('winbtns', s * 3, s * 2, body)

if __name__ == '__main__':
    only = sys.argv[1:]
    for f in (logo, window, setup, buttons, play, tabs, icons, checks, winbtns):
        if not only or f.__name__ in only: f()
