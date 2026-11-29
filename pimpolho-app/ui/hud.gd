extends CanvasLayer
## HUD de debug — não é UI final (dossiê: "Criatura, não dashboard").
## Serve só pra testar gravação de voz, forçar estados manualmente, trocar a
## expressão do Pimpolho na mão, e agora (Life System v0.4) acompanhar e
## cutucar as necessidades dele sem precisar esperar o tempo passar de
## verdade — item 6 do escopo do v0.4 ("obrigatório").

@onready var record_button: Button = %RecordButton
@onready var replay_button: Button = %ReplayButton
@onready var idle_button: Button = %IdleButton
@onready var listening_button: Button = %ListeningButton
@onready var thinking_button: Button = %ThinkingButton
@onready var speaking_button: Button = %SpeakingButton
@onready var sleeping_button: Button = %SleepingButton
@onready var emotion_option: OptionButton = %EmotionOption

@onready var status_label: Label = %StatusLabel
@onready var energy_minus_button: Button = %EnergyMinusButton
@onready var energy_plus_button: Button = %EnergyPlusButton
@onready var curiosity_minus_button: Button = %CuriosityMinusButton
@onready var curiosity_plus_button: Button = %CuriosityPlusButton
@onready var social_minus_button: Button = %SocialMinusButton
@onready var social_plus_button: Button = %SocialPlusButton

# Preenchidos pela Room em _ready() (ver room.gd) — evita acoplar o HUD
# a caminhos fixos até a árvore da cena.
var pimpolho: CharacterBody2D
var state_machine: PimpolhoStateMachine
var voice_recorder: Node
var life_controller: PimpolhoLifeController

var _last_recording: AudioStreamWAV

func _ready() -> void:
	record_button.pressed.connect(_on_record_pressed)
	replay_button.pressed.connect(_on_replay_pressed)
	idle_button.pressed.connect(func(): state_machine.change_state(PimpolhoState.State.IDLE))
	listening_button.pressed.connect(func(): state_machine.change_state(PimpolhoState.State.LISTENING))
	thinking_button.pressed.connect(func(): state_machine.change_state(PimpolhoState.State.THINKING))
	speaking_button.pressed.connect(func(): state_machine.change_state(PimpolhoState.State.SPEAKING))
	sleeping_button.pressed.connect(func(): state_machine.change_state(PimpolhoState.State.SLEEPING))

	for emotion in PimpolhoEmotion.ORDER:
		emotion_option.add_item(PimpolhoEmotion.DISPLAY_NAMES[emotion])
	emotion_option.item_selected.connect(_on_emotion_selected)

	energy_minus_button.pressed.connect(func(): _nudge_need("energy", -10.0))
	energy_plus_button.pressed.connect(func(): _nudge_need("energy", 10.0))
	curiosity_minus_button.pressed.connect(func(): _nudge_need("curiosity", -10.0))
	curiosity_plus_button.pressed.connect(func(): _nudge_need("curiosity", 10.0))
	social_minus_button.pressed.connect(func(): _nudge_need("social", -10.0))
	social_plus_button.pressed.connect(func(): _nudge_need("social", 10.0))

## Atualiza o painel de status a cada frame — é só um debug tool, não vale a
## pena complicar com um timer separado pra economizar umas reatribuições de
## texto por segundo.
func _process(_delta: float) -> void:
	if life_controller == null or state_machine == null:
		return
	var needs := life_controller.get_needs()
	var mood_name: String = PimpolhoEmotion.DISPLAY_NAMES.get(needs.mood(), "?")
	var state_name: String = PimpolhoState.State.keys()[state_machine.current_state]
	status_label.text = "STATE: %s\nACTION: %s\nTARGET: %s\n\nENERGY:    %d\nCURIOSITY: %d\nSOCIAL:    %d\n\nMOOD: %s" % [
		state_name,
		life_controller.get_last_action_id(),
		life_controller.get_debug_target_info(),
		roundi(needs.energy),
		roundi(needs.curiosity),
		roundi(needs.social),
		mood_name,
	]

## Botões +/-10 de necessidade (item 6 do escopo v0.4) — mexe direto na
## instância de PimpolhoNeeds que o LifeController já está usando (não é uma
## cópia), então dá pra jogar Energia pra 5 e ver a roleta reagir na próxima
## batida, sem esperar meia hora.
func _nudge_need(field: String, amount: float) -> void:
	if life_controller == null:
		return
	var needs := life_controller.get_needs()
	match field:
		"energy":
			needs.energy = clamp(needs.energy + amount, PimpolhoNeeds.MIN_VALUE, PimpolhoNeeds.MAX_VALUE)
		"curiosity":
			needs.curiosity = clamp(needs.curiosity + amount, PimpolhoNeeds.MIN_VALUE, PimpolhoNeeds.MAX_VALUE)
		"social":
			needs.social = clamp(needs.social + amount, PimpolhoNeeds.MIN_VALUE, PimpolhoNeeds.MAX_VALUE)

func _on_emotion_selected(index: int) -> void:
	pimpolho.set_emotion(PimpolhoEmotion.ORDER[index])

func _on_record_pressed() -> void:
	if voice_recorder.is_recording():
		voice_recorder.stop_recording()
		record_button.text = "🎙 Gravar"
	else:
		voice_recorder.start_recording()
		record_button.text = "⏹ Parar"

func _on_replay_pressed() -> void:
	if _last_recording != null:
		pimpolho.play_recorded_voice(_last_recording)

func _on_recording_finished(stream: AudioStreamWAV) -> void:
	_last_recording = stream
	replay_button.disabled = false
