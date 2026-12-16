extends Node
## Suite de testes automatizados pro Life System (v0.4/v0.5 + revisão de
## estabilização + infra da Fase 2). Roda os ARQUIVOS REAIS do projeto do
## Pedro (copiados do PC dele) dentro do motor Godot de verdade, headless —
## não é uma reimplementação da lógica, é o código shipado sendo executado.
##
## Uso (a partir da raiz do repo):
##   godot --headless --path pimpolho-app --import
##   godot --headless --path pimpolho-app res://tests/test_main.tscn
## Sai com código 0 se tudo passou, 1 se algum teste falhou (é o que o CI
## em .github/workflows/tests.yml usa).

var _pass := 0
var _fail := 0
var room: Node
var pimpolho: CharacterBody2D
var state_machine
var life_controller
var bed: InteractiveObject
var toy: InteractiveObject

func _check(label: String, cond: bool) -> void:
	if cond:
		_pass += 1
		print("  PASS: ", label)
	else:
		_fail += 1
		print("  FAIL: ", label)

func _approx(a: float, b: float, eps: float = 0.05) -> bool:
	return absf(a - b) <= eps

func _wait_until(predicate: Callable, timeout_sec: float, poll_sec: float = 0.02) -> bool:
	var start_ms := Time.get_ticks_msec()
	while not predicate.call():
		if (Time.get_ticks_msec() - start_ms) / 1000.0 > timeout_sec:
			return false
		await get_tree().create_timer(poll_sec).timeout
	return true

func _ready() -> void:
	Engine.time_scale = 60.0  # acelera Tweens/timers pra rodar o teste rápido

	print("\n=== 1. PimpolhoNeeds (unidade, lógica pura) ===")
	_test_needs()

	print("\n=== 2. PimpolhoDecisionSystem (unidade, lógica pura) ===")
	_test_decision_system()

	print("\n=== 3. InteractiveObject + find_for (grupo real, sem cena completa) ===")
	await _test_interactive_object_isolated()

	print("\n=== 4. Integração: instanciando a room.tscn real ===")
	var packed: PackedScene = load("res://world/room.tscn")
	room = packed.instantiate()
	add_child(room)
	await get_tree().process_frame
	await get_tree().process_frame

	pimpolho = room.get_node("Pimpolho")
	state_machine = pimpolho.get_node("StateMachine")
	life_controller = pimpolho.get_node("LifeController")
	bed = room.get_node("InteractiveObjects/Bed")
	toy = room.get_node("InteractiveObjects/Toy")

	_check("room.tscn instanciou sem erro", room != null)
	_check("Pimpolho encontrado", pimpolho != null)
	_check("StateMachine encontrado", state_machine != null)
	_check("LifeController encontrado", life_controller != null)
	_check("Bed encontrado em InteractiveObjects/Bed", bed != null)
	_check("Toy encontrado em InteractiveObjects/Toy", toy != null)
	_check("Bed.need == ENERGY", bed.need == PimpolhoNeeds.Kind.ENERGY)
	_check("Toy.need == CURIOSITY", toy.need == PimpolhoNeeds.Kind.CURIOSITY)
	_check("Estado inicial é IDLE", state_machine.current_state == PimpolhoState.State.IDLE)
	_check("Pimpolho usa chapéu desenhado na cabeça",
		pimpolho.hat != null and pimpolho.hat.get_child_count() >= 2
		and pimpolho.hat.position.y < 0)

	print("\n=== 5. Ciclo de sono (energia -> cama -> Sleeping -> acorda -> libera) ===")
	await _test_sleep_cycle()

	print("\n=== 5b. Acordado na mão durante o sono libera a cama (APP-010) ===")
	await _test_manual_wake_releases_bed()

	print("\n=== 6. Ciclo de brincar + regressão do bug corrigido (roleta pausada) ===")
	await _test_play_cycle_and_bugfix()

	print("\n=== 7. Fallbacks sem objeto livre (não pode travar nem dar erro) ===")
	_test_fallbacks()

	print("\n=== 8. walkable_area / _clamped (Fase 2) ===")
	_test_walkable_area()

	print("\n=== 9. get_debug_target_info (HUD) ===")
	_test_debug_target_info()

	print("\n=== 10. Cérebro v0: ações do Core aplicadas no Pimpolho ===")
	await _test_brain_actions()

	print("\n=== 11. Voz: empacotar áudio, transcrição, TTS ===")
	_test_voice()

	print("\n=== 12. Modo ouvinte ===")
	_test_listener()

	print("\n=== 13. Alarmes, timers e lembretes ===")
	_test_alarms()

	print("\n=== 14. Tela em pé / deitada e quarto nerd ===")
	_test_screen_layout()

	print("\n=== 15. Servidor principal (PC) com reserva (nuvem) ===")
	_test_server_fallback()

	print("\n=== 16. Painel de alertas ===")
	_test_alerts()

	print("\n=== 17. Gatinho de estimação ===")
	await _test_pet()

	print("\n================================================")
	print("RESULTADO: %d passou, %d falhou (de %d)" % [_pass, _fail, _pass + _fail])
	print("================================================\n")
	# Desmonta tudo (quarto, microfone, tweens) e deixa a árvore assentar antes de sair:
	# no CI o Godot às vezes abortava ao fechar com tudo ainda montado, mesmo com os testes verdes.
	var code := 1 if _fail > 0 else 0
	for child in get_tree().root.get_children():
		if child != self:
			child.queue_free()
	for i in 3:
		await get_tree().process_frame
	get_tree().quit(code)

# ---------------------------------------------------------------------------
# 1. PimpolhoNeeds
# ---------------------------------------------------------------------------
func _test_needs() -> void:
	var n := PimpolhoNeeds.new()
	_check("defaults: energy=80", _approx(n.energy, 80.0))
	_check("defaults: curiosity=30", _approx(n.curiosity, 30.0))
	_check("defaults: social=70", _approx(n.social, 70.0))

	n.update(60.0, false)
	_check("update(60s, acordado): energy cai pra ~70", _approx(n.energy, 70.0))
	_check("update(60s, acordado): curiosity sobe pra ~55", _approx(n.curiosity, 55.0))
	_check("update(60s, acordado): social cai pra ~53.33", _approx(n.social, 53.333, 0.1))

	var n2 := PimpolhoNeeds.new()
	n2.energy = 80.0
	n2.update(30.0, true)
	_check("update(30s, dormindo): energy satura em 100 (não passa)", _approx(n2.energy, 100.0))
	_check("update(dormindo): curiosity não muda", _approx(n2.curiosity, 30.0))
	_check("update(dormindo): social não muda", _approx(n2.social, 70.0))

	var n3 := PimpolhoNeeds.new()
	n3.curiosity = 50.0
	n3.on_explore()
	_check("on_explore(): curiosity -18", _approx(n3.curiosity, 32.0))
	n3.on_play()
	_check("on_play(): curiosity -60 (bem mais que on_explore)", _approx(n3.curiosity, max(0.0, 32.0 - 60.0)))

	var n4 := PimpolhoNeeds.new()
	n4.social = 50.0
	n4.curiosity = 50.0
	n4.on_user_interaction()
	_check("on_user_interaction(): social +30", _approx(n4.social, 80.0))
	_check("on_user_interaction(): curiosity -10", _approx(n4.curiosity, 40.0))

	# mood() — ordem de prioridade importa
	var m := PimpolhoNeeds.new()
	m.energy = 10.0; m.social = 90.0; m.curiosity = 90.0
	_check("mood: energy<25 vence mesmo com social/curiosity altos -> SLEEPY",
		m.mood() == PimpolhoEmotion.Emotion.SLEEPY)

	m.energy = 80.0; m.social = 10.0; m.curiosity = 90.0
	_check("mood: social<25 vence curiosity>75 (quando energy ok) -> SAD",
		m.mood() == PimpolhoEmotion.Emotion.SAD)

	m.energy = 80.0; m.social = 80.0; m.curiosity = 90.0
	_check("mood: curiosity>75 (resto ok) -> FOCUSED",
		m.mood() == PimpolhoEmotion.Emotion.FOCUSED)

	m.energy = 70.0; m.social = 70.0; m.curiosity = 30.0
	_check("mood: energy>60 e social>60, curiosity normal -> HAPPY",
		m.mood() == PimpolhoEmotion.Emotion.HAPPY)

	m.energy = 50.0; m.social = 50.0; m.curiosity = 30.0
	_check("mood: nada extremo -> NORMAL",
		m.mood() == PimpolhoEmotion.Emotion.NORMAL)

	# persistência
	var p := PimpolhoNeeds.new()
	p.energy = 42.0; p.curiosity = 17.0; p.social = 88.0
	var d := p.to_dict()
	var p2 := PimpolhoNeeds.new()
	p2.from_dict(d)
	_check("to_dict/from_dict: round-trip exato", p2.energy == 42.0 and p2.curiosity == 17.0 and p2.social == 88.0)

	var p3 := PimpolhoNeeds.new()
	p3.social = 33.0
	p3.from_dict({"energy": 10.0})  # sem "social" -> mantém o valor atual
	_check("from_dict: chave ausente mantém valor atual (social)", p3.social == 33.0)
	_check("from_dict: chave presente aplica (energy)", p3.energy == 10.0)

	var p4 := PimpolhoNeeds.new()
	p4.from_dict({"energy": 500.0, "curiosity": -50.0})
	_check("from_dict: clampa valor acima do máximo (energy)", p4.energy == 100.0)
	_check("from_dict: clampa valor abaixo do mínimo (curiosity)", p4.curiosity == 0.0)

