from PIL import Image, ImageDraw, ImageFilter, ImageChops
import os

BASE_W, BASE_H = 32, 40
SCALE = 4
FINAL_W, FINAL_H = BASE_W * SCALE, BASE_H * SCALE

BODY_COLOR = (246, 248, 251, 255)
OUTLINE_COLOR = (42, 46, 66, 255)
SHADOW_COLOR = (110, 120, 155, 65)
EYE_COLOR = (35, 38, 55, 255)
BLUSH_COLOR = (255, 175, 175, 130)
SPARK_COLOR = (255, 214, 120, 255)
MOUTH_OPEN_COLOR = (255, 154, 162, 255)
ANGER_COLOR = (224, 48, 64, 255)
TEAR_COLOR = (110, 180, 245, 255)
GLITCH_COLOR_A = (232, 64, 168, 255)
GLITCH_COLOR_B = (120, 90, 230, 255)

OUT_DIR = os.path.join(os.path.dirname(__file__), "..", "pimpolho-app", "pimpolho", "sprites", "expressions")
os.makedirs(OUT_DIR, exist_ok=True)

# Identidade visual v2: em vez de desenhar a silhueta programaticamente (a
# forma "cabeça + torso + 3 gomos" de antes), carregamos uma máscara extraída
# da referência que o Pedro mandou (fantasminha assimétrico, sem pernas) mais
# a marca interna em forma de gancho que aparece nela. Os dois PNGs já vêm
# recortados/redimensionados pra encaixar direto na grade 32x40 (ver
# tools/extract_body_from_reference.py, ou o histórico da sessão, pra como
# foram gerados a partir da imagem original). Preto (0) = fora do corpo,
# branco (255) = dentro — igual à convenção antiga de `body_mask()`.
ASSETS_DIR = os.path.join(os.path.dirname(__file__), "assets")
BODY_SILHOUETTE_PATH = os.path.join(ASSETS_DIR, "body_silhouette_mask.png")
BODY_HOOK_MARK_PATH = os.path.join(ASSETS_DIR, "body_hook_mark.png")


def body_mask():
    """Silhueta do Pimpolho (imagem L, 0/255) em resolucao base.

    Vem de um PNG (não é mais desenhada com primitivas) pra seguir fielmente
    o contorno assimétrico da referência nova."""
    return Image.open(BODY_SILHOUETTE_PATH).convert("L")


def base_body_canvas():
    mask = body_mask()
    dilated = mask.filter(ImageFilter.MaxFilter(3))

    canvas = Image.new("RGBA", (BASE_W, BASE_H), (0, 0, 0, 0))
    outline_rgba = Image.new("RGBA", (BASE_W, BASE_H), OUTLINE_COLOR)
    canvas.paste(outline_rgba, (0, 0), dilated)
    body_rgba = Image.new("RGBA", (BASE_W, BASE_H), BODY_COLOR)
    canvas.paste(body_rgba, (0, 0), mask)

    # Marca interna em "gancho" que a referência tem no corpo — mesma cor do
    # contorno, desenhada por cima do preenchimento. Já alinhada com a
    # silhueta (mesmo recorte/escala/offset na extração), então basta colar.
    hook_mask = Image.open(BODY_HOOK_MARK_PATH).convert("L")
    hook_rgba = Image.new("RGBA", (BASE_W, BASE_H), OUTLINE_COLOR)
    canvas.paste(hook_rgba, (0, 0), hook_mask)

    shadow_layer = Image.new("RGBA", (BASE_W, BASE_H), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow_layer)
    # sombra bem sutil por baixo da "barriga", longe do rosto - reposicionada
    # pra base mais afunilada da silhueta nova (antes ficava sob os 3 gomos).
    sd.ellipse([5, 28, 22, 39], fill=SHADOW_COLOR)
    shadow_alpha = ImageChops.multiply(shadow_layer.split()[3], mask)
    shadow_layer.putalpha(shadow_alpha)
    canvas = Image.alpha_composite(canvas, shadow_layer)
    return canvas


