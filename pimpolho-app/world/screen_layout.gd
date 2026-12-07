extends Node
class_name PimpolhoScreenLayout
## Tela em pé (celular) ou deitada (tablet na estante). O quarto foi desenhado em pé
## (720x1280). Deitado, mostra a parte de baixo dele (parede com o pôster, escrivaninha,
## cama, tapete, brinquedo) centralizada e as laterais ganham mais parede e piso (world/room_sides.gd).
##
## Gira sozinho pelo sensor ("auto", padrão em tablet) ou fica travado com /tela.
## Tudo em código, por isso chega pelo pacote de atualização sem APK novo.

signal layout_changed(landscape: bool)

const CONFIG_PATH := "user://tela.cfg"
const PORTRAIT_BASE := Vector2i(720, 1280)
## Deitado: mostra o quarto de y=LANDSCAPE_TOP até o fim (1280).
const LANDSCAPE_TOP := 380.0
const LANDSCAPE_HEIGHT := 900.0
const ROOM_WIDTH := 720.0
const MODES := ["auto", "vertical", "horizontal"]

var mode := ""
var landscape := false
## Quanto o mundo anda na tela (o chat soma isso ao subir o quarto com o teclado).
var view_offset := Vector2.ZERO
var _window: Window

func _ready() -> void:
	_window = get_tree().root
	var cfg := ConfigFile.new()
	var saved := ""
	if cfg.load(CONFIG_PATH) == OK:
		saved = str(cfg.get_value("tela", "modo", ""))
	set_mode(saved if saved in MODES else default_mode(), false)
	_window.size_changed.connect(relayout)
	relayout()

## Tablet (tela de 7" ou mais) gira sozinho; celular fica em pé, como sempre foi.
static func default_mode() -> String:
	var dpi := DisplayServer.screen_get_dpi()
	var size := Vector2(DisplayServer.screen_get_size())
	if dpi <= 0 or size == Vector2.ZERO:
		return "vertical"
	var inches := size.length() / float(dpi)
	return "auto" if inches >= 7.0 else "vertical"

func set_mode(value: String, save := true) -> void:
	if value not in MODES:
		return
	mode = value
	if OS.has_feature("mobile"):
		var orientation: int = {
			"auto": DisplayServer.SCREEN_SENSOR,
			"vertical": DisplayServer.SCREEN_PORTRAIT,
			"horizontal": DisplayServer.SCREEN_SENSOR_LANDSCAPE,
		}[value]
		DisplayServer.screen_set_orientation(orientation as DisplayServer.ScreenOrientation)
	if save:
		var cfg := ConfigFile.new()
		cfg.load(CONFIG_PATH)
		cfg.set_value("tela", "modo", value)
		cfg.save(CONFIG_PATH)

func relayout() -> void:
	apply(Vector2(_window.size))

## Ajusta a escala da tela e a posição do mundo pro tamanho de janela dado.
func apply(window_size: Vector2) -> void:
	var plan := compute(window_size)
	# Só mexe se mudou: mudar a escala dispara size_changed de novo (laço infinito).
	if _window.content_scale_size != plan["base"]:
		_window.content_scale_size = plan["base"]
	if _window.content_scale_aspect != plan["aspect"]:
		_window.content_scale_aspect = plan["aspect"]
	view_offset = plan["offset"]
	var was := landscape
	landscape = plan["landscape"]
	var viewport := get_viewport()
	viewport.canvas_transform = Transform2D(0.0, view_offset)
	if was != landscape:
		layout_changed.emit(landscape)

## Conta pura (testável): escala base, tipo de ajuste e deslocamento do mundo.
static func compute(window_size: Vector2) -> Dictionary:
	if window_size.y <= 0.0 or window_size.x <= window_size.y:
		return {"landscape": false, "base": PORTRAIT_BASE,
			"aspect": Window.CONTENT_SCALE_ASPECT_KEEP_WIDTH, "offset": Vector2.ZERO,
			"visible": Vector2(PORTRAIT_BASE.x, PORTRAIT_BASE.x * window_size.y / maxf(window_size.x, 1.0))}
	# Deitado: altura fixa (LANDSCAPE_HEIGHT) e a largura que a tela der; o quarto no meio.
	var visible := Vector2(LANDSCAPE_HEIGHT * window_size.x / window_size.y, LANDSCAPE_HEIGHT)
	return {"landscape": true, "base": Vector2i(int(ROOM_WIDTH), int(LANDSCAPE_HEIGHT)),
		"aspect": Window.CONTENT_SCALE_ASPECT_KEEP_HEIGHT,
		"offset": Vector2(roundf((visible.x - ROOM_WIDTH) / 2.0), -LANDSCAPE_TOP), "visible": visible}
