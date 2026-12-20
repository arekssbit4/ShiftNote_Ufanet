# -*- coding: utf-8 -*-
"""Renders every ../frames/*.svg to ../previews/*.png at 1x with headless Chrome/Edge."""
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
FRAMES = HERE.parent / 'frames'
PREVIEWS = HERE.parent / 'previews'
PREVIEWS.mkdir(parents=True, exist_ok=True)

CANDIDATES = [
    r'C:\Program Files\Google\Chrome\Application\chrome.exe',
    r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
    r'C:\Program Files\Microsoft\Edge\Application\msedge.exe',
]


def main():
    browser = next((c for c in CANDIDATES if Path(c).exists()), None)
    if not browser:
        print('no Chrome/Edge found')
        sys.exit(1)
    profile = Path(tempfile.mkdtemp(prefix='sn-preview-'))
    only = sys.argv[1:] if len(sys.argv) > 1 else None
    ok = 0
    for svg in sorted(FRAMES.glob('*.svg')):
        if only and not any(o in svg.stem for o in only):
            continue
        head = svg.read_text(encoding='utf-8')[:300]
        m = re.search(r'width="(\d+)" height="(\d+)"', head)
        w, h = (int(m.group(1)), int(m.group(2))) if m else (1280, 800)
        out = PREVIEWS / (svg.stem + '.png')
        if out.exists():
            out.unlink()
        cmd = [browser, '--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run',
               '--disable-extensions', '--force-device-scale-factor=1', f'--window-size={w},{h}',
               f'--user-data-dir={profile}', f'--screenshot={out}', svg.as_uri()]
        r = subprocess.run(cmd, capture_output=True, timeout=90)
        if out.exists() and out.stat().st_size > 5000:
            ok += 1
            print(f'ok  {out.name:44s} {w}x{h} {out.stat().st_size} b')
        else:
            print(f'ERR {svg.name}: rc={r.returncode} {r.stderr.decode("utf-8", "ignore")[-200:]}')
    shutil.rmtree(profile, ignore_errors=True)
    print(f'\nrendered {ok}')


if __name__ == '__main__':
    main()