# Caixas fixas (mesma posicao em toda expressao, pro "piscar" cobrir certinho)
# Olhos ovais suaves (nem quadrados, nem fenda comprida demais) - mais perto
# da referencia (fantasminha classico, olhos pequenos e arredondados).
EYE_L = (9, 12, 13, 18)  # x0,y0,x1,y1
EYE_R = (18, 12, 22, 18)
MOUTH_X0, MOUTH_X1 = 12, 19
MOUTH_Y = 21  # ancora unica, logo abaixo dos olhos (que terminam em y=18)


def draw_dot_eyes(d):
    d.ellipse(EYE_L, fill=EYE_COLOR)
    d.ellipse(EYE_R, fill=EYE_COLOR)


def draw_happy_eyes(d):
    d.arc([EYE_L[0], EYE_L[1] + 2, EYE_L[2], EYE_L[3] + 3], 200, 340, fill=EYE_COLOR, width=2)
    d.arc([EYE_R[0], EYE_R[1] + 2, EYE_R[2], EYE_R[3] + 3], 200, 340, fill=EYE_COLOR, width=2)


def draw_sleepy_eyes(d):
    y = (EYE_L[1] + EYE_L[3]) // 2 + 1
    d.line([EYE_L[0], y, EYE_L[2], y], fill=EYE_COLOR, width=2)
    d.line([EYE_R[0], y, EYE_R[2], y], fill=EYE_COLOR, width=2)


def draw_focused_eyes(d):
    d.rectangle([EYE_L[0], EYE_L[1] + 2, EYE_L[2], EYE_L[3] - 1], fill=EYE_COLOR)
    d.rectangle([EYE_R[0], EYE_R[1] + 2, EYE_R[2], EYE_R[3] - 1], fill=EYE_COLOR)


## Olho "assustado": retangulo cheio e um pouco maior que a caixa padrao —
## bem mais solido que o antigo (elipse + brilho), pra casar com o susto
## "olhos arregalados" da referencia nova.
def draw_scared_eyes(d):
    d.rectangle([EYE_L[0] - 1, EYE_L[1] - 1, EYE_L[2] + 1, EYE_L[3] + 2], fill=EYE_COLOR)
    d.rectangle([EYE_R[0] - 1, EYE_R[1] - 1, EYE_R[2] + 1, EYE_R[3] + 2], fill=EYE_COLOR)


def draw_error_eyes(d):
    for box in (EYE_L, EYE_R):
        d.line([box[0], box[1], box[2], box[3]], fill=EYE_COLOR, width=2)
        d.line([box[0], box[3], box[2], box[1]], fill=EYE_COLOR, width=2)


def draw_annoyed_eyes(d):
    draw_dot_eyes(d)
    d.line([EYE_L[0] - 1, EYE_L[1] - 2, EYE_L[2] + 1, EYE_L[1] - 4], fill=EYE_COLOR, width=1)
    d.line([EYE_R[0] - 1, EYE_R[1] - 4, EYE_R[2] + 1, EYE_R[1] - 2], fill=EYE_COLOR, width=1)


## Olho em forma de "bandeirinha" (traço vertical + serifa no topo) — pra
## sobrancelha arqueada/preocupada da referência (fica parecido com um "1").
## `mirror=True` põe a serifa do outro lado, pra usar nos dois olhos do
## "sad" sem ficarem espelhados igual (sobrancelhas "fugindo" uma da outra).
def draw_flag_eye(d, box, mirror=False):
    x0, y0, x1, y1 = box
    xm = (x0 + x1) // 2
    d.rectangle([xm - 1, y0, xm, y1], fill=EYE_COLOR)
    if mirror:
        d.rectangle([xm, y0, x1, y0 + 1], fill=EYE_COLOR)
    else:
        d.rectangle([x0, y0, xm - 1, y0 + 1], fill=EYE_COLOR)


## "Confuso": um olho em bandeirinha (sobrancelha arqueada, tipo "?") e o
## outro normal — a assimetria é o que lê como confusão.
def draw_confused_eyes(d):
    draw_flag_eye(d, EYE_L)
    d.rectangle([EYE_R[0], EYE_R[1] + 1, EYE_R[2], EYE_R[3] - 1], fill=EYE_COLOR)


