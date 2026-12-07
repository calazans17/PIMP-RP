extends Node
class_name PimpolhoLifeController
## Life System v0.4/v0.5 — necessidades, humor, personalidade e ambiente.
##
## Quatro camadas agora:
##   - core/state/... + state_machine.gd = ESTADO operacional (o que o
##     Pimpolho está FAZENDO agora). Isso não muda aqui.
##   - pimpolho_needs.gd = NECESSIDADES: três números (energia, curiosidade,
##     social) que sobem/descem sozinhos com o tempo e reagem a ações
##     específicas (explorar, o usuário interagir). Também deriva um humor
##     (`mood()`) a partir deles — humor NÃO é estado: dá pra estar
##     `State = Idle` com `Mood = Triste`, ou `State = Wander` com
##     `Mood = Feliz`.
##   - pimpolho_decision_system.gd = CÉREBRO: decide QUAL ação rodar agora
##     (idle, wander, look_around, gesture, yawn, sleep), pesando a roleta
##     com as necessidades atuais — sem saber nada de Godot/Tween/
##     StateMachine, só números entram, uma Decision sai.
##   - ESTE arquivo = EXECUTOR: atualiza as necessidades a cada frame,
##     pergunta pro cérebro de tempos em tempos (só QUANDO a hierarquia de
##     prioridade permite — ver abaixo), aplica a decisão dele chamando os
##     gestos que já existem em pimpolho.gd, e mantém o humor visível em
##     sincronia com as necessidades.
##   - pimpolho.gd = VISUAL: como cada gesto é de fato animado.
##   - world/interactive_object.gd = AMBIENTE (Life System v0.5): objetos como
##     a cama e o brinquedo, que o executor PERGUNTA ("existe algo que
##     satisfaça Energia?") em vez de conhecer posições fixas na marra — ver
##     `_go_to_sleep`/`_wander` abaixo, que usam `InteractiveObject.find_for`.
##
## Hierarquia de prioridade (a regra mais importante desde o v0.3): autonomia
## é SEMPRE a última da fila.
##   Usuário -> Listening -> Thinking -> Speaking -> necessidade -> autonomia
## "Necessidade" ganhou um significado concreto agora (as três barras acima),
## mas continua sem PARAR nada sozinha — ela só pesa a roleta quando é a vez
## da autonomia decidir (estado IDLE). Qualquer interação que jogue o estado
## pra Listening/Thinking/Speaking pausa a autonomia sozinha (o `!= IDLE` já
## cobre os três) — e, quando o estado vira Listening, é também o gatilho de
## hoje pra "o usuário interagiu" (ver `_on_state_changed`), recuperando
## social. Sleeping também bloqueia a roleta: dormir já É a ação escolhida
## (quem decide DEIXAR de dormir é `_schedule_wake_up`).
##
## Teste de validação (do documento do plano): se o usuário abrir o projeto,
## tirar a mão do mouse e só observar por alguns minutos, o Pimpolho continua
## parecendo existir por conta própria — e dois Pimpolhos ligados ao mesmo
## tempo podem tomar caminhos diferentes dependendo de como cada um "está se
## sentindo"?
##
## Revisão de estabilização do v0.5 (30/09/2026): um bug real foi encontrado
## e corrigido em `_go_play_with` — a roleta (`_traveling_to_object`) só
## ficava pausada durante a VIAGEM até o brinquedo, não durante a brincadeira
## em si (sem estado "Playing" bloqueando por fora como o Sleeping bloqueia o
## sono), então uma decisão como "sleep" no meio do "play" mandava ele andar
## pra cama com o brinquedo ainda ocupado. Também aproveitado pra trocar as
## três margens de wander por um `walkable_area` único (Fase 2: infra de
## quarto) e acrescentar `get_debug_target_info()` pro HUD.

## Intervalo entre "batidas do coração" do Life System — a cada batida, ele
## pergunta pro cérebro (PimpolhoDecisionSystem) o que fazer agora.
@export var min_tick_interval := 2.5
@export var max_tick_interval := 5.5