# ---------------------------------------------------------------------------
# 2. PimpolhoDecisionSystem
# ---------------------------------------------------------------------------
func _test_decision_system() -> void:
	# Cooldown: uma única ação, pedida duas vezes seguidas sem passar o
	# cooldown -> segunda vez devolve null (nada disponível).
	var b1 := PimpolhoDecisionSystem.new()
	b1.add("x", 1.0, 5.0, Callable())
	var needs0 := PimpolhoNeeds.new()
	var d1 := b1.decide(0.0, 100.0, needs0)
	_check("cooldown: primeira chamada escolhe a única ação", d1 != null and d1.id == "x")
	var d2 := b1.decide(1.0, 100.0, needs0)
	_check("cooldown: segunda chamada (1s depois, cooldown 5s) devolve null", d2 == null)
	var d3 := b1.decide(6.0, 100.0, needs0)
	_check("cooldown: depois do cooldown passar, escolhe de novo", d3 != null and d3.id == "x")

	# SLEEP_MIN_IDLE_TIME: sleep não disponível com idle_time baixo.
	var b2 := PimpolhoDecisionSystem.new()
	b2.add("sleep", 1.0, 0.0, Callable())
	_check("sleep bloqueado com idle_time < 25s", b2.decide(0.0, 10.0, needs0) == null)
	_check("sleep liberado com idle_time >= 25s", b2.decide(0.0, 30.0, needs0) != null)

	# Anti-repetição: histórico forçado manualmente, checa o filtro de _available.
	var b3 := PimpolhoDecisionSystem.new()
	b3.add("a", 1.0, 0.0, Callable())
	b3.add("b", 1.0, 0.0, Callable())
	b3._recent_history = ["a", "a"]
	var candidates: Array = b3._available(100.0, 100.0)
	var ids: Array = candidates.map(func(d): return d.id)
	_check("anti-repetição: 'a' usado recentemente é filtrado, resta só 'b'",
		ids.size() == 1 and ids[0] == "b")

	# Pesos reagem às necessidades: sonolência alta favorece sleep/yawn,
	# curiosidade alta favorece wander/look_around. Teste estatístico (sem
	# depender de uma rolagem só, que é aleatória).
	var trials := 3000
	var low_energy_sleep_hits := 0
	var high_energy_sleep_hits := 0
	for i in trials:
		var brain_low := PimpolhoDecisionSystem.new()
		brain_low.add("idle", 5.0, 0.0, Callable())
		brain_low.add("wander", 3.0, 0.0, Callable())
		brain_low.add("look_around", 2.5, 0.0, Callable())
		brain_low.add("gesture", 2.0, 0.0, Callable())
		brain_low.add("yawn", 0.6, 0.0, Callable())
		brain_low.add("sleep", 0.15, 0.0, Callable())
		var needs_low := PimpolhoNeeds.new()
		needs_low.energy = 2.0  # sleepiness ~0.98
		var pick_low := brain_low.decide(1000.0, 1000.0, needs_low)
		if pick_low.id == "sleep" or pick_low.id == "yawn":
			low_energy_sleep_hits += 1

		var brain_high := PimpolhoDecisionSystem.new()
		brain_high.add("idle", 5.0, 0.0, Callable())
		brain_high.add("wander", 3.0, 0.0, Callable())
		brain_high.add("look_around", 2.5, 0.0, Callable())
		brain_high.add("gesture", 2.0, 0.0, Callable())
		brain_high.add("yawn", 0.6, 0.0, Callable())
		brain_high.add("sleep", 0.15, 0.0, Callable())
		var needs_high := PimpolhoNeeds.new()
		needs_high.energy = 95.0  # sleepiness ~0.05
		var pick_high := brain_high.decide(1000.0, 1000.0, needs_high)
		if pick_high.id == "sleep" or pick_high.id == "yawn":
			high_energy_sleep_hits += 1

	var low_rate := float(low_energy_sleep_hits) / trials
	var high_rate := float(high_energy_sleep_hits) / trials
	print("    (estatística: sleep/yawn escolhido %.1f%% com energia crítica vs %.1f%% com energia alta, %d trials)" % [low_rate * 100.0, high_rate * 100.0, trials])
	_check("sonolência: sleep/yawn MUITO mais provável com energia crítica que com energia alta",
		low_rate > high_rate * 3.0 and low_rate > 0.15)

# ---------------------------------------------------------------------------
# 3. InteractiveObject isolado (grupo real da SceneTree, sem a cena completa)
# ---------------------------------------------------------------------------
func _test_interactive_object_isolated() -> void:
	var obj_a := InteractiveObject.new()
	obj_a.need = PimpolhoNeeds.Kind.ENERGY
	obj_a.display_name = "TesteA"
	var obj_b := InteractiveObject.new()
	obj_b.need = PimpolhoNeeds.Kind.ENERGY
	obj_b.display_name = "TesteB"
	add_child(obj_a)
	add_child(obj_b)
	await get_tree().process_frame

	var found := InteractiveObject.find_for(get_tree(), PimpolhoNeeds.Kind.ENERGY)
	_check("find_for: acha um objeto livre do tipo certo", found == obj_a or found == obj_b)

	obj_a.occupy()
	obj_b.occupy()
	var found2 := InteractiveObject.find_for(get_tree(), PimpolhoNeeds.Kind.ENERGY)
	_check("find_for: devolve null quando todos estão ocupados", found2 == null)

	obj_a.release()
	var found3 := InteractiveObject.find_for(get_tree(), PimpolhoNeeds.Kind.ENERGY)
	_check("find_for: volta a achar depois de liberar", found3 == obj_a)

	var found_wrong_kind := InteractiveObject.find_for(get_tree(), PimpolhoNeeds.Kind.CURIOSITY)
	_check("find_for: não confunde Kind diferente (ENERGY != CURIOSITY)", found_wrong_kind == null)

	_check("interaction_position() sem InteractionPoint cai pra global_position",
		obj_a.interaction_position() == obj_a.global_position)

	obj_a.queue_free()
	obj_b.queue_free()
	await get_tree().process_frame

# ---------------------------------------------------------------------------
# 5. Ciclo de sono
# ---------------------------------------------------------------------------
func _test_sleep_cycle() -> void:
	life_controller.sleep_min_duration = 1.5
	life_controller.sleep_max_duration = 2.0
	life_controller.get_needs().energy = 5.0

	_check("pré-condição: Bed está livre", not bed.is_occupied)
	_check("pré-condição: estado é IDLE", state_machine.current_state == PimpolhoState.State.IDLE)

	life_controller._go_to_sleep()
	_check("ao decidir dormir: Bed fica ocupada imediatamente", bed.is_occupied)
	_check("ao decidir dormir: _traveling_to_object fica true (viagem em curso)",
		life_controller._traveling_to_object)
	_check("ao decidir dormir: ainda não entrou em Sleeping (está a caminho)",
		state_machine.current_state == PimpolhoState.State.IDLE)

	var arrived := await _wait_until(func(): return state_machine.current_state == PimpolhoState.State.SLEEPING, 10.0)
	_check("chegou na cama e entrou em Sleeping", arrived)
	_check("_traveling_to_object volta a false ao chegar", not life_controller._traveling_to_object)
	_check("dormindo na cama: pose de dormir com cobertor por cima", pimpolho._is_sleeping_pose
		and bed.get_node("Cover").visible and pimpolho.sleeping_bed == bed)
	var dimmed := await _wait_until(func(): return pimpolho._night != null and pimpolho._night.color.v < 0.9, 3.0)
	_check("dormindo: o quarto escurece", dimmed)

	var woke := await _wait_until(func(): return state_machine.current_state == PimpolhoState.State.IDLE, 10.0)
	_check("acordou sozinho (voltou pra IDLE)", woke)
	var uncovered := await _wait_until(func(): return not bed.get_node("Cover").visible and pimpolho._night.color == Color.WHITE, 5.0)
	_check("acordou: tira o cobertor e acende a luz", uncovered and not pimpolho._is_sleeping_pose)
	_check("Bed foi liberada ao acordar", not bed.is_occupied)
	_check("_current_bed voltou a null", life_controller._current_bed == null)
	_check("_current_target voltou a null", life_controller._current_target == null)
	_check("energia recuperou dormindo (> 5 original)", life_controller.get_needs().energy > 5.0)

