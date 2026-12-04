extends CanvasLayer
## Conversa com o Pimpolho: caixa de texto embaixo, botão de falar (ou
## segurar Espaço), balão de fala em cima dele, painel pra textos longos e
## pedido de confirmação (ações AMARELAS, ex: registrar um projeto).
##
## Voz: grava o microfone, manda pro Core (Whisper local transcreve), mostra
## "Você: ..." com o que ele entendeu e segue como mensagem de texto. A fala
## dele sai pelo TTS do aparelho (core/brain/pimpolho_voice.gd).
##
## Comandos digitados (não vão pro cérebro):
##   /core ws://IP:5080/ws [token]   troca o endereço do Core (ex: celular -> PC)
##   /voz on | off                   liga/desliga a voz dele (o balão continua)
##   /reset                          começa a conversa do zero
##   /debug                          mostra/esconde o painel de números (HUD)

signal listening_changed(active: bool)

var brain_client: PimpolhoBrainClient
var brain_actions: PimpolhoBrainActions
var pimpolho: Node2D
var state_machine: PimpolhoStateMachine
var life_controller: PimpolhoLifeController
var voice_recorder: Node
var voice: PimpolhoVoice
var hud: CanvasLayer

const MAX_TALK_SECONDS := 30.0

var _input: LineEdit
var _send_button: Button
var _status_label: Label
var _bubble: PanelContainer
var _bubble_label: Label
var _panel: PanelContainer
var _panel_title: Label
var _panel_text: Label
var _confirm: PanelContainer
var _confirm_title: Label
var _confirm_summary: Label
var _confirm_id := ""
var _bubble_id := 0
var _mic_button: Button
var _heard_label: Label
var _heard_id := 0
var _talking := false
var _talk_id := 0
var _root: Control
var _bar: HBoxContainer

func _ready() -> void:
	layer = 5
	_build_ui()

## Liga nos sinais depois que a Room preencher as referências.
func setup() -> void:
	brain_client.connection_changed.connect(_on_connection_changed)
	brain_client.action_received.connect(_on_action)
	brain_client.confirm_requested.connect(_on_confirm_requested)
	brain_client.turn_finished.connect(brain_actions.end_turn)
	brain_client.core_error.connect(func(message): show_speech("(%s)" % message, 3.0))
	brain_client.transcript_received.connect(func(_id, text): show_heard(text))
	brain_actions.speech.connect(show_speech)
	brain_actions.panel.connect(show_panel)
	if voice != null:
		brain_actions.speech.connect(func(text, _s): voice.speak(text))
	if voice_recorder != null:
		voice_recorder.recording_finished.connect(_on_recording_finished)
	_on_connection_changed(brain_client.is_connected_to_core(), brain_client.brain_name)

func focus_input() -> void:
	_input.grab_focus()

func _process(_delta: float) -> void:
	_follow_keyboard()
	if _bubble.visible and pimpolho != null:
		var head := pimpolho.get_global_transform_with_canvas().origin
		var width := get_viewport().get_visible_rect().size.x
		_bubble.position = Vector2(
			clampf(head.x - _bubble.size.x / 2.0, 8.0, width - _bubble.size.x - 8.0),
			maxf(head.y - 100.0 - _bubble.size.y, 8.0))

## No celular o teclado virtual cobre a parte de baixo da tela: sobe a barra
## de conversa pra ficar logo acima dele enquanto ele estiver aberto.
func _follow_keyboard() -> void:
	var lift := 0.0
	var keyboard := DisplayServer.virtual_keyboard_get_height()
	var window_h := DisplayServer.window_get_size().y
	if keyboard > 0 and window_h > 0:
		lift = keyboard * get_viewport().get_visible_rect().size.y / window_h
	_bar.offset_top = -76.0 - lift
	_bar.offset_bottom = -16.0 - lift
	_heard_label.offset_top = -120.0 - lift
	_heard_label.offset_bottom = -84.0 - lift

# --- voz ---------------------------------------------------------------------