## Quanto tempo (segundos) ele fica dormindo antes de acordar sozinho. A
## energia já sobe enquanto ele dorme (ver pimpolho_needs.gd); isso aqui é só
## o teto de segurança pra não travar dormindo pra sempre nem virar
## liga-desliga, já que ainda não existe "necessidade" nenhuma decidindo
## QUANDO acordar de propósito.
@export var sleep_min_duration := 20.0
@export var sleep_max_duration := 45.0

## Área onde o Pimpolho pode andar por conta própria — tanto o "wander" quanto
## qualquer `move_to` pra um objeto do ambiente (cama, brinquedo) ficam
## limitados a este retângulo (ver `_wander`/`_clamped`). Fase 2 (infra
## de quarto): antes disso eram três margens calculadas em cima do tamanho da
## VIEWPORT a cada wander; trocamos por um retângulo fixo porque o "quarto" já
## é um fundo de tamanho fixo (720x1280 em pé, o chão do quarto — ver world/room.tscn) — usar a
## viewport deixaria o Pimpolho andar pra fora do cenário pintado se a janela
## fosse redimensionada maior que o fundo. Tela em pé (dez/2026): o padrão
## abaixo é o chão de tábuas do quarto (o piso começa em y=760; o retângulo é
## do CENTRO do sprite, que tem 160px de altura), longe das bordas e da barra
## de conversa lá embaixo.
@export var walkable_area := Rect2(90.0, 720.0, 540.0, 400.0)

## A partir de qual curiosidade (0–100) o "wander" prefere ir brincar com um
## objeto de curiosidade do ambiente (se existir um livre) em vez de andar
## pra um ponto aleatório — ver `_wander`/`_go_play_with` (Life System v0.5).
@export var toy_curiosity_threshold := 60.0

## Intervalo entre piscadas involuntárias. Piscar não é uma ação do cérebro
## (não compete com idle/wander/etc.) — é reflexo, tipo piscar de verdade,
## então roda no seu próprio timer, sempre ativo, em qualquer estado.
@export var blink_min_interval := 2.0
@export var blink_max_interval := 4.5

## A cada quantos segundos as necessidades são salvas em disco (ver
## `_save_needs`) — persistência simples do v0.4: não faz sentido reabrir o
## projeto e ele "magicamente" voltar pra 100 em tudo. Além desse autosave
## periódico (proteção contra o botão Stop do editor, que não fecha a janela
## "de verdade"), também salva ao fechar (ver `_notification`).
@export var autosave_interval := 15.0

## Deixados em branco por padrão: o controller acha o Pimpolho (nó pai) e a
## StateMachine dele sozinho. Só preencha se um dia o LifeController morar em
## outro lugar da árvore.
@export var pimpolho_path: NodePath
@export var state_machine_path: NodePath

const SAVE_PATH := "user://pimpolho_needs.json"

var _pimpolho: Node
var _state_machine: PimpolhoStateMachine
var _brain: PimpolhoDecisionSystem
var _needs := PimpolhoNeeds.new()

var _clock := 0.0
var _idle_time := 0.0
var _autosave_accum := 0.0

## Última ação que o cérebro escolheu (pra debug/HUD — ver `get_last_action_id`).
var _last_action_id := "idle"

## Último humor aplicado no rosto — só chama `set_emotion` de novo quando o
## humor realmente MUDA (ver `_update_mood`), pra não brigar toda hora com
## sugestões temporárias tipo o "piscar de sono" do `yawn()`.
var _last_mood: PimpolhoEmotion.Emotion = PimpolhoEmotion.Emotion.NORMAL

## Identifica cada "sono agendado" — evita que um despertar antigo dispare
## depois de já ter acordado (ou de alguém ter trocado o estado manualmente
## no meio do sono) e force um IDLE indevido por cima do que já está rolando.
var _wake_id: int = 0

## Verdadeiro enquanto ele está OCUPADO com um objeto do ambiente (cama ou
## brinquedo — Life System v0.5): tanto durante a viagem até lá quanto,
## importante, durante a própria interação (brincar) depois de chegar. Pausa
## a roleta inteira nesse meio-tempo (ver `_on_tick`) — sem isso, uma outra
## decisão escolhida no meio do caminho tomaria o `_walk_tween` dele e ele
## nunca chegaria a lugar nenhum (o mesmo problema que o antigo
## `_heading_to_bed` do v0.1 resolvia, agora generalizado pra qualquer
## objeto); e sem cobrir também a fase de "brincando" (bug encontrado na
## revisão do v0.5: `_go_play_with` liberava a roleta assim que chegava no
## brinquedo, então ele podia ser interrompido por um "sleep"/"wander"
## escolhido no MEIO da brincadeira, saindo andando com o brinquedo ainda
## marcado como ocupado), a curiosidade e a cama podiam ficar inconsistentes
## sem nenhum estado (Sleeping) bloqueando a roleta por fora.
var _traveling_to_object := false