# ---------------------------------------------------------------------------
# 5b. Regressão APP-010: acordar na mão (tecla 1/2) enquanto dorme na cama
#     tem que liberar a cama — antes ela ficava ocupada pra sempre e todo
#     sono seguinte caía no fallback "dorme onde estiver".
# ---------------------------------------------------------------------------
func _test_manual_wake_releases_bed() -> void:
	life_controller.get_needs().energy = 5.0
	_check("pré-condição: Bed está livre", not bed.is_occupied)

	life_controller._go_to_sleep()
	var arrived := await _wait_until(func(): return state_machine.current_state == PimpolhoState.State.SLEEPING, 10.0)
	_check("chegou na cama e entrou em Sleeping", arrived)
	_check("Bed ocupada enquanto dorme", bed.is_occupied)

	state_machine.change_state(PimpolhoState.State.LISTENING)  # usuário "acordou" ele na mão
	_check("APP-010: acordado na mão -> Bed liberada", not bed.is_occupied)
	_check("APP-010: _current_bed voltou a null", life_controller._current_bed == null)
	_check("APP-010: _current_target voltou a null", life_controller._current_target == null)

	state_machine.change_state(PimpolhoState.State.IDLE)
	life_controller._go_to_sleep()
	# Ele ainda está em cima da cama, então move_to pode chegar na hora
	# (síncrono) — por isso checa _current_bed, não _traveling_to_object. No
	# fallback "dorme onde estiver" _current_bed nunca é preenchido.
	_check("APP-010: próximo sono usa a cama de novo (não cai no fallback)",
		bed.is_occupied and life_controller._current_bed == bed)

	# Deixa tudo limpo pros próximos testes: dorme, acorda sozinho, libera.
	await _wait_until(func(): return state_machine.current_state == PimpolhoState.State.SLEEPING, 10.0)
	var woke := await _wait_until(func(): return state_machine.current_state == PimpolhoState.State.IDLE, 10.0)
	_check("acordou sozinho depois do segundo sono", woke)
	_check("Bed livre no fim", not bed.is_occupied)

# ---------------------------------------------------------------------------
# 6. Ciclo de brincar + regressão do bug (roleta pausada durante TODA a
#    interação, não só a viagem)
# ---------------------------------------------------------------------------
func _test_play_cycle_and_bugfix() -> void:
	toy.interaction_duration = 1.0
	life_controller.get_needs().curiosity = 90.0

	_check("pré-condição: Toy está livre", not toy.is_occupied)

	life_controller._last_action_id = "__sentinela_antes_do_bug__"
	life_controller._go_play_with(toy)

	_check("ao decidir brincar: Toy fica ocupado imediatamente", toy.is_occupied)
	_check("ao decidir brincar: _traveling_to_object fica true", life_controller._traveling_to_object)

	# Regressão do bug: chamar _on_tick() várias vezes DURANTE a viagem e a
	# brincadeira não pode mudar _last_action_id nem o estado — isso é
	# exatamente o que estava quebrado antes da correção (a roleta ficava
	# livre assim que ele CHEGAVA no brinquedo, antes de terminar de brincar).
	var tick_interference := false
	for i in 8:
		await get_tree().create_timer(0.08).timeout
		life_controller._on_tick()
		if life_controller._last_action_id != "__sentinela_antes_do_bug__":
			tick_interference = true
		if state_machine.current_state != PimpolhoState.State.IDLE:
			tick_interference = true
		if not toy.is_occupied and life_controller._traveling_to_object:
			tick_interference = true
	_check("BUGFIX: _on_tick() chamado durante viagem+brincadeira NUNCA consultou o cérebro de novo",
		not tick_interference)
	var playing := await _wait_until(func(): return pimpolho._is_playing_pose, 5.0)
	_check("brincando: carinha feliz", playing and pimpolho.current_emotion == PimpolhoEmotion.Emotion.HAPPY)

	var finished := await _wait_until(func(): return not life_controller._traveling_to_object, 10.0)
	_check("brincadeira terminou (viagem + interaction_duration completos)", finished)
	_check("Toy foi liberado ao terminar de brincar", not toy.is_occupied)
	_check("parou de brincar: volta a expressão normal", not pimpolho._is_playing_pose
		and pimpolho.current_emotion != PimpolhoEmotion.Emotion.HAPPY)
	# -60 de on_play() é parcialmente compensado pela subida ambiente de
	# curiosity (acordado, não explorando) durante o tempo de viagem+espera —
	# por isso a margem é folgada (35), não os 60 exatos: o que importa aqui é
	# que a queda é CLARAMENTE maior que os -18 de um on_explore comum.
	_check("curiosidade caiu bem mais que um on_explore comum (efeito do on_play)",
		life_controller.get_needs().curiosity <= 90.0 - 35.0)
	_check("_current_target voltou a null depois de brincar", life_controller._current_target == null)

# ---------------------------------------------------------------------------
# 7. Fallbacks sem objeto livre
# ---------------------------------------------------------------------------
func _test_fallbacks() -> void:
	state_machine.change_state(PimpolhoState.State.IDLE)
	bed.is_occupied = true
	toy.is_occupied = true

	life_controller.get_needs().energy = 5.0
	life_controller._go_to_sleep()
	_check("sem cama livre: cai pro fallback e dorme na hora (síncrono, sem travar)",
		state_machine.current_state == PimpolhoState.State.SLEEPING)
	state_machine.change_state(PimpolhoState.State.IDLE)  # o wake timer antigo vai no-opar sozinho

	var before_pos: Vector2 = pimpolho.position
	life_controller.get_needs().curiosity = 95.0
	life_controller._wander()
	_check("sem brinquedo livre: _wander() não trava nem entra em modo 'indo brincar'",
		not life_controller._traveling_to_object)

	bed.is_occupied = false
	toy.is_occupied = false
	pimpolho.position = before_pos

# ---------------------------------------------------------------------------
# 8. walkable_area / _clamped (Fase 2)
# ---------------------------------------------------------------------------
func _test_walkable_area() -> void:
	var area: Rect2 = life_controller.walkable_area
	var inside := Vector2(area.position.x + area.size.x * 0.5, area.position.y + area.size.y * 0.5)
	_check("_clamped: ponto já dentro da área não muda", life_controller._clamped(inside) == inside)

	var far_outside := Vector2(-99999.0, 99999.0)
	var clamped: Vector2 = life_controller._clamped(far_outside)
	var min_pos: Vector2 = area.position
	var max_pos: Vector2 = area.position + area.size
	_check("_clamped: ponto bem fora da área volta pra dentro dos limites (X)",
		clamped.x >= min_pos.x and clamped.x <= max_pos.x)
	_check("_clamped: ponto bem fora da área volta pra dentro dos limites (Y)",
		clamped.y >= min_pos.y and clamped.y <= max_pos.y)

# ---------------------------------------------------------------------------
# 9. get_debug_target_info (HUD)
# ---------------------------------------------------------------------------
func _test_debug_target_info() -> void:
	_check("sem objeto em uso: devolve '—'", life_controller.get_debug_target_info() == "—")

	bed.occupy()
	life_controller._current_target = bed
	var info: String = life_controller.get_debug_target_info()
	_check("com objeto em uso: menciona o display_name", info.find(bed.display_name) != -1)
	_check("com objeto em uso: menciona 'ocupado'", info.find("ocupado") != -1)
	bed.release()
	life_controller._current_target = null

# ---------------------------------------------------------------------------
# 10. Cérebro v0 — simula o Core mandando mensagens (sem rede: chama o mesmo
#     ponto de entrada que o WebSocket usa, BrainClient._handle)
# ---------------------------------------------------------------------------
func _core(message: Dictionary) -> void:
	room.brain_client._handle(JSON.stringify(message))

