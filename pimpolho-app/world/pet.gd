extends Node2D
class_name PimpolhoPet
## Gatinho fantasma de estimação do Pimpolho (escolhido por ele). Desenhado em
## código, sem arquivo de imagem, no mesmo estilo das NerdLights. A origem do nó
## fica nos pés do gatinho (por isso o y-sort do quarto já o põe na frente/atrás
## dos móveis).
##
## Vida simples: anda por aí, às vezes segue o Pimpolho, dorme na cama quando o
## Pimpolho dorme e reage ao toque (miado + pulinho). Tem uma só necessidade, a
## FOME (`food`, 100 = barriguinha cheia), que cai com o tempo; o Pimpolho dá
## comida quando percebe (e o toque do dono também alimenta um pouquinho).

## O que o Pimpolho "diz" sobre o gatinho — a Room liga isso ao balão do chat.
signal comentou(texto: String)

## Fome cai de 100 a 0 em ~11 minutos.
const FOOD_DECAY := 0.15
const FOOD_HUNGRY := 30.0
const FOOD_PECKISH := 60.0

var food := 80.0
var sleeping := false
## Gorrinho de Papai Noel (a Room liga na época de Natal; ver world/natal.gd).
var gorro := false

## Onde ele pode andar (a Room passa o mesmo retângulo do Pimpolho).
var area := Rect2(90.0, 720.0, 540.0, 400.0)
var pimpolho: Node2D
var state_machine: PimpolhoStateMachine

var _t := 0.0
var _think_in := 3.0
var _comment_in := 45.0
var _say := ""
var _say_left := 0.0
var _hop_y := 0.0
var _facing := 1.0
var _moving := false
var _move_tween: Tween
var _hop_tween: Tween

func _process(delta: float) -> void:
	_t += delta
	food = maxf(0.0, food - FOOD_DECAY * delta)
	_say_left = maxf(0.0, _say_left - delta)

	_sync_sleep()
	_think_in -= delta
	if _think_in <= 0.0:
		_think_in = randf_range(3.0, 7.0)
		think()
	_comment_in -= delta
	if _comment_in <= 0.0:
		_comment_in = randf_range(40.0, 80.0)
		comment()
	queue_redraw()

## Dorme quando o Pimpolho dorme e acorda junto com ele.
func _sync_sleep() -> void:
	var owner_sleeps := state_machine != null and state_machine.current_state == PimpolhoState.State.SLEEPING
	if owner_sleeps and not sleeping:
		sleeping = true
		var bed := _find_bed()
		# Em cima da cama, do lado do Pimpolho (ele desenha um pouco acima dos pés).
		var spot := bed.global_position + Vector2(75.0, 2.0) if bed != null else position
		_go(spot, 1.2)
	elif not owner_sleeps and sleeping:
		sleeping = false

func _find_bed() -> Node2D:
	for node in get_tree().get_nodes_in_group(InteractiveObject.GROUP):
		var obj := node as InteractiveObject
		if obj != null and obj.need == PimpolhoNeeds.Kind.ENERGY:
			return obj
	return null

## Decide o que fazer agora: seguir o Pimpolho, passear ou ficar quieto.
func think() -> void:
	if sleeping or _moving:
		return
	var roll := randf()
	if roll < 0.3 and pimpolho != null:
		_go(_clamped(pimpolho.position + Vector2(randf_range(-120.0, 120.0), randf_range(20.0, 60.0))))
	elif roll < 0.8:
		_go(Vector2(randf_range(area.position.x, area.end.x), randf_range(area.position.y, area.end.y)))

func _clamped(point: Vector2) -> Vector2:
	return Vector2(clampf(point.x, area.position.x, area.end.x), clampf(point.y, area.position.y, area.end.y))

func _go(target: Vector2, seconds := -1.0) -> void:
	if _move_tween != null and _move_tween.is_valid():
		_move_tween.kill()
	if absf(target.x - position.x) > 4.0:
		_facing = signf(target.x - position.x)
	if seconds < 0.0:
		seconds = maxf(0.4, position.distance_to(target) / 90.0)
	_moving = true
	_move_tween = create_tween()
	_move_tween.tween_property(self, "position", target, seconds)
	_move_tween.finished.connect(func(): _moving = false)

## Toque do dono: miado (ou ronco, se estiver dormindo) e pulinho. Carinho
## também enche um pouco a barriguinha.
func touch() -> void:
	food = minf(100.0, food + 15.0)
	_speak("zzz..." if sleeping else "miau!")
	hop()

