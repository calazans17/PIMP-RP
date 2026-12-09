extends Node
class_name PimpolhoVoice
## A voz do Pimpolho: texto -> fala usando o TTS nativo do aparelho (Windows,
## Android, macOS, Linux), via DisplayServer. Nada sai da máquina, não custa
## nada e funciona sem o Core. Só um pouco mais aguda (tom esticado demais soava
## robótico); ajuste no Inspector.
##
## Sem vozes instaladas (ou rodando headless, como nos testes), fica mudo e
## só o balão aparece.

@export var pitch := 1.15
@export var rate := 0.95
@export_range(0, 100) var volume := 90

const CONFIG_PATH := "user://core.cfg"

var enabled := true
var voice_id := ""
## Efeito robótico na voz que vem do Core (/voz robo on|off). Desligado por padrão:
## o "pitch shift" do Godot deixa a voz metálica e embolada.
var robot := false
## Bipezinhos de robô (pique Eilik) antes de cada resposta: /voz bip on|off. Ligado por padrão.
## Tocam enquanto o Core ainda gera o áudio, então não atrasam a fala.
var beeps := true

const ROBOT_BUS := "Robo"

var _player: AudioStreamPlayer
var _queue: Array[AudioStreamWAV] = []
## A próxima fala já veio com áudio do Core: não usa a voz do celular.
var _skip_next_tts := false
## Pedaços de fala que o Core ainda vai mandar (cada "voz_audio" é um).
var _pending_parts := 0
var _pending_deadline := 0.0
var _beep_style := 0
## Se o Core sumir no meio, não fica "falando" pra sempre.
const PENDING_TIMEOUT := 15.0

func _ready() -> void:
	var cfg := ConfigFile.new()
	if cfg.load(CONFIG_PATH) == OK:
		enabled = cfg.get_value("voice", "enabled", true)
		# Chave nova: quem tinha o robô ligado (o padrão antigo) começa sem ele.
		robot = cfg.get_value("voice", "robot_v2", false)
		beeps = cfg.get_value("voice", "beeps", true)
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

## A próxima fala vem com áudio do Core (em `parts` pedaços): não usa a voz do celular pra
## ela, e conta como "falando" até o último pedaço chegar e tocar (entre um pedaço e outro
## o balão, a boca e o ouvido não podem achar que ele acabou: era isso que cortava a fala).
func expect_server_audio(parts := 1) -> void:
	_skip_next_tts = true
	if beeps and enabled and not is_busy():
		_play_stream(beep_stream(_beep_style))
		_beep_style += 1
	_pending_parts += maxi(parts, 1)
	_pending_deadline = Time.get_ticks_msec() / 1000.0 + PENDING_TIMEOUT

## Ainda tem fala tocando, na fila ou pra chegar do Core.
func is_busy() -> bool:
	return is_playing_audio() or not _queue.is_empty() \
		or (_pending_parts > 0 and Time.get_ticks_msec() / 1000.0 < _pending_deadline)

## Toca a fala que o Core gerou (Google ou Piper; o tom já vem pronto de lá), no bus "Robo" se ligado.
## Falas seguidas (ex: "deixa eu ver" + a resposta) tocam em fila, na ordem.
func play_wav(wav: PackedByteArray) -> void:
	# Chegou um pedaço (mesmo vazio, quando a voz falhou no Core): um a menos pra esperar.
	_pending_parts = maxi(_pending_parts - 1, 0)
	_pending_deadline = Time.get_ticks_msec() / 1000.0 + PENDING_TIMEOUT
	var stream := wav_from_bytes(wav)
	if stream == null or not enabled:
		return
	_play_stream(stream)

func _play_stream(stream: AudioStreamWAV) -> void:
	if _player.playing:
		_queue.append(stream)
		return
	_player.stream = stream
	_player.play()

## Um bipezinho avulso (ex: entendeu que é com ele, tocaram nele). Respeita /voz bip off.
func beep() -> void:
	if beeps and enabled and not is_busy():
		_play_stream(beep_stream(_beep_style))
		_beep_style += 1

## Risadinha de robô (a fala tinha "haha"): toca antes da voz, no lugar do bipe.
## Não depende do /voz bip: é parte do jeito dele falar, então só respeita o /voz off.
var _giggle_style := 0

func giggle() -> void:
	if enabled:
		_play_stream(giggle_stream(_giggle_style))
		_giggle_style += 1

