extends Node
class_name PimpolhoBrainClient
## Conexão com o Core (o "cérebro" — pimpolho-core/, C#). O Godot só mostra e
## reage (dossiê, seção 3): manda o que o usuário disse + o status do
## Pimpolho, e recebe de volta "ações" (falar, mostrar_emocao, ir_ate...).
## Protocolo completo em docs/protocolo.md.
##
## Reconecta sozinho com espera crescente (1s, 2s, 4s... até 30s). Sem Core
## rodando, o Pimpolho continua vivo só com o Life System local.
##
## Dois servidores: o PRINCIPAL (ex: PC de casa) e a RESERVA (ex: Render). No modo
## "auto", se o principal não responde (PC desligado), vai pra reserva; e, de tempos
## em tempos, com a conversa parada, testa o principal e volta pra ele quando ligar.
## A memória vai junto (cópia no celular, mandada no hello). /servidor escolhe na mão.

signal connection_changed(connected: bool, brain_name: String)
signal action_received(name: String, args: Dictionary)
signal confirm_requested(request_id: String, title: String, summary: String)
signal turn_finished(message_id: String)
signal transcript_received(message_id: String, text: String)
## Modo ouvinte: o trecho ouvido não era pro Pimpolho (sem o nome, ou barulho).
signal transcript_ignored(message_id: String, text: String)
## Escuta em tempo real: o que o Core entendeu até agora (vai sendo trocado).
signal transcript_partial(message_id: String, text: String)
signal core_error(message: String)

const CONFIG_PATH := "user://core.cfg"
const DEFAULT_URL := "ws://127.0.0.1:5080/ws"

## Liga/desliga a conexão automática (a suíte de testes desliga).
@export var autoconnect := true

var url := DEFAULT_URL
var token := ""
var brain_name := ""
## Status da voz no Core: "pronto", "baixando modelo", "desligado" ou "erro: ...".
var stt_status := ""

var reserve_url := ""
var reserve_token := ""
## auto | principal | reserva
var server_mode := "auto"
## Qual está em uso agora: "principal" ou "reserva".
var active := "principal"
const SERVER_MODES := ["auto", "principal", "reserva"]
## Principal com reserva: desiste rápido (PC desligado não precisa de 75 s).
const PRIMARY_TIMEOUT := 20.0
## Na reserva, a cada quanto tempo testa se o principal voltou (só com a conversa parada).
const PROBE_EVERY := 120.0
const PROBE_TIMEOUT := 15.0
const IDLE_BEFORE_SWITCH := 30.0
var _attempting := false
## Quando a tentativa atual começou e quanto ela pode esperar. O Godot não tem
## timeout de conexão no WebSocketPeer: com o PC desligado, o Tailscale não recusa,
## só não responde, e a tentativa ficava "conectando" pra sempre (nunca ia pra reserva).
var _attempt_started := 0.0
var _attempt_timeout := HANDSHAKE_TIMEOUT
var _failures_in_row := 0
var _probe: WebSocketPeer
var _probe_started := 0.0
var _next_probe := 0.0
var _last_activity := 0.0

var _socket := WebSocketPeer.new()
var _was_open := false
var _retry_delay := 1.0
var _retry_at := 0.0
var _clock := 0.0
var _next_id := 0
## Mensagens digitadas com o Core fora do ar (ex: servidor grátis acordando,
## o que leva até ~1 min): saem assim que a conexão abrir.
var _pending: Array[String] = []
const MAX_PENDING := 5
## Quanto esperar o aperto de mão do WebSocket. O padrão do Godot (3 s) é
## curto demais pra um servidor que está acordando: ele desistia e o app
## ficava "sem Core".
const HANDSHAKE_TIMEOUT := 75.0

func _ready() -> void:
	_load_config()
	if autoconnect:
		connect_to_core()

## Tela acendeu / app voltou ao primeiro plano: o Android costuma derrubar o
## socket com a tela apagada, então reconecta na hora (sem esperar a espera crescente).
func _notification(what: int) -> void:
	if what == NOTIFICATION_APPLICATION_RESUMED or what == NOTIFICATION_APPLICATION_FOCUS_IN:
		wake()

func is_connected_to_core() -> bool:
	return _socket.get_ready_state() == WebSocketPeer.STATE_OPEN

func is_connecting() -> bool:
	return _socket.get_ready_state() == WebSocketPeer.STATE_CONNECTING

## Tem mensagem esperando a conexão abrir?
func has_pending() -> bool:
	return not _pending.is_empty()

