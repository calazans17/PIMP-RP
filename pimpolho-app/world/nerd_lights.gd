extends Node2D
class_name PimpolhoNerdLights
## Luzinhas vivas do quarto nerd (a arte fixa vem de world/sprites/fonte/quarto_nerd.py):
## cursor piscando no monitor, fita RGB do PC mudando de cor e os LEDs do servidor
## (nas laterais, que aparecem com a tela deitada). Posições em px do mundo (arte x4).

const CURSOR := Rect2(524, 688, 4, 4)
const PC_RGB := Rect2(656, 724, 8, 64)
## LEDs do servidor: 5 gavetas na lateral direita (x = 720 + 67*4).
const RACK_X := 988.0
const RACK_Y := 688.0

var _t := 0.0

func _process(delta: float) -> void:
	_t += delta
	queue_redraw()

func _draw() -> void:
	if fmod(_t, 1.0) < 0.55:
		draw_rect(CURSOR, Color8(96, 224, 140))
	var hue := fmod(_t * 0.12, 1.0)
	draw_rect(Rect2(PC_RGB.position, Vector2(4, PC_RGB.size.y)), Color.from_hsv(hue, 0.55, 0.95))
	draw_rect(Rect2(PC_RGB.position + Vector2(4, 0), Vector2(4, PC_RGB.size.y)),
		Color.from_hsv(fmod(hue + 0.25, 1.0), 0.55, 0.95))
	for i in 5:
		# Cada gaveta pisca no seu ritmo (parece que o cérebro está pensando).
		var on := sin(_t * (2.0 + i * 0.7) + i) > 0.1
		draw_rect(Rect2(RACK_X, RACK_Y + i * 20.0, 4, 4), Color8(96, 224, 140) if on else Color8(40, 70, 52))
		draw_rect(Rect2(RACK_X + 8.0, RACK_Y + i * 20.0, 4, 4),
			Color8(244, 170, 84) if sin(_t * 1.3 + i * 2.0) > 0.6 else Color8(80, 60, 40))
