extends Node2D
class_name PimpolhoRoomSides
## Mais parede e piso dos lados do quarto, pra tela deitada (tablet) não ter faixa
## vazia (os móveis nerd vêm em side_left/right.png), e mais piso EMBAIXO do quarto, pro
## celular comprido (20:9) em pé não ter uma faixa marrom lisa entre o quarto e a barra. Desenhado em código com as mesmas cores e medidas do room_bg.png: listras
## da parede a cada 32 px, rodapé, tábuas de 36 px com emendas espalhadas.

const ROOM_WIDTH := 720.0
const SIDE := 1200.0
const BOTTOM := 2800.0

const TOP_BAND := Color8(38, 43, 72)
const WALL_LIGHT := Color8(53, 60, 96)
const WALL_DARK := Color8(48, 54, 88)
const TRIM := Color8(78, 66, 92)
const PLANK_A := Color8(96, 66, 54)
const PLANK_B := Color8(106, 74, 60)
const JOINT := Color8(74, 50, 42)

const LEFT_DECOR := preload("res://world/sprites/side_left.png")
const RIGHT_DECOR := preload("res://world/sprites/side_right.png")

func _ready() -> void:
	# Decoração nerd por cima da parede/piso desenhados: estante + puff à esquerda,
	# quadro branco + servidor à direita.
	for pair in [[LEFT_DECOR, -float(LEFT_DECOR.get_width())], [RIGHT_DECOR, ROOM_WIDTH]]:
		var sprite := Sprite2D.new()
		sprite.texture = pair[0]
		sprite.centered = false
		sprite.position = Vector2(pair[1], 0)
		add_child(sprite)

const ROOM_HEIGHT := 1280.0

func _draw() -> void:
	_draw_side(-SIDE)
	_draw_side(ROOM_WIDTH)
	# Embaixo do quarto: as tábuas continuam no mesmo ritmo da arte (que termina em 1280).
	_draw_planks(0.0, ROOM_WIDTH, ROOM_HEIGHT)

func _draw_side(x0: float) -> void:
	var x1 := x0 + SIDE
	draw_rect(Rect2(x0, 0, SIDE, 24), TOP_BAND)
	draw_rect(Rect2(x0, 24, SIDE, 724), WALL_LIGHT)
	# Listra escura de 20 px começando em x ≡ 12 (mod 32), igual à arte.
	var x := floorf((x0 - 12.0) / 32.0) * 32.0 + 12.0
	while x < x1:
		var a := maxf(x, x0)
		var b := minf(x + 20.0, x1)
		if b > a:
			draw_rect(Rect2(a, 24, b - a, 724), WALL_DARK)
		x += 32.0
	draw_rect(Rect2(x0, 748, SIDE, 16), TRIM)
	draw_rect(Rect2(x0, 764, SIDE, 4), TOP_BAND)
	# Tábuas: a 1ª (768-796) tem 28 px; depois emenda de 4 px e tábua de 32, alternando a cor.
	draw_rect(Rect2(x0, 768, SIDE, 28), PLANK_A)
	_draw_seams(x0, x1, 768.0, 28.0, 0)
	_draw_planks(x0, x1, 796.0)

## Fileiras de tábua de y_min até BOTTOM, sempre no mesmo ritmo (emenda em 796 + 36k):
## cortadas em y_min, encaixam com a arte e com as laterais.
func _draw_planks(x0: float, x1: float, y_min: float) -> void:
	var row := 1
	var y := 796.0
	while y < BOTTOM:
		if y + 36.0 > y_min:
			var top := maxf(y, y_min)
			if y + 4.0 > top:
				draw_rect(Rect2(x0, top, x1 - x0, y + 4.0 - top), JOINT)
			var plank_top := maxf(y + 4.0, y_min)
			draw_rect(Rect2(x0, plank_top, x1 - x0, y + 36.0 - plank_top), PLANK_B if row % 2 == 1 else PLANK_A)
			if plank_top == y + 4.0:
				_draw_seams(x0, x1, y + 4.0, 32.0, row)
		y += 36.0
		row += 1

## Emendas das tábuas em lugares "aleatórios" mas fixos (mesmo desenho sempre).
func _draw_seams(x0: float, x1: float, y: float, height: float, row: int) -> void:
	var jx := x0 + float((row * 97) % 140)
	while jx < x1:
		draw_rect(Rect2(jx, y, 4, height), JOINT)
		jx += 150.0 + float(posmod(row * 53 + int(jx), 60))