## Tenta conectar já (sem esperar a espera crescente), ex: quando a pessoa manda algo.
func wake() -> void:
	_retry_delay = 1.0
	if not autoconnect:
		return
	var state := _socket.get_ready_state()
	if state == WebSocketPeer.STATE_OPEN:
		return
	if state == WebSocketPeer.STATE_CONNECTING:
		# Tentativa travada (ex: PC desligado sem recusar, Tailscale sem resposta):
		# aborta e tenta de novo já, em vez de esperar o timeout de 20/75 s.
		_socket.close()
		_socket = WebSocketPeer.new()
		_attempting = false
	if _was_open:  # a queda ainda não foi vista pelo _process: registra antes de trocar o socket
		_was_open = false
		brain_name = ""
		connection_changed.emit(false, "")
	_retry_at = 0.0
	connect_to_core()

## Desiste das mensagens que estavam esperando (ex: não conectou a tempo).
func drop_pending() -> void:
	_pending.clear()

func connect_to_core() -> void:
	_socket = WebSocketPeer.new()
	_attempting = true
	var quick := active == "principal" and has_reserve() and server_mode == "auto"
	_attempt_timeout = PRIMARY_TIMEOUT if quick else HANDSHAKE_TIMEOUT
	_attempt_started = _clock
	_socket.inbound_buffer_size = 8 << 20  # fala com áudio (WAV em base64)
	_socket.outbound_buffer_size = 4 << 20  # áudio de até 30 s
	var err := _socket.connect_to_url(current_url())
	if err != OK:
		_attempting = false
		_on_attempt_failed()
		_schedule_retry()

func has_reserve() -> bool:
	return reserve_url != ""

func current_url() -> String:
	return reserve_url if active == "reserva" and has_reserve() else url

func current_token() -> String:
	return reserve_token if active == "reserva" and has_reserve() else token

## Uma tentativa de conectar falhou: no automático, tenta o outro servidor na próxima.
func _on_attempt_failed() -> void:
	_failures_in_row += 1
	if server_mode == "auto" and has_reserve():
		active = "reserva" if active == "principal" else "principal"
		# Trocou de servidor: tenta já (só espera mais quando os dois falharam).
		if _failures_in_row % 2 == 1:
			_retry_delay = 1.0

## Escolhe o servidor: auto (principal com reserva), principal ou reserva. Salva.
func set_server_mode(mode: String) -> void:
	if mode not in SERVER_MODES:
		return
	server_mode = mode
	_save_config()
	var wanted := "reserva" if mode == "reserva" and has_reserve() else "principal"
	if wanted != active:
		_switch_to(wanted)

func _switch_to(which: String) -> void:
	active = which
	_failures_in_row = 0
	_retry_delay = 1.0
	if _socket.get_ready_state() != WebSocketPeer.STATE_CLOSED:
		_socket.close()  # o _process vê fechar e reconecta no novo
	elif autoconnect:
		_retry_at = 0.0
		connect_to_core()

## Configura a reserva ("/reserva wss://... token") e salva.
func configure_reserve(new_url: String, new_token: String = "") -> void:
	reserve_url = new_url.strip_edges()
	reserve_token = new_token.strip_edges()
	_save_config()

## Na reserva e com a conversa parada: hora de ver se o principal voltou?
func should_probe(now: float) -> bool:
	return server_mode == "auto" and has_reserve() and active == "reserva" and is_connected_to_core() \
		and _probe == null and now >= _next_probe and now - _last_activity >= IDLE_BEFORE_SWITCH \
		and _pending.is_empty()

func _poll_probe() -> void:
	if should_probe(_clock):
		_probe = WebSocketPeer.new()
		_probe.set("handshake_timeout", PROBE_TIMEOUT)
		_probe_started = _clock
		if _probe.connect_to_url(url) != OK:
			_probe = null
			_next_probe = _clock + PROBE_EVERY
		return
	if _probe == null:
		return
	_probe.poll()
	var state := _probe.get_ready_state()
	if state == WebSocketPeer.STATE_OPEN:
		_probe.close()
		_probe = null
		_next_probe = _clock + PROBE_EVERY
		if _clock - _last_activity >= IDLE_BEFORE_SWITCH:
			print("🧠 O servidor principal voltou: trocando pra ele.")
			_switch_to("principal")
	elif state == WebSocketPeer.STATE_CLOSED or _clock - _probe_started > PROBE_TIMEOUT:
		_probe.close()
		_probe = null
		_next_probe = _clock + PROBE_EVERY

## Troca o endereço/token do principal (ex: "/core wss://pc.ts.net/ws senha") e salva.
## O endereço antigo (ex: o Render) vira a reserva, se ainda não tinha uma.
func configure(new_url: String, new_token: String = token) -> void:
	new_url = new_url.strip_edges()
	if not has_reserve() and url != DEFAULT_URL and url != new_url and url != "":
		reserve_url = url
		reserve_token = token
	url = new_url
	token = new_token.strip_edges()
	_save_config()
	active = "principal"
	_failures_in_row = 0
	_socket.close()
	_retry_delay = 1.0
	connect_to_core()

