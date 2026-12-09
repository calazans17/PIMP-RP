extends Node2D
## Cena principal do "quarto" (dossiê, Sprint 0: "mundo 2D provisório").
##
## O painel de debug (ui/hud.tscn) tinha saído da tela de propósito ("criatura,
## não dashboard", dossiê), com os atalhos de teclado abaixo cobrindo o
## básico via console. Ele voltou a partir do Life System v0.4: acompanhar
## energia/curiosidade/social/humor em tempo real (e poder cutucar os
## valores pra testar) só dá pra fazer com números na tela, não só print no
## Output — ver ui/hud.gd. Os atalhos de teclado continuam funcionando em
## paralelo, sem conflito.
##
## Fase 2 (infra de quarto, 30/09/2026): a árvore da cena (ver room.tscn)
## agora segue Background / InteractiveObjects / Pimpolho / Foreground / UI —
## separando o que é cenário fixo, o que é mobília interativa (cama,
## brinquedo — ver world/interactive_object.gd), o personagem, uma camada
## reservada pra sempre ficar na FRENTE de tudo, e a UI (HUD). `Room` e
## `InteractiveObjects` têm `y_sort_enabled = true`: isso funde os móveis no
## mesmo grupo de profundidade do Pimpolho (que é filho direto de Room), então
## quem estiver mais "pra baixo" na tela (maior Y) desenha na frente
## automaticamente — o jeito padrão do Godot de deixar passar na frente/atrás
## de móveis sem z_index manual por objeto. `Foreground` fica DE FORA desse
## grupo de propósito (reservado pra algo que deve ficar sempre por cima,
## independente de posição) e ainda está vazio — só a estrutura já preparada.

@onready var pimpolho: CharacterBody2D = %Pimpolho
@onready var voice_recorder: Node = %VoiceRecorder
@onready var state_machine: PimpolhoStateMachine = pimpolho.get_node("StateMachine")
@onready var life_controller: PimpolhoLifeController = pimpolho.get_node("LifeController")
@onready var hud: CanvasLayer = %HUD
@onready var chat: CanvasLayer = %Chat
@onready var brain_client: PimpolhoBrainClient = %BrainClient
@onready var brain_actions: PimpolhoBrainActions = %BrainActions
@onready var voice: PimpolhoVoice = %Voice

var _last_recording: AudioStreamWAV
var screen_layout: PimpolhoScreenLayout
var pet: PimpolhoPet

