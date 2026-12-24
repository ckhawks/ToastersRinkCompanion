"""Toaster's Rink playing cards: one atlas, 13 columns x 5 rows of W x H cards.

Rows 0-3 are clubs, diamonds, hearts, spades; columns are 2..10, J, Q, K, A (rank 2 in column 0).
Row 4 column 0 is the back. Companion (handlers/Props/CasinoCardArt.cs) cuts cards out by that layout.

Run: python casino/make_cards.py   (writes casino/cards.png and casino/cards_preview.png)
"""

import math
import os
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
LOGO = r"C:\PuckModdingTools\ModelStyleKit\models\hub-hall\assets\branding\toastersrink6.png"
FONTS = r"C:\Windows\Fonts"

W, H = 200, 280
R = 16
COLS, ROWS = 13, 5

CREAM = (247, 242, 232, 255)
INK = (24, 22, 22, 255)
RED = (196, 28, 36, 255)
ORANGE = (226, 128, 36, 255)
DEEP = (34, 22, 18, 255)
GOLD = (232, 170, 70, 255)

SUITS = "cdhs"
GLYPH = {"c": "\u2663", "d": "\u2666", "h": "\u2665", "s": "\u2660"}
RANKS = ["2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K", "A"]


def font(name, size):
    return ImageFont.truetype(os.path.join(FONTS, name), size)


F_RANK = font("bahnschrift.ttf", 46)
F_SUIT_SMALL = font("seguisym.ttf", 34)
F_PIP = font("seguisym.ttf", 44)
F_ACE = font("seguisym.ttf", 150)
F_FACE = font("bahnschrift.ttf", 64)
F_BRAND = font("bahnschrift.ttf", 17)

# Pip layouts on a 3 x 7 grid (column 0..2, row 0..6); pips in the lower half are drawn upside down.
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


def card_mask():
    m = Image.new("L", (W, H), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, W - 1, H - 1), R, fill=255)
    return m


def blank(color):
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(img).rounded_rectangle((0, 0, W - 1, H - 1), R, fill=color)
    return img


def text_center(draw, xy, text, fnt, fill):
    draw.text(xy, text, font=fnt, fill=fill, anchor="mm")


def glyph(text, fnt, fill, flip=False):
    """A glyph on its own tight transparent tile, so it can be turned upside down."""
    box = fnt.getbbox(text)
    tile = Image.new("RGBA", (box[2] - box[0] + 8, box[3] - box[1] + 8), (0, 0, 0, 0))
    ImageDraw.Draw(tile).text((4 - box[0], 4 - box[1]), text, font=fnt, fill=fill)
    return tile.rotate(180) if flip else tile


def paste_center(img, tile, cx, cy):
    img.alpha_composite(tile, (int(cx - tile.width / 2), int(cy - tile.height / 2)))


def corners(img, rank, suit, color):
    """The rank and suit in the top-left corner, and the same turned round in the bottom-right."""
    corner = Image.new("RGBA", (48, 92), (0, 0, 0, 0))
    d = ImageDraw.Draw(corner)
    text_center(d, (24, 24), rank, F_RANK if rank != "10" else font("bahnschrift.ttf", 36), color)
    text_center(d, (24, 64), GLYPH[suit], F_SUIT_SMALL, color)
    img.alpha_composite(corner, (6, 6))
    img.alpha_composite(corner.rotate(180), (W - 6 - 48, H - 6 - 92))


def logo_tile(size, round_r=10):
    logo = Image.open(LOGO).convert("RGBA")
    # The toaster sits in the middle of the square art; trim the halftone margin a little.
    s = logo.width
    logo = logo.crop((int(s * 0.12), int(s * 0.12), int(s * 0.88), int(s * 0.88)))
    logo = logo.resize((size, size), Image.LANCZOS)
    m = Image.new("L", (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, size - 1, size - 1), round_r, fill=255)
    logo.putalpha(m)
    return logo