func _test_brain_actions() -> void:
	var client: PimpolhoBrainClient = room.brain_client
	var actions: PimpolhoBrainActions = room.brain_actions
	var chat = room.chat
	# Desliga a autonomia aqui (roleta só com "idle"): uma ida espontânea ao
	# brinquedo/cama no meio do teste roubaria os comandos do cérebro.
	await _wait_until(func(): return not life_controller._traveling_to_object, 30.0)
	var quiet := PimpolhoDecisionSystem.new()
	quiet.add("idle", 1.0, 0.0, Callable())
	life_controller._brain = quiet
	state_machine.change_state(PimpolhoState.State.IDLE)
	bed.release()
	toy.release()

	var status: Dictionary = life_controller.get_status()
	_check("get_status: tem estado, humor e necessidades",
		status.has("state") and status.has("mood") and status.has("energy") and status.has("social"))
	_check("get_status: estado em minúsculas ('idle')", status["state"] == "idle")

	_core({"type": "welcome", "brain": "offline", "version": "teste"})
	_check("welcome guarda o nome do cérebro", client.brain_name == "offline")

	actions.begin_turn("u1")
	_check("mensagem enviada -> THINKING", state_machine.current_state == PimpolhoState.State.THINKING)

	_core({"type": "action", "reply_to": "u1", "name": "mostrar_emocao", "args": {"emocao": "orgulhoso", "segundos": 30}})
	_check("mostrar_emocao aplica a expressão", pimpolho.current_emotion == PimpolhoEmotion.Emotion.PROUD)
	_check("emoção inválida é recusada", not actions.apply("mostrar_emocao", {"emocao": "pirado"}))
	_check("ação desconhecida é recusada", not actions.apply("voar_pela_janela", {}))

	_core({"type": "action", "reply_to": "u1", "name": "falar", "args": {"texto": "Oi! Que bom te ver."}})
	_check("falar -> SPEAKING", state_machine.current_state == PimpolhoState.State.SPEAKING)
	_check("falar mostra o balão com o texto", chat.is_bubble_visible() and chat.bubble_text() == "Oi! Que bom te ver.")

	_core({"type": "done", "reply_to": "u1"})
	_check("done no meio da fala não corta a fala", state_machine.current_state == PimpolhoState.State.SPEAKING)
	var back := await _wait_until(func(): return state_machine.current_state == PimpolhoState.State.IDLE, 10.0)
	_check("depois da fala volta pra IDLE", back)

	actions.begin_turn("u2")
	_core({"type": "done", "reply_to": "u2"})
	_check("done sem fala: THINKING -> IDLE", state_machine.current_state == PimpolhoState.State.IDLE)

	_core({"type": "action", "name": "mostrar_painel", "args": {"titulo": "Lista", "texto": "1. pão\n2. leite"}})
	_check("mostrar_painel abre o painel", chat.is_panel_visible())

	var confirmations := []
	client.confirm_requested.connect(func(id, _t, _s): confirmations.append(id))
	_core({"type": "confirm_request", "request_id": "c1", "title": "Registrar pedido de projeto?", "summary": "titulo: x"})
	_check("confirm_request mostra a confirmação", chat.is_confirm_visible() and confirmations == ["c1"])
	chat._answer_confirm(false)
	_check("responder fecha a confirmação", not chat.is_confirm_visible())

	_core({"type": "action", "name": "ir_ate", "args": {"lugar": "brinquedo"}})
	_check("ir_ate trava a autonomia durante a viagem", life_controller._traveling_to_object)
	var arrived := await _wait_until(func(): return not life_controller._traveling_to_object, 30.0)
	_check("ir_ate brinquedo: chegou", arrived and pimpolho.position.distance_to(toy.interaction_position()) < 40.0)
	_check("ir_ate não ocupa o brinquedo", not toy.is_occupied)
	_check("ir_ate lugar inexistente é recusado", not life_controller.command_go_to("lua"))

	# Dormir mandado pelo cérebro funciona mesmo com ele "falando" (a conversa
	# é que mandou), e acordar devolve a cama.
	actions.begin_turn("u3")
	_core({"type": "action", "reply_to": "u3", "name": "fazer_acao", "args": {"acao": "dormir"}})
	var slept := await _wait_until(func(): return state_machine.current_state == PimpolhoState.State.SLEEPING, 30.0)
	_check("fazer_acao dormir: foi pra cama e dormiu", slept and bed.is_occupied)
	_core({"type": "done", "reply_to": "u3"})
	_check("dormindo, o done não acorda ele", state_machine.current_state == PimpolhoState.State.SLEEPING)

	actions.begin_turn("u4")
	_check("mensagem com ele dormindo não acorda sozinha", state_machine.current_state == PimpolhoState.State.SLEEPING)
	_core({"type": "action", "reply_to": "u4", "name": "fazer_acao", "args": {"acao": "acordar"}})
	_check("fazer_acao acordar -> IDLE", state_machine.current_state == PimpolhoState.State.IDLE)
	_check("acordar pelo cérebro libera a cama", not bed.is_occupied)
	_core({"type": "done", "reply_to": "u4"})

	_check("acordar já acordado é recusado", not life_controller.command_action("acordar"))
	_check("ação de corpo inexistente é recusada", not life_controller.command_action("voar"))

# ---------------------------------------------------------------------------
# 11. Voz
# ---------------------------------------------------------------------------
func _wav(seconds: float, rate: int, stereo: bool, left: int, right: int) -> AudioStreamWAV:
	var frames := int(seconds * rate)
	var channels := 2 if stereo else 1
	var data := PackedByteArray()
	data.resize(frames * channels * 2)
	for i in frames:
		data.encode_s16(i * channels * 2, left)
		if stereo:
			data.encode_s16(i * channels * 2 + 2, right)
	var wav := AudioStreamWAV.new()
	wav.format = AudioStreamWAV.FORMAT_16_BITS
	wav.mix_rate = rate
	wav.stereo = stereo
	wav.data = data
	return wav

