extends CharacterBody2D
## Corpo visual do Pimpolho.
##
## Duas camadas de "animação por código" (Tween) em cima de sprites estáticos:
## a flutuação contínua (sempre ativa, só pra ele nunca parecer uma imagem
## parada) e um conjunto de gestos avulsos — piscar, olhar de lado, bocejar,
## etc. Este script só sabe COMO fazer cada gesto; a decisão de QUANDO e COM
## QUE FREQUÊNCIA disparar cada um mora inteiramente em
## `pimpolho/life/life_controller.gd` (Life System v0.1). Separar assim evita
## misturar "visual" com "comportamento" — dois motivos bem diferentes pra
## mudar o código no futuro.

const EXPRESSIONS_DIR := "res://pimpolho/sprites/expressions/"

## Velocidade do deslizar horizontal (pixels/segundo) quando o LifeController
## decide que é hora de mudar de lugar (gesto "wander").
@export var walk_speed := 42.0

@onready var sprite: Sprite2D = $Sprite2D
@onready var eyelid_l: Polygon2D = $Sprite2D/EyelidL
@onready var eyelid_r: Polygon2D = $Sprite2D/EyelidR
@onready var hat: Node2D = $Sprite2D/Chapeu
@onready var voice_playback: AudioStreamPlayer2D = $VoicePlayback
@onready var state_machine: PimpolhoStateMachine = $StateMachine

var current_emotion: PimpolhoEmotion.Emotion = PimpolhoEmotion.Emotion.NORMAL

var _base_sprite_y: float
var _base_rotation: float
var _expression_textures: Dictionary = {}

## Posição local "normal" (sem espelhar) das pálpebras, capturada uma vez em
## `_ready()`. Precisamos disso porque `sprite.flip_h` só espelha os PIXELS
## da textura - EyelidL/EyelidR são nós-filho à parte, então quando ele vira
## de lado essas posições têm que ser espelhadas manualmente (ver `_turn`),
## senão a pálpebra fica cobrindo o lugar errado do rosto.
var _eyelid_l_base_x: float
var _eyelid_r_base_x: float

var _float_tween: Tween
var _look_tween: Tween
var _walk_tween: Tween
var _walk_bob_tween: Tween
var _float_y_tween: Tween
var _settle_tween: Tween
var _emotion_suggestion_id: int = 0

## Verdadeiro do início de `walk_to` até ele chegar. Gestos que mexem nas
## mesmas propriedades do balanço de andar (`position:y` do sprite,
## `rotation_degrees`) checam essa flag e desistem em vez de competir com o
## tween do andar - sem isso, um "float_shift" ou "look_left" escolhido pelo
## LifeController no meio de um "wander" brigaria com o balanço pela mesma
## propriedade e o resultado visual ficaria tremido.
var _is_walking: bool = false

## Verdadeiro enquanto a "pose de dormir" (ver `_enter_sleep_pose`) está
## ativa — guardado pra saber, quando o estado muda DE Sleeping pra qualquer
## outro (Idle direto, ou Listening se alguém aparecer no meio do sono), que
## precisa "levantar" visualmente (`_exit_sleep_pose`) antes de continuar.
## Puramente visual: não acopla nada daqui ao Decision System — quem decide
## dormir continua sendo só o LifeController/StateMachine; este script só
## REAGE à troca de estado, do mesmo jeito que já reage pra escolher a
## expressão (ver `_on_state_changed`).
var _is_sleeping_pose: bool = false
var _sleep_tween: Tween

## Mesma ideia da pose de dormir, só que pra "brincando" (Fase 3, 21/10/2026
## — ver `start_playing`/`stop_playing`). Diferente do sono, isso NÃO reage a
## uma troca de `PimpolhoState` (brincar não tem estado próprio, ele continua
## IDLE o tempo todo — ver nota em life_controller.gd sobre
## `_traveling_to_object`); por isso o EXECUTOR (life_controller.gd, não o
## Decision System) chama `start_playing()`/`stop_playing()` direto, do
## mesmo jeito que já chama `yawn()`/`blink()`/etc. pra outros gestos.
var _is_playing_pose: bool = false
var _play_tween: Tween

func _ready() -> void:
	_load_expressions()
	set_emotion(PimpolhoStateEmotionDefaults.for_state(state_machine.current_state))

	_base_sprite_y = sprite.position.y
	_base_rotation = sprite.rotation_degrees
	_eyelid_l_base_x = eyelid_l.position.x
	_eyelid_r_base_x = eyelid_r.position.x
	_start_float_loop()

	state_machine.state_changed.connect(_on_state_changed)