## "Triste": os dois olhos em bandeirinha, com as serifas apontando pra fora
## (sobrancelhas preocupadas "fugindo" uma da outra) — mais a lágrima de
## `add_tear`.
def draw_sad_eyes(d):
    draw_flag_eye(d, EYE_L, mirror=False)
    draw_flag_eye(d, EYE_R, mirror=True)


def draw_mouth(d, kind):
    # Todo mundo ancorado no mesmo MOUTH_Y, só varia a curvatura (+-2/3px) -
    # antes cada "kind" usava um arco com bbox diferente e algumas boca
    # acabavam desenhadas bem mais pra baixo (mais longe dos olhos) que
    # outras. Agora a distância olho-boca é sempre a mesma.
    x0, x1, y = MOUTH_X0, MOUTH_X1, MOUTH_Y
    xm = (x0 + x1) // 2
    if kind == "smile_small":
        d.line([(x0, y), (xm - 1, y + 2), (xm + 1, y + 2), (x1, y)], fill=EYE_COLOR, width=2)
    elif kind == "smile_big":
        d.line([(x0 - 1, y - 1), (xm - 1, y + 3), (xm + 1, y + 3), (x1 + 1, y - 1)], fill=EYE_COLOR, width=2)
    elif kind == "frown":
        d.line([(x0, y + 2), (xm - 1, y), (xm + 1, y), (x1, y + 2)], fill=EYE_COLOR, width=2)
    elif kind == "flat":
        d.line([(x0 + 1, y), (x1 - 1, y)], fill=EYE_COLOR, width=2)
    elif kind == "o":
        cy = y + 1
        d.ellipse([xm - 2, cy - 2, xm + 2, cy + 2], outline=EYE_COLOR, width=2)
    elif kind == "zigzag":
        # "glitch": segmentos iguais (dx=2), amplitude constante - simetrico.
        pts = [(xm - 4, y - 1), (xm - 2, y + 2), (xm, y - 1), (xm + 2, y + 2), (xm + 4, y - 1)]
        d.line(pts, fill=EYE_COLOR, width=2)
    elif kind == "wavy":
        # onda suave e simetrica (2 segmentos iguais), pra "confuso".
        pts = [(xm - 3, y + 1), (xm, y - 2), (xm + 3, y + 1)]
        d.line(pts, fill=EYE_COLOR, width=2)
    elif kind == "dash":
        # tracinho curto e neutro - "normal" nao esta nem sorrindo nem serio.
        d.line([(xm - 1, y), (xm + 1, y)], fill=EYE_COLOR, width=2)
    elif kind == "tongue_smile":
        # sorriso grande de boca aberta com a linguinha pra fora (referencia
        # "feliz"): reusa o arco do smile_big e so acrescenta o retangulinho
        # rosa por baixo, como se estivesse escapando do sorriso.
        d.line([(x0 - 1, y - 1), (xm - 1, y + 3), (xm + 1, y + 3), (x1 + 1, y - 1)], fill=EYE_COLOR, width=2)
        d.rectangle([xm - 1, y + 2, xm + 1, y + 5], fill=BLUSH_COLOR)
    elif kind == "open_scream":
        # boca bem aberta (susto/grito) - oval solida com um miolo rosa vivo
        # (cor opaca propria, MOUTH_OPEN_COLOR - o BLUSH_COLOR e semi-
        # transparente e ficava amarronzado em cima do contorno escuro).
        d.ellipse([xm - 3, y - 2, xm + 3, y + 4], fill=EYE_COLOR)
        d.ellipse([xm - 2, y - 1, xm + 2, y + 3], fill=MOUTH_OPEN_COLOR)


def add_blush(d):
    d.ellipse([EYE_L[0] - 2, EYE_L[3], EYE_L[0] + 1, EYE_L[3] + 3], fill=BLUSH_COLOR)
    d.ellipse([EYE_R[2] - 1, EYE_R[3], EYE_R[2] + 2, EYE_R[3] + 3], fill=BLUSH_COLOR)