## Qual cama ele está usando agora (ou a caminho de usar) — guardado pra
## poder liberar ela (`release()`) quando acordar ou desistir no meio do
## caminho.
var _current_bed: InteractiveObject = null

## Espelho só pra debug (HUD — ver `get_debug_target_info`): qual objeto do
## ambiente está em uso agora, seja cama ou brinquedo. Quem de fato controla
## ocupar/liberar continua sendo `_current_bed` (cama) e o `toy` capturado no
## closure de `_go_play_with` — este campo não participa dessa lógica, é só
## pra exibição.
var _current_target: InteractiveObject = null

func _ready() -> void:
	# Usamos get_node() (não a var @onready do Pimpolho) de propósito: filhos
	# rodam _ready() antes do nó pai, então `_pimpolho.state_machine` ainda
	# poderia não estar atribuída nesse instante. get_node() só depende da
	# árvore da cena já estar montada, o que sempre é verdade aqui.
	_pimpolho = get_node(pimpolho_path) if pimpolho_path != NodePath("") else get_parent()
	_state_machine = get_node(state_machine_path) if state_machine_path != NodePath("") else _pimpolho.get_node("StateMachine")

	_load_needs()
	_last_mood = _needs.mood()

	_state_machine.state_changed.connect(_on_state_changed)
	_build_brain()
	_schedule_next_tick()
	_schedule_next_blink()

func _process(delta: float) -> void:
	_clock += delta
	var is_sleeping := _state_machine.current_state == PimpolhoState.State.SLEEPING
	if _state_machine.current_state == PimpolhoState.State.IDLE:
		_idle_time += delta
	else:
		_idle_time = 0.0

	_needs.update(delta, is_sleeping)
	_update_mood()

	_autosave_accum += delta
	if _autosave_accum >= autosave_interval:
		_autosave_accum = 0.0
		_save_needs()

func _notification(what: int) -> void:
	if what == NOTIFICATION_WM_CLOSE_REQUEST or what == NOTIFICATION_PREDELETE:
		_save_needs()

func _on_state_changed(new_state: PimpolhoState.State) -> void:
	_idle_time = 0.0
	if new_state != PimpolhoState.State.SLEEPING:
		_release_bed_if_awake()
	if new_state == PimpolhoState.State.SLEEPING:
		_schedule_wake_up()
	elif new_state == PimpolhoState.State.LISTENING:
		# Gatilho de hoje pra "o usuário interagiu" (item 5 do escopo v0.4) —
		# no futuro isso pode vir de outro sinal mais específico; por hoje,
		# o Pimpolho entrar em Listening já é prova de que alguém apareceu.
		_needs.on_user_interaction()

## Monta o cérebro com o vocabulário de ações de hoje. Pesos BASE (a
## modulação por necessidade acontece dentro do cérebro — ver
## pimpolho_decision_system.gd): idle/wander são o "normal" dele; look_around/
## gesture aparecem com frequência média; yawn/sleep são raros por padrão,
## mas sobem bastante com a sonolência.
func _build_brain() -> void:
	_brain = PimpolhoDecisionSystem.new()
	_brain.add("idle", 5.0, 0.0, Callable())
	_brain.add("wander", 3.0, 8.0, Callable(self, "_wander"))
	_brain.add("look_around", 2.5, 6.0, Callable(self, "_look_around"))
	_brain.add("gesture", 2.0, 10.0, Callable(self, "_gesture"))
	_brain.add("yawn", 0.6, 20.0, Callable(_pimpolho, "yawn"))
	_brain.add("sleep", 0.15, 30.0, Callable(self, "_go_to_sleep"))

