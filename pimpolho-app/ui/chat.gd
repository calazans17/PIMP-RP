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
##   /voz bip on | off               bipezinhos de robô antes de falar
##   /reserva wss://... [token]      servidor reserva (se o principal cair, usa ele)
##   /servidor auto|pc|nuvem         automático, só o principal (PC) ou só a reserva
##   /reset                          começa a conversa do zero
##   /debug                          mostra/esconde o painel de números (HUD)
##   /ouvir [on | off]               modo ouvinte (escuta direto; responde quando ouve "Pimpolho")
##   /tela auto|vertical|horizontal  gira com o celular/tablet ou trava (world/screen_layout.gd)
##   /timer MINUTOS [texto]          timer sem precisar do cérebro
##   /alarmes [cancelar]             lista (ou apaga) timers, alarmes e lembretes
##
## Alarmes (core/alarm_clock.gd): ficam no celular e tocam na hora (bipe + balão +
## voz do celular) mesmo com o servidor dormindo. Tocar na tela para o bipe.
##
## Modo ouvinte (audio/listener.gd): o microfone fica aberto; quando você para
## de falar, o trecho vai pro Core, que só segue se tiver o nome "Pimpolho".
## Depois que ele responde, por CONVERSATION_SECONDS dá pra continuar sem
## repetir o nome. Enquanto ele fala ou pensa, o ouvido pausa (pra não se ouvir).

signal listening_changed(active: bool)

var brain_client: PimpolhoBrainClient
var brain_actions: PimpolhoBrainActions
var pimpolho: Node2D
var pet: PimpolhoPet
var state_machine: PimpolhoStateMachine
var life_controller: PimpolhoLifeController
var voice_recorder: Node
var voice: PimpolhoVoice
var hud: CanvasLayer

const MAX_TALK_SECONDS := 30.0
## Depois de ele responder, quanto tempo dá pra seguir falando sem dizer "Pimpolho".
const CONVERSATION_SECONDS := 20.0
## Espera depois que ele termina de falar antes de voltar a ouvir (eco da sala).
const ECHO_COOLDOWN := 1.0
## Duas palmas dentro disso = chamou ele.
const CLAP_WINDOW := 0.8
## Quanto esperar o Core acordar com uma mensagem na fila.
const WAKE_TIMEOUT := 120.0  # PC mudo (20 s) + nuvem acordando (até 75 s), com folga

var _input: LineEdit
var _send_button: Button
var _status_label: Label
var _bubble: PanelContainer
var _bubble_label: Label
var _panel: PanelContainer
var _panel_title: Label
var _panel_text: RichTextLabel
var _panel_scroll: ScrollContainer
var _dim: ColorRect
var _bubble_tail: Control
var _heard_pill: PanelContainer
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
var _update_button: Button
var _bar: PanelContainer
var _mic_icon: Control
var _status_dot: Label
var listener: PimpolhoListener
var _listen_button: Button
var _listen_icon: Control
var _update_icon: Control
## "Atualizar" | "Buscando..." | "Reabrir": o botão é só ícone, o estado fica aqui.
var update_state := "Atualizar"
var _chip: PanelContainer
var _top_buttons: HBoxContainer
## Painel de alertas: tudo que o Core mandou por conta própria (mais novo primeiro).
## Cada item: tipo (aviso | pr | pendencia | rotina), titulo, texto, quando, lido.
var alerts: Array = []
var _alerts_button: Button
var _alerts_badge: Label
var _alerts_open := false
const ALERTS_FILE := "user://alertas.json"
## Pendências que o Core manda (lista inteira a cada vez): titulo, estado, url.
var projects: Array = []
const PROJECT_STATES := {"em_andamento": "Em andamento", "pr_aberto": "Pull request aberto", "falhou": "Falhou"}
const ALERTS_MAX := 50
const ALERT_KINDS := {"aviso": "Aviso", "pr": "Pull request", "pendencia": "Pendência", "rotina": "Rotina"}
## Espaço de cima que o celular usa (câmera/notch): a fileira de cima desce esse tanto.
var _top_inset := 0.0
const TOP_MARGIN := 14.0
## Trechos do modo ouvinte esperando o Core transcrever (o ouvido segue aberto enquanto isso).
var _listen_ids: Array[String] = []
## Escuta em tempo real: id da fala que está indo em pedaços pro Core agora ("" = nenhuma).
var _stream_id := ""
## O modo da fala em pedaços (decidido quando ela começa).
var _stream_escuta := ""
var _last_clap := -10.0
var _last_tap_ms := -1000
var _clap_id := 0
var _conversation_until := 0.0
var _quiet_since := 0.0
var _reopen_when_ready := false
var alarm_clock: PimpolhoAlarmClock
var screen_layout: PimpolhoScreenLayout
var _ring_player: AudioStreamPlayer
var _rings_left := 0
## Quantas vezes o bipe repete (a cada RING_EVERY s) se ninguém tocar na tela.
const RINGS := 12
const RING_EVERY := 2.5

const ACCENT := Color(0.56, 0.44, 0.98)
## Pílulas de cima: escura (normal) e verde (versão nova baixada, toca pra reabrir).
const PILL_COLOR := Color(0.08, 0.09, 0.15, 0.88)
const READY_COLOR := Color(0.2, 0.62, 0.38)
const BUBBLE_COLOR := Color(1, 1, 1, 0.96)
const MIC_COLOR := Color(0.22, 0.68, 0.62)
const REC_COLOR := Color(0.9, 0.3, 0.36)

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
	brain_client.transcript_received.connect(_on_transcript)
	brain_client.transcript_ignored.connect(_on_transcript_ignored)
	brain_client.transcript_partial.connect(_on_transcript_partial)
	brain_client.turn_finished.connect(_on_turn_finished)
	brain_actions.app_command.connect(run_app_command)
	alarm_clock = PimpolhoAlarmClock.new()
	alarm_clock.name = "AlarmClock"
	add_child(alarm_clock)
	alarm_clock.rang.connect(_on_alarm_rang)
	brain_actions.alarm_requested.connect(_on_alarm_requested)
	_ring_player = AudioStreamPlayer.new()
	_ring_player.stream = beep_stream()
	_ring_player.finished.connect(_on_ring_finished)
	add_child(_ring_player)
	listener = PimpolhoListener.new()
	listener.name = "Listener"
	add_child(listener)
	listener.utterance.connect(_on_utterance)
	listener.speaking_changed.connect(_on_listener_speaking)
	listener.speech_chunk.connect(_on_speech_chunk)
	listener.discarded.connect(_on_speech_discarded)
	listener.enabled_changed.connect(func(_on): _update_listen_button())
	listener.speaking_changed.connect(func(_on): _update_listen_button())
	listener.barged_in.connect(_on_barged_in)
	listener.clap.connect(_on_clap)
	_update_listen_button()
	brain_actions.speech.connect(show_speech)
	brain_actions.panel.connect(show_panel)
	brain_actions.alert.connect(add_alert)
	brain_actions.projects.connect(set_projects)
	_load_alerts()
	if voice != null:
		brain_actions.voice = voice
		brain_actions.laughed.connect(voice.giggle)
		brain_actions.voice_expected.connect(voice.expect_server_audio)
		brain_actions.voice_audio.connect(voice.play_wav)
		brain_actions.speech.connect(func(text, _s): voice.speak(text))
	if voice_recorder != null:
		voice_recorder.recording_finished.connect(_on_recording_finished)
	_on_connection_changed(brain_client.is_connected_to_core(), brain_client.brain_name)
	var updater := get_node_or_null("/root/Atualizador")
	if updater != null:
		updater.update_ready.connect(func(v):
			set_update_state("Reabrir")
			if _reopen_when_ready:
				_reopen_when_ready = false
				update_now()  # pedido por voz: já fecha pra reabrir na versão nova
			else:
				show_speech("Baixei uma versão nova de mim! Toca em Reabrir pra eu me atualizar.", 6.0))
		updater.apk_needed.connect(func(v):
			show_panel("Atualização %d" % v, "Essa versão precisa de um APK novo (mudou algo nativo).\n" +
				"Baixe em github.com/calazans17/PIMP-RP/actions > APK Android > pimpolho-apk."))

