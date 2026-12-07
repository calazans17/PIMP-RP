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

signal utterance(pcm: PackedByteArray)
signal speaking_changed(speaking: bool)
signal enabled_changed(on: bool)

const BUS := "Escuta"
const TARGET_RATE := 16000
const CONFIG_PATH := "user://ouvinte.cfg"
const CHUNK_SECONDS := 0.02
const START_CHUNKS := 3        # ~60 ms acima do limiar pra contar como fala
const END_SILENCE := 1.0       # segundos de silêncio = parou de falar
const PRE_ROLL := 0.35         # guarda um pouquinho de antes (não corta o "Pim")
const MIN_SPEECH := 0.4        # trecho mais curto que isso é barulho
const MAX_SPEECH := 15.0
const MIN_THRESHOLD := 0.012

var enabled := false
var paused := false:
	set(value):
		if value and not paused:
			_reset()
		paused = value

var _player: AudioStreamPlayer
var _capture: AudioEffectCapture
var _mix_rate := 44100.0
var _noise_floor := 0.004
var _chunk := PackedFloat32Array()
var _pre_roll := PackedFloat32Array()
var _segment := PackedFloat32Array()
var _speaking := false
var _loud_chunks := 0
var _silence := 0.0
var _voiced := 0.0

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
	if paused:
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
	for s in chunk:
		sum += s * s
	var rms := sqrt(sum / max(chunk.size(), 1))
	var threshold := maxf(MIN_THRESHOLD, _noise_floor * 3.0)
	var seconds := chunk.size() / _mix_rate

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
				speaking_changed.emit(true)
		else:
			_loud_chunks = 0
			# Piso de ruído só aprende com o "silêncio" (devagar, pra não seguir um grito).
			_noise_floor = lerpf(_noise_floor, rms, 0.05)
		return

	_segment.append_array(chunk)
	if rms > threshold * 0.7:
		_silence = 0.0
		_voiced += seconds
	else:
		_silence += seconds
	var total := _segment.size() / _mix_rate
	if _silence >= END_SILENCE or total >= MAX_SPEECH:
		var voiced := _voiced
		var samples := _segment
		_reset()
		speaking_changed.emit(false)
		if voiced >= MIN_SPEECH:
			utterance.emit(to_pcm16_16k(samples, _mix_rate))

func _reset() -> void:
	var was_speaking := _speaking
	_speaking = false
	_loud_chunks = 0
	_silence = 0.0
	_voiced = 0.0
	_segment = PackedFloat32Array()
	_pre_roll = PackedFloat32Array()
	_chunk = PackedFloat32Array()
	if _capture != null:
		_capture.clear_buffer()
	if was_speaking:
		speaking_changed.emit(false)

static func to_pcm16_16k(samples: PackedFloat32Array, mix_rate: float) -> PackedByteArray:
	var out := PackedByteArray()
	var step := mix_rate / TARGET_RATE
	var count := int(samples.size() / step)
	out.resize(count * 2)
	for i in count:
		out.encode_s16(i * 2, int(clampf(samples[int(i * step)], -1.0, 1.0) * 32767.0))
	return out
