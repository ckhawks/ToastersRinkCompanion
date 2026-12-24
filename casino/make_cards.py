"""Toaster's Rink playing cards: one atlas, 13 columns x 5 rows of W x H cards.

Rows 0-3 are clubs, diamonds, hearts, spades; columns are 2..10, J, Q, K, A (rank 2 in column 0).
Row 4 column 0 is the back. Companion (handlers/Props/CasinoCardArt.cs) cuts cards out by that layout.

Faces are the brutalist look the user picked (2026-12-23): concrete white, heavy Bahnschrift indices,
orange for hearts and diamonds, no toasters on the faces. Backs use the user's own logo art
(ModelStyleKit models/hub-hall/assets/branding/toastersrink2-toaster.png and -bg.png) and halftone
dots; BACKS lists the options, and BACK picks the one that goes into the atlas.

Run: python casino/make_cards.py [back]   (writes casino/cards.png and casino/cards_preview.png)
"""

import math
import os
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
BRAND = r"C:\PuckModdingTools\ModelStyleKit\models\hub-hall\assets\branding"
FONTS = r"C:\Windows\Fonts"

# Drawn at twice the size and scaled down, for clean edges and dots.
SS = 2
W, H = 200, 280
R = 14
COLS, ROWS = 13, 5

FACE = (233, 230, 224, 255)
FACE_EDGE = (185, 180, 170, 255)
STRIP = (215, 210, 200, 255)
INK = (29, 29, 29, 255)
ORANGE = (224, 102, 26, 255)
CONCRETE = (143, 140, 134, 255)

SUITS = "cdhs"
GLYPH = {"c": "\u2663", "d": "\u2666", "h": "\u2665", "s": "\u2660"}
RANKS = ["2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K", "A"]

BACK = "europa_dark_deep"


def bahn(size, style="Bold"):
    f = ImageFont.truetype(os.path.join(FONTS, "bahnschrift.ttf"), size * SS)
    f.set_variation_by_name(style)
    return f


def sym(size):
    return ImageFont.truetype(os.path.join(FONTS, "seguisym.ttf"), size * SS)


PIPS = {
    2: [(1, 0), (1, 6)],
    3: [(1, 0), (1, 3), (1, 6)],
    4: [(0, 0), (2, 0), (0, 6), (2, 6)],
    5: [(0, 0), (2, 0), (1, 3), (0, 6), (2, 6)],
    6: [(0, 0), (2, 0), (0, 3), (2, 3), (0, 6), (2, 6)],
    7: [(0, 0), (2, 0), (1, 1.5), (0, 3), (2, 3), (0, 6), (2, 6)],
    8: [(0, 0), (2, 0), (1, 1.5), (0, 3), (2, 3), (1, 4.5), (0, 6), (2, 6)],
    9: [(0, 0), (2, 0), (0, 2), (2, 2), (1, 3), (0, 4), (2, 4), (0, 6), (2, 6)],
    10: [(0, 0), (2, 0), (1, 1), (0, 2), (2, 2), (0, 4), (2, 4), (1, 5), (0, 6), (2, 6)],
}


def S(v):
    return int(round(v * SS))


def canvas(fill=(0, 0, 0, 0)):
    return Image.new("RGBA", (W * SS, H * SS), fill)


def mask():
    m = Image.new("L", (W * SS, H * SS), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, W * SS - 1, H * SS - 1), S(R), fill=255)
    return m


def finish(img):
    img.putalpha(ImageChops.multiply(img.getchannel("A"), mask()))
    return img.resize((W, H), Image.LANCZOS)


def glyph(text, fnt, fill, flip=False):
    box = fnt.getbbox(text)
    tile = Image.new("RGBA", (box[2] - box[0] + 8, box[3] - box[1] + 8), (0, 0, 0, 0))
    ImageDraw.Draw(tile).text((4 - box[0], 4 - box[1]), text, font=fnt, fill=fill)
    return tile.rotate(180) if flip else tile


def paste_center(img, tile, cx, cy):
    img.alpha_composite(tile, (int(cx - tile.width / 2), int(cy - tile.height / 2)))