func focus_input() -> void:
	_input.grab_focus()

func _process(delta: float) -> void:
	_follow_keyboard()
	_follow_safe_area()
	if brain_client != null and not brain_client.is_connected_to_core() and brain_client.has_pending():
		_status_label.text = waking_text()
	_spin_update_icon(delta)
	_update_listener()
	if _bubble.visible and pimpolho != null:
		var head := pimpolho.get_global_transform_with_canvas().origin
		var width := get_viewport().get_visible_rect().size.x
		_bubble.position = Vector2(
			clampf(head.x - _bubble.size.x / 2.0, 8.0, width - _bubble.size.x - 8.0),
			maxf(head.y - 100.0 - _bubble.size.y, 8.0))
		# Rabinho embaixo do balão, apontando pra cabeça (sem sair das bordas do balão).
		_bubble_tail.position = Vector2(
			clampf(head.x, _bubble.position.x + 28.0, _bubble.position.x + _bubble.size.x - 28.0),
			_bubble.position.y + _bubble.size.y - 2.0)
	_bubble_tail.visible = _bubble.visible

## No celular o teclado virtual cobre a parte de baixo da tela: sobe a barra
## de conversa pra ficar logo acima dele enquanto ele estiver aberto.
func _follow_keyboard() -> void:
	var lift := 0.0
	var keyboard := DisplayServer.virtual_keyboard_get_height()
	var window_h := DisplayServer.window_get_size().y
	if keyboard > 0 and window_h > 0:
		lift = keyboard * get_viewport().get_visible_rect().size.y / window_h
	_bar.offset_top = -100.0 - lift
	_bar.offset_bottom = -20.0 - lift
	_heard_pill.offset_top = -156.0 - lift
	_heard_pill.offset_bottom = -108.0 - lift
	_lift_world(lift)

## Com o teclado aberto a barra sobe e ficava NA FRENTE do Pimpolho: sobe o
## quarto junto (só o mundo; a UI fica onde está) até ele aparecer acima dela.
func _lift_world(lift: float) -> void:
	if pimpolho == null or not is_inside_tree():
		return
	var viewport := get_viewport()
	# Tela deitada: o mundo já está deslocado e menor (ver world/screen_layout.gd); a subida soma a isso.
	var base := screen_layout.view_offset if screen_layout != null else Vector2.ZERO
	var scale := screen_layout.view_scale if screen_layout != null else 1.0
	var target := 0.0
	if lift > 0.0:
		var bar_top := viewport.get_visible_rect().size.y - 100.0 - lift
		var feet := (pimpolho.global_position.y + 30.0) * scale + base.y
		target = maxf(feet - (bar_top - 24.0), 0.0)
	var current := base.y - viewport.canvas_transform.origin.y
	var next := lerpf(current, target, 0.25)
	if absf(next - target) < 0.5:
		next = target
	var wanted := Transform2D(0.0, Vector2(scale, scale), 0.0, base + Vector2(0.0, -next))
	if viewport.canvas_transform != wanted:
		viewport.canvas_transform = wanted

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
		brain_client.wake()
		show_speech("Tô acordando meu cérebro... tenta falar de novo daqui a pouco.", 4.0)
		return
	if voice != null:
		voice.stop()
	_talking = true
	_talk_id += 1
	if listener != null:
		listener.suspend(true)
	_set_mic_recording(true)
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
	_set_mic_recording(false)
	if listener != null:
		listener.suspend(false)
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
	var id := brain_client.send_audio_message(pcm, PimpolhoVoicePacker.TARGET_RATE, _status())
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
func show_heard(text: String, seconds := 5.0) -> void:
	_heard_label.text = "Você: %s" % (text if text != "" else "(não entendi)")
	_heard_pill.visible = true
	_heard_id += 1
	var my_id := _heard_id
	get_tree().create_timer(seconds).timeout.connect(func():
		if my_id == _heard_id:
			_heard_pill.visible = false
	)

func heard_text() -> String:
	return _heard_label.text if _heard_pill.visible else ""

# --- mensagens ---------------------------------------------------------------

func _submit(text: String = "") -> void:
	text = (text if text != "" else _input.text).strip_edges()
	_input.text = ""
	if text == "":
		return
	if text.begins_with("/"):
		_run_command(text)
		return
	var offline := not brain_client.is_connected_to_core()
	if voice != null:
		voice.stop()  # pergunta nova interrompe a fala anterior
	stop_ringing()
	var id := brain_client.send_user_message(text, _status())
	if id == "":
		show_speech("Calma, ainda tô acordando meu cérebro...", 3.0)
		return
	brain_actions.begin_turn(id)
	_input.release_focus()
	if offline:
		_wait_for_core(id)

## Servidor grátis dorme e leva até ~1 min pra acordar: a mensagem fica na
## fila do BrainClient. Se não conectar a tempo, avisa e desiste dela.
func _wait_for_core(id: String) -> void:
	show_speech("Peraí, tô acordando meu cérebro... já te respondo.", 6.0)
	_status_label.text = waking_text()
	get_tree().create_timer(WAKE_TIMEOUT).timeout.connect(func():
		if not brain_client.is_connected_to_core() and brain_client.has_pending():
			brain_client.drop_pending()
			brain_actions.end_turn(id)
			show_speech("Não consegui acordar meu cérebro. Tenta de novo daqui a pouco?", 4.0)
			show_panel("Cérebro não respondeu", wake_failed_hint())
	)

## Enquanto tenta conectar, o selo diz em qual servidor (PC ou nuvem): sem isso
## "acordando..." parado não dizia se era o PC desligado ou a nuvem dormindo.
func waking_text() -> String:
	if brain_client.active == "reserva" and brain_client.has_reserve():
		return "acordando a nuvem..."
	return "chamando o PC..."

## Não conectou a tempo: o que dá pra fazer, conforme o que está configurado.
func wake_failed_hint() -> String:
	if not brain_client.has_reserve():
		return "O servidor principal (%s) não respondeu e não tem servidor reserva.\n\n" % brain_client.url + \
			"Se o PC está desligado, configure a reserva aqui no chat:\n/reserva wss://ENDERECO/ws SENHA"
	return "Nem o principal nem a reserva responderam.\n\nPrincipal: %s\nReserva: %s\n\n" % [
		brain_client.url, brain_client.reserve_url] + \
		"Abra o endereço da reserva no navegador (troque wss por https e tire o /ws) pra ver se ela está no ar."

# ---------------------------------------------------------------------------
# Modo ouvinte
# ---------------------------------------------------------------------------