## Segurar Espaço = falar (fora da caixa de texto). No celular: botão 🎙.
func _unhandled_key_input(event: InputEvent) -> void:
	if event is InputEventKey and event.keycode == KEY_SPACE and not event.echo:
		if event.pressed and not _talking:
			start_talking()
		elif not event.pressed and _talking:
			stop_talking()
		get_viewport().set_input_as_handled()

func start_talking() -> void:
	if _talking or voice_recorder == null:
		return
	if not brain_client.is_connected_to_core():
		show_speech("Tô sem meu cérebro agora (Core desligado).", 3.0)
		return
	if voice != null:
		voice.stop()
	_talking = true
	_talk_id += 1
	_mic_button.text = "⏹ Enviar"
	if state_machine.current_state == PimpolhoState.State.IDLE:
		state_machine.change_state(PimpolhoState.State.LISTENING)
	voice_recorder.start_recording()
	var my_id := _talk_id
	get_tree().create_timer(MAX_TALK_SECONDS).timeout.connect(func():
		if _talking and my_id == _talk_id:
			stop_talking()
	)

func _on_mic_pressed() -> void:
	if _talking:
		stop_talking()
	else:
		start_talking()

func stop_talking() -> void:
	if not _talking:
		return
	_mic_button.text = "🎙 Falar"
	voice_recorder.stop_recording()  # -> recording_finished -> _on_recording_finished (na hora)
	if _talking:
		# Nada chegou: microfone sem permissão ou bus de gravação quebrado.
		_talking = false
		_back_to_idle_if_listening()
		show_speech("Não consegui ouvir: confere a permissão do microfone.", 3.5)

func _on_recording_finished(stream: AudioStreamWAV) -> void:
	if not _talking:
		return  # gravação de debug (tecla R), não é conversa
	_talking = false
	send_recording(stream)

## Separado de _on_recording_finished pra suíte de testes mandar um áudio sintético.
func send_recording(stream: AudioStreamWAV) -> String:
	if PimpolhoVoicePacker.duration_seconds(stream) < 0.3:
		_back_to_idle_if_listening()
		return ""
	var pcm := PimpolhoVoicePacker.to_pcm16_mono_16k(stream)
	var id := brain_client.send_audio_message(pcm, PimpolhoVoicePacker.TARGET_RATE, life_controller.get_status())
	if id == "":
		_back_to_idle_if_listening()
		show_speech("Não consegui mandar sua voz.", 3.0)
		return ""
	brain_actions.begin_turn(id)
	show_heard("…")
	return id

func _back_to_idle_if_listening() -> void:
	if state_machine.current_state == PimpolhoState.State.LISTENING:
		state_machine.change_state(PimpolhoState.State.IDLE)

## "Você: ..." — o que o Core entendeu da sua fala.
func show_heard(text: String) -> void:
	_heard_label.text = "Você: %s" % (text if text != "" else "(não entendi)")
	_heard_label.visible = true
	_heard_id += 1
	var my_id := _heard_id
	get_tree().create_timer(5.0).timeout.connect(func():
		if my_id == _heard_id:
			_heard_label.visible = false
	)

func heard_text() -> String:
	return _heard_label.text if _heard_label.visible else ""

# --- mensagens ---------------------------------------------------------------

func _submit(text: String = "") -> void:
	text = (text if text != "" else _input.text).strip_edges()
	_input.text = ""
	if text == "":
		return
	if text.begins_with("/"):
		_run_command(text)
		return
	if not brain_client.is_connected_to_core():
		show_speech("Tô sem meu cérebro agora (Core desligado).", 3.0)
		return
	var id := brain_client.send_user_message(text, life_controller.get_status())
	brain_actions.begin_turn(id)
	_input.release_focus()