func _test_voice() -> void:
	var client: PimpolhoBrainClient = room.brain_client
	var chat = room.chat
	var voice: PimpolhoVoice = room.voice

	var stereo := _wav(1.0, 44100, true, 8000, 4000)
	var pcm := PimpolhoVoicePacker.to_pcm16_mono_16k(stereo)
	_check("packer: 1 s de 44,1 kHz estéreo vira 16000 amostras mono", pcm.size() == 32000)
	_check("packer: estéreo vira a média dos canais", pcm.decode_s16(0) == 6000 and pcm.decode_s16(31998) == 6000)
	_check("packer: duração calculada", _approx(PimpolhoVoicePacker.duration_seconds(stereo), 1.0, 0.01))
	var mono16 := _wav(0.5, 16000, false, -1234, 0)
	var same := PimpolhoVoicePacker.to_pcm16_mono_16k(mono16)
	_check("packer: mono 16 kHz passa direto", same.size() == 16000 and same.decode_s16(100) == -1234)
	var eight := AudioStreamWAV.new()
	eight.format = AudioStreamWAV.FORMAT_8_BITS
	_check("packer: formato não suportado devolve vazio", PimpolhoVoicePacker.to_pcm16_mono_16k(eight).is_empty())

	_core({"type": "welcome", "brain": "offline", "stt": "pronto"})
	_check("welcome guarda o status da voz", client.stt_status == "pronto")
	_core({"type": "transcript", "reply_to": "a1", "text": "oi pimpolho"})
	_check("transcript aparece como 'Você: ...'", chat.heard_text() == "Você: oi pimpolho")

	state_machine.change_state(PimpolhoState.State.LISTENING)
	_check("gravação curta demais é ignorada", chat.send_recording(_wav(0.1, 16000, false, 0, 0)) == "")
	_check("...e ele volta pra IDLE", state_machine.current_state == PimpolhoState.State.IDLE)
	_check("sem Core conectado, não manda áudio", chat.send_recording(stereo) == "")

	var queued := client.send_user_message("oi", {})
	_check("sem Core: mensagem digitada fica na fila (servidor acordando)", queued != "" and client.has_pending())
	for i in PimpolhoBrainClient.MAX_PENDING:
		client.send_user_message("mais %d" % i, {})
	_check("fila tem limite", client.send_user_message("demais", {}) == "")
	client.drop_pending()
	_check("drop_pending esvazia a fila", not client.has_pending())
	# Tela acendeu: com o socket caído, reconecta na hora (sem esperar a espera crescente).
	var old_auto := client.autoconnect
	var old_url := client.url
	client.autoconnect = true
	client.url = "ws://"  # inválido: não abre conexão de verdade
	client._was_open = true
	client._retry_at = 999999.0
	client._notification(Node.NOTIFICATION_APPLICATION_RESUMED)
	_check("app voltou ao primeiro plano: registra a queda e tenta reconectar",
		not client._was_open and client._retry_at < 999999.0)
	client.autoconnect = old_auto
	client.url = old_url
	room.brain_actions.begin_turn("t1")
	chat._on_connection_changed(false, "")
	_check("conexão caiu no meio da resposta: para de pensar", not room.brain_actions.is_waiting()
		and room.state_machine.current_state != PimpolhoState.State.THINKING)

	_check("headless: sem voz de TTS, fica só no balão", not voice.can_speak())
	voice.speak("teste")  # não pode quebrar
	chat._run_command("/voz off")
	_check("/voz off desliga a voz", not voice.enabled)
	chat._run_command("/voz on")
	_check("/voz on liga de novo", voice.enabled)
	chat._run_command("/logs alexa")
	_check("/logs sem servidor avisa em vez de mandar", chat._bubble_label.text.contains("sem servidor"))

	# Atualizador (pacote .pck sem reinstalar o APK).
	var upd = get_node("/root/Atualizador")
	_check("pacote mais novo e do mesmo nativo serve", upd.pack_fits({"versao": 12, "nativo": 1}, 10, 1))
	_check("pacote mais velho que o APK não serve", not upd.pack_fits({"versao": 9, "nativo": 1}, 10, 1))
	_check("pacote de outro nativo não serve (precisa de APK)", not upd.pack_fits({"versao": 12, "nativo": 2}, 10, 1))
	_check("autoload Atualizador existe e não baixa nada fora do celular",
		upd != null and not upd.enabled())
	chat.update_now()
	_check("botão Atualizar fora do celular: mostra a versão e não quebra", chat.update_state == "Atualizar")
	# Botões de cima: redondos, só ícone (mesmo estilo dos de baixo), e o estado muda a cor.
	_check("botões de cima são redondos e sem texto",
		chat._update_button.text == "" and chat._listen_button.text == ""
		and chat._update_button.custom_minimum_size == Vector2(56, 56))
	chat.set_update_state("Reabrir")
	var ready_style := chat._update_button.get_theme_stylebox("normal") as StyleBoxFlat
	_check("versão nova baixada: Atualizar fica verde", ready_style.bg_color == chat.READY_COLOR)
	chat.set_update_state("Buscando...")
	chat._spin_update_icon(0.1)
	_check("procurando versão: a setinha gira", chat._update_icon.rotation > 0.0)
	chat.set_update_state("Atualizar")
	_check("parado: a setinha volta pro lugar", chat._update_icon.rotation == 0.0)
	# Acordando: o selo diz se está chamando o PC ou acordando a nuvem, e a dica se não der.
	var bc = chat.brain_client
	var saved := [bc.active, bc.reserve_url]
	bc.reserve_url = ""
	bc.active = "principal"
	_check("sem reserva: selo diz que está chamando o PC", chat.waking_text() == "chamando o PC...")
	_check("sem reserva: a dica ensina o /reserva", chat.wake_failed_hint().contains("/reserva"))
	bc.reserve_url = "wss://reserva.exemplo/ws"
	bc.active = "reserva"
	_check("na reserva: selo diz que está acordando a nuvem", chat.waking_text() == "acordando a nuvem...")
	_check("com reserva: a dica mostra os dois endereços", chat.wake_failed_hint().contains("wss://reserva.exemplo/ws"))
	bc.active = saved[0]
	bc.reserve_url = saved[1]
	_check("status leva a versão do app", chat._status().has("app"))

	# Fala com áudio do Core (Piper): WAV vira AudioStreamWAV e a voz do celular não repete.
	var pcm16 := PackedByteArray()
	pcm16.resize(2205 * 2)
	var wav := PackedByteArray()
	wav.append_array("RIFF".to_ascii_buffer())
	var header := PackedByteArray()
	header.resize(4)
	header.encode_u32(0, 36 + pcm16.size())
	wav.append_array(header)
	wav.append_array("WAVEfmt ".to_ascii_buffer())
	var fmt := PackedByteArray()
	fmt.resize(20)
	fmt.encode_u32(0, 16)
	fmt.encode_u16(4, 1)
	fmt.encode_u16(6, 1)
	fmt.encode_u32(8, 22050)
	fmt.encode_u32(12, 44100)
	fmt.encode_u16(16, 2)
	fmt.encode_u16(18, 16)
	wav.append_array(fmt)
	wav.append_array("data".to_ascii_buffer())
	var data_size := PackedByteArray()
	data_size.resize(4)
	data_size.encode_u32(0, pcm16.size())
	wav.append_array(data_size)
	wav.append_array(pcm16)
	var stream := PimpolhoVoice.wav_from_bytes(wav)
	_check("WAV do Piper vira AudioStreamWAV (22050 Hz mono)",
		stream != null and stream.mix_rate == 22050 and not stream.stereo and stream.data.size() == pcm16.size())
	_check("lixo não vira áudio", PimpolhoVoice.wav_from_bytes("nada".to_ascii_buffer()) == null)
	_check("bus Robo existe com efeitos", AudioServer.get_bus_index("Robo") != -1
		and AudioServer.get_bus_effect_count(AudioServer.get_bus_index("Robo")) == 3)
	room.brain_actions.apply("falar", {"texto": "Oi!", "audio": Marshalls.raw_to_base64(wav)})
	_check("falar com áudio: toca o áudio e pula a voz do celular", not voice._skip_next_tts)
	room.brain_actions.apply("falar", {"texto": "Já volto", "voz": "servidor"})
	_check("falar com voz=servidor: balão na hora, sem voz do celular", not voice._skip_next_tts)
	_check("voz_audio com áudio é aceito", room.brain_actions.apply("voz_audio", {"texto": "Já volto", "audio": Marshalls.raw_to_base64(wav)}))
	voice.stop()
	_check("voz_audio sem áudio: fica só no balão (sem trocar de voz)", room.brain_actions.apply("voz_audio", {"texto": "Já volto"})
		and not voice.is_playing_audio())
	voice.stop()
	room.brain_actions.apply("falar", {"texto": "Oi. Tudo bem? Que legal.", "voz": "servidor", "partes": 3})
	_check("esperando os pedaços da fala conta como falando", voice.is_busy() and voice._pending_parts == 3)
	for i in 2:
		room.brain_actions.apply("voz_audio", {"texto": "x"})
	_check("entre um pedaço e outro ainda está falando (não corta)", voice.is_busy() and voice._pending_parts == 1)
	room.brain_actions.apply("voz_audio", {"texto": "x"})
	voice.stop()
	_check("último pedaço chegou e parou: acabou a fala", not voice.is_busy())
	var giggle := PimpolhoVoice.giggle_stream(0)
	var giggle_seconds := giggle.data.size() / 2.0 / giggle.mix_rate
	_check("risadinha de robô é gerada em código (curtinha)", giggle_seconds > 0.4 and giggle_seconds < 1.0)
	_check("cada estilo de risada soa diferente", PimpolhoVoice.giggle_stream(1).data != giggle.data)
	var giggles_before: int = voice._giggle_style
	room.brain_actions.apply("falar", {"texto": "Haha, essa foi boa!", "voz": "servidor", "partes": 1})
	_check("fala sem risada=true não ri", voice._giggle_style == giggles_before)
	voice.stop()
	room.brain_actions.apply("falar", {"texto": "Haha, essa foi boa!", "voz": "servidor", "partes": 1, "risada": true})
	_check("fala com risada toca a risadinha antes da voz", voice._giggle_style == giggles_before + 1
		and voice.is_busy() and voice._pending_parts == 1)
	room.brain_actions.apply("voz_audio", {"texto": "Essa foi boa!"})
	voice.stop()
	var beep := PimpolhoVoice.beep_stream(1)
	_check("bipezinho de robô é gerado em código (curto)", beep.data.size() > 2000
		and beep.data.size() / 2.0 / beep.mix_rate < 0.5)
	chat._run_command("/voz bip off")
	_check("/voz bip off desliga os bipes", not voice.beeps)
	chat._run_command("/voz bip on")
	_check("/voz bip on liga de volta", voice.beeps)
	_check("voz do Core sai limpa por padrão (sem efeito robô)", not voice.robot and voice._player.bus == "Master")
	chat._run_command("/voz robo off")
	_check("/voz robo off tira o efeito", not voice.robot and voice._player.bus == "Master")
	chat._run_command("/voz robo on")
	_check("/voz robo on põe de volta", voice.robot and voice._player.bus == "Robo")
	voice.set_robot(false)  # volta ao padrão (fica salvo em user://, valeria pra próxima rodada)

# ---------------------------------------------------------------------------
# 12. Modo ouvinte: detector de fala, "Pimpolho" decidido pelo Core, comandos
# ---------------------------------------------------------------------------
func _tone(seconds: float, amplitude: float, rate := 16000.0) -> PackedVector2Array:
	var frames := PackedVector2Array()
	for i in int(seconds * rate):
		var v := amplitude * sin(TAU * 220.0 * i / rate)
		frames.append(Vector2(v, v))
	return frames