func in_conversation() -> bool:
	return Time.get_ticks_msec() / 1000.0 < _conversation_until

## Pausa o ouvido enquanto ele fala/pensa (e um tiquinho depois), e estica a
## janela de conversa enquanto ele ainda está respondendo.
func _update_listener() -> void:
	if listener == null or not listener.enabled:
		return
	var now := Time.get_ticks_msec() / 1000.0
	# Esperar a transcrição NÃO fecha o ouvido: senão, depois de qualquer conversa na
	# sala, ele ficava uns segundos surdo e perdia o "Pimpolho" que vinha logo depois.
	var busy := _talking or (brain_actions != null and brain_actions.is_waiting()) \
		or (voice != null and voice.is_busy()) or DisplayServer.tts_is_speaking()
	if busy:
		_quiet_since = now
		if in_conversation():
			_conversation_until = now + CONVERSATION_SECONDS
	# Começou interrompendo a fala dele: o ouvido fica aberto até o trecho acabar.
	listener.paused = (busy or now - _quiet_since < ECHO_COOLDOWN) and not listener.barged
	listener.barge_in = voice != null and voice.is_playing_audio() and not listener.barged

## Começou a falar: com um Core que aceita, a fala já vai indo em pedaços (legenda ao vivo).
func _on_listener_speaking(on: bool) -> void:
	if not on or _stream_id != "":
		return
	_stream_escuta = "conversa" if in_conversation() else "palavra"
	_stream_id = brain_client.start_audio_stream(_stream_escuta)

func _on_speech_chunk(pcm: PackedByteArray) -> void:
	if _stream_id != "":
		brain_client.send_audio_chunk(_stream_id, pcm)

## Era barulho curto (ou ele começou a falar): o Core joga fora o que recebeu.
func _on_speech_discarded() -> void:
	brain_client.cancel_audio_stream(_stream_id)
	_stream_id = ""

## O texto vai aparecendo enquanto a pessoa fala.
func _on_transcript_partial(id: String, text: String) -> void:
	if text.strip_edges() != "" and (id == _stream_id or id in _listen_ids):
		show_heard(text + "…")

## Não era pro Pimpolho: mostra rapidinho o que ele entendeu (ajuda a ver por que não acordou).
func _on_transcript_ignored(id: String, text: String) -> void:
	_listen_ids.erase(id)
	if text.strip_edges() != "" and listener != null and listener.enabled:
		show_heard("%s  (sem \"Pimpolho\", não é comigo)" % text, 2.5)

func _on_utterance(pcm: PackedByteArray) -> void:
	var stream_id := _stream_id
	_stream_id = ""
	if stream_id != "" and brain_client.is_connected_to_core():
		# A fala já foi em pedaços: só avisa que acabou (a transcrição sai quase na hora).
		brain_client.finish_audio_stream(stream_id, _status(), _stream_escuta)
		_listen_ids.append(stream_id)
		return
	if not brain_client.is_connected_to_core():
		brain_client.wake()
		return
	var escuta := "conversa" if in_conversation() else "palavra"
	var id := brain_client.send_audio_message(pcm, PimpolhoVoicePacker.TARGET_RATE, _status(), escuta)
	if id != "":
		_listen_ids.append(id)

func _on_transcript(id: String, text: String) -> void:
	show_heard(text)
	if id != "" and id in _listen_ids:
		# Era pra ele: agora sim vira um turno de conversa.
		_listen_ids.erase(id)
		if voice != null:
			voice.stop()
			voice.beep()  # "entendi, é comigo": retorno na hora, antes do cérebro responder
		brain_actions.begin_turn(id)

func _on_turn_finished(id: String) -> void:
	_listen_ids.erase(id)
	if listener != null and listener.enabled:
		_conversation_until = Time.get_ticks_msec() / 1000.0 + CONVERSATION_SECONDS

## Falaram por cima dele: cala na hora e escuta (o trecho segue gravando no ouvido).
func _on_barged_in() -> void:
	if voice != null:
		voice.stop()
	DisplayServer.tts_stop()
	_conversation_until = Time.get_ticks_msec() / 1000.0 + CONVERSATION_SECONDS
	if state_machine != null and state_machine.current_state == PimpolhoState.State.SPEAKING:
		state_machine.change_state(PimpolhoState.State.LISTENING)

## Palma: uma assusta; duas seguidinhas (até CLAP_WINDOW) é chamado, ele pula feliz.
func _on_clap() -> void:
	var now := Time.get_ticks_msec() / 1000.0
	if now - _last_clap <= CLAP_WINDOW:
		_last_clap = -10.0
		_clap_id += 1
		if pimpolho != null:
			pimpolho.hop()
		if voice != null:
			voice.beep()
		show_speech("Oi! Me chamou?", 2.5)
		_conversation_until = now + CONVERSATION_SECONDS
		return
	_last_clap = now
	_clap_id += 1
	var my_id := _clap_id
	get_tree().create_timer(CLAP_WINDOW).timeout.connect(func():
		if my_id == _clap_id and pimpolho != null:
			pimpolho.startle()
	)

## Tocou no Pimpolho: falando, ele para; quieto, dá um pulinho feliz.
func poke_pimpolho() -> void:
	if voice != null and voice.is_busy():
		voice.stop()
		DisplayServer.tts_stop()
		_bubble.visible = false
		if state_machine != null and state_machine.current_state == PimpolhoState.State.SPEAKING:
			state_machine.change_state(PimpolhoState.State.IDLE)
		return
	if pimpolho != null:
		pimpolho.hop()
	if voice != null:
		voice.beep()

## O gatinho é pequeno e fica na frente do Pimpolho, então é testado antes dele.
func _is_on_pet(screen_pos: Vector2) -> bool:
	if pet == null:
		return false
	var at := pet.get_global_transform_with_canvas().origin
	var scale := screen_layout.view_scale if screen_layout != null else 1.0
	var lift := 58.0 if pet.sleeping else 0.0
	return absf(screen_pos.x - at.x) < 32.0 * scale and screen_pos.y > at.y - (60.0 + lift) * scale and screen_pos.y < at.y + 10.0 * scale

func _is_on_pimpolho(screen_pos: Vector2) -> bool:
	if pimpolho == null:
		return false
	var at := pimpolho.get_global_transform_with_canvas().origin
	var scale := screen_layout.view_scale if screen_layout != null else 1.0
	return absf(screen_pos.x - at.x) < 80.0 * scale and screen_pos.y > at.y - 130.0 * scale and screen_pos.y < at.y + 60.0 * scale

func set_listening_mode(on: bool) -> void:
	if listener == null:
		return
	listener.set_enabled(on)
	if on and not listener.enabled:
		show_speech("Não consegui abrir o microfone pra ficar ouvindo.", 3.5)
		return
	_conversation_until = 0.0
	show_speech("Tô ouvindo! É só me chamar: \"Pimpolho, ...\"" if on else "Parei de ficar ouvindo.", 3.5)