func _load_expressions() -> void:
	for emotion in PimpolhoEmotion.FILE_NAMES:
		var path: String = EXPRESSIONS_DIR + PimpolhoEmotion.FILE_NAMES[emotion]
		var tex := load(path)
		if tex != null:
			_expression_textures[emotion] = tex
		else:
			push_warning("Não achei a expressão: %s" % path)

## Troca a expressão do rosto do Pimpolho (ver core/state/pimpolho_emotions.gd).
## Qualquer troca "definitiva" passa por aqui — inclusive a que o mapeamento
## de estado dispara em `_on_state_changed`. Por isso ela invalida qualquer
## sugestão temporária pendente (`_emotion_suggestion_id`): sem isso, um
## `yawn()` que ainda não tinha terminado de reverter poderia, alguns
## segundos depois, sobrescrever a expressão certa que uma troca de estado
## mais recente já tinha colocado.
func set_emotion(emotion: PimpolhoEmotion.Emotion) -> void:
	current_emotion = emotion
	_emotion_suggestion_id += 1
	if _expression_textures.has(emotion):
		sprite.texture = _expression_textures[emotion]

func _start_float_loop() -> void:
	_float_tween = create_tween().set_loops()
	_float_tween.tween_property(sprite, "position:y", _base_sprite_y - 6.0, 1.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_float_tween.tween_property(sprite, "position:y", _base_sprite_y, 1.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

func _on_state_changed(new_state: PimpolhoState.State) -> void:
	# Life System v0.2: todo estado novo sugere uma emoção padrão (ver
	# core/state/pimpolho_state_emotion_defaults.gd). Isso NÃO acopla emoção
	# a estado de verdade — é só o fallback de hoje, isolado num mapeamento
	# de dados; qualquer coisa (LifeController, e futuramente o Core) ainda
	# pode chamar `set_emotion`/`suggest_emotion_temporarily` por cima disso
	# a qualquer momento, sem precisar mexer aqui.
	set_emotion(PimpolhoStateEmotionDefaults.for_state(new_state))

	# Revisão visual (20/10/2026): além da expressão, o estado Sleeping agora
	# também muda a POSE do corpo (deitado) — ver `_enter_sleep_pose`. Isso
	# reage à troca de estado do mesmo jeito que a linha de cima já fazia pra
	# emoção; o Decision System continua sem saber que isso existe, só decide
	# "dormir" (muda o estado) — quem representa visualmente essa decisão é
	# só este script.
	if new_state == PimpolhoState.State.SLEEPING:
		_enter_sleep_pose()
	elif _is_sleeping_pose:
		_exit_sleep_pose()

## Toca de volta um áudio (ex: a última gravação de voz) pela "boca" do Pimpolho.
func play_recorded_voice(stream: AudioStream) -> void:
	voice_playback.stream = stream
	voice_playback.play()

## Cama onde ele vai dormir (o life_controller avisa antes de mudar pra
## Sleeping). Com cama: fica sentadinho no colchão, com o cobertor da cama
## por cima do corpo. Sem cama (dormiu onde estava): deita de lado no chão.
var sleeping_bed: Node2D = null

## Escurece o quarto enquanto ele dorme (só o quarto: chat e HUD ficam claros).
var _night: CanvasModulate
var _night_tween: Tween
var _zzz_timer: Timer
var _shuffle_timer: Timer
var _shuffle_side := false
const NIGHT_COLOR := Color(0.55, 0.58, 0.78)

## Dormir: para os outros balanços (que brigam pelas mesmas propriedades do
## sprite), se ajeita na cama, puxa o cobertor, apaga a luz e começa a
## respirar devagar. "Z"s sobem da cabeça e de vez em quando ele se mexe no
## sono. A expressão (Sonolento) vem de `_on_state_changed`.
func _enter_sleep_pose() -> void:
	if _is_sleeping_pose:
		return
	_is_sleeping_pose = true
	for t in [_float_tween, _walk_bob_tween, _look_tween, _settle_tween, _play_tween, _sleep_tween]:
		if t != null and t.is_valid():
			t.kill()
	_is_playing_pose = false
	var in_bed := sleeping_bed != null and is_instance_valid(sleeping_bed)
	_sleep_tween = create_tween()
	_sleep_tween.set_parallel(true)
	if in_bed:
		# Sentadinho no colchão, cabeça pendendo pro travesseiro.
		_sleep_tween.tween_property(sprite, "rotation_degrees", _base_rotation - 8.0, 0.5)\
			.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
		_sleep_tween.tween_property(sprite, "position:y", _base_sprite_y + 4.0, 0.5)\
			.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
		_sleep_tween.tween_property(sprite, "scale", Vector2(0.82, 0.82), 0.5)\
			.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
		if sleeping_bed.has_method("set_covered"):
			sleeping_bed.set_covered(true)
	else:
		# Sem cama: deita de lado onde estiver.
		_sleep_tween.tween_property(sprite, "rotation_degrees", _base_rotation - 80.0, 0.5)\
			.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
		_sleep_tween.tween_property(sprite, "position:y", _base_sprite_y + 24.0, 0.5)\
			.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_sleep_tween.chain().tween_callback(_start_sleep_breathing)
	_set_night(true)
	_start_sleep_timers()

## Respiração lenta: o corpo "enche" e "esvazia" (escala) e sobe um tiquinho.
func _start_sleep_breathing() -> void:
	if not _is_sleeping_pose:
		return
	var base := sprite.scale
	var y := sprite.position.y
	_sleep_tween = create_tween().set_loops()
	_sleep_tween.tween_property(sprite, "scale", base * Vector2(1.03, 0.95), 1.8)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_sleep_tween.parallel().tween_property(sprite, "position:y", y + 2.0, 1.8)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_sleep_tween.tween_property(sprite, "scale", base, 1.8)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_sleep_tween.parallel().tween_property(sprite, "position:y", y, 1.8)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

func _start_sleep_timers() -> void:
	if _zzz_timer == null:
		_zzz_timer = Timer.new()
		_zzz_timer.wait_time = 1.7
		_zzz_timer.timeout.connect(_spawn_z)
		add_child(_zzz_timer)
		_shuffle_timer = Timer.new()
		_shuffle_timer.one_shot = true
		_shuffle_timer.timeout.connect(_sleep_shuffle)
		add_child(_shuffle_timer)
	_zzz_timer.start()
	_shuffle_timer.start(randf_range(7.0, 12.0))
	_spawn_z()

func _stop_sleep_timers() -> void:
	if _zzz_timer != null:
		_zzz_timer.stop()
		_shuffle_timer.stop()

## Um "z" que sobe da cabeça balançando, cresce e some.
func _spawn_z() -> void:
	if not _is_sleeping_pose:
		return
	var z := Label.new()
	z.text = "z" if randf() < 0.6 else "Z"
	z.add_theme_font_size_override("font_size", 34)
	z.add_theme_color_override("font_color", Color(1.0, 1.0, 1.0))
	z.add_theme_color_override("font_outline_color", Color(0.12, 0.12, 0.25))
	z.add_theme_constant_override("outline_size", 6)
	z.z_index = 5
	var dir := -1.0 if sprite.flip_h else 1.0
	z.position = Vector2(dir * 18.0 - 8.0, -64.0)
	z.scale = Vector2(0.6, 0.6)
	z.modulate.a = 0.0
	add_child(z)
	var t := create_tween().set_parallel(true)
	t.tween_property(z, "position", z.position + Vector2(dir * randf_range(22.0, 40.0), -70.0), 2.6)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	t.tween_property(z, "scale", Vector2(1.2, 1.2), 2.6)
	t.tween_property(z, "rotation_degrees", dir * randf_range(-15.0, 15.0), 2.6)
	t.tween_property(z, "modulate:a", 1.0, 0.5)
	t.chain().tween_property(z, "modulate:a", 0.0, 0.6)
	t.chain().tween_callback(z.queue_free)

## Mexidinha no sono: vira pro outro lado devagar, se aconchega e volta a respirar.
func _sleep_shuffle() -> void:
	if not _is_sleeping_pose:
		return
	if _sleep_tween != null and _sleep_tween.is_valid():
		_sleep_tween.kill()
	var in_bed := sleeping_bed != null and is_instance_valid(sleeping_bed)
	var base_scale := Vector2(0.82, 0.82) if in_bed else Vector2.ONE
	var lean := (-8.0 if in_bed else -80.0)
	_shuffle_side = not _shuffle_side
	var other := (14.0 if _shuffle_side else 0.0) if in_bed else (6.0 if _shuffle_side else 0.0)
	var t := create_tween()
	t.tween_property(sprite, "scale", base_scale * Vector2(1.08, 0.9), 0.25)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	t.parallel().tween_property(sprite, "rotation_degrees", _base_rotation + lean + other, 0.6)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	t.tween_property(sprite, "scale", base_scale, 0.35)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_sleep_tween = t
	t.finished.connect(func():
		_start_sleep_breathing()
		_shuffle_timer.start(randf_range(8.0, 14.0)))

func _set_night(on: bool) -> void:
	if _night == null:
		_night = CanvasModulate.new()
		_night.color = Color.WHITE
		get_parent().add_child.call_deferred(_night)
	if _night_tween != null and _night_tween.is_valid():
		_night_tween.kill()
	_night_tween = create_tween()
	_night_tween.tween_property(_night, "color", NIGHT_COLOR if on else Color.WHITE, 1.5 if on else 0.8)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

## Acordar: acende a luz, espreguiça (estica pra cima), esfrega os olhos
## (piscadas), tira o cobertor e desce da cama flutuando. Só então volta a
## flutuar normal. Chamado em qualquer saída de Sleeping (sozinho ou chamado).
func _exit_sleep_pose() -> void:
	if not _is_sleeping_pose:
		return
	_is_sleeping_pose = false
	_stop_sleep_timers()
	_set_night(false)
	if _sleep_tween != null and _sleep_tween.is_valid():
		_sleep_tween.kill()
	var bed := sleeping_bed if sleeping_bed != null and is_instance_valid(sleeping_bed) else null
	sleeping_bed = null
	var wake := create_tween()
	_sleep_tween = wake
	# Espreguiçada: estica pra cima, endireita.
	wake.tween_property(sprite, "rotation_degrees", _base_rotation, 0.25)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	wake.parallel().tween_property(sprite, "scale", Vector2(0.86, 1.18), 0.3)\
		.set_trans(Tween.TRANS_BACK).set_ease(Tween.EASE_OUT)
	wake.parallel().tween_property(sprite, "position:y", _base_sprite_y - 10.0, 0.3)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	wake.tween_interval(0.25)
	wake.tween_callback(double_blink)
	wake.tween_property(sprite, "scale", Vector2.ONE, 0.25)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	wake.parallel().tween_property(sprite, "position:y", _base_sprite_y, 0.25)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	if bed != null:
		# Tira o cobertor e desce da cama pro chão, num arco curtinho.
		wake.tween_callback(func():
			if bed.has_method("set_covered"):
				bed.set_covered(false))
		var landing := position + Vector2(90.0, 150.0)  # pra frente, rumo ao meio do quarto
		wake.tween_property(self, "position:x", landing.x, 0.55)\
			.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
		wake.parallel().tween_property(self, "position:y", landing.y, 0.55)\
			.set_trans(Tween.TRANS_BACK).set_ease(Tween.EASE_IN)
	wake.tween_callback(_start_float_loop)

## Pulinhos animados (esticar/espremer clássico de animação) enquanto ele
## está "brincando" com um objeto de curiosidade (ver
## life_controller.gd:_go_play_with) — sem isso ele só ficava parado do lado
## do brinquedo, sem nenhum feedback visual de que estava interagindo. Para a
## flutuação normal (senão ela briga pela mesma `position:y`) e entra num
## loop de pulo: espreme (antecipação) -> sobe esticando -> cai espremendo
## (aterrissagem) -> assenta -> pausa curta -> repete.
func start_playing(toy: Node2D = null) -> void:
	if _is_playing_pose:
		return
	_is_playing_pose = true
	_play_toy = toy
	for t in [_float_tween, _look_tween, _sleep_tween, _settle_tween, _play_tween]:
		if t != null and t.is_valid():
			t.kill()
	set_emotion(PimpolhoEmotion.Emotion.HAPPY)
	_play_round = 0
	_play_step()

var _play_toy: Node2D = null
var _play_round := 0

## Uma "rodada" da brincadeira; no fim chama a próxima até `stop_playing`.
## Alterna: pulinhos -> dá o bote no brinquedo (ele quica) -> pirueta com estrelinhas.
func _play_step() -> void:
	if not _is_playing_pose:
		return
	var y := _base_sprite_y
	var t := create_tween()
	_play_tween = t
	match _play_round % 3:
		0:  # dois pulinhos (estica e espreme)
			for i in 2:
				t.tween_property(sprite, "scale", Vector2(0.88, 1.12), 0.1)\
					.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
				t.tween_property(sprite, "position:y", y - 18.0, 0.16)\
					.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
				t.parallel().tween_property(sprite, "scale", Vector2(1.05, 0.95), 0.16)
				t.tween_property(sprite, "position:y", y, 0.14)\
					.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN)
				t.parallel().tween_property(sprite, "scale", Vector2(1.12, 0.88), 0.14)
				t.tween_property(sprite, "scale", Vector2.ONE, 0.1)
		1:  # bote: agacha, avança no brinquedo, ele quica, volta
			var dir := 1.0
			if _play_toy != null and is_instance_valid(_play_toy):
				dir = 1.0 if _play_toy.global_position.x >= global_position.x else -1.0
			t.tween_property(sprite, "scale", Vector2(1.15, 0.85), 0.18)\
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
			t.parallel().tween_property(sprite, "rotation_degrees", _base_rotation + dir * 10.0, 0.18)
			t.tween_property(sprite, "position:x", dir * 30.0, 0.12)\
				.set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_OUT)
			t.parallel().tween_property(sprite, "scale", Vector2(0.9, 1.1), 0.12)
			t.tween_callback(func():
				if _play_toy != null and is_instance_valid(_play_toy) and _play_toy.has_method("knock"):
					_play_toy.knock(dir))
			t.tween_property(sprite, "position:x", 0.0, 0.3)\
				.set_trans(Tween.TRANS_BACK).set_ease(Tween.EASE_OUT)
			t.parallel().tween_property(sprite, "rotation_degrees", _base_rotation, 0.3)
			t.parallel().tween_property(sprite, "scale", Vector2.ONE, 0.3)
		2:  # pirueta no ar com estrelinhas
			t.tween_property(sprite, "scale", Vector2(1.1, 0.9), 0.1)
			t.tween_property(sprite, "position:y", y - 34.0, 0.25)\
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
			t.parallel().tween_property(sprite, "scale", Vector2.ONE, 0.25)
			t.parallel().tween_property(sprite, "rotation_degrees", _base_rotation + 360.0, 0.5)\
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
			t.parallel().tween_callback(_sparkles).set_delay(0.2)
			t.tween_property(sprite, "position:y", y, 0.2)\
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN)
			t.tween_callback(func(): sprite.rotation_degrees = _base_rotation)
			t.tween_property(sprite, "scale", Vector2(1.12, 0.88), 0.08)
			t.tween_property(sprite, "scale", Vector2.ONE, 0.12)
	t.tween_interval(0.2)
	_play_round += 1
	t.finished.connect(_play_step)

