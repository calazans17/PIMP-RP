class_name PimpolhoListener
extends Node
## Modo ouvinte: o microfone fica aberto e este nó separa os trechos de fala
## sozinho (detector de voz por volume, com piso de ruído que se adapta). Quando
## a pessoa PARA de falar (um silêncio de `END_SILENCE`), o trecho sai pelo
## sinal `utterance` (PCM 16 bits mono 16 kHz, pronto pro Core). Quem decide se
## era pro Pimpolho (tem o nome "Pimpolho"?) é o Core, depois de transcrever.
##
## O áudio do microfone vai pro bus "Escuta" (criado aqui, com volume no
## mínimo: a gente não quer ouvir o próprio microfone no alto-falante) com um
## AudioEffectCapture, de onde os quadros são lidos a cada frame.
##
## `paused`: enquanto o Pimpolho fala ou pensa, o ouvido descarta o que chega,
## pra ele não "ouvir a si mesmo" pelo alto-falante.
##
## `barge_in` (interromper): enquanto ele FALA, o ouvido segue medindo o volume. O eco
## da própria voz vira a referência; se alguém falar bem mais alto que esse eco por um
## instante, sai `barged_in` (o chat cala ele) e o trecho segue sendo gravado normal.
##
## Palma/estalo: barulho alto e curtinho (curto demais pra ser fala) sai como `clap`.

signal utterance(pcm: PackedByteArray)
signal speaking_changed(speaking: bool)
signal enabled_changed(on: bool)
## Alguém começou a falar por cima dele (ver `barge_in`).
signal barged_in
## Palma, estalo ou batida: alto e curtinho.
signal clap
## Escuta em tempo real: pedaços da fala (PCM 16 bits mono 16 kHz) enquanto a pessoa fala,
## desde o começo do trecho. O `utterance` no fim continua vindo com o trecho inteiro.
signal speech_chunk(pcm: PackedByteArray)
## O trecho acabou sem virar fala (curto demais, palma, ou ele começou a falar): quem
## estava mandando os pedaços descarta.
signal discarded

const BUS := "Escuta"
const TARGET_RATE := 16000
const CONFIG_PATH := "user://ouvinte.cfg"
const CHUNK_SECONDS := 0.02
const START_CHUNKS := 3        # ~60 ms acima do limiar pra contar como fala
const END_SILENCE := 1.2       # segundos de silêncio = parou de falar (0.8 cortava a frase no meio)
const PRE_ROLL := 0.35         # guarda um pouquinho de antes (não corta o "Pim")
const MIN_SPEECH := 0.4        # trecho mais curto que isso é barulho
const MAX_SPEECH := 15.0
## Voz de longe (da cama, do outro lado do quarto) chega com RMS ~0,008-0,01: com 0,012
## ela nem virava "fala". O barulho que passar a mais morre no Core (sem "Pimpolho", ignora).
const MIN_THRESHOLD := 0.007
## Fala = RMS acima do piso de ruído x isto.
const NOISE_FACTOR := 2.5
## Interromper: mais alto que o eco dele x BARGE_FACTOR (e que BARGE_MIN) por BARGE_CHUNKS seguidos.
const BARGE_FACTOR := 3.0
const BARGE_MIN := 0.06
const BARGE_CHUNKS := 10      # ~200 ms
## Primeiros ~400 ms da fala dele: só aprende o eco, não interrompe (senão o próprio
## começo da fala dele contaria como "alguém falando").
const BARGE_WARMUP := 20
## Palma: pico bem alto e o trecho todo curtinho.
const CLAP_PEAK := 0.3
const CLAP_MAX := 0.3         # segundos de "som" no máximo

var enabled := false
## Ligado pelo chat enquanto o áudio da fala dele está tocando.
var barge_in := false
## Este trecho começou interrompendo a fala dele (o chat não pausa o ouvido até acabar).
var barged := false
var paused := false:
	set(value):
		if value and not paused:
			if _speaking:
				discarded.emit()
			_reset()
		paused = value