## Comandos que o cérebro manda pro app (pedidos por voz ou texto).
func run_app_command(command: String) -> void:
	match command:
		"ouvir_ligar":
			# Liga depois que ele terminar de falar a confirmação.
			get_tree().create_timer(0.1).timeout.connect(func(): set_listening_mode(true))
		"ouvir_desligar":
			set_listening_mode(false)
		"servidor_principal", "servidor_reserva", "servidor_auto":
			# Deixa ele terminar a fala no servidor de agora antes de trocar.
			var mode := command.trim_prefix("servidor_")
			get_tree().create_timer(4.0).timeout.connect(func(): brain_client.set_server_mode(mode))
		"atualizar":
			var updater := get_node_or_null("/root/Atualizador")
			if updater != null and updater.enabled() and updater.pending_version == 0:
				_reopen_when_ready = true
				get_tree().create_timer(20.0).timeout.connect(func(): _reopen_when_ready = false)
			get_tree().create_timer(3.0).timeout.connect(update_now)  # deixa ele terminar a fala

func _on_listen_pressed() -> void:
	set_listening_mode(listener == null or not listener.enabled)

func _update_listen_button() -> void:
	if _listen_button == null:
		return
	var on := listener != null and listener.enabled
	var hearing := on and listener.is_speaking()
	_listen_button.tooltip_text = ("Ouvindo..." if hearing else "Ouvindo") if on else "Ouvir"
	# Ligado: verde do microfone; escutando alguém agora: mais claro.
	_paint_round(_listen_button, (MIC_COLOR.lightened(0.25) if hearing else MIC_COLOR) if on else PILL_COLOR, not on)

## Status do Pimpolho + versão do app (pra ele saber em que versão está).
func _status() -> Dictionary:
	var status: Dictionary = life_controller.get_status()
	if listener != null:
		status["ouvinte"] = listener.enabled
	var updater := get_node_or_null("/root/Atualizador")
	if updater != null:
		status["app"] = updater.running_version
	if alarm_clock != null and not alarm_clock.alarms.is_empty():
		status["alarmes"] = alarm_clock.describe()
	return status

## Botão "Atualizar": procura versão nova agora. Se já baixou, fecha o app
## (no Android não dá pra reiniciar sozinho: é só abrir de novo).
func update_now() -> void:
	var updater := get_node_or_null("/root/Atualizador")
	if updater == null or not updater.enabled():
		show_panel("Versão", (updater.describe() + "\n\n" if updater != null else "") +
			"A atualização automática só funciona no app do celular.")
		return
	if updater.pending_version > 0:
		show_speech("Vou fechar pra me atualizar. Abre o app de novo!", 3.0)
		get_tree().create_timer(2.5).timeout.connect(func(): get_tree().quit())
		return
	set_update_state("Buscando...")
	updater.check_now()
	get_tree().create_timer(15.0).timeout.connect(func():
		if updater.pending_version == 0:
			set_update_state("Atualizar")
			show_speech("Já estou na versão mais nova (v%d)." % updater.running_version, 3.0)
	)

func _run_command(text: String) -> void:
	var parts := text.split(" ", false)
	match parts[0]:
		"/core":
			if parts.size() < 2:
				show_panel("Core", "Endereço atual: %s\nUso: /core ws://IP:5080/ws [token]" % brain_client.url)
				return
			brain_client.configure(parts[1], parts[2] if parts.size() > 2 else brain_client.token)
			show_speech("Conectando em %s..." % parts[1], 3.0)
		"/reserva":
			if parts.size() < 2:
				show_panel("Reserva", "Reserva: %s\nUso: /reserva wss://endereco/ws [senha]" %
					(brain_client.reserve_url if brain_client.has_reserve() else "(nenhuma)"))
				return
			brain_client.configure_reserve(parts[1], parts[2] if parts.size() > 2 else "")
			show_speech("Reserva configurada!", 2.5)
		"/servidor":
			var aliases := {"pc": "principal", "casa": "principal", "nuvem": "reserva", "render": "reserva"}
			if parts.size() > 1:
				brain_client.set_server_mode(aliases.get(parts[1], parts[1]))
			show_panel("Servidor", server_description())
		"/reset":
			brain_client.reset_conversation()
			show_speech("Esqueci a conversa. Do zero!", 2.5)
		"/voz":
			if voice == null:
				return
			if parts.size() > 1 and parts[1] == "bip":
				voice.set_beeps(parts.size() < 3 or parts[2] != "off")
				show_speech("Bipezinhos %s." % ("ligados" if voice.beeps else "desligados"), 2.5)
				return
			if parts.size() > 1 and parts[1] == "robo":
				voice.set_robot(parts.size() < 3 or parts[2] != "off")
				show_speech("Efeito robô %s." % ("ligado" if voice.robot else "desligado"), 2.5)
				return
			voice.set_enabled(parts.size() < 2 or parts[1] != "off")
			show_speech("Voz %s." % ("ligada" if voice.enabled else "desligada (só balão)"), 2.5)
		"/versao":
			var updater := get_node_or_null("/root/Atualizador")
			show_panel("Versão", updater.describe() if updater != null else "sem atualizador")
			if updater != null:
				updater.check_now()
		"/ouvir":
			set_listening_mode(parts[1] != "off" if parts.size() > 1 else not listener.enabled)
		"/tela":
			if screen_layout == null:
				return
			if parts.size() > 1 and parts[1] in PimpolhoScreenLayout.MODES:
				screen_layout.set_mode(parts[1])
			show_speech("Tela: %s." % screen_layout.mode, 2.5)
		"/timer":
			var minutes := float(parts[1]) if parts.size() > 1 and parts[1].is_valid_float() else 0.0
			if minutes <= 0.0:
				show_speech("Uso: /timer 10 tirar o miojo", 3.0)
				return
			var label := " ".join(parts.slice(2)) if parts.size() > 2 else ""
			alarm_clock.handle({"tipo": "timer", "segundos": minutes * 60.0, "texto": label})
			show_speech("Timer de %s min marcado!" % str(minutes).trim_suffix(".0"), 3.0)
		"/alarmes":
			if parts.size() > 1 and parts[1] == "cancelar":
				show_speech("Apaguei %d." % alarm_clock.cancel("todos"), 2.5)
				return
			var list := alarm_clock.describe().replace("; ", "\n")
			show_panel("Alarmes", list if list != "" else "Nenhum alarme, timer ou lembrete marcado.")
		"/logs":
			# O log do servidor aparece num painel (ex.: /logs alexa): dá pra ver o que houve sem abrir a VM.
			if brain_client.is_connected_to_core():
				brain_client.send_user_message(text, _status())
			else:
				show_speech("Tô sem servidor agora, não consigo ver o log.", 3.0)
		"/debug":
			if hud != null:
				hud.visible = not hud.visible
				show_speech("Painel de debug %s." % ("ligado" if hud.visible else "desligado"), 2.0)
		_:
			show_panel("Comandos", "/core ws://IP:5080/ws [token]\n/reserva wss://... [token]\n/servidor auto | pc | nuvem\n/voz on | off\n/voz robo on | off\n/voz bip on | off\n/versao\n/ouvir on | off\n/tela auto | vertical | horizontal\n/timer MINUTOS [texto]\n/alarmes [cancelar]\n/logs [filtro, ex: alexa]\n/reset\n/debug")

# ---------------------------------------------------------------------------
# Alarmes, timers e lembretes
# ---------------------------------------------------------------------------

func _on_alarm_requested(args: Dictionary) -> void:
	if alarm_clock.handle(args) == null:
		show_speech("Hmm... não consegui marcar esse horário. Fala de novo?", 3.5)

