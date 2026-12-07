extends Node
class_name PimpolhoVoice
## A voz do Pimpolho: texto -> fala usando o TTS nativo do aparelho (Windows,
## Android, macOS, Linux), via DisplayServer. Nada sai da máquina, não custa
## nada e funciona sem o Core. O tom mais agudo e um pouco mais rápido é o
## que deixa a voz "de fantasminha"; ajuste no Inspector.
##
## Sem vozes instaladas (ou rodando headless, como nos testes), fica mudo e
## só o balão aparece.

@export var pitch := 1.45
@export var rate := 1.1
@export_range(0, 100) var volume := 90

const CONFIG_PATH := "user://core.cfg"

var enabled := true
var voice_id := ""
## Efeito robótico na voz que vem do Core (/voz robo on|off). Desligado por padrão:
## o "pitch shift" do Godot deixa a voz metálica e embolada.
var robot := false

const ROBOT_BUS := "Robo"

var _player: AudioStreamPlayer
var _queue: Array[AudioStreamWAV] = []
## A próxima fala já veio com áudio do Core: não usa a voz do celular.
var _skip_next_tts := false

func _ready() -> void:
	var cfg := ConfigFile.new()
	if cfg.load(CONFIG_PATH) == OK:
		enabled = cfg.get_value("voice", "enabled", true)
		# Chave nova: quem tinha o robô ligado (o padrão antigo) começa sem ele.
		robot = cfg.get_value("voice", "robot_v2", false)
	_ensure_robot_bus()
	_player = AudioStreamPlayer.new()
	_player.bus = ROBOT_BUS if robot else "Master"
	_player.finished.connect(_on_player_finished)
	add_child(_player)
	voice_id = pick_voice()
	if voice_id == "":
		print("🔈 Sem voz de TTS disponível — o Pimpolho fala só pelo balão.")
	else:
		print("🔈 Voz do Pimpolho: %s" % voice_id)

## Prefere uma voz em português do Brasil, depois qualquer português, depois a primeira.
static func pick_voice() -> String:
	if not _tts_supported():
		return ""
	var voices := DisplayServer.tts_get_voices()
	if voices.is_empty():
		return ""
	for prefix in ["pt_BR", "pt-BR", "pt"]:
		for v in voices:
			if str(v.get("language", "")).begins_with(prefix):
				return str(v.get("id", ""))
	return str(voices[0].get("id", ""))

static func _tts_supported() -> bool:
	return DisplayServer.get_name() != "headless" \
		and ProjectSettings.get_setting("audio/general/text_to_speech", false)

func can_speak() -> bool:
	return enabled and voice_id != ""

func speak(text: String) -> void:
	if _skip_next_tts:
		_skip_next_tts = false
		return
	if not can_speak() or text.strip_edges() == "":
		return
	DisplayServer.tts_speak(text, voice_id, volume, pitch, rate, 0, true)

## Fala agora com a voz do celular, mesmo se estava esperando áudio do Core (ex: alarme
## tocando sem servidor por perto).
func speak_now(text: String) -> void:
	_skip_next_tts = false
	speak(text)

## A próxima fala vem com áudio do Core: não usa a voz do celular pra ela.
func expect_server_audio() -> void:
	_skip_next_tts = true

## Toca a fala que o Core gerou (Google ou Piper; o tom já vem pronto de lá), no bus "Robo" se ligado.
## Falas seguidas (ex: "deixa eu ver" + a resposta) tocam em fila, na ordem.
func play_wav(wav: PackedByteArray) -> void:
	var stream := wav_from_bytes(wav)
	if stream == null or not enabled:
		return
	if _player.playing:
		_queue.append(stream)
		return
	_player.stream = stream
	_player.play()

func _on_player_finished() -> void:
	if not _queue.is_empty():
		_player.stream = _queue.pop_front()
		_player.play()

func is_playing_audio() -> bool:
	return _player != null and _player.playing

## Para tudo (ex: a pessoa começou a falar ou mandou outra mensagem).
func stop() -> void:
	_queue.clear()
	if _player != null:
		_player.stop()
	if voice_id != "":
		DisplayServer.tts_stop()

func set_robot(value: bool) -> void:
	robot = value
	if _player != null:
		_player.bus = ROBOT_BUS if robot else "Master"
	var cfg := ConfigFile.new()
	cfg.load(CONFIG_PATH)
	cfg.set_value("voice", "robot_v2", robot)
	cfg.save(CONFIG_PATH)

## WAV PCM 16 bits (o que o Piper gera) -> AudioStreamWAV. Null se não entender.
static func wav_from_bytes(bytes: PackedByteArray) -> AudioStreamWAV:
	if bytes.size() < 44 or bytes.slice(0, 4).get_string_from_ascii() != "RIFF" \
			or bytes.slice(8, 12).get_string_from_ascii() != "WAVE":
		return null
	var channels := 1
	var rate := 22050
	var bits := 16
	var pos := 12
	while pos + 8 <= bytes.size():
		var id := bytes.slice(pos, pos + 4).get_string_from_ascii()
		var size := bytes.decode_u32(pos + 4)
		var body := pos + 8
		if id == "fmt ":
			if bytes.decode_u16(body) != 1:
				return null  # só PCM
			channels = bytes.decode_u16(body + 2)
			rate = bytes.decode_u32(body + 4)
			bits = bytes.decode_u16(body + 14)
		elif id == "data":
			if bits != 16:
				return null
			var stream := AudioStreamWAV.new()
			stream.format = AudioStreamWAV.FORMAT_16_BITS
			stream.mix_rate = rate
			stream.stereo = channels == 2
			stream.data = bytes.slice(body, mini(body + size, bytes.size()))
			return stream
		pos = body + size + (size % 2)
	return null

## Bus "Robo": voz de robozinho em cima da fala do Core. Tom um pouco mais
## agudo, eco metálico curto (chorus) e um leve "lo-fi" digital.
static func _ensure_robot_bus() -> void:
	if AudioServer.get_bus_index(ROBOT_BUS) != -1:
		return
	AudioServer.add_bus()
	var index := AudioServer.bus_count - 1
	AudioServer.set_bus_name(index, ROBOT_BUS)
	AudioServer.set_bus_send(index, "Master")
	var shift := AudioEffectPitchShift.new()
	shift.pitch_scale = 1.12
	AudioServer.add_bus_effect(index, shift)
	var chorus := AudioEffectChorus.new()
	chorus.voice_count = 2
	chorus.dry = 0.7
	chorus.wet = 0.6
	chorus.set_voice_delay_ms(0, 6.0)
	chorus.set_voice_rate_hz(0, 15.0)
	chorus.set_voice_depth_ms(0, 1.5)
	chorus.set_voice_delay_ms(1, 11.0)
	chorus.set_voice_rate_hz(1, 20.0)
	chorus.set_voice_depth_ms(1, 1.0)
	AudioServer.add_bus_effect(index, chorus)
	var lofi := AudioEffectDistortion.new()
	lofi.mode = AudioEffectDistortion.MODE_LOFI
	lofi.drive = 0.15
	lofi.post_gain = -2.0
	AudioServer.add_bus_effect(index, lofi)

func set_enabled(value: bool) -> void:
	enabled = value
	if not enabled:
		stop()
	var cfg := ConfigFile.new()
	cfg.load(CONFIG_PATH)
	cfg.set_value("voice", "enabled", enabled)
	cfg.save(CONFIG_PATH)