## Estrelinhas que espirram em volta dele (pirueta da brincadeira).
func _sparkles() -> void:
	for i in 6:
		var star := Polygon2D.new()
		var pts := PackedVector2Array()
		for k in 8:  # estrelinha de 4 pontas
			var r := 9.0 if k % 2 == 0 else 3.0
			pts.append(Vector2(cos(TAU * k / 8.0), sin(TAU * k / 8.0)) * r)
		star.polygon = pts
		star.color = [Color(1, 0.86, 0.35), Color(1, 0.6, 0.8), Color(0.7, 0.85, 1)][i % 3]
		star.z_index = 5
		star.position = Vector2(-8, -40)
		add_child(star)
		var angle := TAU * i / 6.0 + randf_range(-0.3, 0.3)
		var t := create_tween().set_parallel(true)
		t.tween_property(star, "position", star.position + Vector2(cos(angle), sin(angle)) * randf_range(55.0, 80.0), 0.6)\
			.set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_OUT)
		t.tween_property(star, "rotation_degrees", randf_range(-90.0, 90.0), 0.6)
		t.tween_property(star, "modulate:a", 0.0, 0.3).set_delay(0.35)
		t.chain().tween_callback(star.queue_free)

## Fim da brincadeira: volta pra posição/escala normais e religa a flutuação.
func stop_playing() -> void:
	if not _is_playing_pose:
		return
	_is_playing_pose = false
	_play_toy = null
	if _play_tween != null and _play_tween.is_valid():
		_play_tween.kill()
	set_emotion(PimpolhoStateEmotionDefaults.for_state(state_machine.current_state))
	var settle := create_tween()
	settle.tween_property(sprite, "position", Vector2(0.0, _base_sprite_y), 0.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	settle.parallel().tween_property(sprite, "scale", Vector2.ONE, 0.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	settle.parallel().tween_property(sprite, "rotation_degrees", _base_rotation, 0.2)
	settle.finished.connect(_start_float_loop)

# ---------------------------------------------------------------------------
# Gestos do Life System — cada função é um gesto isolado e "burro": só sabe
# executar a si mesmo, sem saber quando ou por quê foi chamado. Quem decide
# isso é o LifeController (life/life_controller.gd). Nenhum gesto aqui
# reagenda a si mesmo — isso também é trabalho do LifeController.
# ---------------------------------------------------------------------------

## Um piscar simples.
func blink() -> void:
	var tween := create_tween()
	tween.tween_property(eyelid_l, "scale:y", 1.0, 0.05)
	tween.parallel().tween_property(eyelid_r, "scale:y", 1.0, 0.05)
	tween.tween_interval(0.03)
	tween.tween_property(eyelid_l, "scale:y", 0.0, 0.07)
	tween.parallel().tween_property(eyelid_r, "scale:y", 0.0, 0.07)

## Dois piscares em sequência rápida — leitura de "espanto"/"reparou em algo".
func double_blink() -> void:
	blink()
	get_tree().create_timer(0.18).timeout.connect(blink)

## Olha de lado (leve rotação) e volta. `direction` é -1 (esquerda) ou 1 (direita).
func _look(direction: float, angle: float = 6.0, hold: float = 0.5) -> void:
	if _is_walking:
		return
	if _look_tween != null and _look_tween.is_valid():
		_look_tween.kill()
	_look_tween = create_tween()
	_look_tween.tween_property(sprite, "rotation_degrees", _base_rotation + direction * angle, 0.35)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_look_tween.tween_interval(hold)
	_look_tween.tween_property(sprite, "rotation_degrees", _base_rotation, 0.4)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

func look_left() -> void:
	_look(-1.0)

func look_right() -> void:
	_look(1.0)

## Inclina levemente pra trás, como se estivesse reparando em algo acima dele.
## Usa o mesmo mecanismo de `_look`, só que com ângulo maior e simétrico (sem
## lado fixo), pra não parecer repetição de `look_left`/`look_right`.
func look_up() -> void:
	_look(-1.0, 9.0, 0.6)

## Desliza até `target_x` (posição global no eixo X), na velocidade
## `walk_speed`. Só sabe COMO chegar lá — PRA ONDE ir (e quando) é decisão do
## LifeController (gesto "wander"), não deste script. Se o destino é pro lado
## oposto de onde ele já está olhando, vira suavemente antes (ver `_turn`) —
## e troca a flutuação lenta por um balanço de andar (`_start_walk_bob`) +
## uma leve inclinação na direção do movimento, pra não parecer que ele só
## "desliza" parado em cima de uma esteira.
##
## `on_arrived`, se passado, é chamado quando ele chega (ou já estava perto o
## bastante do destino).
func walk_to(target_x: float, on_arrived: Callable = Callable()) -> void:
	var distance := absf(target_x - position.x)
	if distance < 2.0:
		if on_arrived.is_valid():
			on_arrived.call()
		return
	var direction := 1.0 if target_x > position.x else -1.0
	var facing_left := direction < 0.0
	if facing_left != sprite.flip_h:
		_turn(facing_left)
	_is_walking = true
	if _walk_tween != null and _walk_tween.is_valid():
		_walk_tween.kill()
	var duration: float = distance / max(walk_speed, 1.0)
	_walk_tween = create_tween()
	_walk_tween.tween_property(self, "position:x", target_x, duration)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_start_walk_bob(direction)
	_walk_tween.finished.connect(_on_walk_arrived.bind(on_arrived))

## Anda até um ponto 2D específico e avisa quando chega nos dois eixos ao
## mesmo tempo — diferente de `walk_to` + `float_to_y` soltos (o que o
## "wander" usa, onde não importa exatamente quando cada eixo termina), aqui
## os dois eixos andam num tween só, com uma duração calculada pela
## distância total. Sem isso, "chegar" em X e "chegar" em Y quase nunca
## coincidem, e um `on_arrived` baseado só no X dispararia com ele ainda a
## caminho no Y. Usado pelo LifeController pra ir até um objeto do ambiente
## (cama, brinquedo — ver world/interactive_object.gd, Life System v0.5).
func move_to(target: Vector2, on_arrived: Callable = Callable()) -> void:
	var distance := position.distance_to(target)
	if distance < 2.0:
		if on_arrived.is_valid():
			on_arrived.call()
		return
	var direction := 1.0 if target.x >= position.x else -1.0
	var facing_left := direction < 0.0
	if facing_left != sprite.flip_h:
		_turn(facing_left)
	_is_walking = true
	if _walk_tween != null and _walk_tween.is_valid():
		_walk_tween.kill()
	var duration: float = distance / max(walk_speed, 1.0)
	# Um float_to_y de um "wander" anterior ainda rodando brigaria com o
	# eixo Y deste tween e ele nunca chegaria exatamente no destino.
	if _float_y_tween != null and _float_y_tween.is_valid():
		_float_y_tween.kill()
	_walk_tween = create_tween()
	_walk_tween.tween_property(self, "position", target, duration)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_start_walk_bob(direction)
	_walk_tween.finished.connect(_on_walk_arrived.bind(on_arrived))

## Vira de lado num giro rapidinho (espreme na horizontal, troca o lado,
## desespreme) em vez de espelhar de repente (`flip_h` puro) — some em ~0.18s,
## rápido o bastante pra não atrasar o andar, mas suave o bastante pra não
## parecer um "pop". Como `flip_h` só espelha a TEXTURA (não os nós-filho),
## também espelhamos manualmente a posição das pálpebras aqui - senão elas
## ficam cobrindo o lado errado do rosto depois de virar.
func _turn(facing_left: bool) -> void:
	var turn_tween := create_tween()
	turn_tween.tween_property(sprite, "scale:x", 0.0, 0.09)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN)
	turn_tween.tween_callback(func():
		sprite.flip_h = facing_left
		var mirror := -1.0 if facing_left else 1.0
		eyelid_l.position.x = _eyelid_l_base_x * mirror
		eyelid_r.position.x = _eyelid_r_base_x * mirror
		# O chapéu também é nó-filho: espelha a inclinação pra ficar de lado.
		hat.scale.x = mirror
	)
	turn_tween.tween_property(sprite, "scale:x", 1.0, 0.09)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)