def add_spark(img):
    d = ImageDraw.Draw(img)
    cx, cy = 26, 1
    d.line([cx - 3, cy, cx + 3, cy], fill=SPARK_COLOR, width=2)
    d.line([cx, cy - 3, cx, cy + 3], fill=SPARK_COLOR, width=2)


def add_zzz(img):
    d = ImageDraw.Draw(img)
    d.line([25, 1, 30, 1], fill=EYE_COLOR, width=2)
    d.line([30, 1, 25, 5], fill=EYE_COLOR, width=2)
    d.line([25, 5, 30, 5], fill=EYE_COLOR, width=2)


## Cruzinha vermelha de raiva (mesmo desenho do `add_spark`, só maior/mais
## grossa e vermelha) — canto superior direito, longe do rosto.
def add_anger_cross(img):
    d = ImageDraw.Draw(img)
    cx, cy = 26, 3
    d.line([cx - 3, cy, cx + 3, cy], fill=ANGER_COLOR, width=3)
    d.line([cx, cy - 3, cx, cy + 3], fill=ANGER_COLOR, width=3)


## Lagrima caindo do olho esquerdo - so um pinguinho (elipse) com uma pontinha
## triangular no topo, pra "triste" não depender só da sobrancelha.
def add_tear(d):
    x0 = EYE_L[0]
    y0 = EYE_L[3] + 1
    d.polygon([(x0, y0 + 1), (x0 + 2, y0 + 1), (x0 + 1, y0 - 1)], fill=TEAR_COLOR)
    d.ellipse([x0, y0 + 1, x0 + 2, y0 + 3], fill=TEAR_COLOR)


## Ruido de "glitch" - uns tracinhos magenta/roxo espalhados perto da borda,
## como estatica de tela quebrada, pro "error".
def add_glitch(img):
    d = ImageDraw.Draw(img)
    marks = [
        (27, 9, 3, GLITCH_COLOR_A), (29, 14, 2, GLITCH_COLOR_B),
        (28, 20, 3, GLITCH_COLOR_B), (30, 24, 2, GLITCH_COLOR_A),
        (27, 29, 3, GLITCH_COLOR_B), (1, 17, 4, GLITCH_COLOR_A),
        (0, 26, 3, GLITCH_COLOR_B),
    ]
    for x, y, length, color in marks:
        d.line([(x, y), (x + length, y)], fill=color, width=1)


EXPRESSIONS = {
    "normal": (draw_dot_eyes, "dash", None),
    "happy": (draw_happy_eyes, "tongue_smile", None),
    "confused": (draw_confused_eyes, "wavy", None),
    "proud": (draw_happy_eyes, "smile_small", "spark"),
    "annoyed": (draw_annoyed_eyes, "flat", "anger_cross"),
    "sad": (draw_sad_eyes, "frown", "tear"),
    "scared": (draw_scared_eyes, "open_scream", None),
    "sleepy": (draw_sleepy_eyes, "o", "zzz"),
    "focused": (draw_focused_eyes, "o", None),
    "error": (draw_error_eyes, "zigzag", "glitch"),
}

for name, (eyes_fn, mouth_kind, extra) in EXPRESSIONS.items():
    canvas = base_body_canvas()
    d = ImageDraw.Draw(canvas)
    eyes_fn(d)
    draw_mouth(d, mouth_kind)
    if extra == "blush":
        add_blush(d)
    elif extra == "spark":
        add_spark(canvas)
    elif extra == "zzz":
        add_zzz(canvas)
    elif extra == "anger_cross":
        add_anger_cross(canvas)
    elif extra == "tear":
        add_tear(d)
    elif extra == "glitch":
        add_glitch(canvas)

    final = canvas.resize((FINAL_W, FINAL_H), Image.NEAREST)
    final.save(os.path.join(OUT_DIR, f"pimpolho_{name}.png"))

print("Geradas", len(EXPRESSIONS), "expressoes em", OUT_DIR)