## Ação "wander": quando a curiosidade está alta E existe um objeto de
## curiosidade livre no ambiente (ver world/interactive_object.gd), prefere
## ir brincar de propósito com ele (`_go_play_with`) em vez de andar pra um
## ponto qualquer — "explorar" vira "ir atrás do brinquedo" quando faz
## sentido. Sem objeto (ou curiosidade normal), cai no wander de sempre: um
## ponto novo da tela (2D — ele é um fantasma), que já sacia um pouco de
## curiosidade só por andar por aí.
func _wander() -> void:
	if _needs.curiosity >= toy_curiosity_threshold:
		var toy := InteractiveObject.find_for(get_tree(), PimpolhoNeeds.Kind.CURIOSITY)
		if toy != null:
			_go_play_with(toy)
			return

	var min_pos: Vector2 = walkable_area.position
	var max_pos: Vector2 = walkable_area.position + walkable_area.size
	_pimpolho.walk_to(randf_range(min_pos.x, max_pos.x))
	_pimpolho.float_to_y(randf_range(min_pos.y, max_pos.y))
	_needs.on_explore()

## Trava um ponto dentro de `walkable_area` — usada nos destinos de
## `move_to()` pra objetos do ambiente (cama, brinquedo). Rede de segurança da
## Fase 2: o `InteractionPoint` de cada objeto já é posicionado à mão dentro
## da área jogável, então isso raramente faz diferença hoje, mas garante que
## um objeto futuro posicionado perto de uma borda nunca tire o Pimpolho pra
## fora do quarto.
func _clamped(point: Vector2) -> Vector2:
	var min_pos: Vector2 = walkable_area.position
	var max_pos: Vector2 = walkable_area.position + walkable_area.size
	return Vector2(clamp(point.x, min_pos.x, max_pos.x), clamp(point.y, min_pos.y, max_pos.y))

## Vai até um objeto de curiosidade (o brinquedo), "brinca" por
## `interaction_duration` segundos e satisfaz curiosidade de verdade (bem
## mais que só passar perto explorando). `_traveling_to_object` fica ligado
## durante TODA a operação — viagem E brincadeira — não só a viagem: sem
## isso, a roleta voltava a ficar livre assim que ele chegava no brinquedo (o
## estado continua IDLE durante o "play", não existe um estado "Playing"
## como o Sleeping bloqueando por fora), e uma decisão como "sleep" escolhida
## no meio da brincadeira mandava ele andar pra cama com o brinquedo ainda
## marcado como ocupado.
func _go_play_with(toy: InteractiveObject, commanded := false) -> void:
	toy.occupy()
	_traveling_to_object = true
	_current_target = toy
	print("🧸 Indo brincar com %s (curiosidade %.0f)..." % [toy.display_name, _needs.curiosity])
	_pimpolho.move_to(_clamped(toy.interaction_position()), func():
		if not _can_finish_plan(commanded):
			# Mudou de plano no meio do caminho (ex: usuário apareceu) — larga
			# o brinquedo livre pra próxima vez, sem forçar a brincadeira.
			_traveling_to_object = false
			_current_target = null
			toy.release()
			return
		print("🧸 Brincando com %s..." % toy.display_name)
		# Revisão visual (Fase 3, 21/10/2026): antes disso ele só ficava parado
		# do lado do brinquedo pelos `interaction_duration` segundos — sem
		# nenhum feedback visual de que estava interagindo. `start_playing()`
		# (pimpolho.gd) e `play_interaction_feedback()` (genérico, qualquer
		# InteractiveObject — ver world/interactive_object.gd) são só gestos
		# visuais chamados pelo EXECUTOR, do mesmo jeito que `yawn()`/
		# `blink()` já eram — o Decision System continua sem saber que isso
		# existe.
		_pimpolho.start_playing(toy)
		toy.play_interaction_feedback()
		get_tree().create_timer(toy.interaction_duration).timeout.connect(func():
			_traveling_to_object = false
			_current_target = null
			_needs.on_play()
			_pimpolho.stop_playing()
			toy.stop_interaction_feedback()
			toy.release()
			print("🧸 Cansou de brincar (curiosidade %.0f)." % _needs.curiosity)
		)
	)