## Irmã vertical do `walk_to()` - desliza até `target_y` (posição global no
## eixo Y). Ele é um fantasma, não devia ficar preso a uma "altura do chão"
## fixa: o LifeController usa isso (junto com `walk_to`) pra fazer o
## "wander" escolher qualquer ponto da tela, não só pontos numa linha reta.
## Não mexe em flip/inclinação (isso é só coisa do eixo horizontal), só
## desliza suave pra nova altura.
func float_to_y(target_y: float) -> void:
	var distance := absf(target_y - position.y)
	if distance < 2.0:
		return
	if _float_y_tween != null and _float_y_tween.is_valid():
		_float_y_tween.kill()
	var duration: float = distance / max(walk_speed, 1.0)
	_float_y_tween = create_tween()
	_float_y_tween.tween_property(self, "position:y", target_y, duration)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

## Chamado quando o tween de `walk_to` termina (chegou no destino). Devolve a
## flutuação/inclinação pro normal ANTES de avisar quem pediu o passeio -
## assim `on_arrived` (ex: "virar Sleeping" do LifeController) nunca corre
## com o balanço de andar ainda ligado por cima.
func _on_walk_arrived(on_arrived: Callable) -> void:
	_is_walking = false
	_stop_walk_bob()
	if on_arrived.is_valid():
		on_arrived.call()

