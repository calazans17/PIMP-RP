"""Gera o cenário do quarto (pixel art) e os sprites da cama e do brinquedo.

Mesmo jeito das expressões (gen_expressions.py): desenha numa grade pequena e
amplia 4x sem suavizar, pra combinar com o pixel art do Pimpolho.

    python tools/gen_room.py      (precisa de: pip install pillow)

Saída em pimpolho-app/world/sprites/: room_bg.png (720x1280, tela em pé),
bed.png e toy.png.
"""
import math
import os
import random

from PIL import Image, ImageDraw

SCALE = 4
W, H = 180, 320  # 720x1280 depois de ampliar
FLOOR_Y = 190

OUT = os.path.join(os.path.dirname(__file__), "..", "pimpolho-app", "world", "sprites")
os.makedirs(OUT, exist_ok=True)

OUTLINE = (42, 46, 66, 255)
WALL = (48, 54, 88, 255)
WALL_STRIPE = (53, 60, 96, 255)
WALL_SHADOW = (38, 43, 72, 255)
BASEBOARD = (78, 66, 92, 255)
PLANK_A = (96, 66, 54, 255)
PLANK_B = (106, 74, 60, 255)
PLANK_SEAM = (74, 50, 42, 255)
WOOD = (128, 86, 62, 255)
WOOD_DARK = (96, 62, 46, 255)
SKY_TOP = (24, 32, 78, 255)
SKY_BOTTOM = (64, 70, 140, 255)
MOON = (246, 236, 196, 255)
STAR = (255, 230, 150, 255)
CURTAIN = (176, 84, 108, 255)
CURTAIN_DARK = (142, 62, 88, 255)
RUG = (116, 72, 116, 255)
RUG_BORDER = (156, 104, 150, 255)
RUG_DOT = (196, 150, 186, 255)
LEAF = (86, 160, 98, 255)
LEAF_DARK = (58, 120, 74, 255)
POT = (190, 104, 72, 255)
BOOKS = [(210, 90, 90, 255), (90, 150, 210, 255), (230, 190, 90, 255), (120, 190, 130, 255), (170, 120, 200, 255)]

random.seed(7)


def save(img, name):
    big = img.resize((img.width * SCALE, img.height * SCALE), Image.NEAREST)
    big.save(os.path.join(OUT, name))
    print("ok", name, big.size)


