# -*- coding: utf-8 -*-
"""Prepare derived screenshot assets for the ShiftNote v0.3 protocol and guide.

Sources are ONLY own real ShiftNote screenshots taken from the live app:
  D:\\ShiftNote\\docs\\screenshots\\v03\\       (live v0.3 capture, new redesign UI)

No mocks, no drawings.

Output: %TEMP%\\bwork\\shots_doc\\full\\<name>.png    1280x800 RGB, pixel-exact app content area
        %TEMP%\\bwork\\shots_doc\\native\\<name>.png  native-pixel dialog / fragment shots (RGB)
        %TEMP%\\bwork\\shots_doc\\crop\\<name>.png    detail crops of full-window shots

Full-window sources are 1298x847 PNG of the ShiftNote window: window border at
x=8 / x=1289, title bar rows 0..37, bottom border at y=838.  The application
content area below the OS title bar is exactly x 9..1289, y 38..838 = 1280x800,
so the crop is pixel-exact (no resampling).
"""
import os
import shutil
from PIL import Image

V03 = r"D:\ShiftNote\docs\screenshots\v03"
TMP = os.environ.get("TEMP", r"C:\Users\13121\AppData\Local\Temp")
OUT = os.path.join(TMP, "bwork", "shots_doc")
FULL = os.path.join(OUT, "full")
NATIVE = os.path.join(OUT, "native")
CROP = os.path.join(OUT, "crop")

WIN = (9, 38, 1289, 838)          # 1280x800 app content area of a 1298x847 window shot
WINDOW = (1298, 847)
TARGET = (1280, 800)

# v0.3 files that are NOT used in documents:
#   34-tag-custom-saved.png - extra maximized-window shot of the list after the custom tag
#   _tmp-* - intermediate crops made by the capture operator
EXCLUDE = {"34-tag-custom-saved.png"}

# non-window v03 files (dialog fragments, crops) are auto-classified as "native":
# any numbered PNG that is neither a 1298x847 window shot nor excluded

# detail crops: (out_name, source file in v03, box in source pixels)
# sidebar of the new main screen: search, statuses with counters, tags, sort select
CROP_SRC = [
    ("sidebar-filters", os.path.join(V03, "08-main-list.png"), (17, 205, 353, 838)),
]


def to_rgb_png(im, out_path):
    if im.mode in ("RGBA", "LA", "P"):
        im = im.convert("RGBA")
        bg = Image.new("RGB", im.size, (0, 0, 0))
        bg.paste(im, mask=im.split()[3])
        im = bg
    else:
        im = im.convert("RGB")
    im.save(out_path, "PNG", optimize=True)
    return im


def main():
    for d in (FULL, NATIVE, CROP):
        if os.path.isdir(d):
            shutil.rmtree(d)
        os.makedirs(d)
    report = []

    # 1. full-window 1298x847 shots -> crop WIN -> 1280x800
    names = sorted(f for f in os.listdir(V03) if f.lower().endswith(".png") and not f.startswith("_tmp")
                   and f not in EXCLUDE)
    native_names = []
    for f in names:
        src = os.path.join(V03, f)
        im = Image.open(src)
        if im.size != WINDOW:
            native_names.append(f)
            continue
        c = im.crop(WIN)
        assert c.size == TARGET, c.size
        out = os.path.join(FULL, f[:-4] + ".png")
        to_rgb_png(c, out)
        report.append("FULL   %-28s %s -> crop %s -> %s" % (f[:-4], im.size, WIN, os.path.getsize(out)))
    for f in ("20-note-reminder-datetime.png",):
        if f not in native_names and os.path.exists(os.path.join(V03, f)):
            native_names.append(f)

    # 2. native-pixel dialog shots (no window frame; saved as is)
    for f in sorted(native_names):
        src = os.path.join(V03, f)
        im = Image.open(src)
        out = os.path.join(NATIVE, f[:-4] + ".png")
        to_rgb_png(im, out)
        report.append("NATIVE %-28s %s -> %s" % (f[:-4], im.size, os.path.getsize(out)))

    # 3. detail crops
    for name, src, box in CROP_SRC:
        im = Image.open(src)
        c = im.crop(box)
        out = os.path.join(CROP, name + ".png")
        to_rgb_png(c, out)
        report.append("CROP   %-28s %s -> crop %s -> %s" % (name, im.size, box, c.size))

    txt = "\n".join(report)
    with open(os.path.join(OUT, "prep_report.txt"), "w", encoding="utf-8") as fh:
        fh.write(txt + "\n")
    print("prepared %d files" % len(report))
    print(txt.encode("ascii", "replace").decode("ascii"))


if __name__ == "__main__":
    main()