func _run_command(text: String) -> void:
	var parts := text.split(" ", false)
	match parts[0]:
		"/core":
			if parts.size() < 2:
				show_panel("Core", "Endereço atual: %s\nUso: /core ws://IP:5080/ws [token]" % brain_client.url)
				return
			brain_client.configure(parts[1], parts[2] if parts.size() > 2 else brain_client.token)
			show_speech("Conectando em %s..." % parts[1], 3.0)
		"/reset":
			brain_client.reset_conversation()
			show_speech("Esqueci a conversa. Do zero!", 2.5)
		"/voz":
			if voice == null:
				return
			voice.set_enabled(parts.size() < 2 or parts[1] != "off")
			show_speech("Voz %s." % ("ligada" if voice.enabled else "desligada (só balão)"), 2.5)
		"/debug":
			if hud != null:
				hud.visible = not hud.visible
				show_speech("Painel de debug %s." % ("ligado" if hud.visible else "desligado"), 2.0)
		_:
			show_panel("Comandos", "/core ws://IP:5080/ws [token]\n/voz on | off\n/reset\n/debug")

func _on_action(name: String, args: Dictionary) -> void:
	if not brain_actions.apply(name, args):
		print("🧠 Ação não aplicada: %s %s" % [name, args])

func _on_connection_changed(connected: bool, brain_name: String) -> void:
	if connected:
		var stt := brain_client.stt_status
		_status_label.text = "● %s" % brain_name
		_status_label.tooltip_text = "Voz: %s" % (stt if stt != "" else "?")
		_status_label.modulate = Color(0.55, 0.95, 0.6)
	else:
		_status_label.text = "○ sem Core"
		_status_label.modulate = Color(0.75, 0.75, 0.8)

func _on_confirm_requested(request_id: String, title: String, summary: String) -> void:
	_confirm_id = request_id
	_confirm_title.text = title
	_confirm_summary.text = summary
	_confirm.visible = true

func _answer_confirm(approved: bool) -> void:
	if _confirm_id != "":
		brain_client.send_confirm(_confirm_id, approved)
	_confirm_id = ""
	_confirm.visible = false

## Digitando = ouvindo (LISTENING). Saiu da caixa sem mandar = volta pro normal.
func _on_input_focus(active: bool) -> void:
	listening_changed.emit(active)
	if state_machine == null:
		return
	var state := state_machine.current_state
	if active and state == PimpolhoState.State.IDLE:
		state_machine.change_state(PimpolhoState.State.LISTENING)
	elif not active and state == PimpolhoState.State.LISTENING:
		state_machine.change_state(PimpolhoState.State.IDLE)

# --- saídas visuais ------------------------------------------------------------

func show_speech(text: String, seconds: float) -> void:
	_bubble_label.text = text
	_bubble.reset_size()
	_bubble.visible = true
	_bubble_id += 1
	var my_id := _bubble_id
	get_tree().create_timer(seconds + 1.0).timeout.connect(func():
		if my_id == _bubble_id:
			_bubble.visible = false
	)

func show_panel(title: String, text: String) -> void:
	_panel_title.text = title
	_panel_text.text = text
	_panel.visible = true

func is_bubble_visible() -> bool:
	return _bubble.visible

func bubble_text() -> String:
	return _bubble_label.text

func is_panel_visible() -> bool:
	return _panel.visible

func is_confirm_visible() -> bool:
	return _confirm.visible

# --- montagem da UI (em código: menos arquivo .tscn pra manter à mão) ---------

