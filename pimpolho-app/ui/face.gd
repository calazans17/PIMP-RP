extends CanvasLayer
class_name PimpolhoFace
## Modo rosto (inspirado em robozinhos de mesa tipo Looi): a tela inteira vira o rosto
## do Pimpolho, dois olhos grandes e brilhantes que piscam, olham em volta e mudam com
## a emoção e o estado (ouvindo, pensando, falando, dormindo). Pensado pro tablet na
## estante. Tudo desenhado em código: chega pelo pacote de atualização, sem APK novo.
##
## Liga/desliga: botão "Rosto" no canto, /rosto on|off, ou pedindo pra ele (comando_app
## rosto_ligar / rosto_desligar). Fica salvo em user://rosto.cfg.

signal toggled(on: bool)
## Tocou no rosto (o chat responde com um bipezinho).
signal poked

const CONFIG_PATH := "user://rosto.cfg"
const BACKGROUND := Color(0.025, 0.03, 0.06)
const EYE_COLOR := Color(0.8, 0.94, 1.0)
const GLOW_COLOR := Color(0.42, 0.72, 1.0, 0.55)
const LISTEN_GLOW := Color(0.62, 0.5, 1.0, 0.7)
const ERROR_COLOR := Color(1.0, 0.45, 0.45)
const BLUSH := Color(1.0, 0.55, 0.75, 0.5)
## Olho base (no espaço de 720 de largura; escala com a tela).
const EYE_SIZE := Vector2(150, 190)
const EYE_GAP := 230.0

var pimpolho: Node
var state_machine: PimpolhoStateMachine
var voice: PimpolhoVoice
## Algo que diz se o microfone está ouvindo alguém falar agora (modo ouvinte).
var hearing: Callable = func(): return false

var enabled := false
var _canvas: Control
var _time := 0.0
## Parâmetros atuais (vão "andando" até o alvo: as expressões se transformam suave).
var _p := {}
var _look := Vector2.ZERO
var _look_target := Vector2.ZERO
var _next_glance := 1.0
var _blink := 0.0        # 0 aberto, 1 fechado
var _next_blink := 2.5
var _poke_until := 0.0

func _ready() -> void:
	layer = 4  # abaixo do chat (5): balão e barra ficam por cima do rosto
	_canvas = Control.new()
	_canvas.set_anchors_preset(Control.PRESET_FULL_RECT)
	_canvas.mouse_filter = Control.MOUSE_FILTER_STOP
	_canvas.draw.connect(_draw_face)
	_canvas.gui_input.connect(_on_input)
	add_child(_canvas)
	_p = target_for(PimpolhoState.State.IDLE, PimpolhoEmotion.Emotion.NORMAL)
	var cfg := ConfigFile.new()
	set_enabled(cfg.load(CONFIG_PATH) == OK and bool(cfg.get_value("rosto", "ligado", false)), false)

func set_enabled(on: bool, save := true) -> void:
	enabled = on
	visible = on
	if save:
		var cfg := ConfigFile.new()
		cfg.load(CONFIG_PATH)
		cfg.set_value("rosto", "ligado", on)
		cfg.save(CONFIG_PATH)
	toggled.emit(on)

## O alvo de cada parâmetro pra um estado + emoção. Conta pura (testável).
## size: tamanho do olho (x1); lid: pálpebra de cima (0 aberto, 1 fechado);
## tilt: inclinação da pálpebra (+ bravo, - triste); smile: "^^" de baixo (0..1);
## look: pra onde olha (-1..1); squash: olho esquerdo menor (confuso); blush: bochecha.
static func target_for(state: int, emotion: int) -> Dictionary:
	var t := {"size": 1.0, "lid": 0.0, "tilt": 0.0, "smile": 0.0, "look": Vector2.ZERO,
		"squash": 0.0, "blush": 0.0, "glow": 1.0, "error": 0.0, "shake": 0.0}
	match emotion:
		PimpolhoEmotion.Emotion.HAPPY:
			t["smile"] = 0.6
			t["blush"] = 1.0
		PimpolhoEmotion.Emotion.PROUD:
			t["smile"] = 0.35
			t["lid"] = 0.3
			t["blush"] = 0.6
		PimpolhoEmotion.Emotion.CONFUSED:
			t["squash"] = 0.45
			t["look"] = Vector2(0.3, -0.2)
		PimpolhoEmotion.Emotion.ANNOYED:
			t["lid"] = 0.35
			t["tilt"] = 1.0
		PimpolhoEmotion.Emotion.SAD:
			t["lid"] = 0.3
			t["tilt"] = -1.0
			t["look"] = Vector2(0.0, 0.5)
		PimpolhoEmotion.Emotion.SCARED:
			t["size"] = 0.72
			t["shake"] = 1.0
		PimpolhoEmotion.Emotion.SLEEPY:
			t["lid"] = 0.6
		PimpolhoEmotion.Emotion.FOCUSED:
			t["lid"] = 0.42
		PimpolhoEmotion.Emotion.ERROR:
			t["error"] = 1.0
	match state:
		PimpolhoState.State.LISTENING:
			t["size"] *= 1.08
			t["glow"] = 1.6
			t["look"] = Vector2.ZERO
		PimpolhoState.State.THINKING:
			t["look"] = Vector2(0.55, -0.6)
			t["lid"] = maxf(t["lid"], 0.15)
		PimpolhoState.State.SLEEPING:
			t["lid"] = 1.0
			t["smile"] = 0.0
			t["glow"] = 0.4
	return t