## Ação "look_around": reaproveita os `_look`-based já existentes em
## pimpolho.gd, só decide PRA ONDE olhar dessa vez. Também conta como
## "explorar", só que mais leve que o wander (não muda de lugar).
func _look_around() -> void:
	var choice := randi() % 3
	if choice == 0:
		_pimpolho.look_left()
	elif choice == 1:
		_pimpolho.look_right()
	else:
		_pimpolho.look_up()
	_needs.on_explore()

## Ação "gesture": reação avulsa ("percebi algo" / "quebra de rotina") —
## também reaproveita gestos que já existem, só decide QUAL usar dessa vez.
func _gesture() -> void:
	if randi() % 2 == 0:
		_pimpolho.double_blink()
	else:
		_pimpolho.float_shift()

func _schedule_next_tick() -> void:
	get_tree().create_timer(randf_range(min_tick_interval, max_tick_interval)).timeout.connect(_on_tick)

## Piscar de verdade não passa pelo cérebro — tem seu próprio relógio, sempre
## correndo, do jeito que olhos de verdade piscam sem "decidir" fazer isso.
## Roda em qualquer estado, inclusive enquanto ele anda (não mexe em
## posição/rotação, só nas pálpebras — não briga com o balanço de andar).
func _schedule_next_blink() -> void:
	get_tree().create_timer(randf_range(blink_min_interval, blink_max_interval)).timeout.connect(_on_blink_tick)

func _on_blink_tick() -> void:
	_pimpolho.blink()
	_schedule_next_blink()

## Coração do Life System: só consulta o cérebro (autonomia) quando ninguém
## mais na hierarquia está usando o Pimpolho agora — ver comentário no topo
## do arquivo. Listening/Thinking/Speaking/Sleeping bloqueiam sozinhos (o
## `!= IDLE` já cobre os quatro). Também pausa enquanto ele está a caminho de
## um objeto do ambiente (`_traveling_to_object`) — senão uma decisão nova no
## meio da viagem rouba o `_walk_tween` dele e ele nunca chega lá.
func _on_tick() -> void:
	if _state_machine.current_state != PimpolhoState.State.IDLE:
		_schedule_next_tick()
		return
	if _traveling_to_object:
		_schedule_next_tick()
		return
	var decision: PimpolhoDecisionSystem.Decision = _brain.decide(_clock, _idle_time, _needs)
	if decision != null:
		_last_action_id = decision.id
		print("🧠 Pimpolho decidiu: %s (energia %.0f, curiosidade %.0f, social %.0f)" % [
			decision.id, _needs.energy, _needs.curiosity, _needs.social,
		])
		if decision.action.is_valid():
			decision.action.call()
	_schedule_next_tick()

## Mantém o rosto mostrando o humor atual enquanto ele está livre (Idle) —
## só reaplica quando o humor de fato MUDA, pra não brigar com sugestões
## temporárias (tipo o "piscar de sono" do `yawn()`) nem ficar reatribuindo a
## mesma textura toda hora à toa.
func _update_mood() -> void:
	if _state_machine.current_state != PimpolhoState.State.IDLE:
		return
	var current_mood := _needs.mood()
	if current_mood != _last_mood:
		_last_mood = current_mood
		_pimpolho.set_emotion(current_mood)

## Ação "sleep" do cérebro (Life System v0.5): PERGUNTA ao ambiente se existe
## uma cama livre (ver world/interactive_object.gd) — se sim, anda até lá e
## só entra em Sleeping ao chegar; sem cama nenhuma na cena (ou todas
## ocupadas), cai pro comportamento antigo e dorme na hora, onde estiver.
## Ciclo completo: energia cai -> cérebro decide sleep -> acha cama -> anda
## até ela -> Sleeping -> energia recupera (ver pimpolho_needs.gd:update) ->
## acorda -> libera a cama -> volta pra autonomia.
func _go_to_sleep(commanded := false) -> void:
	var bed := InteractiveObject.find_for(get_tree(), PimpolhoNeeds.Kind.ENERGY)
	if bed == null:
		print("😴 Foi dormir sozinho (sem cama por perto; energia %.0f)." % _needs.energy)
		_state_machine.change_state(PimpolhoState.State.SLEEPING)
		return

	bed.occupy()
	_current_bed = bed
	_current_target = bed
	_traveling_to_object = true
	print("🛏️ Indo pra %s (energia %.0f)..." % [bed.display_name, _needs.energy])
	_pimpolho.move_to(_clamped(bed.interaction_position()), func():
		_traveling_to_object = false
		if _can_finish_plan(commanded):
			print("😴 Deitou na %s e foi dormir." % bed.display_name)
			_pimpolho.sleeping_bed = bed
			_state_machine.change_state(PimpolhoState.State.SLEEPING)
		else:
			# Mudou de plano no meio do caminho (ex: usuário apareceu) — larga
			# a cama livre pra próxima vez, sem forçar o sono por cima.
			bed.release()
			_current_bed = null
			_current_target = null
	)

