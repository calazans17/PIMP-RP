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

func _ready() -> void:
	var cfg := ConfigFile.new()
	if cfg.load(CONFIG_PATH) == OK:
		enabled = cfg.get_value("voice", "enabled", true)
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
	if not can_speak() or text.strip_edges() == "":
		return
	DisplayServer.tts_speak(text, voice_id, volume, pitch, rate, 0, true)

func stop() -> void:
	if voice_id != "":
		DisplayServer.tts_stop()

func set_enabled(value: bool) -> void:
	enabled = value
	if not enabled:
		stop()
	var cfg := ConfigFile.new()
	cfg.load(CONFIG_PATH)
	cfg.set_value("voice", "enabled", enabled)
	cfg.save(CONFIG_PATH)