func _process(delta: float) -> void:
	if not enabled:
		return
	_time += delta
	var state: int = state_machine.current_state if state_machine != null else PimpolhoState.State.IDLE
	var emotion: int = pimpolho.current_emotion if pimpolho != null and "current_emotion" in pimpolho \
		else PimpolhoEmotion.Emotion.NORMAL
	if _time < _poke_until:
		emotion = PimpolhoEmotion.Emotion.HAPPY
	var target := target_for(state, emotion)
	if hearing.call():
		target["glow"] = maxf(target["glow"], 1.6)
		target["size"] *= 1.05
	var k := clampf(delta * 9.0, 0.0, 1.0)
	for key in target:
		_p[key] = lerp(_p[key], target[key], k)
	_update_eyes_life(delta, state, target["look"])
	_canvas.queue_redraw()

## Piscar e olhar em volta sozinho (o "vivo" do rosto). Pensando/triste, segue o alvo fixo.
func _update_eyes_life(delta: float, state: int, fixed_look: Vector2) -> void:
	_next_blink -= delta
	if _next_blink <= 0.0 and state != PimpolhoState.State.SLEEPING:
		_blink = 1.0
		_next_blink = randf_range(2.0, 5.5)
	_blink = maxf(_blink - delta * 7.0, 0.0)
	_next_glance -= delta
	if fixed_look != Vector2.ZERO:
		_look_target = fixed_look
	elif _next_glance <= 0.0:
		_next_glance = randf_range(1.2, 3.5)
		_look_target = Vector2(randf_range(-0.6, 0.6), randf_range(-0.35, 0.35)) if randf() < 0.65 else Vector2.ZERO
	# Olhar anda rápido (sacada), como olho de verdade.
	_look = _look.lerp(_look_target, clampf(delta * 14.0, 0.0, 1.0))

func _on_input(event: InputEvent) -> void:
	if event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		var size := _canvas.size
		_look_target = Vector2(clampf((event.position.x / size.x - 0.5) * 2.0, -1, 1),
			clampf((event.position.y / size.y - 0.45) * 2.0, -1, 1))
		_next_glance = 1.5
		_poke_until = _time + 1.6
		poked.emit()

# --- desenho -------------------------------------------------------------------

func _draw_face() -> void:
	var size := _canvas.size
	_canvas.draw_rect(Rect2(Vector2.ZERO, size), BACKGROUND)
	# Escala: o rosto ocupa bem a tela, em pé ou deitado.
	var unit := minf(size.x / 540.0, size.y / 620.0)
	var center := Vector2(size.x / 2.0, size.y * 0.42)
	var speaking := voice != null and voice.is_busy()
	var bounce := sin(_time * 14.0) * 0.06 if speaking else 0.0
	var breath := sin(_time * 1.6) * 0.015
	var shake := Vector2(randf_range(-3, 3), randf_range(-3, 3)) * float(_p["shake"]) * unit
	var look := Vector2(_look.x * 70.0, _look.y * 50.0) * unit
	for side in [-1, 1]:
		var eye_size: Vector2 = EYE_SIZE * float(_p["size"]) * unit * (1.0 + breath)
		eye_size.y *= 1.0 + bounce
		if side == -1:
			eye_size *= 1.0 - float(_p["squash"])
		var eye_center: Vector2 = center + Vector2(side * EYE_GAP / 2.0 * unit, 0) + look + shake
		_draw_eye(eye_center, eye_size, side, unit)
		if float(_p["blush"]) > 0.02:
			var cheek := eye_center + Vector2(side * eye_size.x * 0.55, eye_size.y * 0.62)
			var blush := BLUSH
			blush.a *= float(_p["blush"])
			_canvas.draw_circle(cheek, 26.0 * unit, blush)
	if state_machine != null and state_machine.current_state == PimpolhoState.State.THINKING:
		_draw_thinking_dots(center + Vector2(0, 170 * unit), unit)
	if state_machine != null and state_machine.current_state == PimpolhoState.State.SLEEPING:
		_draw_zzz(center + Vector2(200 * unit, -150 * unit), unit)