## Ainda não existe uma "necessidade" decidindo QUANDO acordar de propósito —
## por hoje ele acorda sozinho depois de um tempo aleatório, de volta pra
## IDLE (a energia já deve estar bem melhor a essa altura — ver
## pimpolho_needs.gd:update). A cama é liberada por `_on_state_changed` (ver
## `_release_bed_if_awake`), não aqui.
func _schedule_wake_up() -> void:
	_wake_id += 1
	var my_id := _wake_id
	get_tree().create_timer(randf_range(sleep_min_duration, sleep_max_duration)).timeout.connect(func():
		if my_id == _wake_id and _state_machine.current_state == PimpolhoState.State.SLEEPING:
			print("🌅 Acordou sozinho (energia %.0f)." % _needs.energy)
			_state_machine.change_state(PimpolhoState.State.IDLE)
	)

## Libera a cama sempre que ele sai de Sleeping, por QUALQUER caminho — acordar
## sozinho (`_schedule_wake_up`) ou ser acordado na mão (teclas 1–4, e no
## futuro o Core). Correção de 03/12/2026 (APP-010): antes a cama só era
## liberada dentro do timer de despertar, que não faz nada se o estado já
## mudou; acordado na mão, a cama ficava ocupada pra sempre e todo sono
## seguinte caía no fallback "dorme onde estiver".
## Não mexe durante a VIAGEM até a cama (`_traveling_to_object`): nesse
## trecho quem decide largar ou usar a cama é o callback de chegada em
## `_go_to_sleep`.
func _release_bed_if_awake() -> void:
	if _current_bed == null or _traveling_to_object:
		return
	_current_bed.release()
	_current_bed = null
	_current_target = null

## Necessidades salvas em `user://` (pasta de dados do projeto no Godot —
## funciona igual dentro do editor ou num build exportado, sem precisar saber
## o caminho real do SO). Formato é só o Dictionary de `PimpolhoNeeds.to_dict()`
## em JSON puro — o suficiente pro escopo de hoje (sem "passagem de tempo
## offline", isso fica pra depois).
func _save_needs() -> void:
	var file := FileAccess.open(SAVE_PATH, FileAccess.WRITE)
	if file == null:
		return
	file.store_string(JSON.stringify(_needs.to_dict()))
	file.close()

func _load_needs() -> void:
	if not FileAccess.file_exists(SAVE_PATH):
		return
	var file := FileAccess.open(SAVE_PATH, FileAccess.READ)
	if file == null:
		return
	var text := file.get_as_text()
	file.close()
	var parsed = JSON.parse_string(text)
	if parsed is Dictionary:
		_needs.from_dict(parsed)
		print("💾 Necessidades carregadas: %s" % str(parsed))

## API de leitura pro HUD de debug (ver ui/hud.gd) — devolve a instância de
## verdade (não uma cópia), então os botões +/-10 do HUD podem mexer direto
## nos campos dela pra testar sem esperar o tempo passar de verdade.
func get_needs() -> PimpolhoNeeds:
	return _needs

func get_last_action_id() -> String:
	return _last_action_id

## Pra o HUD de debug mostrar qual objeto do ambiente está em jogo agora
## (cama ou brinquedo), se ele está livre/ocupado e pra onde o `move_to()`
## atual está levando o Pimpolho — item 3 do escopo desta rodada (Fase 2:
## infra de debug do v0.5). Devolve "—" quando ele não está usando nenhum
## objeto agora (autonomia livre, ou já dormindo/brincando sem objeto).
func get_debug_target_info() -> String:
	if _current_target == null:
		return "—"
	var pos := _current_target.interaction_position()
	var status := "ocupado" if _current_target.is_occupied else "livre"
	return "%s (%s) @ (%d, %d)" % [_current_target.display_name, status, pos.x, pos.y]