func set_beeps(value: bool) -> void:
	beeps = value
	var cfg := ConfigFile.new()
	cfg.load(CONFIG_PATH)
	cfg.set_value("voice", "beeps", beeps)
	cfg.save(CONFIG_PATH)

## "Bip-bup" de robozinho feito em código (sem arquivo de som): 2 ou 3 notas curtas com
## deslize de tom, onda quase senoidal com um toque quadrado (som de brinquedo eletrônico).
static func beep_stream(style: int) -> AudioStreamWAV:
	var rate := 22050
	var patterns := [
		[[880.0, 1320.0, 0.07], [1320.0, 1760.0, 0.09]],                   # sobe: "bip-biu!"
		[[1200.0, 900.0, 0.06], [1500.0, 1500.0, 0.05], [1100.0, 1650.0, 0.08]],  # "bup-bi-biu"
		[[1000.0, 1000.0, 0.05], [1400.0, 1000.0, 0.1]],                   # "bi-buu"
		[[1600.0, 1200.0, 0.05], [1000.0, 1800.0, 0.1]],                   # "piu-biiu?"
	]
	var notes: Array = patterns[posmod(style, patterns.size())]
	var data := PackedByteArray()
	var phase := 0.0
	for note in notes:
		var count := int(note[2] * rate)
		for i in count:
			var k := float(i) / count
			var freq: float = lerpf(note[0], note[1], k)
			phase += TAU * freq / rate
			var wave := sin(phase) * 0.8 + signf(sin(phase)) * 0.2
			var env := minf(1.0, minf(k * 12.0, (1.0 - k) * 8.0))
			data.append_array(_s16(wave * env * 0.32))
		for i in int(0.025 * rate):  # respiro entre as notas
			data.append_array(_s16(0.0))
	var stream := AudioStreamWAV.new()
	stream.format = AudioStreamWAV.FORMAT_16_BITS
	stream.mix_rate = rate
	stream.data = data
	return stream

## "Hihihi" de robozinho feito em código: 4 ou 5 sílabas curtas, cada uma subindo um
## pouquinho de tom, e a risada inteira descendo (é o desenho de uma risada de verdade).
## Um sopro de ruído no começo de cada sílaba faz o "h", e o tremidinho (vibrato) deixa
## ela viva em vez de um apito.
static func giggle_stream(style: int) -> AudioStreamWAV:
	var rate := 22050
	var styles := [
		[1500.0, 5, 0.075],  # hihihihi fininho
		[1250.0, 4, 0.085],  # hehehe
		[1700.0, 4, 0.065],  # ihihih rapidinho
	]
	var s: Array = styles[posmod(style, styles.size())]
	var base: float = s[0]
	var count: int = s[1]
	var length: float = s[2]
	var data := PackedByteArray()
	var phase := 0.0
	var noise := RandomNumberGenerator.new()
	noise.seed = 7 + style  # mesma risada pro mesmo estilo (e pros testes)
	for n in count:
		var top := base * pow(0.93, n)  # cada "hi" um tiquinho mais grave
		var samples := int(length * rate)
		for i in samples:
			var k := float(i) / samples
			var freq := top * lerpf(0.92, 1.08, k) * (1.0 + 0.03 * sin(TAU * 28.0 * i / rate))
			phase += TAU * freq / rate
			var tone := sin(phase) * 0.75 + sin(phase * 2.0) * 0.15
			var breath := noise.randf_range(-1.0, 1.0) * maxf(0.0, 1.0 - k * 6.0) * 0.35
			var env := minf(1.0, minf(k * 10.0, (1.0 - k) * 5.0))
			data.append_array(_s16((tone * env + breath) * 0.3 * (1.0 - 0.08 * n)))
		for i in int(0.045 * rate):  # respiro entre os "hi"
			data.append_array(_s16(0.0))
	var stream := AudioStreamWAV.new()
	stream.format = AudioStreamWAV.FORMAT_16_BITS
	stream.mix_rate = rate
	stream.data = data
	return stream

static func _s16(value: float) -> PackedByteArray:
	var b := PackedByteArray()
	b.resize(2)
	b.encode_s16(0, int(clampf(value, -1.0, 1.0) * 32767.0))
	return b

func _on_player_finished() -> void:
	if not _queue.is_empty():
		_player.stream = _queue.pop_front()
		_player.play()

func is_playing_audio() -> bool:
	return _player != null and _player.playing

## Para tudo (ex: a pessoa começou a falar ou mandou outra mensagem).
func stop() -> void:
	_queue.clear()
	_pending_parts = 0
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