## Balanço de andar: sobe e desce mais rápido e com menos curso que a
## flutuação parada (`_start_float_loop`), e inclina o sprite alguns graus na
## direção de `direction` (1 = indo pra direita, -1 = pra esquerda) - o
## suficiente pra ler como "esforço de andar" sem exagerar, já que ele
## continua de frente o tempo todo (sem virar de lado).
func _start_walk_bob(direction: float) -> void:
	if _float_tween != null and _float_tween.is_valid():
		_float_tween.kill()
	if _walk_bob_tween != null and _walk_bob_tween.is_valid():
		_walk_bob_tween.kill()
	_walk_bob_tween = create_tween().set_loops()
	_walk_bob_tween.tween_property(sprite, "position:y", _base_sprite_y - 4.0, 0.18)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_walk_bob_tween.tween_property(sprite, "position:y", _base_sprite_y, 0.18)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

	if _look_tween != null and _look_tween.is_valid():
		_look_tween.kill()
	var lean_tween := create_tween()
	lean_tween.tween_property(sprite, "rotation_degrees", _base_rotation + direction * 5.0, 0.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)

## Encerra o balanço de andar e devolve o sprite pra posição/rotação de
## repouso antes de religar a flutuação lenta de sempre.
func _stop_walk_bob() -> void:
	if _walk_bob_tween != null and _walk_bob_tween.is_valid():
		_walk_bob_tween.kill()
	_settle_tween = create_tween()
	_settle_tween.tween_property(sprite, "position:y", _base_sprite_y, 0.15)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_settle_tween.parallel().tween_property(sprite, "rotation_degrees", _base_rotation, 0.25)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_settle_tween.finished.connect(_start_float_loop)