## Ao chegar no objeto, decide se ainda segue o plano. Na autonomia, só se
## ele continua livre (IDLE). Quando o pedido veio do cérebro (Core/Claude),
## ele também segue se estiver no meio da conversa (THINKING/SPEAKING) — foi
## justamente a conversa que mandou ele ir; só desiste se alguém começou a
## falar com ele de novo (LISTENING) ou ele já estiver dormindo.
func _can_finish_plan(commanded: bool) -> bool:
	var state := _state_machine.current_state
	if state == PimpolhoState.State.IDLE:
		return true
	return commanded and (state == PimpolhoState.State.THINKING or state == PimpolhoState.State.SPEAKING)

# ---------------------------------------------------------------------------
# API pro cérebro (Cérebro v0 — ver core/brain/brain_actions.gd). O Core manda
# "ações" e quem traduz pra comportamento é este executor, do mesmo jeito que
# já fazia com as decisões da autonomia. Devolvem false quando não deu pra
# fazer (ex: brinquedo ocupado), pra quem chamou poder avisar.
# ---------------------------------------------------------------------------

## O usuário falou com ele (mensagem de texto/voz): conta como interação social.
func notify_user_interaction() -> void:
	_needs.on_user_interaction()

func command_action(action: String) -> bool:
	match action:
		"dormir":
			if _state_machine.current_state == PimpolhoState.State.SLEEPING or _traveling_to_object:
				return false
			_last_action_id = "sleep (cérebro)"
			_go_to_sleep(true)
			return true
		"acordar":
			if _state_machine.current_state != PimpolhoState.State.SLEEPING:
				return false
			_last_action_id = "wake (cérebro)"
			_state_machine.change_state(PimpolhoState.State.IDLE)
			return true
		"brincar":
			if _traveling_to_object:
				return false
			var toy := InteractiveObject.find_for(get_tree(), PimpolhoNeeds.Kind.CURIOSITY)
			if toy == null:
				return false
			_last_action_id = "play (cérebro)"
			_go_play_with(toy, true)
			return true
		"bocejar":
			_pimpolho.yawn()
			return true
		"olhar_em_volta":
			_look_around()
			return true
		"gesto":
			_gesture()
			return true
	return false

## Anda até um lugar nomeado. Objetos são procurados no ambiente pelo nome de
## exibição (Cama, Brinquedo) — não ocupa o objeto, é só "ir até lá".
func command_go_to(place: String) -> bool:
	if _traveling_to_object or _state_machine.current_state == PimpolhoState.State.SLEEPING:
		return false
	var target := Vector2.ZERO
	var center := walkable_area.position + walkable_area.size / 2.0
	match place:
		"centro":
			target = center
		"esquerda":
			target = Vector2(walkable_area.position.x + 60.0, center.y)
		"direita":
			target = Vector2(walkable_area.end.x - 60.0, center.y)
		_:
			var obj := _find_object_named(place)
			if obj == null:
				return false
			target = obj.interaction_position() + Vector2(0, -10)
	_last_action_id = "go_to %s (cérebro)" % place
	_traveling_to_object = true
	_pimpolho.move_to(_clamped(target), func(): _traveling_to_object = false)
	return true

func _find_object_named(place: String) -> InteractiveObject:
	for node in get_tree().get_nodes_in_group(InteractiveObject.GROUP):
		var obj := node as InteractiveObject
		if obj != null and obj.display_name.to_lower() == place.to_lower():
			return obj
	return null

## Retrato do Pimpolho pro Core (vai junto de cada mensagem do usuário).
func get_status() -> Dictionary:
	return {
		"state": PimpolhoState.State.keys()[_state_machine.current_state].to_lower(),
		"emotion": PimpolhoEmotion.DISPLAY_NAMES[_pimpolho.current_emotion].to_lower(),
		"mood": PimpolhoEmotion.DISPLAY_NAMES[_needs.mood()].to_lower(),
		"energy": snappedf(_needs.energy, 1.0),
		"curiosity": snappedf(_needs.curiosity, 1.0),
		"social": snappedf(_needs.social, 1.0),
		"action": _last_action_id,
		"target": _current_target.display_name if _current_target != null else "",
	}
