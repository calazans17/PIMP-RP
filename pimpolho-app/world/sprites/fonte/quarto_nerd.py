"""Gera o quarto nerd do Pimpolho a partir da arte original (pixel art em escala 4x).

Rode de dentro de pimpolho-app/world/sprites:  python3 fonte/quarto_nerd.py
Saída: room_bg.png (quarto em pé) e side_left.png / side_right.png (decoração das
laterais, que aparecem com a tela deitada). A pasta fonte/ tem .gdignore: o Godot ignora.
"""
from PIL import Image

U = 4  # 1 "pixel" da arte = 4 px da imagem

# Paleta (mesma pegada da arte original: cores chapadas, sem contorno preto)
WALL_L = (53, 60, 96); WALL_D = (48, 54, 88); TOP = (38, 43, 72)
WOOD = (128, 86, 62); WOOD_D = (96, 62, 46); WOOD_L = (150, 104, 74)
SHADOW = (34, 38, 64)
METAL = (58, 62, 84); METAL_D = (40, 43, 60); METAL_L = (86, 92, 120)
SCREEN = (14, 20, 32)
GREEN = (96, 224, 140); CYAN = (96, 204, 236); PURPLE = (176, 124, 244)
PINK = (236, 110, 170); ORANGE = (244, 170, 84); YELLOW = (244, 214, 96)
WHITE = (236, 234, 226); CREAM = (232, 222, 196); RED = (220, 84, 84); BLUE = (84, 140, 220)
NAVY = (22, 26, 56)


class Canvas:
    def __init__(self, img):
        self.img = img

    def rect(self, x, y, w, h, color):
        """Retângulo em unidades da arte (x4)."""
        if color is None:
            return
        for yy in range(int(y * U), int((y + h) * U)):
            for xx in range(int(x * U), int((x + w) * U)):
                if 0 <= xx < self.img.width and 0 <= yy < self.img.height:
                    self.img.putpixel((xx, yy), color + (255,) if self.img.mode == "RGBA" else color)

    def dot(self, x, y, color):
        self.rect(x, y, 1, 1, color)

    def wall(self, x, y, w, h):
        """Repinta parede (listras de 8 unidades: 5 escuras começando em x≡3)."""
        for xx in range(x, x + w):
            self.rect(xx, y, 1, h, WALL_D if 3 <= xx % 8 < 8 else WALL_L)


# ---------------------------------------------------------------- peças