func _draw_eye(c: Vector2, size: Vector2, side: int, unit: float) -> void:
	var color := EYE_COLOR.lerp(ERROR_COLOR, float(_p["error"]))
	var glow := LISTEN_GLOW if float(_p["glow"]) > 1.3 else GLOW_COLOR
	glow = glow.lerp(ERROR_COLOR, float(_p["error"]))
	var lid := clampf(maxf(float(_p["lid"]), _blink), 0.0, 1.0)
	var shapes := eye_shapes(c, size, side, lid, float(_p["tilt"]), float(_p["smile"]))
	if shapes.is_empty():
		# Fechado: um arquinho (dormindo / piscando).
		var points := PackedVector2Array()
		for i in 13:
			var a := PI * (0.15 + 0.7 * i / 12.0)
			points.append(c + Vector2(cos(a) * size.x * 0.5, sin(a) * size.y * 0.12))
		_canvas.draw_polyline(points, color.darkened(0.15), 7.0 * unit, true)
		return
	# Brilho: o mesmo formato, cada vez maior e mais transparente (segue o recorte do olho).
	var strength := clampf(float(_p["glow"]), 0.3, 1.8)
	for poly in shapes:
		for step in range(4, 0, -1):
			var grown := Geometry2D.offset_polygon(poly, step * 9.0 * unit * strength, Geometry2D.JOIN_ROUND)
			for g in grown:
				_canvas.draw_colored_polygon(g, Color(glow.r, glow.g, glow.b, glow.a * 0.22 * strength / step))
	for poly in shapes:
		_canvas.draw_colored_polygon(poly, color)
		var outline := poly.duplicate()
		outline.append(poly[0])
		_canvas.draw_polyline(outline, color, 2.0, true)  # borda lisa (o polígono sozinho fica serrilhado)

## O olho como polígono: retângulo bem arredondado, menos a pálpebra de cima (que desce
## e inclina: bravo/triste) e menos um círculo por baixo (o "^^" de feliz). Vazio = fechado.
static func eye_shapes(c: Vector2, size: Vector2, side: int, lid: float, tilt: float, smile: float) -> Array[PackedVector2Array]:
	var result: Array[PackedVector2Array] = []
	if lid > 0.95:
		return result
	var rect := Rect2(c - size / 2.0, size)
	var radius := minf(size.x, size.y) * 0.38
	var eye := PackedVector2Array()
	for corner in [[rect.end.x - radius, rect.end.y - radius, 0.0], [rect.position.x + radius, rect.end.y - radius, 0.5],
			[rect.position.x + radius, rect.position.y + radius, 1.0], [rect.end.x - radius, rect.position.y + radius, 1.5]]:
		for i in 9:
			var a: float = (corner[2] + 0.5 * i / 8.0) * PI
			eye.append(Vector2(corner[0], corner[1]) + Vector2(cos(a), sin(a)) * radius)
	result.append(eye)
	var cuts: Array[PackedVector2Array] = []
	if lid > 0.01:
		var drop := size.y * lid
		# Bravo (tilt +): a pálpebra desce do lado de dentro (perto do nariz); triste (-): do lado de fora.
		var inner := tilt * size.y * 0.28
		var pad := size.x
		var y_in := rect.position.y + drop + inner
		var y_out := rect.position.y + drop - inner
		var x_in := c.x - side * (size.x / 2.0 + pad)
		var x_out := c.x + side * (size.x / 2.0 + pad)
		cuts.append(PackedVector2Array([Vector2(x_in, rect.position.y - size.y), Vector2(x_out, rect.position.y - size.y),
			Vector2(x_out, y_out), Vector2(x_in, y_in)]))
	if smile > 0.02:
		var r := size.x * 0.85
		var center := Vector2(c.x, rect.end.y + r - size.y * smile * 0.9)
		var circle := PackedVector2Array()
		for i in 40:
			circle.append(center + Vector2(cos(TAU * i / 40.0), sin(TAU * i / 40.0)) * r)
		cuts.append(circle)
	for cut in cuts:
		var next: Array[PackedVector2Array] = []
		for poly in result:
			for piece in Geometry2D.clip_polygons(poly, cut):
				if not Geometry2D.is_polygon_clockwise(piece):  # buraco: não acontece aqui, mas por garantia
					next.append(piece)
		result = next
	return result

func _draw_thinking_dots(at: Vector2, unit: float) -> void:
	for i in 3:
		var phase := sin(_time * 5.0 - i * 0.8)
		_canvas.draw_circle(at + Vector2((i - 1) * 34.0 * unit, -maxf(phase, 0.0) * 12.0 * unit),
			9.0 * unit, Color(EYE_COLOR, 0.5 + 0.4 * maxf(phase, 0.0)))

func _draw_zzz(at: Vector2, unit: float) -> void:
	var font := ThemeDB.fallback_font
	for i in 3:
		var t := fmod(_time * 0.5 + i / 3.0, 1.0)
		var pos := at + Vector2(t * 40.0, -t * 90.0) * unit
		_canvas.draw_string(font, pos, "z", HORIZONTAL_ALIGNMENT_LEFT, -1, int((26 + i * 8) * unit),
			Color(EYE_COLOR, 1.0 - t))