func _test_listener() -> void:
	var record_bus := AudioServer.get_bus_index("Record")
	_check("microfone não toca no alto-falante (sem microfonia)",
		record_bus != -1 and AudioServer.get_bus_volume_db(record_bus) <= -60.0)
	var listener := PimpolhoListener.new()
	add_child(listener)
	var got := []
	listener.utterance.connect(func(pcm): got.append(pcm))
	listener.feed(_tone(0.5, 0.001), 16000.0)
	listener.feed(_tone(0.8, 0.3), 16000.0)
	listener.feed(_tone(0.5, 0.001), 16000.0)
	_check("ouvinte: ainda falando (pausa curta) não manda nada", got.is_empty() and listener.is_speaking())
	listener.feed(_tone(1.0, 0.001), 16000.0)
	_check("ouvinte: parou de falar -> manda um trecho", got.size() == 1)
	var seconds: float = got[0].size() / 2.0 / 16000.0 if got.size() == 1 else 0.0
	_check("ouvinte: trecho tem a fala inteira (+ um pouco de antes e o silêncio)", seconds > 1.5 and seconds < 2.6)

	var longe := PimpolhoListener.new()
	add_child(longe)
	var got_far := []
	longe.utterance.connect(func(pcm): got_far.append(pcm))
	longe.feed(_tone(0.5, 0.001), 16000.0)
	longe.feed(_tone(0.8, 0.016), 16000.0)  # voz baixinha, de longe (RMS ~0,011)
	longe.feed(_tone(PimpolhoListener.END_SILENCE + 0.3, 0.001), 16000.0)
	_check("ouvinte: pega voz baixinha de longe", got_far.size() == 1)
	longe.queue_free()

	var claps := [0]
	listener.clap.connect(func(): claps[0] += 1)
	listener.feed(_tone(0.1, 0.4), 16000.0)  # estalo
	listener.feed(_tone(1.5, 0.001), 16000.0)
	_check("ouvinte: estalo curto não vira fala", got.size() == 1)
	_check("ouvinte: estalo alto e curto vira palma", claps[0] == 1)

	# Interromper: enquanto ele fala (pausado), só o eco dele não conta; gente falando alto, sim.
	var talker := PimpolhoListener.new()
	add_child(talker)
	var barges := [0]
	var talk_got := []
	talker.barged_in.connect(func(): barges[0] += 1)
	talker.utterance.connect(func(pcm): talk_got.append(pcm))
	talker.paused = true
	talker.feed(_tone(2.0, 0.05), 16000.0)  # eco da voz dele
	_check("interromper: o eco da própria voz não interrompe", barges[0] == 0 and not talker.is_speaking())
	talker.feed(_tone(0.5, 0.4), 16000.0)  # alguém fala bem mais alto
	_check("interromper: falar alto por cima dele interrompe", barges[0] == 1 and talker.barged and not talker.paused)
	talker.feed(_tone(1.5, 0.001), 16000.0)
	_check("interromper: o que a pessoa falou vira um trecho normal", talk_got.size() == 1 and not talker.barged)
	talker.queue_free()

	var dropped := [0]
	listener.discarded.connect(func(): dropped[0] += 1)
	listener.feed(_tone(0.3, 0.3), 16000.0)
	listener.paused = true  # ele começou a falar: descarta o que estava ouvindo
	_check("ouvinte: pausado limpa o que estava ouvindo", not listener.is_speaking())
	_check("ouvinte: pausado no meio avisa que descartou (a fala em pedaços é cancelada)", dropped[0] == 1)
	listener.queue_free()

	# Escuta em tempo real: os pedaços saem enquanto fala e somam o trecho inteiro.
	var streamer := PimpolhoListener.new()
	add_child(streamer)
	var pieces := []
	var whole := []
	var gone := [0]
	streamer.speech_chunk.connect(func(pcm): pieces.append(pcm))
	streamer.utterance.connect(func(pcm): whole.append(pcm))
	streamer.discarded.connect(func(): gone[0] += 1)
	streamer.feed(_tone(0.5, 0.001), 16000.0)
	streamer.feed(_tone(0.8, 0.3), 16000.0)
	_check("tempo real: pedaços saem enquanto ainda está falando", pieces.size() >= 5 and whole.is_empty())
	streamer.feed(_tone(PimpolhoListener.END_SILENCE + 0.3, 0.001), 16000.0)
	var sent := 0
	for p in pieces:
		sent += p.size()
	_check("tempo real: os pedaços somam o trecho inteiro", whole.size() == 1 and sent == whole[0].size())
	streamer.feed(_tone(0.5, 0.001), 16000.0)
	streamer.feed(_tone(0.1, 0.3), 16000.0)  # barulho curtinho
	streamer.feed(_tone(PimpolhoListener.END_SILENCE + 0.3, 0.001), 16000.0)
	_check("tempo real: barulho curto avisa que descartou", gone[0] == 1 and whole.size() == 1)
	streamer.queue_free()

	var client: PimpolhoBrainClient = room.brain_client
	var actions: PimpolhoBrainActions = room.brain_actions
	var chat = room.chat
	chat._listen_ids.assign(["a77", "a78"])
	_core({"type": "transcript", "reply_to": "a77", "text": "vou na padaria", "ignorado": true})
	_check("ouvinte: fala sem o nome é ignorada (não vira turno)", chat._listen_ids == ["a78"] and not actions.is_waiting())
	chat.listener.enabled = true
	chat._update_listener()
	_check("ouvinte: esperando a transcrição o ouvido segue aberto", not chat.listener.paused)
	chat.listener.enabled = false
	_core({"type": "transcript", "reply_to": "a78", "text": "Pimpolho, oi"})
	_check("ouvinte: com o nome vira turno de conversa", chat._listen_ids.is_empty() and actions.is_waiting())
	chat.listener.enabled = true
	_core({"type": "done", "reply_to": "a78"})
	_check("ouvinte: depois da resposta abre a janela de conversa", chat.in_conversation() and not actions.is_waiting())
	chat.listener.enabled = false
	_check("ouvinte: status leva o modo ouvinte", chat._status().has("ouvinte"))
	_core({"type": "welcome", "brain": "assinatura", "stt": "pronto", "recursos": ["audio_stream"]})
	_check("tempo real: welcome do Core diz que aceita pedaços", "audio_stream" in client.features)
	chat._stream_id = "s90"
	_core({"type": "transcript_parcial", "reply_to": "s90", "text": "Pimpolho que horas"})
	_check("tempo real: legenda aparece enquanto fala", "Pimpolho que horas…" in chat.heard_text())
	chat._on_speech_discarded()
	_check("tempo real: barulho descartado fecha a fala em pedaços", chat._stream_id == "")
	chat.listener.enabled = true
	_core({"type": "transcript", "reply_to": "s91", "text": "vou na padaria", "ignorado": true})
	_check("tempo real: mostra o que ouviu quando não era com ele", "padaria" in chat.heard_text() and "comigo" in chat.heard_text())
	chat.listener.enabled = false
	chat._on_clap()
	chat._on_clap()
	_check("duas palmas: ele atende (pulinho + 'me chamou?')", "chamou" in chat.bubble_text() and chat.in_conversation())
	chat.voice.expect_server_audio(2)
	chat.poke_pimpolho()
	_check("tocar nele enquanto fala: ele para", not chat.voice.is_busy())
	_check("o Pimpolho fica embaixo do dedo quando toca nele",
		chat._is_on_pimpolho(room.pimpolho.get_global_transform_with_canvas().origin + Vector2(0, -40))
		and not chat._is_on_pimpolho(Vector2(5, 5)))

	# Cópia da memória: o Core manda "backup" (não vira ação no Pimpolho) e o app devolve no hello.
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PimpolhoBrainClient.BACKUP_PATH))
	_core({"type": "action", "name": "backup", "args": {"memoria": ["se chama Pedro"], "conversa": []}})
	_check("backup: guardado no celular", client.load_backup().get("memoria", []) == ["se chama Pedro"])
	client.reset_conversation()
	_check("backup: /reset esquece a conversa mas mantém os fatos",
		not client.load_backup().has("conversa") and client.load_backup().has("memoria"))
	DirAccess.remove_absolute(ProjectSettings.globalize_path(PimpolhoBrainClient.BACKUP_PATH))

	var commands := []
	actions.app_command.connect(func(c): commands.append(c))
	_check("comando_app: aceita ouvir_desligar", actions.apply("comando_app", {"comando": "ouvir_desligar"}))
	_check("comando_app: recusa comando desconhecido", not actions.apply("comando_app", {"comando": "formatar"}))
	_check("comando_app: emitiu só o válido", commands == ["ouvir_desligar"])