def desk_with_pc(c, x, floor_y):
    """Escrivaninha com dois monitores (código e gráfico), teclado, caneca e PC com RGB. Largura 60.
    As luzes que piscam (cursor, LED do PC) ficam em world/nerd_lights.gd."""
    top = floor_y - 20
    c.rect(x + 2, top + 2, 56, 2, SHADOW)               # sombra do tampo na parede
    c.rect(x, top, 60, 3, WOOD_L)                         # tampo
    c.rect(x, top + 3, 60, 1, WOOD_D)
    c.rect(x + 2, top + 4, 3, 16, WOOD_D)                 # pernas
    c.rect(x + 39, top + 4, 3, 16, WOOD_D)
    c.rect(x + 5, top + 7, 34, 1, WOOD_D)                 # travessa
    # PC (gabinete) no chão, à direita, com fita RGB e ventoinhas
    px = x + 44
    c.rect(px, top - 1, 15, 21, METAL)
    c.rect(px, top - 1, 15, 1, METAL_L)
    c.rect(px + 2, top + 1, 1, 16, PURPLE)
    c.rect(px + 3, top + 1, 1, 16, CYAN)
    for fy in (top + 2, top + 9):
        c.rect(px + 6, fy, 6, 6, METAL_D)
        c.rect(px + 8, fy + 2, 2, 2, PINK)
    # Monitor principal com código
    mx, my = x + 4, top - 22
    c.rect(mx + 13, top - 4, 4, 4, METAL_D)               # pé
    c.rect(mx + 9, top - 1, 12, 1, METAL)
    c.rect(mx, my, 30, 19, METAL_D)                       # moldura
    c.rect(mx + 1, my + 1, 28, 16, SCREEN)
    lines = [(1, 8, PURPLE), (3, 12, CYAN), (3, 7, GREEN), (5, 10, ORANGE), (5, 6, YELLOW), (3, 14, GREEN),
             (1, 5, PURPLE)]
    for i, (ind, ln, col) in enumerate(lines):
        c.rect(mx + 2 + ind, my + 2 + i * 2, ln, 1, col)
    c.rect(mx + 1, my + 17, 28, 1, METAL)
    c.dot(mx + 27, my + 18, GREEN)                        # luzinha de ligado
    # Monitor de lado (em pé) com gráfico
    sx, sy = x + 36, top - 19
    c.rect(sx + 3, top - 3, 2, 3, METAL_D)
    c.rect(sx, sy, 8, 15, METAL_D)
    c.rect(sx + 1, sy + 1, 6, 13, SCREEN)
    for i, hh in enumerate([3, 6, 4, 9, 7, 11]):
        if i < 6:
            c.dot(sx + 1 + i, sy + 13 - hh, CYAN)
    c.rect(sx + 1, sy + 13, 6, 1, METAL)
    # Teclado, mouse e caneca
    c.rect(x + 7, top - 2, 18, 2, METAL)
    for k in range(9):
        c.dot(x + 8 + k * 2, top - 2, METAL_L)
    c.rect(x + 27, top - 1, 2, 1, METAL_L)                # mouse
    c.rect(x + 31, top - 4, 3, 4, WHITE)                  # caneca
    c.dot(x + 34, top - 3, WHITE)
    c.rect(x + 31, top - 4, 3, 1, (120, 80, 60))         # café


def space_poster(c, x, y):
    """Pôster espacial: planeta com anel, estrelas e um foguetinho. 36x28."""
    c.rect(x + 1, y + 1, 36, 28, SHADOW)
    c.rect(x, y, 36, 28, CREAM)
    c.rect(x + 1, y + 1, 34, 26, NAVY)
    for sx, sy in [(3, 3), (9, 2), (30, 4), (27, 21), (4, 22), (16, 3), (32, 14), (7, 12), (22, 24)]:
        c.dot(x + sx, y + sy, WHITE)
    cx, cy = x + 21, y + 13
    for dy in range(-6, 7):
        for dx in range(-6, 7):
            if dx * dx + dy * dy <= 38:
                c.dot(cx + dx, cy + dy, ORANGE if dy < 1 else (214, 120, 70))
    c.rect(cx - 11, cy, 23, 1, YELLOW)                    # anel
    c.rect(cx - 9, cy + 1, 3, 1, YELLOW)
    c.rect(cx + 7, cy - 1, 3, 1, YELLOW)
    rx, ry = x + 5, y + 14
    c.rect(rx + 1, ry, 3, 7, WHITE)
    c.rect(rx + 1, ry - 1, 3, 1, RED); c.dot(rx + 2, ry - 2, RED)
    c.dot(rx + 2, ry + 2, BLUE)
    c.rect(rx, ry + 4, 1, 3, RED); c.rect(rx + 4, ry + 4, 1, 3, RED)
    c.rect(rx + 1, ry + 7, 3, 1, ORANGE); c.dot(rx + 2, ry + 8, YELLOW)


def rocket_model(c, x, base_y):
    """Foguete de brinquedo em pé na estante. 7x14."""
    c.rect(x + 2, base_y - 12, 3, 10, WHITE)
    c.rect(x + 3, base_y - 14, 1, 2, RED)
    c.rect(x + 2, base_y - 12, 3, 1, RED)
    c.dot(x + 3, base_y - 9, BLUE)
    c.rect(x, base_y - 4, 2, 3, RED)
    c.rect(x + 5, base_y - 4, 2, 3, RED)
    c.rect(x + 2, base_y - 2, 3, 2, METAL)