var _player: AudioStreamPlayer
var _capture: AudioEffectCapture
var _mix_rate := 44100.0
var _noise_floor := 0.004
var _chunk := PackedFloat32Array()
var _pre_roll := PackedFloat32Array()
var _segment := PackedFloat32Array()
## Quanto do _segment já saiu em speech_chunk.
var _streamed := 0
## Junta ~100 ms antes de soltar um pedaço (não manda 50 mensagens por segundo).
const STREAM_SECONDS := 0.1
var _speaking := false
var _loud_chunks := 0
var _silence := 0.0
var _voiced := 0.0
var _peak := 0.0
var _echo := 0.0
var _barge_chunks := 0
var _echo_chunks := 0

func _ready() -> void:
	_mix_rate = AudioServer.get_mix_rate()
	var cfg := ConfigFile.new()
	if cfg.load(CONFIG_PATH) == OK and cfg.get_value("ouvinte", "ligado", false):
		set_enabled(true, false)

func _setup_audio() -> bool:
	if _capture != null:
		return true
	var idx := AudioServer.get_bus_index(BUS)
	if idx == -1:
		AudioServer.add_bus()
		idx = AudioServer.bus_count - 1
		AudioServer.set_bus_name(idx, BUS)
		AudioServer.set_bus_volume_db(idx, -80.0)  # captura sem tocar no alto-falante
		AudioServer.add_bus_effect(idx, AudioEffectCapture.new(), 0)
	_capture = AudioServer.get_bus_effect(idx, 0) as AudioEffectCapture
	_player = AudioStreamPlayer.new()
	_player.stream = AudioStreamMicrophone.new()
	_player.bus = BUS
	add_child(_player)
	return _capture != null

func set_enabled(on: bool, save := true) -> void:
	if on and OS.get_name() == "Android":
		OS.request_permissions()
	if on and not _setup_audio():
		push_warning("Modo ouvinte indisponível (sem captura de áudio).")
		on = false
	enabled = on
	_reset()
	if _player != null:
		if on and not _player.playing:
			_player.play()
		elif not on:
			_player.stop()
	if save:
		var cfg := ConfigFile.new()
		cfg.load(CONFIG_PATH)
		cfg.set_value("ouvinte", "ligado", on)
		cfg.save(CONFIG_PATH)
	enabled_changed.emit(on)

## O botão de microfone precisa do microfone só pra ele por um tempo.
func suspend(on: bool) -> void:
	if _player == null or not enabled:
		return
	_reset()
	if on:
		_player.stop()
	elif not _player.playing:
		_player.play()

func is_speaking() -> bool:
	return _speaking

func _process(_delta: float) -> void:
	if not enabled or _capture == null:
		return
	var available := _capture.get_frames_available()
	if available <= 0:
		return
	var frames := _capture.get_buffer(available)
	if paused and not barge_in:
		return
	feed(frames, _mix_rate)

## Processa quadros do microfone (estéreo, -1..1). Separado do _process pra
## suíte de testes alimentar áudio sintético.
func feed(frames: PackedVector2Array, mix_rate: float) -> void:
	_mix_rate = mix_rate
	var chunk_size := int(mix_rate * CHUNK_SECONDS)
	for f in frames:
		_chunk.append((f.x + f.y) * 0.5)
		if _chunk.size() >= chunk_size:
			_on_chunk(_chunk)
			_chunk = PackedFloat32Array()