def room():
    img = Image.new("RGBA", (W, H), WALL)
    d = ImageDraw.Draw(img)

    # Parede: listras de papel de parede + sombra no teto.
    for x in range(0, W, 8):
        d.rectangle([x, 0, x + 2, FLOOR_Y], fill=WALL_STRIPE)
    d.rectangle([0, 0, W, 5], fill=WALL_SHADOW)

    # Chão de tábuas.
    for i, y in enumerate(range(FLOOR_Y, H, 9)):
        d.rectangle([0, y, W, y + 8], fill=PLANK_A if i % 2 == 0 else PLANK_B)
        d.line([0, y, W, y], fill=PLANK_SEAM)
        offset = (i * 23) % 40
        for x in range(offset, W, 40):
            d.line([x, y, x, y + 8], fill=PLANK_SEAM)
    d.rectangle([0, FLOOR_Y - 3, W, FLOOR_Y], fill=BASEBOARD)
    d.line([0, FLOOR_Y + 1, W, FLOOR_Y + 1], fill=WALL_SHADOW)

    # Janela com noite, lua e estrelas.
    wx0, wy0, wx1, wy1 = 22, 34, 88, 112
    for y in range(wy0, wy1):
        t = (y - wy0) / (wy1 - wy0)
        c = tuple(int(SKY_TOP[k] + (SKY_BOTTOM[k] - SKY_TOP[k]) * t) for k in range(3)) + (255,)
        d.line([wx0, y, wx1, y], fill=c)
    d.ellipse([66, 42, 80, 56], fill=MOON)
    d.ellipse([70, 41, 84, 54], fill=SKY_TOP)  # lua crescente
    for _ in range(14):
        sx, sy = random.randint(wx0 + 2, wx1 - 2), random.randint(wy0 + 2, wy1 - 14)
        d.point([sx, sy], fill=STAR)
    d.rectangle([wx0, wy0, wx1, wy1], outline=WOOD_DARK, width=2)
    d.line([(wx0 + wx1) // 2, wy0, (wx0 + wx1) // 2, wy1], fill=WOOD_DARK, width=2)
    d.line([wx0, (wy0 + wy1) // 2, wx1, (wy0 + wy1) // 2], fill=WOOD_DARK, width=2)
    d.rectangle([wx0 - 4, wy1, wx1 + 4, wy1 + 3], fill=WOOD)
    # Cortinas.
    for x0, x1 in ((wx0 - 10, wx0 + 2), (wx1 - 2, wx1 + 10)):
        d.rectangle([x0, wy0 - 6, x1, wy1 + 8], fill=CURTAIN)
        for x in range(x0 + 2, x1, 4):
            d.line([x, wy0 - 6, x, wy1 + 8], fill=CURTAIN_DARK)
    d.rectangle([wx0 - 14, wy0 - 9, wx1 + 14, wy0 - 7], fill=WOOD_DARK)

    # Luar no chão (mais claro, em perspectiva).
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.polygon([(30, FLOOR_Y + 2), (86, FLOOR_Y + 2), (120, 262), (40, 262)], fill=(180, 190, 255, 28))
    img.alpha_composite(glow)

    # Estante com livros e planta.
    for sy in (58, 92):
        d.rectangle([110, sy, 168, sy + 3], fill=WOOD)
        d.line([110, sy + 4, 168, sy + 4], fill=WALL_SHADOW)
    x = 113
    for i in range(8):
        bw = random.choice([3, 4, 5])
        bh = random.randint(11, 16)
        d.rectangle([x, 58 - bh, x + bw - 1, 57], fill=BOOKS[i % len(BOOKS)])
        d.line([x, 58 - bh, x, 57], fill=OUTLINE)
        x += bw + 1
    d.rectangle([150, 48, 160, 57], fill=POT)
    for lx, ly in ((152, 40), (156, 37), (159, 42), (148, 43), (155, 44)):
        d.ellipse([lx - 3, ly - 3, lx + 3, ly + 3], fill=LEAF)
    # Porta-retrato e despertador na prateleira de baixo.
    d.rectangle([116, 76, 132, 91], fill=WOOD_DARK)
    d.rectangle([118, 78, 130, 89], fill=(120, 170, 220, 255))
    d.ellipse([121, 81, 127, 87], fill=(250, 250, 250, 255))
    d.ellipse([142, 80, 154, 91], fill=(230, 120, 100, 255))
    d.ellipse([144, 82, 152, 90], fill=(250, 245, 230, 255))
    d.line([148, 83, 148, 86], fill=OUTLINE)
    d.line([148, 86, 150, 86], fill=OUTLINE)

    # Quadrinho com um desenho do Pimpolho.
    d.rectangle([124, 120, 160, 150], fill=WOOD_DARK)
    d.rectangle([126, 122, 158, 148], fill=(236, 226, 206, 255))
    d.ellipse([134, 127, 150, 143], fill=(250, 250, 255, 255), outline=OUTLINE)
    d.point([139, 133], fill=OUTLINE)
    d.point([145, 133], fill=OUTLINE)

    # Tapete redondo.
    cx, cy, rx, ry = 92, 258, 64, 24
    d.ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=RUG_BORDER)
    d.ellipse([cx - rx + 4, cy - ry + 3, cx + rx - 4, cy + ry - 3], fill=RUG)
    for a in range(0, 360, 30):
        px = cx + int((rx - 12) * math.cos(math.radians(a)))
        py = cy + int((ry - 7) * math.sin(math.radians(a)))
        d.point([px, py], fill=RUG_DOT)

    # Planta grande no canto.
    d.rectangle([150, 174, 168, 192], fill=POT)
    d.rectangle([148, 172, 170, 175], fill=(210, 124, 90, 255))
    for lx, ly, r in ((159, 160, 7), (152, 150, 6), (166, 148, 6), (158, 140, 5), (150, 164, 5), (167, 163, 5)):
        d.ellipse([lx - r, ly - r, lx + r, ly + r], fill=LEAF if (lx + ly) % 2 else LEAF_DARK)

    save(img, "room_bg.png")


def bed():
    img = Image.new("RGBA", (64, 34), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rectangle([0, 2, 7, 33], fill=WOOD, outline=OUTLINE)            # cabeceira
    d.rectangle([2, 4, 5, 10], fill=WOOD_DARK)
    d.rectangle([6, 14, 63, 26], fill=WOOD, outline=OUTLINE)          # estrado
    d.rectangle([8, 10, 61, 18], fill=(236, 236, 246, 255), outline=OUTLINE)  # colchão
    d.rectangle([24, 8, 61, 20], fill=(92, 100, 186, 255), outline=OUTLINE)   # cobertor
    for x in range(28, 60, 6):
        d.point([x, 12], fill=(250, 220, 120, 255))
        d.point([x + 3, 16], fill=(250, 220, 120, 255))
    d.rectangle([9, 7, 21, 13], fill=(250, 250, 255, 255), outline=OUTLINE)   # travesseiro
    d.rectangle([58, 26, 62, 33], fill=WOOD_DARK, outline=OUTLINE)    # pé
    d.rectangle([8, 26, 12, 33], fill=WOOD_DARK, outline=OUTLINE)
    save(img, "bed.png")


def toy():
    img = Image.new("RGBA", (14, 16), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.polygon([(2, 6), (4, 0), (6, 5)], fill=(210, 120, 40, 255), outline=OUTLINE)
    d.polygon([(8, 5), (10, 0), (12, 6)], fill=(210, 120, 40, 255), outline=OUTLINE)
    d.ellipse([0, 3, 13, 15], fill=(244, 144, 52, 255), outline=OUTLINE)
    d.ellipse([3, 6, 6, 9], fill=(252, 220, 90, 255))
    d.point([5, 10], fill=OUTLINE)
    d.point([9, 10], fill=OUTLINE)
    save(img, "toy.png")


room()
bed()
toy()