func _on_alarm_rang(alarm: Dictionary) -> void:
	var text := str(alarm.get("texto", ""))
	if alarm.get("atrasado", false):
		text += " (era pra antes; o app estava fechado)"
	if state_machine != null and state_machine.current_state == PimpolhoState.State.SLEEPING:
		brain_actions.apply("fazer_acao", {"acao": "acordar"})
	brain_actions.apply("mostrar_emocao", {"emocao": "assustado" if alarm.get("tipo") == "alarme" else "focado", "segundos": 6})
	show_speech("⏰ " + text, 12.0)
	if voice != null:
		voice.speak_now(str(alarm.get("texto", "")))
	_rings_left = RINGS
	_ring_player.play()

func is_ringing() -> bool:
	return _rings_left > 0

func stop_ringing() -> void:
	_rings_left = 0
	if _ring_player != null:
		_ring_player.stop()

func _on_ring_finished() -> void:
	_rings_left -= 1
	if _rings_left > 0:
		get_tree().create_timer(RING_EVERY - 0.6).timeout.connect(func():
			if _rings_left > 0:
				_ring_player.play())

## Tocou na tela: para o bipe (o balão continua). (_input já é o nome da caixa de texto.)
func _unhandled_input(event: InputEvent) -> void:
	var tapped: bool = (event is InputEventScreenTouch and event.pressed) \
		or (event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT)
	# No celular um toque chega duas vezes (toque + clique emulado): conta uma só.
	var now := Time.get_ticks_msec()
	if not tapped or now - _last_tap_ms < 250:
		return
	_last_tap_ms = now
	if is_ringing():
		stop_ringing()
	elif _is_on_pet(event.position):
		pet.touch()
	elif _is_on_pimpolho(event.position):
		poke_pimpolho()

## Bipe de despertador gerado em código (três toques curtos), sem arquivo de áudio.
static func beep_stream() -> AudioStreamWAV:
	var rate := 22050
	var data := PackedByteArray()
	for i in 3:
		for n in int(rate * 0.12):
			var envelope := minf(1.0, minf(n, int(rate * 0.12) - n) / 300.0)
			var sample := int(sin(TAU * 1046.5 * n / rate) * 9000.0 * envelope)
			data.append(sample & 0xFF)
			data.append((sample >> 8) & 0xFF)
		for n in int(rate * 0.08):
			data.append(0)
			data.append(0)
	var stream := AudioStreamWAV.new()
	stream.format = AudioStreamWAV.FORMAT_16_BITS
	stream.mix_rate = rate
	stream.data = data
	return stream

func _on_action(name: String, args: Dictionary) -> void:
	if not brain_actions.apply(name, args):
		print("🧠 Ação não aplicada: %s %s" % [name, args])

## Texto do /servidor: qual está em uso e como está configurado.
func server_description() -> String:
	var modes := {"auto": "automático (principal, e a reserva se ele cair)", "principal": "só o principal",
		"reserva": "só a reserva"}
	return "Modo: %s\nEm uso agora: %s\nPrincipal: %s\nReserva: %s" % [
		modes.get(brain_client.server_mode, brain_client.server_mode), brain_client.active,
		brain_client.url, brain_client.reserve_url if brain_client.has_reserve() else "(nenhuma — use /reserva)"]

func _on_connection_changed(connected: bool, brain_name: String) -> void:
	if connected:
		var stt := brain_client.stt_status
		_status_label.text = brain_name + (" · reserva" if brain_client.active == "reserva" else "")
		_status_label.tooltip_text = "Voz: %s" % (stt if stt != "" else "?")
		_status_dot.add_theme_color_override("font_color", Color(0.45, 0.95, 0.55))
	else:
		_status_label.text = "sem Core"
		if brain_actions != null and brain_actions.abandon_turn():
			show_speech("Perdi a conexão com meu cérebro no meio da resposta. Manda de novo?", 4.0)
		_status_dot.add_theme_color_override("font_color", Color(0.6, 0.6, 0.68))

func _on_confirm_requested(request_id: String, title: String, summary: String) -> void:
	_confirm_id = request_id
	_confirm_title.text = title
	_confirm_summary.text = summary
	_confirm.visible = true
	_dim.visible = true
	_pop(_confirm)

func _answer_confirm(approved: bool) -> void:
	if _confirm_id != "":
		brain_client.send_confirm(_confirm_id, approved)
	_confirm_id = ""
	_confirm.visible = false
	_dim.visible = _panel.visible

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
	if not _bubble.visible:
		_pop(_bubble)
	_bubble.visible = true
	_bubble_id += 1
	var my_id := _bubble_id
	_hide_bubble_after(my_id, seconds + 1.0)

## Some depois do tempo de leitura, mas nunca com ele ainda falando (a fala comprida
## sumia do balão no meio).
func _hide_bubble_after(my_id: int, seconds: float) -> void:
	get_tree().create_timer(seconds).timeout.connect(func():
		if my_id != _bubble_id:
			return
		if voice != null and voice.is_busy():
			_hide_bubble_after(my_id, 0.8)
			return
		_bubble.visible = false
	)

func show_panel(title: String, text: String) -> void:
	_alerts_open = false  # só _show_alerts marca o painel como lista de alertas
	_panel_title.text = title
	_panel_text.text = linkify(text)
	_panel_scroll.scroll_vertical = 0
	_panel.visible = true
	_dim.visible = true
	_pop(_panel)

func _close_panel() -> void:
	_panel.visible = false
	_alerts_open = false
	_dim.visible = _confirm.visible

## Texto do painel em BBCode: escapa os colchetes e vira link tocável o que for endereço web.
static func linkify(text: String) -> String:
	var safe := text.replace("[", "[lb]")
	var regex := RegEx.create_from_string("https?://[^\\s<>\\]]+")
	var out := ""
	var last := 0
	for m in regex.search_all(safe):
		var url := m.get_string().rstrip(".,;:!?)")
		out += safe.substr(last, m.get_start() - last)
		out += "[url=%s][color=#8fd3ff][u]%s[/u][/color][/url]" % [url, url]
		last = m.get_start() + url.length()
	return out + safe.substr(last)