## Manda uma fala do usuário. Devolve o id (pra casar com o "done"). Com o
## Core fora do ar, guarda (até MAX_PENDING) e tenta conectar na hora;
## devolve "" só se a fila estiver cheia.
func send_user_message(text: String, status: Dictionary) -> String:
	_last_activity = _clock
	if not is_connected_to_core() and _pending.size() >= MAX_PENDING:
		return ""
	_next_id += 1
	var id := "u%d" % _next_id
	var message := JSON.stringify({"type": "user_message", "id": id, "text": text, "status": status})
	if is_connected_to_core():
		_socket.send_text(message)
	else:
		_pending.append(message)
		wake()
	return id

## Manda uma fala gravada (PCM 16 bits mono, ver voice_packer.gd). O Core
## transcreve, devolve um "transcript" e segue como uma mensagem normal.
## `escuta`: "" (botão de microfone), "palavra" (modo ouvinte: só vale com o
## nome "Pimpolho") ou "conversa" (modo ouvinte, logo depois de ele responder).
func send_audio_message(pcm: PackedByteArray, sample_rate: int, status: Dictionary, escuta := "") -> String:
	_last_activity = _clock
	if not is_connected_to_core() or pcm.is_empty():
		return ""
	_next_id += 1
	var id := "a%d" % _next_id
	_send({
		"type": "audio_message", "id": id, "sample_rate": sample_rate, "channels": 1,
		"audio": Marshalls.raw_to_base64(pcm), "status": status,
	}.merged({"escuta": escuta} if escuta != "" else {}))
	return id

## O que o Core conectado sabe fazer a mais (vem no "welcome"; Core antigo manda nada).
var features: Array = []

## Escuta em tempo real: o Core recebe a fala em pedaços e devolve o texto parcial.
func can_stream_audio() -> bool:
	return is_connected_to_core() and "audio_stream" in features

## Começa a mandar uma fala em pedaços. Devolve o id ("" se não der).
func start_audio_stream(escuta := "") -> String:
	if not can_stream_audio():
		return ""
	_last_activity = _clock
	_next_id += 1
	var id := "s%d" % _next_id
	_send({"type": "audio_stream", "id": id, "fase": "inicio"}.merged({"escuta": escuta} if escuta != "" else {}))
	return id

func send_audio_chunk(id: String, pcm: PackedByteArray) -> void:
	if id != "" and not pcm.is_empty():
		_send({"type": "audio_stream", "id": id, "fase": "pedaco", "audio": Marshalls.raw_to_base64(pcm)})

## A pessoa parou de falar: o Core fecha a transcrição e responde como num audio_message.
func finish_audio_stream(id: String, status: Dictionary, escuta := "") -> void:
	_last_activity = _clock
	_send({"type": "audio_stream", "id": id, "fase": "fim", "status": status}.merged({"escuta": escuta} if escuta != "" else {}))

func cancel_audio_stream(id: String) -> void:
	if id != "":
		_send({"type": "audio_stream", "id": id, "fase": "cancelar"})

func send_confirm(request_id: String, approved: bool) -> void:
	_send({"type": "confirm", "request_id": request_id, "approved": approved})

func reset_conversation() -> void:
	_send({"type": "reset"})
	var backup := load_backup()
	if backup.has("conversa"):
		backup.erase("conversa")  # "/reset" esquece a conversa (os fatos da memória ficam)
		save_backup(backup)

func _process(delta: float) -> void:
	_clock += delta
	_socket.poll()
	var state := _socket.get_ready_state()
	if state == WebSocketPeer.STATE_CONNECTING and attempt_expired(_clock):
		_give_up_attempt()
		return

	if state == WebSocketPeer.STATE_OPEN:
		if not _was_open:
			_was_open = true
			_attempting = false
			_failures_in_row = 0
			_retry_delay = 1.0
			_next_probe = _clock + PROBE_EVERY
			# Devolve a cópia da memória: o servidor pode ter acordado com o disco apagado.
			var hello := {"type": "hello", "token": current_token(), "client": "godot"}
			var backup := load_backup()
			if not backup.is_empty():
				hello["backup"] = backup
			_send(hello)
			for message in _pending:
				_socket.send_text(message)
			_pending.clear()
		while _socket.get_available_packet_count() > 0:
			_last_activity = _clock
			_handle(_socket.get_packet().get_string_from_utf8())
		_poll_probe()
	elif state == WebSocketPeer.STATE_CLOSED:
		if _attempting and not _was_open:
			_attempting = false
			_on_attempt_failed()
		if _was_open:
			_was_open = false
			brain_name = ""
			connection_changed.emit(false, "")
			print("🧠 Core desconectado.")
			_schedule_retry()
		elif autoconnect and _retry_at > 0.0 and _clock >= _retry_at:
			_retry_at = 0.0
			connect_to_core()
		elif autoconnect and _retry_at == 0.0:
			_schedule_retry()