# ---------------------------------------------------------------------------
# 13. Alarmes: guardados e tocados no celular
# ---------------------------------------------------------------------------
func _test_alarms() -> void:
	var path := "user://alarmes_teste.json"
	DirAccess.remove_absolute(ProjectSettings.globalize_path(path))
	var clock := PimpolhoAlarmClock.new()
	clock.save_path = path
	var now := 1_000_000.0
	var local := {"year": 2026, "month": 12, "day": 7, "hour": 22, "minute": 0, "second": 0}

	var timer = clock.handle({"tipo": "timer", "segundos": 600, "texto": "tirar o miojo"}, now, local)
	_check("timer de 10 min toca daqui a 600 s", timer is Dictionary and _approx(timer["quando"], now + 600.0))
	var wake = clock.handle({"tipo": "alarme", "horario": "07:00", "texto": "Hora de acordar!"}, now, local)
	_check("alarme 07:00 às 22:00 = amanhã (+9 h)", wake is Dictionary and _approx(wake["quando"], now + 9 * 3600.0))
	var later = clock.handle({"tipo": "alarme", "horario": "23:30", "texto": "dormir"}, now, local)
	_check("alarme 23:30 às 22:00 = hoje (+1h30)", later is Dictionary and _approx(later["quando"], now + 5400.0))
	var dated = clock.handle({"tipo": "lembrete", "horario": "09:00", "data": "09/12/2026", "texto": "pagar o boleto"}, now, local)
	_check("lembrete com data: 09/12 09:00 (+35 h)", dated is Dictionary and _approx(dated["quando"], now + 35 * 3600.0))
	_check("horário que não dá pra entender é recusado", clock.handle({"tipo": "alarme", "horario": "sete"}, now, local) == null)
	_check("data que já passou é recusada",
		clock.handle({"tipo": "lembrete", "horario": "09:00", "data": "01/01/2020", "texto": "x"}, now, local) == null)
	_check("4 marcados, em ordem de horário", clock.alarms.size() == 4 and clock.alarms[0]["texto"] == "tirar o miojo")
	_check("resumo pro cérebro tem o texto", "boleto" in clock.describe(now))

	var reloaded := PimpolhoAlarmClock.new()
	reloaded.save_path = path
	reloaded.load_alarms()
	_check("alarmes sobrevivem a fechar o app", reloaded.alarms.size() == 4)

	_check("cancelar o do miojo", clock.cancel("miojo") == 1 and clock.alarms.size() == 3)
	var rang := []
	clock.rang.connect(func(a): rang.append(a))
	clock.check(now + 5400.0 + 1.0)
	_check("na hora certa toca (e sai da lista)", rang.size() == 1 and rang[0]["texto"] == "dormir" and clock.alarms.size() == 2)
	clock.check(now + 9 * 3600.0 + 7 * 3600.0)
	_check("atrasado demais (app fechado) some sem tocar", rang.size() == 1 and clock.alarms.size() == 1)
	_check("cancelar todos", clock.handle({"tipo": "cancelar", "texto": "todos"}, now, local) is Dictionary and clock.alarms.is_empty())
	clock.add("lembrete", now + 60.0, "pagar o boleto")
	clock.add("lembrete", now + 120.0, "ligar pra vó")
	_check("cancelar 'lembrete do boleto' apaga só o do boleto",
		clock.cancel("lembrete do boleto") == 1 and clock.alarms.size() == 1 and clock.alarms[0]["texto"] == "ligar pra vó")
	_check("cancelar pelo tipo ainda vale quando nenhum texto bate", clock.cancel("lembrete") == 1 and clock.alarms.is_empty())
	clock.free()
	reloaded.free()

	# Integração: o cérebro manda "alarme", o app guarda, e quando toca: bipe + balão.
	var chat = room.chat
	chat.alarm_clock.cancel("todos")
	_check("ação alarme do Core é aceita", room.brain_actions.apply("alarme", {"tipo": "timer", "segundos": 60, "texto": "miojo"}))
	_check("ação alarme marcou no celular", chat.alarm_clock.alarms.size() == 1)
	_check("status leva os alarmes pro cérebro", "miojo" in str(chat._status().get("alarmes", "")))
	_check("tipo inválido é recusado", not room.brain_actions.apply("alarme", {"tipo": "explodir"}))
	chat._on_alarm_rang({"tipo": "timer", "texto": "miojo"})
	_check("tocando: bipe e balão com o texto", chat.is_ringing() and "miojo" in chat.bubble_text())
	chat.stop_ringing()
	_check("parou o bipe", not chat.is_ringing())
	chat._run_command("/timer 5 chá")
	_check("/timer 5 marca sem precisar do cérebro", chat.alarm_clock.alarms.size() == 2)
	chat._run_command("/alarmes cancelar")
	_check("/alarmes cancelar apaga tudo", chat.alarm_clock.alarms.is_empty())
	_check("bipe gerado em código tem som", PimpolhoChat_beep_ok(chat))

func PimpolhoChat_beep_ok(chat) -> bool:
	var beep: AudioStreamWAV = chat.beep_stream()
	return beep != null and beep.data.size() > 10000

# ---------------------------------------------------------------------------
# 14. Tela em pé (celular) e deitada (tablet na estante)
# ---------------------------------------------------------------------------
func _test_screen_layout() -> void:
	var portrait := PimpolhoScreenLayout.compute(Vector2(1080, 2400))
	_check("em pé: quarto inteiro na largura, sem deslocar", not portrait["landscape"]
		and portrait["base"] == Vector2i(720, 1280) and portrait["offset"] == Vector2.ZERO)
	var tablet := PimpolhoScreenLayout.compute(Vector2(1280, 800))
	var vis: Vector2 = tablet["visible"]
	_check("deitado: altura fixa e largura da tela", tablet["landscape"]
		and _approx(vis.y, PimpolhoScreenLayout.LANDSCAPE_HEIGHT) and _approx(vis.x, PimpolhoScreenLayout.LANDSCAPE_HEIGHT * 1.6))
	var off: Vector2 = tablet["offset"]
	var room_scale: float = tablet["scale"]
	_check("deitado: quarto centralizado, sem cortar o topo",
		_approx(off.x, (vis.x - 720.0 * room_scale) / 2.0, 1.0) and off.y == 0.0)
	_check("deitado: o quarto inteiro (1280 de altura) cabe na tela", _approx(1280.0 * room_scale, vis.y, 1.0))
	_check("deitado: as laterais desenhadas cobrem a sobra até 21:9",
		(PimpolhoScreenLayout.LANDSCAPE_HEIGHT * 21.0 / 9.0 / room_scale - 720.0) / 2.0 <= PimpolhoRoomSides.SIDE)

	var layout: PimpolhoScreenLayout = room.screen_layout
	_check("room tem o layout de tela", layout != null and room.chat.screen_layout == layout)
	layout.apply(Vector2(1280, 800))
	_check("aplicar deitado centraliza o quarto inteiro", layout.landscape and layout.view_offset.x > 0.0
		and layout.view_offset.y == 0.0
		and room.get_viewport().canvas_transform.origin == layout.view_offset
		and _approx(room.get_viewport().canvas_transform.get_scale().x, layout.view_scale))
	room.chat._lift_world(0.0)
	_check("deitado: o chat não desfaz o tamanho do quarto",
		_approx(room.get_viewport().canvas_transform.get_scale().x, layout.view_scale))
	layout.apply(Vector2(720, 1280))
	room.chat._lift_world(0.0)
	_check("voltar em pé zera o deslocamento e o tamanho", not layout.landscape and layout.view_offset == Vector2.ZERO
		and room.get_viewport().canvas_transform == Transform2D.IDENTITY)

	var sides = room.get_node_or_null("Background/Sides")
	_check("laterais do quarto com a decoração nerd", sides != null and sides.get_child_count() == 2)
	_check("embaixo do quarto tem tábuas desenhadas (não a faixa lisa antiga)",
		room.get_node_or_null("Background/FloorExtension") == null)
	_check("luzinhas nerd (cursor, PC, servidor)", room.get_node_or_null("Background/NerdLights") != null)
	_check("natal: dezembro e até o Dia de Reis é época; fora disso não",
		PimpolhoNatal.epoca({"month": 12, "day": 1}) and PimpolhoNatal.epoca({"month": 12, "day": 25})
		and PimpolhoNatal.epoca({"month": 1, "day": 6}) and not PimpolhoNatal.epoca({"month": 1, "day": 7})
		and not PimpolhoNatal.epoca({"month": 11, "day": 30}))
	var natal_agora := PimpolhoNatal.epoca(Time.get_date_dict_from_system())
	_check("natal: decoração e gorro só na época",
		(room.get_node_or_null("Background/Natal") != null) == natal_agora
		and pimpolho.hat.has_node("Gorro") == natal_agora)
	var chapeu_teste := Node2D.new()
	var copa_teste := Polygon2D.new()
	chapeu_teste.add_child(copa_teste)
	PimpolhoNatal.vestir_gorro(chapeu_teste)
	PimpolhoNatal.vestir_gorro(chapeu_teste)
	_check("natal: o gorro esconde a cartola e não duplica",
		not copa_teste.visible and chapeu_teste.get_child_count() == 2 and (chapeu_teste.get_node("Gorro") as Node2D).visible)
	# Polígono que se cruza não triangula e o Godot não desenha nada: era por isso que o
	# gorro aparecia sem o vermelho.
	var vermelho := chapeu_teste.get_node("Gorro/Vermelho") as Polygon2D
	_check("natal: o gorro é vermelho e o cone dá pra desenhar",
		vermelho.color.r > 0.7 and vermelho.color.g < 0.3 and vermelho.color.b < 0.3
		and not Geometry2D.triangulate_polygon(vermelho.polygon).is_empty())
	var barra := chapeu_teste.get_node("Gorro/Barra") as Polygon2D
	var pompom := chapeu_teste.get_node("Gorro/Pompom") as Polygon2D
	_check("natal: barra e pontinha brancas, desenháveis",
		barra.color.v > 0.9 and barra.color.s < 0.1 and pompom.color == barra.color
		and not Geometry2D.triangulate_polygon(barra.polygon).is_empty()
		and not Geometry2D.triangulate_polygon(pompom.polygon).is_empty())
	chapeu_teste.free()
	_check("natal: o gatinho usa gorro só na época", room.pet.gorro == natal_agora)
	_check("celular (20:9 e 16:9) fica em pé", PimpolhoScreenLayout.mode_for_screen(Vector2(1080, 2400)) == "vertical"
		and PimpolhoScreenLayout.mode_for_screen(Vector2(1080, 1920)) == "vertical")
	_check("tablet (16:10 e 4:3) gira sozinho", PimpolhoScreenLayout.mode_for_screen(Vector2(1600, 2560)) == "auto"
		and PimpolhoScreenLayout.mode_for_screen(Vector2(1536, 2048)) == "auto")
	var before := layout.mode
	room.chat._run_command("/tela horizontal")
	_check("/tela horizontal trava deitado", layout.mode == "horizontal")
	room.chat._run_command("/tela " + before)
	_check("/tela volta ao modo de antes", layout.mode == before)