## O Pimpolho (ou o dono) dá comida.
func feed(amount := 50.0) -> void:
	food = minf(100.0, food + amount)
	_speak("nham!")
	hop()

func hop() -> void:
	if _hop_tween != null and _hop_tween.is_valid():
		_hop_tween.kill()
	_hop_y = 0.0
	_hop_tween = create_tween()
	_hop_tween.tween_property(self, "_hop_y", -26.0, 0.12)
	_hop_tween.tween_property(self, "_hop_y", 0.0, 0.14)

## Texto curtinho sobre a cabeça do gatinho.
func _speak(text: String) -> void:
	_say = text
	_say_left = 1.8

## O Pimpolho comenta o estado do gatinho. Com fome, ele mesmo dá comida. Só fala
## quando está livre (não interrompe conversa nem sono).
func comment() -> void:
	if state_machine == null or state_machine.current_state != PimpolhoState.State.IDLE:
		return
	if food < FOOD_HUNGRY:
		comentou.emit("O gatinho tá com fome! Vou dar comida pra ele.")
		feed()
	elif food < FOOD_PECKISH:
		comentou.emit("Acho que o gatinho já tá querendo um petisco...")
	else:
		var frases := ["O gatinho tá quietinho e feliz.", "Olha o gatinho passeando!", "Meu gatinho fantasma é o mais fofo."]
		comentou.emit(frases[randi() % frases.size()])

func _draw() -> void:
	var bob := absf(sin(_t * 12.0)) * -3.0 if _moving else 0.0
	var lift := Vector2(0.0, -58.0 if sleeping else 0.0)
	var base := lift + Vector2(0.0, _hop_y + bob)
	var body := Color(0.92, 0.95, 1.0, 0.85)
	var shade := Color(0.7, 0.76, 0.9, 0.85)
	var s := _facing
	# Sombrinha no chão.
	draw_circle(Vector2(0, -2), 14.0, Color(0, 0, 0, 0.12))
	# Rabinho curvo atrás.
	draw_line(base + Vector2(-14.0 * s, -16.0), base + Vector2(-24.0 * s, -30.0 + sin(_t * 3.0) * 3.0), shade, 4.0)
	# Corpo de fantasma: cabeça redonda em cima, barra ondulada embaixo.
	draw_circle(base + Vector2(0, -26.0), 15.0, body)
	draw_rect(Rect2(base + Vector2(-15.0, -26.0), Vector2(30.0, 20.0)), body)
	for i in 3:
		draw_circle(base + Vector2(-10.0 + i * 10.0, -6.0), 5.0, body)
	# Orelhinhas de gato.
	draw_colored_polygon(PackedVector2Array([base + Vector2(-14, -34), base + Vector2(-12, -48), base + Vector2(-3, -39)]), body)
	draw_colored_polygon(PackedVector2Array([base + Vector2(14, -34), base + Vector2(12, -48), base + Vector2(3, -39)]), body)
	# Carinha: olhos fechadinhos dormindo, bolinhas acordado.
	var eye_y := -27.0
	if sleeping:
		draw_line(base + Vector2(-8, eye_y), base + Vector2(-3, eye_y), Color8(60, 60, 90), 2.0)
		draw_line(base + Vector2(3, eye_y), base + Vector2(8, eye_y), Color8(60, 60, 90), 2.0)
	else:
		draw_circle(base + Vector2(-6, eye_y), 2.5, Color8(40, 40, 70))
		draw_circle(base + Vector2(6, eye_y), 2.5, Color8(40, 40, 70))
	draw_circle(base + Vector2(0, -22.0), 1.8, Color8(240, 150, 170))
	# Gorrinho no alto da cabeça, entre as orelhas: o mesmo do Pimpolho, menor, virando
	# pro lado que o gatinho olha.
	var acima := 0.0
	if gorro:
		draw_set_transform(base + Vector2(0, -38), -0.15 * s, Vector2(0.6 * s, 0.6))
		PimpolhoNatal.desenhar_gorro(self)
		draw_set_transform(Vector2.ZERO)
		acima = -10.0
	# Balãozinho de texto (miau, nham, zzz) e, com fome, uma gotinha de preocupação.
	var font := ThemeDB.fallback_font
	if _say_left > 0.0:
		draw_string(font, base + Vector2(-24, -56 + acima), _say, HORIZONTAL_ALIGNMENT_CENTER, 48.0, 18, Color.WHITE)
	elif food < FOOD_HUNGRY and not sleeping:
		draw_string(font, base + Vector2(-8, -54 + acima), "?", HORIZONTAL_ALIGNMENT_CENTER, 16.0, 20, Color8(255, 200, 120))
