# Draws the Simple Firewall icon: a navy shield with a brick wall and a flame inside, plus the tray variants
# for "firewall off" (grey, red line), "a popup is waiting" (amber dot), "update available" (green up arrow) and "all internet blocked" (red).
#   python tools/make_icons.py SimpleFirewall        (needs: pip install cairocffi pillow)
# Sizes up to 24 px use a simpler drawing (two rows of bricks, thicker rim) so they stay sharp in the tray.
import sys
import cairocffi as cairo, math
from PIL import Image

def rgb(h): return tuple(int(h[i:i+2],16)/255 for i in (1,3,5))

def shield(c):
    c.move_to(32,3); c.line_to(57,11); c.line_to(57,29)
    c.curve_to(57,45,46,55,32,61); c.curve_to(18,55,7,45,7,29); c.line_to(7,11); c.close_path()

def flame_outer(c, small):
    if small:
        c.move_to(31,8); c.curve_to(36,15,40,19,41,23); c.curve_to(42,20,43,18,44,16)
        c.curve_to(48,22,49,28,47,34); c.line_to(17,34); c.curve_to(16,28,19,23,23,18)
        c.curve_to(23,22,25,24,27,25); c.curve_to(26,18,28,13,31,8); c.close_path()
    else:
        c.move_to(31,8); c.curve_to(35,14,38,18,39,22); c.curve_to(40,19,41,17,42,15)
        c.curve_to(46,21,47,27,46,32); c.curve_to(45,35,44,37,43,39); c.line_to(21,39)
        c.curve_to(19,35,18,32,19,28); c.curve_to(20,24,23,21,25,18); c.curve_to(25,22,26,25,28,26)
        c.curve_to(27,19,28,13,31,8); c.close_path()

def flame_inner(c, small):
    if small:
        c.move_to(32,20); c.curve_to(36,24,39,28,39,34); c.line_to(25,34); c.curve_to(25,28,28,24,32,20); c.close_path()
    else:
        c.move_to(32,21); c.curve_to(35,25,38,28,38,33); c.curve_to(38,35,37,37,36,38); c.line_to(28,38)
        c.curve_to(27,37,26,35,26,33); c.curve_to(26,28,29,25,32,21); c.close_path()

def lin(y0,y1,c0,c1):
    g=cairo.LinearGradient(0,y0,0,y1); g.add_color_stop_rgb(0,*rgb(c0)); g.add_color_stop_rgb(1,*rgb(c1)); return g

V={
 "red":   dict(bg=("#e0353b","#8f1418"), rim="#ffe9e9", edge="#3b0507", brick=("#5a0b0e","#3d0709"), mortar=None, fl=("#ffd6d6","#ffb3b3"), fi=("#ffffff","#ffe4e4")),   # internet blocked (panic)
 "navy":  dict(bg=("#2c64b0","#132f5c"), rim="#e6eff9", edge="#0b1830", brick=("#f2733a","#c9461f"), mortar=None, fl=("#ffc23a","#f2561d"), fi=("#fff1a8","#ffc93a")),
 "night": dict(bg=("#24324a","#0f1724"), rim="#cfd8e3", edge="#05080d", brick=("#e8623a","#b5401f"), mortar=None, fl=("#ffb52e","#ee4a1b"), fi=("#fff0a0","#ffbf33")),
 "steel": dict(bg=("#3d8bd9","#1d5aa8"), rim="#ffffff", edge="#0d2c55", brick=("#f47a3d","#d14e22"), mortar=None, fl=("#ffd04a","#f7631f"), fi=("#fff6c4","#ffd34a")),
}