def rubik(c, x, base_y):
    cols = [[RED, WHITE, BLUE], [YELLOW, GREEN, ORANGE], [BLUE, RED, GREEN]]
    for j, row in enumerate(cols):
        for i, col in enumerate(row):
            c.rect(x + i * 2, base_y - 6 + j * 2, 2, 2, col)


def controller(c, x, base_y):
    pad = (200, 202, 214)
    c.rect(x + 1, base_y - 4, 10, 3, pad)
    c.rect(x, base_y - 3, 3, 3, pad)
    c.rect(x + 9, base_y - 3, 3, 3, pad)
    c.dot(x + 2, base_y - 3, METAL)
    c.dot(x + 9, base_y - 4, RED); c.dot(x + 10, base_y - 3, BLUE)


def led_strip(c, x, w, y):
    """Fita de LED no alto da parede: degradê roxo -> rosa -> ciano."""
    stops = [PURPLE, PINK, CYAN, PURPLE]
    for i in range(w):
        t = i / max(w - 1, 1) * (len(stops) - 1)
        a, b = stops[int(t)], stops[min(int(t) + 1, len(stops) - 1)]
        f = t - int(t)
        col = tuple(int(a[k] + (b[k] - a[k]) * f) for k in range(3))
        c.dot(x + i, y, col)
        glow = tuple(int(WALL_L[k] * 0.6 + col[k] * 0.4) for k in range(3))
        c.dot(x + i, y + 1, glow)


def bookshelf(c, x, floor_y):
    """Estante alta cheia de livros e tralha nerd. 34 de largura, 62 de altura."""
    top = floor_y - 62
    c.rect(x + 2, top + 2, 32, 60, SHADOW)
    c.rect(x, top, 34, 62, WOOD)
    c.rect(x, top, 34, 2, WOOD_L)
    books = [RED, BLUE, YELLOW, GREEN, PURPLE, ORANGE, CYAN, PINK, WHITE]
    for shelf in range(4):
        sy = top + 3 + shelf * 15
        c.rect(x + 2, sy, 30, 12, WOOD_D)                 # fundo do nicho
        bx = x + 3
        n = 0
        while bx < x + 31:
            h = 7 + (shelf * 3 + n * 5) % 5
            w = 2 + (n + shelf) % 2
            if (shelf == 1 and n == 4) or (shelf == 3 and n == 2):
                bx += 1  # espaço pra tralha
                if shelf == 1:
                    rubik(c, bx, sy + 12); bx += 7
                else:
                    rocket_model(c, bx, sy + 12); bx += 8
                n += 1
                continue
            if bx + w > x + 31:
                break
            c.rect(bx, sy + 12 - h, w, h, books[(n * 3 + shelf) % len(books)])
            c.dot(bx, sy + 12 - h + 1, WHITE)
            bx += w
            n += 1
        c.rect(x + 1, sy + 12, 32, 2, WOOD_L)            # prateleira
    c.rect(x + 2, floor_y - 2, 30, 2, WOOD_D)


def whiteboard(c, x, y):
    """Quadro branco com fórmula, gráfico e diagrama. 40x26."""
    c.rect(x + 1, y + 1, 40, 26, SHADOW)
    c.rect(x, y, 40, 26, METAL_L)
    c.rect(x + 1, y + 1, 38, 23, WHITE)
    # "E=mc²" em blocos
    ink = (60, 80, 160)
    for dx, dy, w, h in [(3, 3, 1, 5), (3, 3, 3, 1), (3, 5, 2, 1), (3, 7, 3, 1),   # E
                         (8, 4, 3, 1), (8, 6, 3, 1),                                 # =
                         (13, 5, 1, 3), (13, 5, 4, 1), (15, 5, 1, 3), (17, 5, 1, 3),  # m
                         (19, 5, 3, 1), (19, 5, 1, 3), (19, 7, 3, 1),                # c
                         (23, 3, 2, 1), (24, 3, 1, 2), (23, 4, 2, 1)]:               # ²
        c.rect(x + dx, y + dy, w, h, ink)
    # gráfico subindo
    red = (200, 70, 80)
    c.rect(x + 4, y + 12, 1, 9, (40, 40, 50)); c.rect(x + 4, y + 20, 14, 1, (40, 40, 50))
    for i, hh in enumerate([2, 3, 3, 5, 6, 8]):
        c.dot(x + 6 + i * 2, y + 20 - hh, red); c.dot(x + 7 + i * 2, y + 20 - hh, red)
    # diagrama: caixas e setas
    c.rect(x + 24, y + 12, 5, 3, GREEN); c.rect(x + 32, y + 12, 5, 3, CYAN)
    c.rect(x + 29, y + 13, 3, 1, (40, 40, 50))
    c.rect(x + 28, y + 18, 5, 3, ORANGE); c.rect(x + 30, y + 15, 1, 3, (40, 40, 50))
    c.rect(x + 1, y + 24, 38, 2, METAL)                   # bandeja
    c.rect(x + 6, y + 24, 3, 1, RED); c.rect(x + 11, y + 24, 3, 1, BLUE)


