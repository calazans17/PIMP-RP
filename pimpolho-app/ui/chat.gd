extends CanvasLayer
## Conversa com o Pimpolho (Cérebro v0): caixa de texto embaixo, balão de fala
## em cima dele, painel pra textos longos e pedido de confirmação (ações
## AMARELAS, ex: registrar um projeto). Voz entra numa sprint seguinte; o
## protocolo com o Core já é o mesmo.
##
## Comandos digitados (não vão pro cérebro):
##   /core ws://IP:5080/ws [token]   troca o endereço do Core (ex: celular -> PC)
##   /reset                          começa a conversa do zero

signal listening_changed(active: bool)

var brain_client: PimpolhoBrainClient
var brain_actions: PimpolhoBrainActions
var pimpolho: Node2D
var state_machine: PimpolhoStateMachine
var life_controller: PimpolhoLifeController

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
	brain_actions.speech.connect(show_speech)
	brain_actions.panel.connect(show_panel)
	_on_connection_changed(brain_client.is_connected_to_core(), brain_client.brain_name)

func focus_input() -> void:
	_input.grab_focus()

func _process(_delta: float) -> void:
	if _bubble.visible and pimpolho != null:
		var head := pimpolho.get_global_transform_with_canvas().origin
		_bubble.position = Vector2(
			clampf(head.x - _bubble.size.x / 2.0, 8.0, 1280.0 - _bubble.size.x - 8.0),
			maxf(head.y - 150.0 - _bubble.size.y, 8.0))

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
		_:
			show_panel("Comandos", "/core ws://IP:5080/ws [token]\n/reset")

func _on_action(name: String, args: Dictionary) -> void:
	if not brain_actions.apply(name, args):
		print("🧠 Ação não aplicada: %s %s" % [name, args])

func _on_connection_changed(connected: bool, brain_name: String) -> void:
	if connected:
		_status_label.text = "● %s" % brain_name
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
	var bar := HBoxContainer.new()
	bar.position = Vector2(360, 670)
	bar.size = Vector2(900, 40)
	add_child(bar)

	_status_label = Label.new()
	_status_label.custom_minimum_size = Vector2(110, 0)
	_status_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	bar.add_child(_status_label)

	_input = LineEdit.new()
	_input.placeholder_text = "Fale com o Pimpolho... (Enter)"
	_input.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_input.max_length = 1000
	_input.text_submitted.connect(func(t): _submit(t))
	_input.focus_entered.connect(_on_input_focus.bind(true))
	_input.focus_exited.connect(_on_input_focus.bind(false))
	bar.add_child(_input)

	_send_button = Button.new()
	_send_button.text = "Enviar"
	_send_button.pressed.connect(func(): _submit())
	bar.add_child(_send_button)

	_bubble = _make_panel(Color(1, 1, 1, 0.95))
	_bubble.custom_minimum_size = Vector2(120, 0)
	_bubble.visible = false
	_bubble_label = Label.new()
	_bubble_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_bubble_label.custom_minimum_size = Vector2(260, 0)
	_bubble_label.add_theme_color_override("font_color", Color(0.1, 0.1, 0.15))
	_bubble.add_child(_bubble_label)
	add_child(_bubble)

	_panel = _make_panel(Color(0.12, 0.13, 0.2, 0.95))
	_panel.position = Vector2(860, 20)
	_panel.custom_minimum_size = Vector2(400, 0)
	_panel.visible = false
	var pbox := VBoxContainer.new()
	_panel.add_child(pbox)
	_panel_title = Label.new()
	_panel_title.add_theme_font_size_override("font_size", 20)
	pbox.add_child(_panel_title)
	_panel_text = Label.new()
	_panel_text.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_panel_text.custom_minimum_size = Vector2(380, 0)
	pbox.add_child(_panel_text)
	var close := Button.new()
	close.text = "Fechar"
	close.pressed.connect(func(): _panel.visible = false)
	pbox.add_child(close)
	add_child(_panel)

	_confirm = _make_panel(Color(0.25, 0.2, 0.08, 0.97))
	_confirm.position = Vector2(440, 260)
	_confirm.custom_minimum_size = Vector2(400, 0)
	_confirm.visible = false
	var cbox := VBoxContainer.new()
	_confirm.add_child(cbox)
	_confirm_title = Label.new()
	_confirm_title.add_theme_font_size_override("font_size", 20)
	cbox.add_child(_confirm_title)
	_confirm_summary = Label.new()
	_confirm_summary.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_confirm_summary.custom_minimum_size = Vector2(380, 0)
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
	add_child(_confirm)

func _make_panel(color: Color) -> PanelContainer:
	var panel := PanelContainer.new()
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.set_corner_radius_all(12)
	style.set_content_margin_all(12)
	panel.add_theme_stylebox_override("panel", style)
	return panel