## Um "soluço" na flutuação — um ciclo com bob maior que o normal, quebrando
## a previsibilidade do loop constante. Mata o loop de flutuação, faz um ciclo
## diferente e reinicia o loop normal em seguida (pra nunca ter dois tweens
## disputando `position:y` do sprite ao mesmo tempo).
func float_shift() -> void:
	if _is_walking:
		return
	if _float_tween != null and _float_tween.is_valid():
		_float_tween.kill()
	var shift := create_tween()
	shift.tween_property(sprite, "position:y", _base_sprite_y - 11.0, 0.6)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	shift.tween_property(sprite, "position:y", _base_sprite_y, 0.7)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	shift.finished.connect(_start_float_loop)

## Bocejo: estica um pouco na vertical e sugere a expressão Sonolento por um
## instante, sem "prender" a expressão que estava selecionada antes.
func yawn() -> void:
	var tween := create_tween()
	tween.tween_property(sprite, "scale", Vector2(1.05, 0.95), 0.25)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	tween.tween_property(sprite, "scale", Vector2(1.0, 1.0), 0.35)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	suggest_emotion_temporarily(PimpolhoEmotion.Emotion.SLEEPY, 1.2)

## Susto (palma, estalo, barulho alto): dá um pulinho pra trás, encolhe e faz cara de assustado.
func startle() -> void:
	if _is_sleeping_pose:
		return
	_react_jump(-26.0, Vector2(0.9, 1.12), 0.12)
	suggest_emotion_temporarily(PimpolhoEmotion.Emotion.SCARED, 1.4)