## Entrada com "pop": cresce de leve a partir do centro (balão, painel, confirmação).
func _pop(control: Control) -> void:
	control.pivot_offset = control.size / 2.0
	control.scale = Vector2(0.85, 0.85)
	control.modulate.a = 0.0
	var tween := control.create_tween().set_parallel()
	tween.tween_property(control, "scale", Vector2.ONE, 0.18).set_trans(Tween.TRANS_BACK).set_ease(Tween.EASE_OUT)
	tween.tween_property(control, "modulate:a", 1.0, 0.12)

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

	# Selo de conexão no canto de cima ("● assinatura" / "● sem Core").
	# Mesmo formato das pílulas da direita (altura, cantos, borda).
	var chip := _make_panel(PILL_COLOR)
	var chip_style := chip.get_theme_stylebox("panel") as StyleBoxFlat
	chip_style.set_corner_radius_all(25)
	chip_style.content_margin_left = 16
	chip_style.content_margin_right = 18
	chip_style.content_margin_top = 0
	chip_style.content_margin_bottom = 0
	chip_style.border_color = Color(1, 1, 1, 0.1)
	chip_style.set_border_width_all(1)
	chip.custom_minimum_size = Vector2(0, 44)
	chip.position = Vector2(16, TOP_MARGIN + 6)
	_chip = chip
	var chip_row := HBoxContainer.new()
	chip_row.add_theme_constant_override("separation", 8)
	chip_row.alignment = BoxContainer.ALIGNMENT_CENTER
	chip.add_child(chip_row)
	_status_dot = Label.new()
	_status_dot.text = "●"
	_status_dot.add_theme_font_size_override("font_size", 16)
	chip_row.add_child(_status_dot)
	_status_label = Label.new()
	_status_label.add_theme_font_size_override("font_size", 18)
	_status_label.add_theme_color_override("font_color", Color(0.88, 0.9, 1.0))
	chip_row.add_child(_status_label)
	_root.add_child(chip)

	# Canto de cima à direita: Ouvir e Atualizar como botões redondos só com ícone,
	# no mesmo estilo dos de baixo (enviar/microfone). Texto em pílula ficava pesado.
	var top_buttons := HBoxContainer.new()
	top_buttons.add_theme_constant_override("separation", 12)
	top_buttons.set_anchors_preset(Control.PRESET_TOP_RIGHT)
	top_buttons.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	top_buttons.offset_right = -16
	top_buttons.offset_top = TOP_MARGIN
	_top_buttons = top_buttons
	_root.add_child(top_buttons)
	_listen_button = _top_button("ear")
	_listen_button.tooltip_text = "Ouvir"
	_listen_icon = _listen_button.get_child(0)
	_listen_button.pressed.connect(_on_listen_pressed)
	top_buttons.add_child(_listen_button)
	_update_button = _top_button("refresh")
	_update_button.tooltip_text = "Atualizar"
	_update_icon = _update_button.get_child(0)
	_update_button.pressed.connect(update_now)
	top_buttons.add_child(_update_button)
	_alerts_button = _top_button("bell")
	_alerts_button.tooltip_text = "Alertas"
	_alerts_button.pressed.connect(toggle_alerts)
	top_buttons.add_child(_alerts_button)
	# Selo com a quantidade de alertas ainda não vistos, no canto do botão.
	_alerts_badge = Label.new()
	_alerts_badge.add_theme_font_size_override("font_size", 14)
	_alerts_badge.add_theme_color_override("font_color", Color(1, 1, 1))
	_alerts_badge.add_theme_stylebox_override("normal", _badge_style())
	_alerts_badge.position = Vector2(34, -4)
	_alerts_badge.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_alerts_badge.visible = false
	_alerts_button.add_child(_alerts_badge)

	# Barra de conversa: uma pílula escura com a caixa de texto e dois botões redondos.
	_bar = PanelContainer.new()
	var bar_style := StyleBoxFlat.new()
	bar_style.bg_color = Color(0.08, 0.09, 0.15, 0.9)
	bar_style.set_corner_radius_all(40)
	bar_style.set_content_margin_all(10)
	bar_style.border_color = Color(1, 1, 1, 0.08)
	bar_style.set_border_width_all(1)
	bar_style.shadow_color = Color(0, 0, 0, 0.35)
	bar_style.shadow_size = 10
	_bar.add_theme_stylebox_override("panel", bar_style)
	_bar.set_anchors_preset(Control.PRESET_BOTTOM_WIDE)
	_bar.offset_left = 16.0
	_bar.offset_right = -16.0
	_bar.offset_top = -100.0
	_bar.offset_bottom = -20.0
	_root.add_child(_bar)
	var bar := HBoxContainer.new()
	bar.add_theme_constant_override("separation", 10)
	_bar.add_child(bar)

	_input = LineEdit.new()
	_input.placeholder_text = "Fale com o Pimpolho..."
	_input.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_input.max_length = 1000
	var field := StyleBoxFlat.new()
	field.bg_color = Color(1, 1, 1, 0.07)
	field.set_corner_radius_all(30)
	field.content_margin_left = 20
	field.content_margin_right = 20
	field.content_margin_top = 8
	field.content_margin_bottom = 8
	var field_focus := field.duplicate() as StyleBoxFlat
	field_focus.border_color = ACCENT
	field_focus.set_border_width_all(2)
	_input.add_theme_stylebox_override("normal", field)
	_input.add_theme_stylebox_override("focus", field_focus)
	_input.add_theme_color_override("font_color", Color(0.95, 0.96, 1.0))
	_input.add_theme_color_override("font_placeholder_color", Color(0.62, 0.64, 0.75))
	_input.add_theme_color_override("caret_color", ACCENT)
	_input.text_submitted.connect(func(t): _submit(t))
	_input.focus_entered.connect(_on_input_focus.bind(true))
	_input.focus_exited.connect(_on_input_focus.bind(false))
	bar.add_child(_input)

	_send_button = _round_button(ACCENT, "send")
	_send_button.tooltip_text = "Enviar (Enter)"
	_send_button.pressed.connect(func(): _submit())
	bar.add_child(_send_button)

	_mic_button = _round_button(MIC_COLOR, "mic")
	_mic_icon = _mic_button.get_child(0) as Control
	_mic_button.tooltip_text = "Toque pra falar, toque de novo pra mandar (ou segure Espaço)"
	_mic_button.pressed.connect(_on_mic_pressed)
	bar.add_child(_mic_button)

	# "Você: ..." numa pílula escura logo acima da barra.
	_heard_pill = _make_panel(Color(0.1, 0.11, 0.19, 0.88), 24, Color(0.55, 0.62, 1.0, 0.5))
	_heard_pill.set_anchors_preset(Control.PRESET_BOTTOM_WIDE)
	_heard_pill.offset_left = 28.0
	_heard_pill.offset_right = -28.0
	_heard_pill.offset_top = -156.0
	_heard_pill.offset_bottom = -108.0
	_heard_pill.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_heard_pill.visible = false
	_heard_label = Label.new()
	_heard_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	_heard_label.add_theme_font_size_override("font_size", 21)
	_heard_label.add_theme_color_override("font_color", Color(0.9, 0.92, 1.0))
	_heard_pill.add_child(_heard_label)
	_root.add_child(_heard_pill)

	# Balão de fala: branco, bem redondo, com sombra e um rabinho apontando pro Pimpolho.
	_bubble_tail = Control.new()
	_bubble_tail.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bubble_tail.visible = false
	_bubble_tail.draw.connect(func():
		_bubble_tail.draw_colored_polygon(PackedVector2Array([
			Vector2(-14, 0), Vector2(14, 0), Vector2(0, 22)]), BUBBLE_COLOR))
	_root.add_child(_bubble_tail)
	_bubble = _make_panel(BUBBLE_COLOR, 22)
	_bubble.custom_minimum_size = Vector2(120, 0)
	_bubble.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_bubble.visible = false
	_bubble_label = Label.new()
	_bubble_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_bubble_label.custom_minimum_size = Vector2(320, 0)
	_bubble_label.add_theme_color_override("font_color", Color(0.12, 0.12, 0.2))
	_bubble.add_child(_bubble_label)
	_root.add_child(_bubble)

	# Fundo escurecido atrás do painel e da confirmação (tocar nele fecha o painel).
	_dim = ColorRect.new()
	_dim.set_anchors_preset(Control.PRESET_FULL_RECT)
	_dim.color = Color(0.02, 0.02, 0.06, 0.45)
	_dim.visible = false
	_dim.gui_input.connect(func(event: InputEvent):
		if event is InputEventMouseButton and event.pressed and not _confirm.visible:
			_close_panel())
	_root.add_child(_dim)

	# Painel: cartão no meio da tela, com rolagem e links que dá pra tocar.
	_panel = _make_panel(Color(0.11, 0.12, 0.2, 0.97), 24, Color(0.45, 0.55, 1.0, 0.6))
	_panel.set_anchors_preset(Control.PRESET_CENTER)
	_panel.offset_left = -330.0
	_panel.offset_right = 330.0
	_panel.grow_vertical = Control.GROW_DIRECTION_BOTH
	_panel.visible = false
	var pbox := VBoxContainer.new()
	pbox.add_theme_constant_override("separation", 14)
	_panel.add_child(pbox)
	_panel_title = Label.new()
	_panel_title.add_theme_font_size_override("font_size", 26)
	_panel_title.add_theme_color_override("font_color", Color(0.75, 0.82, 1.0))
	pbox.add_child(_panel_title)
	_panel_scroll = ScrollContainer.new()
	_panel_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	pbox.add_child(_panel_scroll)
	_panel_text = RichTextLabel.new()
	_panel_text.bbcode_enabled = true
	_panel_text.fit_content = true
	_panel_text.scroll_active = false
	_panel_text.selection_enabled = false
	_panel_text.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_panel_text.add_theme_font_size_override("normal_font_size", 22)
	_panel_text.meta_clicked.connect(func(meta): OS.shell_open(str(meta)))
	_panel_text.resized.connect(_fit_panel_scroll)
	_panel_scroll.add_child(_panel_text)
	var close := _pill_button("Fechar", Color(0.3, 0.36, 0.62))
	close.size_flags_horizontal = Control.SIZE_SHRINK_END
	close.pressed.connect(_close_panel)
	pbox.add_child(close)
	_root.add_child(_panel)

	# Confirmação: cartão em destaque (borda âmbar) com botões grandes.
	_confirm = _make_panel(Color(0.14, 0.12, 0.08, 0.98), 24, Color(1.0, 0.72, 0.25, 0.9))
	_confirm.set_anchors_preset(Control.PRESET_CENTER)
	_confirm.offset_left = -310.0
	_confirm.offset_right = 310.0
	_confirm.grow_vertical = Control.GROW_DIRECTION_BOTH
	_confirm.visible = false
	var cbox := VBoxContainer.new()
	cbox.add_theme_constant_override("separation", 16)
	_confirm.add_child(cbox)
	_confirm_title = Label.new()
	_confirm_title.add_theme_font_size_override("font_size", 26)
	_confirm_title.add_theme_color_override("font_color", Color(1.0, 0.82, 0.45))
	_confirm_title.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	cbox.add_child(_confirm_title)
	_confirm_summary = Label.new()
	_confirm_summary.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_confirm_summary.custom_minimum_size = Vector2(560, 0)
	cbox.add_child(_confirm_summary)
	var buttons := HBoxContainer.new()
	buttons.add_theme_constant_override("separation", 16)
	cbox.add_child(buttons)
	var no := _pill_button("Não", Color(0.32, 0.3, 0.36))
	no.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	no.pressed.connect(_answer_confirm.bind(false))
	buttons.add_child(no)
	var yes := _pill_button("Sim, pode", Color(0.2, 0.62, 0.38))
	yes.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	yes.pressed.connect(_answer_confirm.bind(true))
	buttons.add_child(yes)
	_root.add_child(_confirm)