# ---------------------------------------------------------------------------
# 15. PC de casa como principal, Render de reserva
# ---------------------------------------------------------------------------
func _test_server_fallback() -> void:
	var c := PimpolhoBrainClient.new()
	c.autoconnect = false
	var saved := ConfigFile.new()
	var had_config := saved.load(PimpolhoBrainClient.CONFIG_PATH) == OK
	c.url = "wss://nuvem.exemplo/ws"
	c.token = "senha-nuvem"
	c.configure("wss://pc.exemplo/ws", "senha-pc")
	_check("/core novo: o endereço antigo (nuvem) vira a reserva",
		c.url == "wss://pc.exemplo/ws" and c.reserve_url == "wss://nuvem.exemplo/ws" and c.reserve_token == "senha-nuvem")
	_check("começa no principal", c.active == "principal" and c.current_url() == "wss://pc.exemplo/ws")
	c._on_attempt_failed()
	_check("PC não respondeu: vai pra reserva com a senha dela",
		c.active == "reserva" and c.current_url() == "wss://nuvem.exemplo/ws" and c.current_token() == "senha-nuvem")
	c._on_attempt_failed()
	_check("reserva também falhou: tenta o PC de novo", c.active == "principal")
	# PC desligado pelo Tailscale: aceita a conexão e nunca responde. Sem timeout nosso,
	# ficava "conectando" pra sempre e nunca ia pra reserva.
	var mute := TCPServer.new()
	var port := 0
	for p in range(47310, 47330):
		if mute.listen(p, "127.0.0.1") == OK:
			port = p
			break
	var real_url := c.url
	c.url = "ws://127.0.0.1:%d/ws" % port
	c.connect_to_core()
	var held := []  # segura a conexão aceita: solta, ela fecharia
	for i in 5:
		c._process(0.05)
		OS.delay_msec(20)
		if mute.is_connection_available():
			held.append(mute.take_connection())  # aceita e fica quieto
	_check("PC mudo: ainda conectando, no principal", c.is_connecting() and c.active == "principal")
	c._process(c.PRIMARY_TIMEOUT + 1.0)
	_check("PC mudo: passou o tempo, desiste e vai pra reserva", c.active == "reserva" and not c.is_connecting())
	mute.stop()
	c.url = real_url
	c.active = "principal"
	c.set_server_mode("principal")
	c._on_attempt_failed()
	_check("modo só principal: não troca sozinho", c.active == "principal")
	c.set_server_mode("reserva")
	_check("modo só reserva: usa a nuvem", c.active == "reserva" and c.current_url() == "wss://nuvem.exemplo/ws")
	c.set_server_mode("auto")
	_check("voltar pro automático começa no principal", c.active == "principal")
	_check("sem conexão não testa o principal", not c.should_probe(1000.0))
	c.configure("wss://pc2.exemplo/ws", "x")
	_check("trocar o principal mantém a reserva que já existia", c.reserve_url == "wss://nuvem.exemplo/ws")
	c._socket.close()
	c.free()
	if had_config:
		saved.save(PimpolhoBrainClient.CONFIG_PATH)  # devolve a configuração de antes do teste
	else:
		DirAccess.remove_absolute(ProjectSettings.globalize_path(PimpolhoBrainClient.CONFIG_PATH))

	_check("comando_app servidor_auto é aceito", room.brain_actions.apply("comando_app", {"comando": "servidor_auto"}))
	_check("comando_app inventado é recusado", not room.brain_actions.apply("comando_app", {"comando": "explodir"}))
	room.chat._run_command("/servidor")
	_check("/servidor mostra o modo e qual está em uso", room.chat.is_panel_visible() and "Modo" in room.chat._panel_text.text)
	_check("painel escurece o fundo", room.chat._dim.visible)
	room.chat._close_panel()
	_check("fechar o painel some com o fundo escuro", not room.chat.is_panel_visible() and not room.chat._dim.visible)
	var linked: String = room.chat.linkify("veja https://exemplo.com/a. [x]")
	_check("link vira tocável e colchete fica escapado",
		"[url=https://exemplo.com/a]" in linked and "[lb]x]" in linked and linked.ends_with(". [lb]x]"))

# ---------------------------------------------------------------------------
# 16. Painel de alertas (botão com sininho e selo)
# ---------------------------------------------------------------------------
func _test_alerts() -> void:
	var chat = room.chat
	chat.alerts.clear()
	chat._update_alerts_badge()
	_check("alertas: sem nada, o selo fica escondido", not chat._alerts_badge.visible)

	_core({"type": "action", "name": "alerta", "args": {"tipo": "pr", "titulo": "Pull request: Chapéu",
		"texto": "https://github.com/x/y/pull/9\n\nFeito.", "quando": "2026-12-09T10:00:00Z"}})
	_core({"type": "action", "name": "alerta", "args": {"tipo": "coisa-estranha", "titulo": "Oi", "texto": "Aviso"}})
	_check("alertas: ação alerta guarda o item (mais novo primeiro)",
		chat.alerts.size() == 2 and chat.alerts[1]["tipo"] == "pr")
	_check("alertas: tipo desconhecido vira aviso", chat.alerts[0]["tipo"] == "aviso")
	_check("alertas: selo conta só o aviso (o pull request vem como pendência)",
		chat._alerts_badge.visible and chat._alerts_badge.text == "1")

	chat.toggle_alerts()
	_check("alertas: botão abre o painel com os itens", chat._panel.visible and chat._panel_title.text == "Alertas"
		and "Pull request: Chapéu" in chat._panel_text.text)
	_check("alertas: abrir marca como visto e some o selo", chat.unread_alerts() == 0 and not chat._alerts_badge.visible)

	chat.toggle_alerts()
	_check("alertas: tocar de novo fecha o painel", not chat._panel.visible)

	# Pendências que o Core manda (<projetos>): em andamento, PR aberto e falhou; aplicado nem chega.
	_core({"type": "action", "name": "projetos", "args": {"itens": [
		{"titulo": "Toggle de alertas", "estado": "pr_aberto", "url": "https://github.com/x/y/pull/8"},
		{"titulo": "Voltar chapéu original", "estado": "em_andamento", "url": ""},
		{"titulo": "Coisa que quebrou", "estado": "falhou", "url": ""},
		{"titulo": "Já feito", "estado": "aplicado", "url": ""}]}})
	_check("alertas: ação projetos guarda só as 3 pendências", chat.projects.size() == 3)
	_check("alertas: selo mostra a contagem de pendências",
		chat._alerts_badge.visible and chat._alerts_badge.text == "3")
	chat.toggle_alerts()
	_check("alertas: painel lista título, estado e link",
		"Toggle de alertas" in chat._panel_text.text and "Pull request aberto" in chat._panel_text.text
		and "github.com/x/y/pull/8" in chat._panel_text.text and "Em andamento" in chat._panel_text.text
		and "Falhou" in chat._panel_text.text and not "Já feito" in chat._panel_text.text)
	_check("alertas: abrir o painel não zera a contagem das pendências", chat._alerts_badge.text == "3")
	_core({"type": "action", "name": "projetos", "args": {"itens": []}})
	_check("alertas: lista vazia limpa as pendências e o selo", chat.projects.is_empty() and not chat._alerts_badge.visible)
	chat.toggle_alerts()

	chat.alerts.clear()
	chat._save_alerts()
	chat._update_alerts_badge()

# ---------------------------------------------------------------------------
# 17. Gatinho de estimação
# ---------------------------------------------------------------------------
func _test_pet() -> void:
	var pet: PimpolhoPet = room.pet
	_check("gatinho: existe no quarto e a Room o conhece", pet != null and pet.get_parent() == room and room.chat.pet == pet)

	pet.food = 100.0
	await get_tree().create_timer(0.2).timeout
	_check("gatinho: a fome cresce com o tempo (comida cai)", pet.food < 100.0)

	pet.food = 10.0
	pet.touch()
	_check("gatinho: tocar nele dá um pouco de carinho", pet.food > 10.0)
	pet.feed()
	_check("gatinho: dar comida enche a barriguinha", pet.food >= 60.0)

	var falas: Array[String] = []
	pet.comentou.connect(func(t: String): falas.append(t))
	state_machine.change_state(PimpolhoState.State.IDLE)
	pet.food = 10.0
	pet.comment()
	_check("gatinho: com fome, o Pimpolho comenta e dá comida", falas.size() == 1 and "fome" in falas[0] and pet.food > 10.0)
	pet.food = 50.0
	pet.comment()
	_check("gatinho: meio faminto, o Pimpolho comenta sem dar comida", falas.size() == 2 and pet.food == 50.0)
	state_machine.change_state(PimpolhoState.State.THINKING)
	pet.comment()
	_check("gatinho: o Pimpolho não comenta no meio da conversa", falas.size() == 2)

	state_machine.change_state(PimpolhoState.State.SLEEPING)
	pet._sync_sleep()
	_check("gatinho: dorme quando o Pimpolho dorme", pet.sleeping)
	state_machine.change_state(PimpolhoState.State.IDLE)
	pet._sync_sleep()
	_check("gatinho: acorda quando o Pimpolho acorda", not pet.sleeping)