def halftone(size, density, color, cell, angle=45.0, bg=None):
    """Dots on a grid turned by angle; density(u, v) in 0..1 (u, v in 0..1 across the tile) sets each dot's size."""
    w, h = size
    img = Image.new("RGBA", size, bg or (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    a = math.radians(angle)
    ca, sa = math.cos(a), math.sin(a)
    reach = int(math.hypot(w, h) / cell) + 2
    cx0, cy0 = w / 2, h / 2
    for i in range(-reach, reach + 1):
        for j in range(-reach, reach + 1):
            gx, gy = i * cell, j * cell
            x = cx0 + gx * ca - gy * sa
            y = cy0 + gx * sa + gy * ca
            if x < -cell or y < -cell or x > w + cell or y > h + cell:
                continue
            t = density(min(max(x / w, 0.0), 1.0), min(max(y / h, 0.0), 1.0))
            if t <= 0.02:
                continue
            r = cell * 0.5 * math.sqrt(min(t, 1.0)) * 1.05
            d.ellipse((x - r, y - r, x + r, y + r), fill=color)
    return img


# ---------------------------------------------------------------- faces

def face_base():
    img = canvas(FACE)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((S(0.5), S(0.5), S(W - 0.5), S(H - 0.5)), S(R), outline=FACE_EDGE, width=S(1.5))
    return img


def corners(img, rank, suit, color):
    cw, ch = 46, 88
    corner = Image.new("RGBA", (S(cw), S(ch)), (0, 0, 0, 0))
    d = ImageDraw.Draw(corner)
    f = bahn(40 if rank != "10" else 34, "Bold Condensed" if rank == "10" else "Bold")
    d.text((S(cw / 2), S(22)), rank, font=f, fill=color, anchor="mm")
    d.text((S(cw / 2), S(62)), GLYPH[suit], font=sym(36), fill=color, anchor="mm")
    img.alpha_composite(corner, (S(6), S(6)))
    img.alpha_composite(corner.rotate(180), (S(W - 6 - cw), S(H - 6 - ch)))


def face(rank, suit):
    color = ORANGE if suit in "dh" else INK
    img = face_base()
    corners(img, rank, suit, color)
    d = ImageDraw.Draw(img)
    n = RANKS.index(rank) + 2

    if n <= 10:
        x0, x1 = S(66), S(W - 66)
        y0, y1 = S(50), S(H - 54)
        f = sym(42)
        for gx, gy in PIPS[n]:
            cx = x0 + (x1 - x0) * gx / 2
            cy = y0 + (y1 - y0) * gy / 6
            paste_center(img, glyph(GLYPH[suit], f, color, flip=gy > 3), cx, cy)
        return finish(img)

    # Court cards and aces: a framed panel of halftone in the suit's colour, the letter big over it.
    fx0, fy0, fx1, fy1 = S(54), S(36), S(W - 54), S(H - 40)
    pw, ph = fx1 - fx0, fy1 - fy0
    tint = (color[0], color[1], color[2], 150)
    if rank == "A":
        dots = halftone((pw, ph), lambda u, v: 1.0 - 1.6 * math.hypot(u - 0.5, (v - 0.5) * 0.7), tint, S(9))
    else:
        # Dense at the top-left, thinning toward the bottom-right, and the same turned round.
        dots = halftone((pw, ph), lambda u, v: abs(1.0 - (u * 0.6 + v * 1.2)) * 1.1, tint, S(8))
    img.alpha_composite(dots, (fx0, fy0))
    d.rectangle((fx0, fy0, fx1, fy1), outline=INK, width=S(2.5))

    if rank == "A":
        big = glyph(GLYPH[suit], sym(110), color)
        paste_center(img, big, (fx0 + fx1) / 2, (fy0 + fy1) / 2)
    else:
        # The letter straight on the dots, with a face-coloured outline to lift it off them.
        f = bahn(96, "Bold")
        box = f.getbbox(rank, stroke_width=S(4))
        letter = Image.new("RGBA", (box[2] - box[0] + 8, box[3] - box[1] + 8), (0, 0, 0, 0))
        ImageDraw.Draw(letter).text((4 - box[0], 4 - box[1]), rank, font=f, fill=INK, stroke_width=S(4), stroke_fill=FACE)
        cx, cy = (fx0 + fx1) / 2, (fy0 + fy1) / 2
        paste_center(img, letter, cx, cy - S(2))
        paste_center(img, glyph(GLYPH[suit], sym(28), color), cx, cy - letter.height / 2 - S(16))
        paste_center(img, glyph(GLYPH[suit], sym(28), color, flip=True), cx, cy + letter.height / 2 + S(12))
    return finish(img)


# ---------------------------------------------------------------- backs

def toaster_cutout(width):
    t = Image.open(os.path.join(BRAND, "toastersrink2-toaster.png")).convert("RGBA")
    t = t.crop(t.getbbox())
    h = int(t.height * width / t.width)
    return t.resize((width, h), Image.LANCZOS)


def toaster_solid(width):
    """The toaster without its soft black glow: only the opaque pixels."""
    t = toaster_cutout(width)
    a = t.getchannel("A").point(lambda v: 255 if v > 200 else 0)
    t.putalpha(a)
    return t


def toaster_as_dots(width, color, cell, bg_lum=False):
    """The toaster redrawn as halftone dots: bigger dots where it is brighter."""
    t = toaster_solid(width)
    lum = t.convert("L")
    alpha = t.getchannel("A")
    w, h = t.size

    def dens(u, v):
        x, y = min(int(u * (w - 1)), w - 1), min(int(v * (h - 1)), h - 1)
        if alpha.getpixel((x, y)) == 0:
            return 0.0
        l = lum.getpixel((x, y)) / 255.0
        # Contrast pushed so the dark front panel nearly empties and the steel and toast fill in.
        return 0.04 + 1.1 * l ** 1.6

    return halftone((w, h), dens, color, cell, angle=45)


def back_frame(img, color, inset=8, width=2):
    # Corners concentric with the card's own: the radius shrinks by the inset.
    ImageDraw.Draw(img).rounded_rectangle((S(inset), S(inset), S(W - inset), S(H - inset)), S(max(R - inset, 2)), outline=color, width=S(width))


def edge_glow(img, color, inset, width, blur):
    """A soft glow: a rounded outline (concentric with the card) blurred out both ways."""
    layer = Image.new("L", img.size, 0)
    ImageDraw.Draw(layer).rounded_rectangle((S(inset), S(inset), S(W - inset), S(H - inset)), S(max(R - inset, 2)), outline=255, width=S(width))
    layer = layer.filter(ImageFilter.GaussianBlur(S(blur)))
    g = Image.new("RGBA", img.size, color)
    g.putalpha(layer.point(lambda v: int(v * color[3] / 255)))
    img.alpha_composite(g)


def wordmark(img, text, color, y, flip=False, bg=None):
    f = bahn(15, "Bold SemiCondensed")
    g = glyph(text, f, color, flip=flip)
    if bg:
        d = ImageDraw.Draw(img)
        d.rectangle((S(W / 2) - g.width / 2 - S(6), S(y) - g.height / 2 - S(3), S(W / 2) + g.width / 2 + S(6), S(y) + g.height / 2 + S(3)), fill=bg)
    paste_center(img, g, S(W / 2), S(y))


def back_logo():
    """The logo as it is: the orange halftone background and the toaster with its glow."""
    bg = Image.open(os.path.join(BRAND, "toastersrink2-bg.png")).convert("RGBA")
    side = max(W, H) * SS
    bg = bg.resize((side, side), Image.LANCZOS).crop((int((side - W * SS) / 2), 0, int((side + W * SS) / 2), H * SS))
    img = canvas()
    img.alpha_composite(bg)
    t = toaster_cutout(S(150))
    paste_center(img, t, S(W / 2), S(H / 2))
    back_frame(img, (255, 236, 210, 230), 8, 2)
    wordmark(img, "TOASTER'S RINK", (40, 22, 10, 255), 28)
    wordmark(img, "TOASTER'S RINK", (40, 22, 10, 255), H - 28, flip=True)
    return finish(img)


def back_dots():
    """Black, an orange halftone sweep, and the toaster itself drawn in dots."""
    img = canvas((18, 16, 15, 255))
    sweep = halftone((W * SS, H * SS), lambda u, v: max(0.0, 1.0 - abs((u + v) - 1.0) * 1.6) * 0.55, (224, 102, 26, 120), S(7))
    img.alpha_composite(sweep)
    t = toaster_as_dots(S(156), (240, 150, 60, 255), S(3.4))
    paste_center(img, t, S(W / 2), S(H / 2))
    back_frame(img, ORANGE, 8, 2)
    wordmark(img, "TOASTER'S RINK", ORANGE, 28, bg=(18, 16, 15, 255))
    wordmark(img, "TOASTER'S RINK", ORANGE, H - 28, flip=True, bg=(18, 16, 15, 255))
    return finish(img)


def back_concrete():
    """Concrete grey, a heavy orange band of halftone across it, the toaster on the band."""
    img = canvas(CONCRETE)
    grain = halftone((W * SS, H * SS), lambda u, v: 0.18, (0, 0, 0, 40), S(3.5), angle=20)
    img.alpha_composite(grain)
    band = halftone((W * SS, H * SS), lambda u, v: max(0.0, 1.0 - abs(v - 0.5) * 3.2), (224, 102, 26, 255), S(6))
    img.alpha_composite(band)
    t = toaster_solid(S(124))
    paste_center(img, t, S(W / 2), S(H / 2))
    back_frame(img, INK, 8, 2.5)
    f = bahn(14, "Bold Condensed")
    ImageDraw.Draw(img).text((S(16), S(H - 20)), "TOASTER'S RINK", font=f, fill=INK, anchor="ls")
    return finish(img)


def back_mono():
    """Face-white with the toaster in black dots, and an orange stripe: the faces' own palette."""
    img = canvas(FACE)
    t = toaster_as_dots(S(156), INK, S(3.4))
    paste_center(img, t, S(W / 2), S(H / 2))
    d = ImageDraw.Draw(img)
    d.rectangle((0, S(22), S(W), S(34)), fill=ORANGE)
    d.rectangle((0, S(H - 34), S(W), S(H - 22)), fill=ORANGE)
    back_frame(img, INK, 8, 2)
    wordmark(img, "TOASTER'S RINK", INK, 50)
    wordmark(img, "TOASTER'S RINK", INK, H - 50, flip=True)
    return finish(img)


def logo_bg():
    bg = Image.open(os.path.join(BRAND, "toastersrink2-bg.png")).convert("RGBA")
    side = max(W, H) * SS
    return bg.resize((side, side), Image.LANCZOS).crop((int((side - W * SS) / 2), 0, int((side + W * SS) / 2), H * SS))


def vignette(img, color, strength=0.85, reach=0.55):
    """Darkens toward the edges: an oval falloff in the given colour."""
    w, h = img.size
    m = Image.new("L", (w, h), 0)
    px = m.load()
    for y in range(0, h):
        for x in range(0, w):
            dx = (x / w - 0.5) / 0.5
            dy = (y / h - 0.5) / 0.5
            r = math.sqrt(dx * dx * 0.9 + dy * dy * 0.75)
            t = max(0.0, min(1.0, (r - (1.0 - reach)) / reach))
            px[x, y] = int(255 * strength * t ** 1.6)
    layer = Image.new("RGBA", (w, h), color)
    layer.putalpha(m)
    img.alpha_composite(layer)


def back_logo_vignette():
    """1 with a burnt-orange vignette, so the middle glows and the edges hold the card together."""
    img = canvas()
    img.alpha_composite(logo_bg())
    vignette(img, (70, 28, 6, 255), 0.9, 0.6)
    t = toaster_cutout(S(150))
    paste_center(img, t, S(W / 2), S(H / 2))
    back_frame(img, (255, 214, 160, 220), 8, 2)
    wordmark(img, "TOASTER'S RINK", (255, 226, 190, 255), 28)
    wordmark(img, "TOASTER'S RINK", (255, 226, 190, 255), H - 28, flip=True)
    return finish(img)


def back_logo_dots():
    """1's orange background with the toaster drawn in dark dots on it."""
    img = canvas()
    img.alpha_composite(logo_bg())
    vignette(img, (70, 28, 6, 255), 0.75, 0.55)
    t = toaster_as_dots(S(156), (40, 18, 6, 255), S(3.4))
    paste_center(img, t, S(W / 2), S(H / 2))
    back_frame(img, (40, 18, 6, 230), 8, 2)
    wordmark(img, "TOASTER'S RINK", (40, 18, 6, 255), 28)
    wordmark(img, "TOASTER'S RINK", (40, 18, 6, 255), H - 28, flip=True)
    return finish(img)


def colour_dots(width, cell):
    """The toaster in dots that keep its own colours: steel grey, golden toast."""
    t = toaster_solid(width)
    w, h = t.size
    out = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(out)
    a = math.radians(45)
    ca, sa = math.cos(a), math.sin(a)
    reach = int(math.hypot(w, h) / cell) + 2
    for i in range(-reach, reach + 1):
        for j in range(-reach, reach + 1):
            x = w / 2 + i * cell * ca - j * cell * sa
            y = h / 2 + i * cell * sa + j * cell * ca
            if x < 0 or y < 0 or x >= w or y >= h:
                continue
            p = t.getpixel((int(x), int(y)))
            if p[3] == 0:
                continue
            l = (0.3 * p[0] + 0.59 * p[1] + 0.11 * p[2]) / 255.0
            r = cell * 0.5 * math.sqrt(0.12 + 0.95 * l ** 1.3) * 1.05
            # Lift the colour a little so dark steel still shows on black.
            c = tuple(min(255, int(v * 0.8 + 50)) for v in p[:3]) + (255,)
            d.ellipse((x - r, y - r, x + r, y + r), fill=c)
    return out


def back_dots_colour():
    """2, but the dots keep the toaster's real colours over the orange sweep."""
    img = canvas((18, 16, 15, 255))
    sweep = halftone((W * SS, H * SS), lambda u, v: max(0.0, 1.0 - abs((u + v) - 1.0) * 1.6) * 0.6, (224, 102, 26, 150), S(7))
    img.alpha_composite(sweep)
    paste_center(img, colour_dots(S(156), S(3.4)), S(W / 2), S(H / 2))
    back_frame(img, ORANGE, 8, 2)
    wordmark(img, "TOASTER'S RINK", ORANGE, 28, bg=(18, 16, 15, 255))
    wordmark(img, "TOASTER'S RINK", ORANGE, H - 28, flip=True, bg=(18, 16, 15, 255))
    return finish(img)


def back_dots_glow():
    """2 with 1's warmth: an orange halftone that glows out from behind the dotted toaster."""
    img = canvas((18, 16, 15, 255))
    glow = halftone((W * SS, H * SS), lambda u, v: max(0.0, 1.0 - math.hypot(u - 0.5, (v - 0.5) * 0.75) * 2.1), (232, 120, 30, 255), S(6))
    img.alpha_composite(glow)
    t = toaster_as_dots(S(156), (255, 232, 200, 255), S(3.4))
    shadow = Image.new("RGBA", t.size, (18, 16, 15, 0))
    shadow.putalpha(toaster_solid(S(156)).getchannel("A").filter(ImageFilter.GaussianBlur(S(6))).point(lambda v: int(v * 0.85)))
    paste_center(img, shadow, S(W / 2), S(H / 2))
    paste_center(img, t, S(W / 2), S(H / 2))
    back_frame(img, ORANGE, 8, 2)
    wordmark(img, "TOASTER'S RINK", ORANGE, 28, bg=(18, 16, 15, 255))
    wordmark(img, "TOASTER'S RINK", ORANGE, H - 28, flip=True, bg=(18, 16, 15, 255))
    return finish(img)


def back_split():
    """Half and half: the logo's orange on top, black below, the toaster across the seam."""
    img = canvas((18, 16, 15, 255))
    top = logo_bg().crop((0, 0, W * SS, H * SS // 2))
    img.alpha_composite(top, (0, 0))
    fade = halftone((W * SS, S(60)), lambda u, v: 1.0 - v, (224, 102, 26, 255), S(5))
    img.alpha_composite(fade, (0, H * SS // 2))
    t = toaster_cutout(S(150))
    paste_center(img, t, S(W / 2), S(H / 2))
    back_frame(img, (255, 214, 160, 220), 8, 2)
    wordmark(img, "TOASTER'S RINK", (40, 18, 6, 255), 28)
    wordmark(img, "TOASTER'S RINK", ORANGE, H - 28, flip=True)
    return finish(img)


def europa_icon(size, color=(255, 255, 255, 255)):
    """The user's Europa mark (branding/Europa.svg), drawn at size x size in one colour."""
    import io
    import resvg_py
    svg = open(os.path.join(BRAND, "Europa.svg"), encoding="utf-8").read().replace('fill="black"', 'fill="#ffffff"')
    png = resvg_py.svg_to_bytes(svg_string=svg, width=size, height=size)
    icon = Image.open(io.BytesIO(bytes(png))).convert("RGBA")
    if color[:3] != (255, 255, 255):
        tint = Image.new("RGBA", icon.size, color)
        tint.putalpha(icon.getchannel("A"))
        icon = tint
    return icon


def europa_bg(zoom=1.0):
    """branding/europa_bg.png turned on its side to fill the card's tall shape, zoomed in by zoom and cropped to the middle."""
    bg = Image.open(os.path.join(BRAND, "europa_bg.png")).convert("RGBA").rotate(90, expand=True)
    w, h = W * SS, H * SS
    scale = max(w / bg.width, h / bg.height) * zoom
    bg = bg.resize((int(bg.width * scale) + 1, int(bg.height * scale) + 1), Image.LANCZOS)
    x0 = (bg.width - w) // 2
    y0 = (bg.height - h) // 2
    return bg.crop((x0, y0, x0 + w, y0 + h))


def glow(icon, radius, color):
    """A soft halo the shape of the icon, on a tile big enough that the blur isn't cut off (same centre)."""
    pad = int(radius * 3)
    a = Image.new("L", (icon.width + 2 * pad, icon.height + 2 * pad), 0)
    a.paste(icon.getchannel("A"), (pad, pad))
    g = Image.new("RGBA", a.size, color)
    g.putalpha(a.filter(ImageFilter.GaussianBlur(radius)).point(lambda v: min(255, int(v * color[3] / 255 * 1.6))))
    return g


def europa_base():
    img = canvas()
    img.alpha_composite(europa_bg(1.6))
    icon = europa_icon(S(88))
    paste_center(img, glow(icon, S(8), (255, 255, 255, 120)), S(W / 2), S(H / 2))
    paste_center(img, icon, S(W / 2), S(H / 2))
    return img


def back_europa():
    """The grey halftone background on its side, the Europa mark in white in the middle; a hairline
    frame with a soft glow just inside the card's edge."""
    img = europa_base()
    edge_glow(img, (255, 255, 255, 70), 0, 6, 7)
    back_frame(img, (255, 255, 255, 150), 8, 1)
    return finish(img)


def back_europa_glow():
    """No frame line: only light glowing in from the card's edge."""
    img = europa_base()
    edge_glow(img, (255, 255, 255, 110), 0, 10, 10)
    return finish(img)


def back_europa_lit():
    """The frame line itself glowing, like a lit tube, over a faint edge glow."""
    img = europa_base()
    edge_glow(img, (255, 255, 255, 45), 0, 6, 8)
    edge_glow(img, (255, 255, 255, 170), 9, 2, 3)
    back_frame(img, (255, 255, 255, 230), 9, 1)
    return finish(img)


def back_europa_orange():
    """The same with the house orange: a thin orange frame and an orange glow behind the white mark."""
    img = canvas()
    img.alpha_composite(europa_bg())
    vignette(img, (0, 0, 0, 255), 0.7, 0.5)
    icon = europa_icon(S(110))
    paste_center(img, glow(icon, S(12), (224, 102, 26, 200)), S(W / 2), S(H / 2))
    paste_center(img, icon, S(W / 2), S(H / 2))
    back_frame(img, ORANGE, 8, 2)
    wordmark(img, "TOASTER'S RINK", (255, 255, 255, 230), 28)
    wordmark(img, "TOASTER'S RINK", (255, 255, 255, 230), H - 28, flip=True)
    return finish(img)


def back_europa_twin():
    """The mark twice, mirrored like a court card, with a band across the middle."""
    img = canvas()
    img.alpha_composite(europa_bg())
    d = ImageDraw.Draw(img)
    d.rectangle((0, S(H / 2 - 1.5), S(W), S(H / 2 + 1.5)), fill=(255, 255, 255, 170))
    icon = europa_icon(S(78))
    paste_center(img, icon, S(W / 2), S(H * 0.28))
    paste_center(img, icon.rotate(180), S(W / 2), S(H * 0.72))
    back_frame(img, (255, 255, 255, 170), 8, 1.5)
    back_frame(img, (255, 255, 255, 70), 13, 1)
    return finish(img)


def back_europa_dark():
    """Shade instead of light: a black glow in from the card's edge under a hairline frame."""
    img = europa_base()
    edge_glow(img, (0, 0, 0, 200), 0, 12, 10)
    back_frame(img, (255, 255, 255, 140), 8, 1)
    return finish(img)


def back_europa_dark_deep():
    """A heavier black edge with no frame line, so the card darkens toward its rim and the mark floats."""
    img = europa_base()
    edge_glow(img, (0, 0, 0, 235), 0, 22, 14)
    return finish(img)


def back_europa_dark_lit():
    """A black glow in from the edge, then a crisp white line just inside it."""
    img = europa_base()
    edge_glow(img, (0, 0, 0, 220), 0, 14, 9)
    edge_glow(img, (255, 255, 255, 120), 10, 2, 2)
    back_frame(img, (255, 255, 255, 220), 10, 1)
    return finish(img)


BACKS = {
    "europa": back_europa,
    "europa_dark": back_europa_dark,
    "europa_dark_deep": back_europa_dark_deep,
    "europa_dark_lit": back_europa_dark_lit,
    "europa_glow": back_europa_glow,
    "europa_lit": back_europa_lit,
    "europa_orange": back_europa_orange,
    "europa_twin": back_europa_twin,
    "logo_vignette": back_logo_vignette,
    "logo_dots": back_logo_dots,
    "toaster_dots": back_dots,
    "dots_colour": back_dots_colour,
    "dots_glow": back_dots_glow,
    "split": back_split,
}


def main():
    back_name = sys.argv[1] if len(sys.argv) > 1 else BACK
    atlas = Image.new("RGBA", (W * COLS, H * ROWS), (0, 0, 0, 0))
    for row, suit in enumerate(SUITS):
        for col, rank in enumerate(RANKS):
            atlas.alpha_composite(face(rank, suit), (col * W, row * H))
    atlas.alpha_composite(BACKS[back_name](), (0, 4 * H))
    atlas.save(os.path.join(HERE, "cards.png"), optimize=True)

    # Preview: a row of faces, then every back option, on felt.
    faces = [("A", "s"), ("K", "h"), ("Q", "c"), ("J", "d"), ("10", "s"), ("7", "d")]
    pad = 12
    names = sys.argv[2].split(",") if len(sys.argv) > 2 else list(BACKS)
    rows = 1 + (len(names) + 5) // 6
    prev = Image.new("RGBA", (pad + 6 * (W + pad), pad + rows * (H + pad)), (14, 70, 40, 255))
    for i, (r, s) in enumerate(faces):
        prev.alpha_composite(face(r, s), (pad + i * (W + pad), pad))
    for i, name in enumerate(names):
        prev.alpha_composite(BACKS[name](), (pad + (i % 6) * (W + pad), pad + (1 + i // 6) * (H + pad)))
    prev.save(os.path.join(HERE, "cards_preview.png"))
    print("backs left to right:", ", ".join(BACKS))


if __name__ == "__main__":
    main()