## Texto curto: o painel fica do tamanho dele. Comprido: para em ~60% da tela e rola.
func _fit_panel_scroll() -> void:
	var limit := get_viewport().get_visible_rect().size.y * 0.6 if is_inside_tree() else 600.0
	_panel_scroll.custom_minimum_size.y = minf(_panel_text.size.y, limit)

## Botão em pílula (fácil de acertar com o dedo).
func _pill_button(text: String, color: Color) -> Button:
	var button := Button.new()
	button.text = text
	button.custom_minimum_size = Vector2(160, 58)
	button.focus_mode = Control.FOCUS_NONE
	for state in ["normal", "hover", "pressed", "disabled"]:
		var style := StyleBoxFlat.new()
		style.bg_color = color.lightened(0.12) if state == "hover" else color.darkened(0.15) if state == "pressed" else color
		style.set_corner_radius_all(29)
		style.set_content_margin_all(10)
		button.add_theme_stylebox_override(state, style)
	button.add_theme_color_override("font_color", Color(1, 1, 1))
	return button

## Botão redondo de cima (Ouvir/Atualizar): escuro com bordinha, ícone girável no meio.
func _top_button(icon: String) -> Button:
	var button := _round_button(PILL_COLOR, icon)
	button.custom_minimum_size = Vector2(56, 56)
	_paint_round(button, PILL_COLOR, true)
	var drawer: Control = button.get_child(0)
	# Ícone num quadrado fixo centrado: dá pra girar em volta do meio (Buscando...).
	drawer.set_anchors_preset(Control.PRESET_TOP_LEFT)
	drawer.size = Vector2(56, 56)
	drawer.pivot_offset = Vector2(28, 28)
	return button

func _badge_style() -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = REC_COLOR
	style.set_corner_radius_all(12)
	style.content_margin_left = 7
	style.content_margin_right = 7
	return style

## Guarda um aviso do Core no histórico (e no selo do botão).
func add_alert(item: Dictionary) -> void:
	var kind := str(item.get("tipo", "aviso"))
	alerts.push_front({
		"tipo": kind if ALERT_KINDS.has(kind) else "aviso",
		"titulo": str(item.get("titulo", "")),
		"texto": str(item.get("texto", "")),
		"quando": str(item.get("quando", "")),
		"lido": false,
	})
	if alerts.size() > ALERTS_MAX:
		alerts.resize(ALERTS_MAX)
	# Com a lista aberta, o item novo já aparece (e conta como visto).
	if _alerts_open and _panel.visible:
		_show_alerts()
	_save_alerts()
	_update_alerts_badge()

## Troca a lista de pendências (o Core manda tudo de novo a cada mudança).
func set_projects(items: Array) -> void:
	projects.clear()
	for item in items:
		if item is Dictionary and PROJECT_STATES.has(str(item.get("estado", ""))):
			projects.append({"titulo": str(item.get("titulo", "")), "estado": str(item["estado"]),
				"url": str(item.get("url", ""))})
	if _alerts_open and _panel.visible:
		_show_alerts()
	_update_alerts_badge()

## Quantos alertas ainda não foram vistos.
func unread_alerts() -> int:
	var count := 0
	for item in alerts:
		if not item["lido"]:
			count += 1
	return count

## Número do selo: pendências + avisos não vistos. Alertas de pull request e de pendência
## já aparecem como pendência, então não entram de novo na conta.
func badge_count() -> int:
	var count := projects.size()
	for item in alerts:
		if not item["lido"] and item["tipo"] not in ["pr", "pendencia"]:
			count += 1
	return count

## Botão de alertas: abre a lista (e marca tudo como visto); tocando de novo, fecha.
func toggle_alerts() -> void:
	if _alerts_open and _panel.visible:
		_close_panel()
		return
	_show_alerts()

func _show_alerts() -> void:
	var text := ""
	for p in projects:
		text += "[%s] %s\n%s\n\n" % [PROJECT_STATES[p["estado"]], p["titulo"], p["url"]]
	for item in alerts:
		item["lido"] = true
		text += "[%s] %s\n%s\n\n" % [ALERT_KINDS[item["tipo"]], item["titulo"], item["texto"]]
	show_panel("Alertas", text.strip_edges() if text != "" else "Nenhum alerta por enquanto.")
	_alerts_open = true
	_save_alerts()
	_update_alerts_badge()