def server_rack(c, x, floor_y):
    """Servidorzinho (o "cérebro" dele) com luzes. 16x30. As luzes piscam em código (nerd_lights.gd)."""
    top = floor_y - 30
    c.rect(x + 2, top + 2, 16, 28, SHADOW)
    c.rect(x, top, 16, 30, METAL_D)
    c.rect(x, top, 16, 1, METAL_L)
    for i in range(5):
        y = top + 2 + i * 5
        c.rect(x + 2, y, 12, 4, METAL)
        c.rect(x + 3, y + 1, 6, 1, METAL_D)
        c.rect(x + 3, y + 2, 6, 1, METAL_D)
    c.rect(x + 1, floor_y - 2, 2, 2, METAL_D); c.rect(x + 13, floor_y - 2, 2, 2, METAL_D)


def beanbag(c, x, floor_y):
    """Puff roxo pra jogar videogame. 22x12."""
    col, dark = (124, 84, 176), (98, 64, 146)
    for dy in range(12):
        w = int(22 * (0.55 + 0.45 * min(1, dy / 6)))
        c.rect(x + (22 - w) // 2, floor_y - 12 + dy, w, 1, col if dy < 9 else dark)
    c.rect(x + 6, floor_y - 9, 8, 2, (150, 110, 200))
    controller(c, x + 6, floor_y - 10)


# ---------------------------------------------------------------- quarto em pé

def room():
    img = Image.open("fonte/room_bg_original.png").convert("RGB")
    c = Canvas(img)
    # tira a planta do chão e o quadro do fantasminha (vira escrivaninha + pôster)
    c.wall(118, 118, 62, 70)
    c.rect(118, 187, 62, 4, (78, 66, 92))   # rodapé por cima de onde era o vaso
    c.rect(118, 191, 62, 1, TOP)
    img.paste(Image.open("fonte/room_bg_original.png").convert("RGB").crop((472, 768, 720, 800)), (472, 768))
    c.rect(145, 192, 30, 1, (96, 66, 54))   # pé do vaso que sobrava na 1ª tábua
    # planta da prateleira de cima vira foguete; quadrinho vira cubo mágico + controle
    c.wall(144, 30, 22, 28)
    rocket_model(c, 150, 58)
    c.wall(114, 74, 20, 19)
    rubik(c, 117, 92)
    controller(c, 124, 92)
    space_poster(c, 128, 100)
    desk_with_pc(c, 118, 200)
    led_strip(c, 0, 180, 7)
    return img


def side(kind):
    img = Image.new("RGBA", (640, 1280), (0, 0, 0, 0))
    c = Canvas(img)
    if kind == "left":
        # Encostado no quarto (a imagem termina em x=160, colada no x=0 dele).
        led_strip(c, 0, 160, 7)
        bookshelf(c, 122, 198)
        beanbag(c, 94, 205)
    else:
        led_strip(c, 0, 160, 7)
        whiteboard(c, 8, 128)
        server_rack(c, 56, 199)
    return img


if __name__ == "__main__":
    room().save("room_bg.png")
    side("left").save("side_left.png")
    side("right").save("side_right.png")
    print("ok")