## Pulinho feliz (duas palmas, carinho): pula, achata na volta e sorri.
func hop() -> void:
	if _is_sleeping_pose:
		return
	_react_jump(-34.0, Vector2(1.12, 0.88), 0.18)
	suggest_emotion_temporarily(PimpolhoEmotion.Emotion.HAPPY, 1.6)

func _react_jump(height: float, squash: Vector2, up_time: float) -> void:
	if _is_walking:
		return  # o balanço de andar mexe nas mesmas propriedades
	if _float_tween != null and _float_tween.is_valid():
		_float_tween.kill()
	var jump := create_tween()
	jump.tween_property(sprite, "position:y", _base_sprite_y + height, up_time)\
		.set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_OUT)
	jump.tween_property(sprite, "position:y", _base_sprite_y, up_time * 1.4)\
		.set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_IN)
	jump.tween_property(sprite, "scale", squash, 0.07)
	jump.tween_property(sprite, "scale", Vector2.ONE, 0.16).set_trans(Tween.TRANS_BACK).set_ease(Tween.EASE_OUT)
	jump.finished.connect(_start_float_loop)

## Muda a expressão por `duration` segundos e depois volta pra que estava
## antes — desde que ninguém tenha mudado a expressão de novo nesse meio
## tempo (troca manual, outra sugestão, ou uma troca de estado). Como
## `set_emotion` já incrementa `_emotion_suggestion_id` a cada chamada, basta
## guardar o id de DEPOIS de aplicar a sugestão e comparar no fim do prazo.
func suggest_emotion_temporarily(emotion: PimpolhoEmotion.Emotion, duration: float) -> void:
	var previous := current_emotion
	set_emotion(emotion)
	var my_id := _emotion_suggestion_id
	get_tree().create_timer(duration).timeout.connect(func():
		if my_id == _emotion_suggestion_id:
			set_emotion(previous)
	)
