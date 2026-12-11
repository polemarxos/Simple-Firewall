# Draws the Simple Firewall icon (design A: shield with bricks) in all sizes, plus tray "off" and "alert" variants.
import sys, cairocffi as cairo
from PIL import Image

def shield(c):
    c.move_to(32, 3); c.line_to(57, 11); c.line_to(57, 29)
    c.curve_to(57, 45, 46, 55, 32, 61); c.curve_to(18, 55, 7, 45, 7, 29); c.line_to(7, 11); c.close_path()

def rgb(h): return tuple(int(h[i:i+2], 16) / 255 for i in (1, 3, 5))

def draw(size, variant):
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
    c = cairo.Context(surf)
    c.scale(size / 64, size / 64)
    off = variant == "off"
    body, brick, edge = ("#5b6068", "#8d939b", "#c9ced4") if off else ("#1f4e8c", "#f06a2a", "#e8f1fb")
    # small sizes: thicker outline so it survives scaling
    lw = 5 if size <= 20 else (4.5 if size <= 32 else 4)
    shield(c); c.set_source_rgb(*rgb(body)); c.fill()
    c.save(); shield(c); c.clip()
    c.set_source_rgb(*rgb(brick))
    if size >= 24:
        rows = [(33, [(5, 24), (31, 28)]), (43, [(5, 12), (19, 25), (46, 13)]), (53, [(5, 24), (31, 28)])]
        for y, bricks in rows:
            for x, w in bricks:
                c.rectangle(x, y, w, 8 if y < 53 else 9)
        c.fill()
    else:   # 16/20 px: two rows only, wider mortar, otherwise it turns to mush
        for x, w in [(5, 23), (31, 28)]:
            c.rectangle(x, 32, w, 11)
        for x, w in [(5, 12), (20, 24), (47, 12)]:
            c.rectangle(x, 46, w, 16)
        c.fill()
    c.restore()
    shield(c); c.set_line_width(lw); c.set_line_join(cairo.LINE_JOIN_ROUND); c.set_source_rgb(*rgb(edge)); c.stroke()
    if off:
        c.move_to(10, 56); c.line_to(54, 8); c.set_line_cap(cairo.LINE_CAP_ROUND)
        c.set_line_width(9 if size <= 20 else 7); c.set_source_rgb(*rgb("#ff3b30")); c.stroke()
    if variant == "alert":
        r = 14 if size <= 20 else 12
        c.arc(64 - r - 1, r + 1, r + 2.5, 0, 6.2832); c.set_source_rgb(0.12, 0.12, 0.12); c.fill()
        c.arc(64 - r - 1, r + 1, r, 0, 6.2832); c.set_source_rgb(*rgb("#ffb020")); c.fill()
    surf.flush()
    img = Image.frombuffer("RGBA", (size, size), bytes(surf.get_data()), "raw", "BGRA", 0, 1)
    # cairo gives premultiplied alpha: undo it
    px = img.load()
    for y in range(size):
        for x in range(size):
            r, g, b, a = px[x, y]
            if 0 < a < 255:
                px[x, y] = (min(255, r * 255 // a), min(255, g * 255 // a), min(255, b * 255 // a), a)
    return img

def save_ico(path, variant, sizes):
    imgs = [draw(s, variant) for s in sizes]
    big = max(imgs, key=lambda i: i.size[0])
    big.save(path, format="ICO", sizes=[i.size for i in imgs], append_images=[i for i in imgs if i is not big])

out = sys.argv[1]
save_ico(f"{out}/app.ico", "on", [16, 20, 24, 32, 40, 48, 64, 128, 256])
save_ico(f"{out}/tray-off.ico", "off", [16, 20, 24, 32, 40, 48])
save_ico(f"{out}/tray-alert.ico", "alert", [16, 20, 24, 32, 40, 48])
draw(256, "on").resize((160, 160), Image.LANCZOS).save(f"{out}/icon-preview.png")
prev = Image.new("RGBA", (640, 80), (32, 32, 32, 255)); x = 8
for v in ("on", "off", "alert"):
    for s in (16, 20, 24, 32):
        im = draw(s, v).resize((s * 2, s * 2), Image.NEAREST); prev.paste(im, (x, 40 - s), im); x += s * 2 + 6
    x += 10
prev.save(f"{out}/tray-preview.png")