func _update_alerts_badge() -> void:
	if _alerts_badge == null:
		return
	var unread := badge_count()
	_alerts_badge.visible = unread > 0
	_alerts_badge.text = str(unread) if unread < 100 else "99+"

func _save_alerts() -> void:
	var file := FileAccess.open(ALERTS_FILE, FileAccess.WRITE)
	if file != null:
		file.store_string(JSON.stringify(alerts))

func _load_alerts() -> void:
	if FileAccess.file_exists(ALERTS_FILE):
		var data = JSON.parse_string(FileAccess.get_file_as_string(ALERTS_FILE))
		if data is Array:
			for item in data:
				if item is Dictionary and ALERT_KINDS.has(str(item.get("tipo", ""))):
					alerts.append({"tipo": item["tipo"], "titulo": str(item.get("titulo", "")),
						"texto": str(item.get("texto", "")), "quando": str(item.get("quando", "")),
						"lido": bool(item.get("lido", false))})
	_update_alerts_badge()

## Estado do botão Atualizar: procurando (gira), pronto pra reabrir (verde) ou parado.
func set_update_state(state: String) -> void:
	update_state = state
	if _update_button == null:
		return
	_update_button.tooltip_text = state
	_paint_round(_update_button, READY_COLOR if state == "Reabrir" else PILL_COLOR, state != "Reabrir")
	_update_icon.rotation = 0.0
	_update_icon.queue_redraw()

## Setinha girando enquanto procura versão nova.
func _spin_update_icon(delta: float) -> void:
	if update_state == "Buscando..." and _update_icon != null:
		_update_icon.rotation += delta * 6.0
		_update_icon.queue_redraw()

## Fileira de cima abaixo da câmera/notch (no celular, a tela vai até a borda).
func _follow_safe_area() -> void:
	if _chip == null or not OS.has_feature("mobile"):
		return
	var window := DisplayServer.window_get_size()
	var safe := DisplayServer.get_display_safe_area()
	if window.y <= 0 or safe.size.y <= 0:
		return
	var inset := float(safe.position.y) * get_viewport().get_visible_rect().size.y / float(window.y)
	if absf(inset - _top_inset) < 0.5:
		return
	_top_inset = inset
	_chip.position.y = TOP_MARGIN + 6 + inset
	_top_buttons.offset_top = TOP_MARGIN + inset

## Botão redondo com ícone desenhado em código (emoji nem sempre existe na
## fonte do celular, e assim o ícone fica nítido em qualquer tela).
func _round_button(color: Color, icon: String) -> Button:
	var button := Button.new()
	button.custom_minimum_size = Vector2(60, 60)
	button.focus_mode = Control.FOCUS_NONE
	_paint_round(button, color)
	var drawer := Control.new()
	drawer.set_anchors_preset(Control.PRESET_FULL_RECT)
	drawer.mouse_filter = Control.MOUSE_FILTER_IGNORE
	drawer.set_meta("icon", icon)
	drawer.draw.connect(func(): _draw_icon(drawer))
	button.add_child(drawer)
	return button

func _paint_round(button: Button, color: Color, border := false) -> void:
	for state in ["normal", "hover", "pressed", "disabled", "focus"]:
		var style := StyleBoxFlat.new()
		style.bg_color = color.lightened(0.12) if state == "hover" else color.darkened(0.15) if state == "pressed" else color
		style.set_corner_radius_all(30)
		if border:
			# Escuro em cima do quarto escuro: a bordinha clara separa o botão do fundo.
			style.border_color = Color(1, 1, 1, 0.14)
			style.set_border_width_all(2)
		style.shadow_color = Color(0, 0, 0, 0.3)
		style.shadow_size = 6
		style.shadow_offset = Vector2(0, 2)
		button.add_theme_stylebox_override(state, style)

func _draw_icon(c: Control) -> void:
	var m := c.size / 2.0
	var white := Color(1, 1, 1)
	match c.get_meta("icon"):
		"send":
			c.draw_colored_polygon(PackedVector2Array([
				m + Vector2(-10, -12), m + Vector2(13, 0), m + Vector2(-10, 12), m + Vector2(-5, 0)]), white)
		"mic":
			c.draw_rect(Rect2(m + Vector2(-6, -13), Vector2(12, 14)), white)
			c.draw_circle(m + Vector2(0, -13), 6, white)
			c.draw_circle(m + Vector2(0, 1), 6, white)
			c.draw_arc(m + Vector2(0, -2), 11, 0.0, PI, 16, white, 3.0, true)
			c.draw_line(m + Vector2(0, 9), m + Vector2(0, 15), white, 3.0)
			c.draw_line(m + Vector2(-7, 15), m + Vector2(7, 15), white, 3.0)
		"stop":
			c.draw_rect(Rect2(m - Vector2(9, 9), Vector2(18, 18)), white)
		"ear":
			# Ondinhas de som saindo de um ponto (ouvindo).
			c.draw_circle(m + Vector2(-7, 0), 3.5, white)
			c.draw_arc(m + Vector2(-7, 0), 8.0, -0.9, 0.9, 10, white, 2.5, true)
			c.draw_arc(m + Vector2(-7, 0), 14.0, -0.8, 0.8, 12, white, 2.5, true)
		"bell":
			# Sininho: arco de cima, laterais, borda de baixo e badalo.
			c.draw_arc(m + Vector2(0, -2), 10.0, PI, TAU, 16, white, 2.6, true)
			c.draw_line(m + Vector2(-10, -2), m + Vector2(-12, 9), white, 2.6, true)
			c.draw_line(m + Vector2(10, -2), m + Vector2(12, 9), white, 2.6, true)
			c.draw_line(m + Vector2(-13, 9), m + Vector2(13, 9), white, 2.6, true)
			c.draw_circle(m + Vector2(0, 14), 3.0, white)
		"refresh":
			# Setinha girando (atualizar).
			c.draw_arc(m, 9.0, 0.6, TAU - 0.4, 24, white, 2.6, true)
			var tip := m + Vector2(cos(0.6), sin(0.6)) * 9.0
			c.draw_colored_polygon(PackedVector2Array([tip + Vector2(-6, -2), tip + Vector2(5, -4), tip + Vector2(2, 6)]), white)

## Gravando: botão vermelho com quadrado (parar e mandar). Parado: microfone.
func _set_mic_recording(recording: bool) -> void:
	_paint_round(_mic_button, REC_COLOR if recording else MIC_COLOR)
	_mic_icon.set_meta("icon", "stop" if recording else "mic")
	_mic_icon.queue_redraw()

func _make_panel(color: Color, radius := 12, border := Color(0, 0, 0, 0)) -> PanelContainer:
	var panel := PanelContainer.new()
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.set_corner_radius_all(radius)
	style.set_content_margin_all(maxf(12.0, radius * 0.75))
	if border.a > 0.0:
		style.set_border_width_all(2)
		style.border_color = border
	if radius > 12:
		# Sombra macia: o cartão "descola" do quarto.
		style.shadow_color = Color(0, 0, 0, 0.35)
		style.shadow_size = 10
		style.shadow_offset = Vector2(0, 4)
	panel.add_theme_stylebox_override("panel", style)
	return panel