## A tentativa de conectar passou do tempo (servidor que não responde nem recusa)?
func attempt_expired(now: float) -> bool:
	return _attempting and now - _attempt_started > _attempt_timeout

## Desiste da tentativa travada: conta como falha (no automático, vai pro outro servidor).
func _give_up_attempt() -> void:
	print("🧠 %s não respondeu em %d s: desistindo dessa tentativa." % [active, int(_attempt_timeout)])
	_socket.close()
	_socket = WebSocketPeer.new()
	_attempting = false
	_on_attempt_failed()
	_schedule_retry()

func _schedule_retry() -> void:
	_retry_at = _clock + _retry_delay
	_retry_delay = minf(_retry_delay * 2.0, 30.0)

func _send(message: Dictionary) -> void:
	if is_connected_to_core():
		_socket.send_text(JSON.stringify(message))

## Ponto único de entrada das mensagens do Core — público pra suíte de testes
## poder simular o Core sem rede.
func _handle(text: String) -> void:
	var msg = JSON.parse_string(text)
	if not msg is Dictionary:
		return
	match msg.get("type", ""):
		"welcome":
			brain_name = str(msg.get("brain", ""))
			stt_status = str(msg.get("stt", ""))
			var recursos = msg.get("recursos", [])
			features = recursos if recursos is Array else []
			print("🧠 Core conectado (cérebro: %s, versão %s)." % [brain_name, msg.get("version", "?")])
			connection_changed.emit(true, brain_name)
		"action":
			if str(msg.get("name", "")) == "backup":
				save_backup(msg.get("args", {}))
				return
			var args = msg.get("args", {})
			action_received.emit(str(msg.get("name", "")), args if args is Dictionary else {})
		"confirm_request":
			confirm_requested.emit(str(msg.get("request_id", "")), str(msg.get("title", "")), str(msg.get("summary", "")))
		"transcript":
			if msg.get("ignorado", false):
				transcript_ignored.emit(str(msg.get("reply_to", "")), str(msg.get("text", "")))
				return
			transcript_received.emit(str(msg.get("reply_to", "")), str(msg.get("text", "")))
		"transcript_parcial":
			transcript_partial.emit(str(msg.get("reply_to", "")), str(msg.get("text", "")))
		"done":
			turn_finished.emit(str(msg.get("reply_to", "")))
		"error":
			push_warning("Core: %s" % msg.get("message", ""))
			core_error.emit(str(msg.get("message", "")))

## Cópia da memória do Pimpolho (fatos + conversa recente) que o Core manda
## depois de cada resposta. Fica no celular, que não perde nada ao reiniciar.
const BACKUP_PATH := "user://cerebro_backup.json"

func save_backup(backup) -> void:
	if not backup is Dictionary:
		return
	var file := FileAccess.open(BACKUP_PATH, FileAccess.WRITE)
	if file != null:
		file.store_string(JSON.stringify(backup))

func load_backup() -> Dictionary:
	if not FileAccess.file_exists(BACKUP_PATH):
		return {}
	var data = JSON.parse_string(FileAccess.get_file_as_string(BACKUP_PATH))
	return data if data is Dictionary else {}

func _load_config() -> void:
	var env_url := OS.get_environment("PIMPOLHO_CORE_URL")
	var env_token := OS.get_environment("PIMPOLHO_CORE_TOKEN")
	var cfg := ConfigFile.new()
	if cfg.load(CONFIG_PATH) == OK:
		url = cfg.get_value("core", "url", DEFAULT_URL)
		token = cfg.get_value("core", "token", "")
		reserve_url = cfg.get_value("reserva", "url", "")
		reserve_token = cfg.get_value("reserva", "token", "")
		server_mode = cfg.get_value("reserva", "modo", "auto")
		active = "reserva" if server_mode == "reserva" and reserve_url != "" else "principal"
	if env_url != "":
		url = env_url
	if env_token != "":
		token = env_token

func _save_config() -> void:
	var cfg := ConfigFile.new()
	cfg.set_value("core", "url", url)
	cfg.set_value("core", "token", token)
	cfg.set_value("reserva", "url", reserve_url)
	cfg.set_value("reserva", "token", reserve_token)
	cfg.set_value("reserva", "modo", server_mode)
	cfg.save(CONFIG_PATH)
