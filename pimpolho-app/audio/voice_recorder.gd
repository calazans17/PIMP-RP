extends Node
## Grava a voz do microfone e devolve o áudio gravado pra tocar de novo.
##
## Fluxo oficial do Godot 4 pra gravação (bus "Record" + AudioEffectRecord),
## ver: https://docs.godotengine.org/en/stable/tutorials/audio/recording_with_microphone.html
##
## Esse é o protótipo descrito na conversa: capturar a voz e o Pimpolho
## "repetir" o que foi dito com a voz dele. Por enquanto é literalmente o
## mesmo áudio gravado — o processamento de voz (seção 6 do dossiê,
## TTS + textura digital) fica pra uma fase posterior.

signal recording_finished(stream: AudioStreamWAV)

@onready var mic_player: AudioStreamPlayer = $MicPlayer

var _effect: AudioEffectRecord
var _is_recording: bool = false

func _ready() -> void:
	# Android: a permissão de microfone precisa ser pedida em tempo de execução
	# (a do manifesto sozinha não basta a partir do Android 6).
	if OS.get_name() == "Android":
		OS.request_permissions()
	mic_player.stream = AudioStreamMicrophone.new()
	mic_player.bus = "Record"

	var bus_idx := AudioServer.get_bus_index("Record")
	if bus_idx == -1:
		push_warning("Bus 'Record' não encontrado. Confira default_bus_layout.tres e as configurações de Audio > Bus no projeto.")
		return

	# O bus "Record" mandava o microfone pro alto-falante no volume cheio: microfone
	# perto da caixa = microfonia (o chiado alto ao abrir o microfone). A gravação
	# acontece no efeito, antes do volume, então dá pra zerar o som sem perder nada.
	AudioServer.set_bus_volume_db(bus_idx, -80.0)
	_effect = AudioServer.get_bus_effect(bus_idx, 0)
	if _effect == null:
		push_warning("Efeito AudioEffectRecord não encontrado no bus 'Record'.")

func is_recording() -> bool:
	return _is_recording

func start_recording() -> void:
	if _effect == null:
		push_warning("Gravação indisponível: confira o bus 'Record' e a permissão de microfone.")
		return
	mic_player.play()
	_effect.set_recording_active(true)
	_is_recording = true

func stop_recording() -> void:
	if _effect == null or not _is_recording:
		return
	_effect.set_recording_active(false)
	mic_player.stop()
	_is_recording = false

	var recording: AudioStreamWAV = _effect.get_recording()
	if recording != null:
		recording_finished.emit(recording)
	else:
		push_warning("Nada foi gravado (recording veio vazio).")