def draw(size, v, variant="on"):
    s=cairo.ImageSurface(cairo.FORMAT_ARGB32,size,size); c=cairo.Context(s); c.scale(size/64,size/64)
    small = size<=24
    off = variant=="off"
    P=dict(V[v])
    if off:
        P.update(bg=("#6b7280","#4b5260"), rim="#d1d5db", brick=("#a3a8b0","#8a9098"), fl=("#c5c9cf","#9ca1a8"), fi=("#e5e7eb","#c5c9cf"))
    # shield body
    shield(c); c.set_source(lin(3,61,*P["bg"])); c.fill()
    c.save(); shield(c); c.clip()
    # subtle light on the left half (large sizes)
    if not small:
        c.move_to(32,3); c.line_to(7,11); c.line_to(7,29); c.curve_to(7,45,18,55,32,61); c.close_path()
        c.set_source_rgba(1,1,1,0.07); c.fill()
    # flame (behind the wall)
    flame_outer(c,small); c.set_source(lin(9,38,*P["fl"])); c.fill()
    flame_inner(c,small); c.set_source(lin(20,38,*P["fi"])); c.fill()
    # wall
    if small:
        rows=[(33,[(4,26),(32,30)],11),(46,[(4,12),(18,28),(48,14)],18)]
        gap=0
    else:
        a=[(-4,20),(16,20),(36,20),(56,20)]
        b=[(6,20),(26,20),(46,20)]
        b=[(-4,10)]+b+[(66,10)]
        rows=[(37,a,6.5),(45.5,b,6.5),(54,a,8)]
    for y,bricks,h in rows:
        for x,w in bricks:
            c.rectangle(x+0.0,y,w-1.8 if not small else w-3.0,h)
            c.set_source(lin(y,y+h,*P["brick"])); c.fill()
            if not small:      # light top edge on each brick
                c.rectangle(x,y,w-1.8,1.1); c.set_source_rgba(1,1,1,0.22); c.fill()
    c.restore()
    # rim: dark outline then light inner rim
    lw = 5.5 if small else (3.6 if size <= 48 else 2.8)
    shield(c); c.set_line_join(cairo.LINE_JOIN_ROUND)
    c.set_line_width(lw+(2.2 if size <= 48 else 1.6)); c.set_source_rgb(*rgb(P["edge"])); c.stroke_preserve()
    c.set_line_width(lw); c.set_source_rgb(*rgb(P["rim"])); c.stroke()
    if off:
        c.move_to(11,55); c.line_to(53,9); c.set_line_cap(cairo.LINE_CAP_ROUND)
        c.set_line_width(10 if small else 8); c.set_source_rgb(*rgb("#1f1f1f")); c.stroke_preserve()
        c.set_line_width(6.5 if small else 5); c.set_source_rgb(*rgb("#ff3b30")); c.stroke()
    if variant=="update":       # green badge with a white up arrow: a new version is available
        r = 15 if small else 13
        cx, cy = 64-r-1, r+1
        c.arc(cx,cy,r+2.5,0,2*math.pi); c.set_source_rgb(.1,.1,.1); c.fill()
        c.arc(cx,cy,r,0,2*math.pi); c.set_source_rgb(*rgb("#22c55e")); c.fill()
        a = r*0.62
        c.set_source_rgb(1,1,1); c.set_line_width(r*0.36 if small else r*0.3)
        c.set_line_cap(cairo.LINE_CAP_ROUND); c.set_line_join(cairo.LINE_JOIN_ROUND)
        c.move_to(cx,cy+a); c.line_to(cx,cy-a); c.stroke()
        c.move_to(cx-a*0.75,cy-a*0.1); c.line_to(cx,cy-a); c.line_to(cx+a*0.75,cy-a*0.1); c.stroke()
    if variant=="alert":
        r = 14 if small else 12
        c.arc(64-r-1,r+1,r+2.5,0,2*math.pi); c.set_source_rgb(.12,.12,.12); c.fill()
        c.arc(64-r-1,r+1,r,0,2*math.pi); c.set_source_rgb(*rgb("#ffb020")); c.fill()
    s.flush()
    img=Image.frombuffer("RGBA",(size,size),bytes(s.get_data()),"raw","BGRA",0,1)
    px=img.load()
    for y in range(size):
        for x in range(size):
            r,g,b,a=px[x,y]
            if 0<a<255: px[x,y]=(min(255,r*255//a),min(255,g*255//a),min(255,b*255//a),a)
    return img


def save_ico(path, variant, sizes, v="navy"):
    imgs = [draw(s, v, variant) for s in sizes]
    big = max(imgs, key=lambda i: i.size[0])
    big.save(path, format="ICO", sizes=[i.size for i in imgs], append_images=[i for i in imgs if i is not big])

if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else "SimpleFirewall"
    save_ico(f"{out}/app.ico", "on", [16, 20, 24, 32, 40, 48, 64, 128, 256])
    save_ico(f"{out}/tray-off.ico", "off", [16, 20, 24, 32, 40, 48])
    save_ico(f"{out}/tray-alert.ico", "alert", [16, 20, 24, 32, 40, 48])
    save_ico(f"{out}/tray-update.ico", "update", [16, 20, 24, 32, 40, 48])
    save_ico(f"{out}/tray-blocked.ico", "on", [16, 20, 24, 32, 40, 48], v="red")
    draw(160, "navy").save("docs/icon.png")