def face(rank, suit):
    color = RED if suit in "dh" else INK
    img = blank(CREAM)
    d = ImageDraw.Draw(img)
    # Thin inner line, the house's orange.
    d.rounded_rectangle((10, 10, W - 11, H - 11), R - 6, outline=(226, 128, 36, 110), width=2)
    corners(img, rank, suit, color)

    n = RANKS.index(rank) + 2
    if n <= 10:
        x0, x1 = 66, W - 66
        y0, y1 = 52, H - 52
        for gx, gy in PIPS[n]:
            cx = x0 + (x1 - x0) * gx / 2
            cy = y0 + (y1 - y0) * gy / 6
            paste_center(img, glyph(GLYPH[suit], F_PIP, color, flip=gy > 3), cx, cy)
    elif rank == "A":
        big = glyph(GLYPH[suit], F_ACE, color)
        paste_center(img, big, W / 2, H / 2)
        if suit == "s":
            # The ace of spades carries the house mark.
            t = logo_tile(84, 42)
            paste_center(img, t, W / 2, H / 2 + 4)
    else:
        # Court cards: the toaster in a frame wearing the rank's headgear, edged in the suit's colour.
        fx0, fy0, fx1, fy1 = 58, 40, W - 58, H - 40
        d.rounded_rectangle((fx0 - 4, fy0 - 4, fx1 + 4, fy1 + 4), 12, fill=color)
        aw, ah = fx1 - fx0, fy1 - fy0
        half = Image.new("RGBA", (aw, ah // 2), DEEP)
        t = logo_tile(int(aw * 0.74), 8)
        half.alpha_composite(t, ((aw - t.width) // 2, half.height - t.height - 6))
        headgear(half, rank, aw // 2, half.height - t.height + 6, color)
        # Mirrored top and bottom like a real court card.
        art = Image.new("RGBA", (aw, ah), DEEP)
        art.alpha_composite(half, (0, 0))
        art.alpha_composite(half.rotate(180), (0, ah - half.height))
        ImageDraw.Draw(art).line((4, ah // 2, aw - 4, ah // 2), fill=color, width=2)
        img.alpha_composite(art, (fx0, fy0))
    return img


def headgear(img, rank, cx, top, color):
    """A crown for the king, a tiara for the queen, a flat cap for the jack, sat on the toaster."""
    d = ImageDraw.Draw(img)
    gold = GOLD
    if rank == "K":
        w, h = 46, 26
        pts = [(cx - w / 2, top), (cx - w / 2, top - h), (cx - w / 4, top - h / 2), (cx, top - h - 6),
               (cx + w / 4, top - h / 2), (cx + w / 2, top - h), (cx + w / 2, top)]
        d.polygon(pts, fill=gold, outline=(120, 70, 10, 255))
        for x in (cx - w / 2, cx, cx + w / 2):
            y = top - h - (6 if x == cx else 0)
            d.ellipse((x - 4, y - 4, x + 4, y + 4), fill=color)
    elif rank == "Q":
        w = 40
        d.arc((cx - w / 2, top - 18, cx + w / 2, top + 14), 180, 360, fill=gold, width=5)
        for i, x in enumerate((cx - 12, cx, cx + 12)):
            r = 5 if i == 1 else 3
            d.ellipse((x - r, top - 16 - r - (4 if i == 1 else 0), x + r, top - 16 + r - (4 if i == 1 else 0)), fill=color)
    else:
        w = 52
        d.chord((cx - w / 2, top - 20, cx + w / 2, top + 16), 180, 360, fill=color)
        d.rectangle((cx - w / 2 - 6, top - 3, cx + 10, top + 1), fill=color)
        d.ellipse((cx - 3, top - 22, cx + 3, top - 16), fill=gold)


def back():
    img = blank(DEEP)
    d = ImageDraw.Draw(img)
    # A diagonal lattice of small orange diamonds.
    step = 16
    for y in range(-step, H + step, step):
        for x in range(-step, W + step, step):
            ox = x + (step / 2 if (y // step) % 2 else 0)
            d.polygon([(ox, y - 4), (ox + 4, y), (ox, y + 4), (ox - 4, y)], fill=(226, 128, 36, 70))
    img.putalpha(card_mask())
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((8, 8, W - 9, H - 9), R - 4, outline=GOLD, width=3)
    d.rounded_rectangle((15, 15, W - 16, H - 16), R - 8, outline=(232, 170, 70, 120), width=1)
    t = logo_tile(126, 63)
    ring = Image.new("RGBA", (138, 138), (0, 0, 0, 0))
    ImageDraw.Draw(ring).ellipse((0, 0, 137, 137), fill=GOLD)
    paste_center(img, ring, W / 2, H / 2)
    paste_center(img, t, W / 2, H / 2)
    d = ImageDraw.Draw(img)
    for y in (38, H - 38):
        d.rectangle((22, y - 13, W - 23, y + 13), fill=DEEP)
    text_center(d, (W / 2, 38), "TOASTER'S RINK", F_BRAND, GOLD)
    flipped = glyph("TOASTER'S RINK", F_BRAND, GOLD, flip=True)
    paste_center(img, flipped, W / 2, H - 38)
    return img


def main():
    atlas = Image.new("RGBA", (W * COLS, H * ROWS), (0, 0, 0, 0))
    for row, suit in enumerate(SUITS):
        for col, rank in enumerate(RANKS):
            atlas.alpha_composite(face(rank, suit), (col * W, row * H))
    atlas.alpha_composite(back(), (0, 4 * H))
    out = os.path.join(HERE, "cards.png")
    atlas.save(out, optimize=True)

    # A preview on felt: a few cards and the back, for checking the look.
    pick = [("A", "s"), ("K", "h"), ("Q", "c"), ("J", "d"), ("10", "h"), ("7", "c"), ("3", "d")]
    prev = Image.new("RGBA", (W * 4 + 50, H * 2 + 30), (14, 70, 40, 255))
    cards = [face(r, s) for r, s in pick] + [back()]
    for i, c in enumerate(cards):
        prev.alpha_composite(c, (10 + (i % 4) * (W + 10), 10 + (i // 4) * (H + 10)))
    prev.save(os.path.join(HERE, "cards_preview.png"))
    print(out)


if __name__ == "__main__":
    sys.exit(main())