func _ready() -> void:
	voice_recorder.recording_finished.connect(_on_recording_finished)
	# HUD de debug (ver ui/hud.gd) — "preenchidos pela Room", pro HUD não
	# precisar conhecer caminhos fixos da árvore da cena. Fica visível de
	# novo a partir do Life System v0.4 (item 6 do escopo: acompanhar/cutucar
	# necessidades em tempo real).
	hud.pimpolho = pimpolho
	hud.state_machine = state_machine
	hud.voice_recorder = voice_recorder
	hud.life_controller = life_controller
	voice_recorder.recording_finished.connect(hud._on_recording_finished)

	# Cérebro v0: Godot <-> Core (ver core/brain/ e docs/protocolo.md). Sem
	# Core rodando, nada disso atrapalha — ele segue vivo com o Life System.
	brain_actions.pimpolho = pimpolho
	brain_actions.state_machine = state_machine
	brain_actions.life_controller = life_controller
	chat.brain_client = brain_client
	chat.brain_actions = brain_actions
	chat.pimpolho = pimpolho
	chat.state_machine = state_machine
	chat.life_controller = life_controller
	chat.voice_recorder = voice_recorder
	chat.voice = voice
	chat.hud = hud
	# Tela em pé ou deitada (tablet): laterais extras do quarto + escala + posição do mundo.
	var sides := PimpolhoRoomSides.new()
	sides.name = "Sides"
	$Background.add_child(sides)
	$Background.move_child(sides, 0)
	var lights := PimpolhoNerdLights.new()
	lights.name = "NerdLights"
	$Background.add_child(lights)
	# Natal (dezembro até o Dia de Reis): decoração no quarto e gorro no lugar da cartola.
	if PimpolhoNatal.epoca(Time.get_date_dict_from_system()):
		var natal := PimpolhoNatal.new()
		natal.name = "Natal"
		$Background.add_child(natal)
		PimpolhoNatal.vestir_gorro(pimpolho.hat)
	# Gatinho fantasma do Pimpolho: filho direto da Room pra entrar no y-sort junto
	# com ele e os móveis. Quando o Pimpolho comenta dele, vira fala no balão.
	pet = PimpolhoPet.new()
	pet.name = "Pet"
	pet.position = Vector2(480, 1000)
	pet.pimpolho = pimpolho
	pet.state_machine = state_machine
	pet.area = life_controller.walkable_area
	# No Natal o gatinho também ganha gorrinho, igual ao do dono.
	pet.gorro = PimpolhoNatal.epoca(Time.get_date_dict_from_system())
	add_child(pet)
	pet.comentou.connect(func(texto: String): chat.show_speech(texto, 3.5))
	chat.pet = pet
	screen_layout = PimpolhoScreenLayout.new()
	screen_layout.name = "ScreenLayout"
	add_child(screen_layout)
	chat.screen_layout = screen_layout
	chat.setup()
	# Começa só com o quarto e ele na tela; os números voltam com F3 ou /debug.
	hud.visible = false
	print("Pimpolho — atalhos de debug (além do HUD na tela):")
	print("  R = gravar/parar   P = repetir última gravação")
	print("  1-5 = Idle/Listening/Thinking/Speaking/Sleeping")
	print("  F3 (ou /debug no chat) = alternar HUD de debug")
	print("  Enter = escrever pro Pimpolho   Espaço (segurar) = falar com ele")
	print("  (precisa do Core rodando — ver pimpolho-core/)")

func _unhandled_key_input(event: InputEvent) -> void:
	if not event.pressed or event.echo:
		return
	match event.keycode:
		KEY_R:
			_toggle_recording()
		KEY_P:
			_replay_last_recording()
		KEY_1:
			_change_state(PimpolhoState.State.IDLE)
		KEY_2:
			_change_state(PimpolhoState.State.LISTENING)
		KEY_3:
			_change_state(PimpolhoState.State.THINKING)
		KEY_4:
			_change_state(PimpolhoState.State.SPEAKING)
		KEY_5:
			_change_state(PimpolhoState.State.SLEEPING)
		KEY_F3:
			_toggle_observation_mode()
		KEY_ENTER, KEY_KP_ENTER:
			chat.focus_input()

## Fase 3 (21/10/2026) — "modo observação": F3 esconde o HUD de debug por
## completo, deixando só cenário/Pimpolho/objetos/interações na tela (pra
## testar ele como um "pet de mesa" num monitor secundário sem a cara de
## debug). Só visibilidade — nenhuma lógica do Life System muda com isso, o
## HUD continua recebendo os mesmos dados de sempre por baixo, só não é
## desenhado.
func _toggle_observation_mode() -> void:
	hud.visible = not hud.visible
	print("Modo observação: %s" % ("OFF (HUD visível)" if hud.visible else "ON (HUD escondido)"))

func _toggle_recording() -> void:
	if voice_recorder.is_recording():
		voice_recorder.stop_recording()
		print("⏹ Gravação parada.")
	else:
		voice_recorder.start_recording()
		print("🎙 Gravando...")

func _replay_last_recording() -> void:
	if _last_recording != null:
		pimpolho.play_recorded_voice(_last_recording)
	else:
		print("Nenhuma gravação ainda — aperte R primeiro.")

func _change_state(state: PimpolhoState.State) -> void:
	state_machine.change_state(state)
	print("Estado: %s" % PimpolhoState.State.keys()[state])

func _on_recording_finished(stream: AudioStreamWAV) -> void:
	_last_recording = stream
	print("Gravação pronta — aperte P pra ouvir.")