func _on_chunk(chunk: PackedFloat32Array) -> void:
	var sum := 0.0
	var peak := 0.0
	for s in chunk:
		sum += s * s
		peak = maxf(peak, absf(s))
	var rms := sqrt(sum / max(chunk.size(), 1))
	var threshold := maxf(MIN_THRESHOLD, _noise_floor * NOISE_FACTOR)
	var seconds := chunk.size() / _mix_rate
	if paused:
		_watch_barge_in(chunk, rms)
		return
	_peak = maxf(_peak, peak)

	if not _speaking:
		_pre_roll.append_array(chunk)
		var keep := int(PRE_ROLL * _mix_rate)
		if _pre_roll.size() > keep:
			_pre_roll = _pre_roll.slice(_pre_roll.size() - keep)
		if rms > threshold:
			_loud_chunks += 1
			if _loud_chunks >= START_CHUNKS:
				_speaking = true
				_segment = _pre_roll.duplicate()
				_silence = 0.0
				_voiced = _loud_chunks * seconds
				_streamed = 0
				speaking_changed.emit(true)
				_flush_stream(true)
		else:
			_loud_chunks = 0
			# Piso de ruído só aprende com o "silêncio" (devagar, pra não seguir um grito).
			_noise_floor = lerpf(_noise_floor, rms, 0.05)
		return

	_segment.append_array(chunk)
	_flush_stream(false)
	if rms > threshold * 0.7:
		_silence = 0.0
		_voiced += seconds
	else:
		_silence += seconds
	var total := _segment.size() / _mix_rate
	if _silence >= END_SILENCE or total >= MAX_SPEECH:
		var voiced := _voiced
		var samples := _segment
		var tail := _segment.slice(_streamed)
		var loudest := _peak
		_reset()
		speaking_changed.emit(false)
		if voiced >= MIN_SPEECH:
			if not tail.is_empty():
				speech_chunk.emit(to_pcm16_16k(tail, _mix_rate))
			utterance.emit(to_pcm16_16k(samples, _mix_rate))
		else:
			discarded.emit()
			if loudest >= CLAP_PEAK and voiced <= CLAP_MAX:
				clap.emit()

## Ele está falando: o que o microfone pega é quase tudo eco da voz dele. Aprende esse
## nível e, se vier algo bem mais alto por ~200 ms, é gente falando por cima.
func _watch_barge_in(chunk: PackedFloat32Array, rms: float) -> void:
	_pre_roll.append_array(chunk)
	var keep := int(PRE_ROLL * 2.0 * _mix_rate)
	if _pre_roll.size() > keep:
		_pre_roll = _pre_roll.slice(_pre_roll.size() - keep)
	_echo_chunks += 1
	if _echo_chunks <= BARGE_WARMUP:
		_echo = maxf(_echo, rms)
		return
	var limit := maxf(BARGE_MIN, _echo * BARGE_FACTOR)
	if rms > limit:
		_barge_chunks += 1
		if _barge_chunks >= BARGE_CHUNKS:
			_barge_chunks = 0
			barged = true
			paused = false
			_speaking = true
			_segment = _pre_roll.duplicate()
			_streamed = 0
			_silence = 0.0
			_voiced = BARGE_CHUNKS * chunk.size() / _mix_rate
			barged_in.emit()
			speaking_changed.emit(true)
			_flush_stream(true)
	else:
		_barge_chunks = 0
		# Eco sobe rápido e desce devagar (pega os picos da voz dele, não só a média).
		_echo = lerpf(_echo, rms, 0.3 if rms > _echo else 0.02)

func _reset() -> void:
	var was_speaking := _speaking
	_speaking = false
	_streamed = 0
	_loud_chunks = 0
	_silence = 0.0
	_voiced = 0.0
	_peak = 0.0
	_barge_chunks = 0
	_echo = 0.0
	_echo_chunks = 0
	barged = false
	_segment = PackedFloat32Array()
	_pre_roll = PackedFloat32Array()
	_chunk = PackedFloat32Array()
	if _capture != null:
		_capture.clear_buffer()
	if was_speaking:
		speaking_changed.emit(false)

## Solta o que ainda não saiu do trecho (a cada ~100 ms, ou tudo se `all`).
func _flush_stream(all: bool) -> void:
	var pending := _segment.size() - _streamed
	if pending <= 0 or (not all and pending < int(STREAM_SECONDS * _mix_rate)):
		return
	speech_chunk.emit(to_pcm16_16k(_segment.slice(_streamed), _mix_rate))
	_streamed = _segment.size()

static func to_pcm16_16k(samples: PackedFloat32Array, mix_rate: float) -> PackedByteArray:
	var out := PackedByteArray()
	var step := mix_rate / TARGET_RATE
	var count := int(samples.size() / step)
	out.resize(count * 2)
	for i in count:
		out.encode_s16(i * 2, int(clampf(samples[int(i * step)], -1.0, 1.0) * 32767.0))
	return out