func _build_ui() -> void:
	# Tudo dentro de um Control do tamanho da tela: as âncoras seguem a tela
	# (em pé, qualquer altura de celular) e a fonte fica maior pro dedo.
	_root = Control.new()
	_root.set_anchors_preset(Control.PRESET_FULL_RECT)
	_root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var theme := Theme.new()
	theme.default_font_size = 24
	_root.theme = theme
	add_child(_root)

	_bar = HBoxContainer.new()
	_bar.set_anchors_preset(Control.PRESET_BOTTOM_WIDE)
	_bar.offset_left = 12.0
	_bar.offset_right = -12.0
	_bar.offset_top = -76.0
	_bar.offset_bottom = -16.0
	_root.add_child(_bar)
	var bar := _bar

	_status_label = Label.new()
	_status_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_status_label.add_theme_font_size_override("font_size", 18)
	bar.add_child(_status_label)

	_input = LineEdit.new()
	_input.placeholder_text = "Fale com o Pimpolho..."
	_input.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_input.max_length = 1000
	_input.text_submitted.connect(func(t): _submit(t))
	_input.focus_entered.connect(_on_input_focus.bind(true))
	_input.focus_exited.connect(_on_input_focus.bind(false))
	bar.add_child(_input)

	_send_button = Button.new()
	_send_button.text = "➤"
	_send_button.tooltip_text = "Enviar (Enter)"
	_send_button.custom_minimum_size = Vector2(64, 0)
	_send_button.focus_mode = Control.FOCUS_NONE
	_send_button.pressed.connect(func(): _submit())
	bar.add_child(_send_button)

	_mic_button = Button.new()
	_mic_button.text = "🎙 Falar"
	_mic_button.tooltip_text = "Toque pra falar, toque de novo pra mandar (ou segure Espaço)"
	_mic_button.focus_mode = Control.FOCUS_NONE
	_mic_button.pressed.connect(_on_mic_pressed)
	bar.add_child(_mic_button)

	_heard_label = Label.new()
	_heard_label.set_anchors_preset(Control.PRESET_BOTTOM_WIDE)
	_heard_label.offset_left = 16.0
	_heard_label.offset_right = -16.0
	_heard_label.offset_top = -120.0
	_heard_label.offset_bottom = -84.0
	_heard_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	_heard_label.modulate = Color(0.85, 0.9, 1.0)
	_heard_label.visible = false
	_root.add_child(_heard_label)

	_bubble = _make_panel(Color(1, 1, 1, 0.95))
	_bubble.custom_minimum_size = Vector2(120, 0)
	_bubble.visible = false
	_bubble_label = Label.new()
	_bubble_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_bubble_label.custom_minimum_size = Vector2(320, 0)
	_bubble_label.add_theme_color_override("font_color", Color(0.1, 0.1, 0.15))
	_bubble.add_child(_bubble_label)
	_root.add_child(_bubble)

	_panel = _make_panel(Color(0.12, 0.13, 0.2, 0.95))
	_panel.set_anchors_preset(Control.PRESET_TOP_WIDE)
	_panel.offset_left = 20.0
	_panel.offset_right = -20.0
	_panel.offset_top = 24.0
	_panel.visible = false
	var pbox := VBoxContainer.new()
	_panel.add_child(pbox)
	_panel_title = Label.new()
	_panel_title.add_theme_font_size_override("font_size", 20)
	pbox.add_child(_panel_title)
	_panel_text = Label.new()
	_panel_text.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_panel_text.custom_minimum_size = Vector2(600, 0)
	pbox.add_child(_panel_text)
	var close := Button.new()
	close.text = "Fechar"
	close.pressed.connect(func(): _panel.visible = false)
	pbox.add_child(close)
	_root.add_child(_panel)

	_confirm = _make_panel(Color(0.25, 0.2, 0.08, 0.97))
	_confirm.set_anchors_preset(Control.PRESET_TOP_WIDE)
	_confirm.offset_left = 40.0
	_confirm.offset_right = -40.0
	_confirm.offset_top = 320.0
	_confirm.visible = false
	var cbox := VBoxContainer.new()
	_confirm.add_child(cbox)
	_confirm_title = Label.new()
	_confirm_title.add_theme_font_size_override("font_size", 20)
	cbox.add_child(_confirm_title)
	_confirm_summary = Label.new()
	_confirm_summary.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_confirm_summary.custom_minimum_size = Vector2(560, 0)
	cbox.add_child(_confirm_summary)
	var buttons := HBoxContainer.new()
	cbox.add_child(buttons)
	var yes := Button.new()
	yes.text = "Sim, pode"
	yes.pressed.connect(_answer_confirm.bind(true))
	buttons.add_child(yes)
	var no := Button.new()
	no.text = "Não"
	no.pressed.connect(_answer_confirm.bind(false))
	buttons.add_child(no)
	_root.add_child(_confirm)

func _make_panel(color: Color) -> PanelContainer:
	var panel := PanelContainer.new()
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.set_corner_radius_all(12)
	style.set_content_margin_all(12)
	panel.add_theme_stylebox_override("panel", style)
	return panel
