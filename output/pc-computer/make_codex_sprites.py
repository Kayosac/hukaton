"""Pixel sprites for the PC's «Справочник», drawn 1:1 in the style of make_storage_sprites.py.
Run: python3 make_codex_sprites.py <out dir>   (out dir: hukaton/Assets/Computer/Art/Ui)
- xp_icon_codex.png 32x32: a thick brown field guide with a gold corner and a magnifying glass over it.
- xp_codex_unknown.png 32x32: a not-yet-found item: a grey stone tablet with a question mark."""
import sys
from PIL import Image, ImageDraw

OUT = sys.argv[1]
def hx(c, a=255):
    c = c.lstrip('#'); return (int(c[0:2], 16), int(c[2:4], 16), int(c[4:6], 16), a)
OUTLINE = hx('#3A2618')

def icon_codex():
    img = Image.new('RGBA', (32, 32), (0, 0, 0, 0)); dr = ImageDraw.Draw(img)
    dr.rectangle([4, 29, 27, 30], fill=hx('#000000', 70))                    # floor shadow
    # pages block (seen from the side, bottom and right)
    dr.rectangle([6, 5, 26, 28], fill=hx('#F3E7C9'), outline=OUTLINE)
    for y in (24, 26): dr.line([(8, y), (25, y)], fill=hx('#CDBE98'))
    # the cover, a little up and left of the pages
    dr.rectangle([3, 3, 23, 26], fill=hx('#8A4A22'), outline=OUTLINE)
    dr.line([(4, 4), (22, 4)], fill=hx('#B06A36'))                           # lit top edge
    dr.line([(4, 25), (22, 25)], fill=hx('#5E2E14'))                         # shaded bottom
    dr.rectangle([4, 4, 6, 25], fill=hx('#6C3618'))                          # spine band
    dr.line([(7, 4), (7, 25)], fill=hx('#4A230F'))
    # gold corners and a label plate
    for (x, y) in ((20, 4), (21, 4), (22, 4), (22, 5), (22, 6)): dr.point((x, y), fill=hx('#E8C35A'))
    for (x, y) in ((20, 25), (21, 25), (22, 25), (22, 24), (22, 23)): dr.point((x, y), fill=hx('#C99A35'))
    dr.rectangle([10, 8, 19, 12], fill=hx('#E8C35A'), outline=hx('#7A5A18'))
    dr.line([(12, 10), (17, 10)], fill=hx('#7A5A18'))
    # a creature's paw print on the cover: the book is about who drops what
    for (x, y) in ((12, 16), (14, 15), (16, 15), (18, 16)): dr.point((x, y), fill=hx('#D9A55C'))
    dr.rectangle([13, 17, 17, 19], fill=hx('#D9A55C'))
    # the magnifying glass over the lower right corner
    dr.ellipse([16, 15, 27, 26], fill=hx('#BFE3F5', 220), outline=hx('#2A2A2A'))
    dr.ellipse([17, 16, 26, 25], outline=hx('#9AA6B0'))
    dr.point((19, 18), fill=hx('#FFFFFF')); dr.point((20, 18), fill=hx('#FFFFFF')); dr.point((19, 19), fill=hx('#FFFFFF'))
    dr.line([(26, 25), (30, 29)], fill=hx('#2A2A2A'), width=3)
    dr.line([(26, 25), (29, 28)], fill=hx('#7A4A22'))
    return img

def unknown():
    img = Image.new('RGBA', (32, 32), (0, 0, 0, 0)); dr = ImageDraw.Draw(img)
    dr.rounded_rectangle([3, 3, 28, 28], radius=4, fill=hx('#B8BCC4'), outline=hx('#4A4E56'))
    dr.line([(5, 4), (26, 4)], fill=hx('#D8DCE2'))
    dr.line([(5, 27), (26, 27)], fill=hx('#8A8E96'))
    q = ["..XXXXX..", ".XXXXXXX.", "XXX...XXX", "......XXX", ".....XXX.", "....XXX..", "....XX...", "....XX...", ".........", "....XX...", "....XX..."]
    ox, oy = 11, 9
    for y, r in enumerate(q):
        for x, ch in enumerate(r):
            if ch == 'X':
                dr.point((ox + x, oy + y), fill=hx('#5A5E66'))
                dr.point((ox + x + 1, oy + y + 1), fill=hx('#E6E9EE')) if (ox + x + 1, oy + y + 1) and False else None
    return img

icon_codex().save(f"{OUT}/xp_icon_codex.png")
unknown().save(f"{OUT}/xp_codex_unknown.png")
