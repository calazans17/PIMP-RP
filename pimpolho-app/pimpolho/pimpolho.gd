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

## Deita: para a flutuação/balanço normais (senão eles continuam disputando
## `position:y`/`rotation_degrees` do sprite por baixo) e tomba o sprite de
## lado (reaproveita a mesma propriedade que `_look` já usa pra "olhar" —
## sem sprite próprio deitado ainda, girar o sprite existente é o jeito mais
## simples e 100% reversível de ler como "deitado" sem redesenhar nada).
## Depois de assentar, troca pra uma "respiração" lenta (pulso de escala) em
## loop — é o que faz dar pra reconhecer "ele tá dormindo" só de olhar pra
## tela, sem precisar abrir o HUD. A expressão (Sonolento) já é tratada por
## `_on_state_changed` separadamente — esta função só cuida do CORPO.
func _enter_sleep_pose() -> void:
	if _is_sleeping_pose:
		return
	_is_sleeping_pose = true
	if _float_tween != null and _float_tween.is_valid():
		_float_tween.kill()
	if _walk_bob_tween != null and _walk_bob_tween.is_valid():
		_walk_bob_tween.kill()
	if _look_tween != null and _look_tween.is_valid():
		_look_tween.kill()
	if _settle_tween != null and _settle_tween.is_valid():
		# Chegou na cama e foi dormir no MESMO instante que termina de andar
		# (caminho comum): o "assentar" do fim do walk_bob ainda podia estar
		# correndo por cima das mesmas propriedades (position:y/rotation) que
		# a pose de dormir vai usar agora — mata ele aqui pra não brigarem.
		_settle_tween.kill()
	if _play_tween != null and _play_tween.is_valid():
		# Defensivo: na teoria "brincando" e "dormindo" nunca acontecem ao
		# mesmo tempo (quem controla isso é o life_controller), mas como os
		# dois mexem nas mesmas propriedades do sprite, melhor garantir.
		_play_tween.kill()
	if _sleep_tween != null and _sleep_tween.is_valid():
		_sleep_tween.kill()
	_sleep_tween = create_tween()
	_sleep_tween.set_parallel(true)
	_sleep_tween.tween_property(sprite, "rotation_degrees", _base_rotation + 90.0, 0.4)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_sleep_tween.tween_property(sprite, "position:y", _base_sprite_y + 8.0, 0.4)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_sleep_tween.chain().tween_callback(_start_sleep_breathing)

## Pulso de escala bem lento no sprite já deitado — lê como "respirando" sem
## precisar de um sprite animado novo. Fica em loop até `_exit_sleep_pose`
## matar o tween (ao acordar).
func _start_sleep_breathing() -> void:
	_sleep_tween = create_tween().set_loops()
	_sleep_tween.tween_property(sprite, "scale:y", 0.95, 1.6)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_sleep_tween.tween_property(sprite, "scale:y", 1.0, 1.6)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)

## Levanta: desfaz a pose de dormir (rotação/posição/escala voltam ao normal)
## e só então religa a flutuação de sempre — chamado pelo `_on_state_changed`
## em qualquer troca de estado que SAIA de Sleeping (acordou sozinho, ou foi
## interrompido no meio do sono por alguém aparecer).
func _exit_sleep_pose() -> void:
	if not _is_sleeping_pose:
		return
	_is_sleeping_pose = false
	if _sleep_tween != null and _sleep_tween.is_valid():
		_sleep_tween.kill()
	var wake_tween := create_tween()
	wake_tween.set_parallel(true)
	wake_tween.tween_property(sprite, "rotation_degrees", _base_rotation, 0.3)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	wake_tween.tween_property(sprite, "position:y", _base_sprite_y, 0.3)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	wake_tween.tween_property(sprite, "scale:y", 1.0, 0.3)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	wake_tween.chain().tween_callback(_start_float_loop)

## Pulinhos animados (esticar/espremer clássico de animação) enquanto ele
## está "brincando" com um objeto de curiosidade (ver
## life_controller.gd:_go_play_with) — sem isso ele só ficava parado do lado
## do brinquedo, sem nenhum feedback visual de que estava interagindo. Para a
## flutuação normal (senão ela briga pela mesma `position:y`) e entra num
## loop de pulo: espreme (antecipação) -> sobe esticando -> cai espremendo
## (aterrissagem) -> assenta -> pausa curta -> repete.
func start_playing() -> void:
	if _is_playing_pose:
		return
	_is_playing_pose = true
	if _float_tween != null and _float_tween.is_valid():
		_float_tween.kill()
	if _look_tween != null and _look_tween.is_valid():
		_look_tween.kill()
	if _sleep_tween != null and _sleep_tween.is_valid():
		_sleep_tween.kill()
	if _settle_tween != null and _settle_tween.is_valid():
		_settle_tween.kill()
	if _play_tween != null and _play_tween.is_valid():
		_play_tween.kill()
	_play_tween = create_tween().set_loops()
	_play_tween.tween_property(sprite, "scale", Vector2(0.88, 1.12), 0.1)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_play_tween.tween_property(sprite, "position:y", _base_sprite_y - 16.0, 0.16)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_play_tween.parallel().tween_property(sprite, "scale", Vector2(1.05, 0.95), 0.16)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_play_tween.tween_property(sprite, "position:y", _base_sprite_y, 0.14)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN)
	_play_tween.parallel().tween_property(sprite, "scale", Vector2(1.12, 0.88), 0.14)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN)
	_play_tween.tween_property(sprite, "scale", Vector2.ONE, 0.12)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_play_tween.tween_interval(0.18)

## Chamado pelo life_controller quando o tempo de brincar (`interaction_duration`
## do brinquedo) acaba — desfaz o pulo (volta pra escala/posição normais) e só
## então religa a flutuação de sempre.
func stop_playing() -> void:
	if not _is_playing_pose:
		return
	_is_playing_pose = false
	if _play_tween != null and _play_tween.is_valid():
		_play_tween.kill()
	var settle := create_tween()
	settle.tween_property(sprite, "position:y", _base_sprite_y, 0.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	settle.parallel().tween_property(sprite, "scale", Vector2.ONE, 0.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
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
