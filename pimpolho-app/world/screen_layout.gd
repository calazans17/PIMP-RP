extends Node
class_name PimpolhoScreenLayout
## Tela em pé (celular) ou deitada (tablet na estante). O quarto foi desenhado em pé
## (720x1280). Deitado, mostra o quarto INTEIRO no meio (antes cortava no meio da janela
## e do pôster, parecia bug) e as laterais ganham mais parede, piso e móveis (world/room_sides.gd).
##
## Gira sozinho pelo sensor ("auto", padrão no tablet) ou fica travado com /tela.
## Tudo em código, por isso chega pelo pacote de atualização sem APK novo.

signal layout_changed(landscape: bool)

const CONFIG_PATH := "user://tela.cfg"
const PORTRAIT_BASE := Vector2i(720, 1280)
## Deitado: a tela (e os botões) tem LANDSCAPE_HEIGHT de altura, e o quarto inteiro
## (1280) cabe nela encolhido por ROOM_SCALE: botões do mesmo tamanho, quarto completo.
const LANDSCAPE_HEIGHT := 900.0
const ROOM_HEIGHT := 1280.0
const ROOM_SCALE := LANDSCAPE_HEIGHT / ROOM_HEIGHT
const ROOM_WIDTH := 720.0
const MODES := ["auto", "vertical", "horizontal"]

var mode := ""
var landscape := false
## Quanto o mundo anda na tela (o chat soma isso ao subir o quarto com o teclado).
var view_offset := Vector2.ZERO
## Tamanho do mundo na tela (1 em pé; menor deitado, pra caber o quarto inteiro).
var view_scale := 1.0
var _window: Window

func _ready() -> void:
	_window = get_tree().root
	var cfg := ConfigFile.new()
	var saved := ""
	if cfg.load(CONFIG_PATH) == OK:
		saved = str(cfg.get_value("tela", "modo", ""))
	set_mode(saved if saved in MODES else default_mode(), false)
	_window.size_changed.connect(_on_size_changed)
	relayout()

## No Android, ao girar, o tamanho às vezes chega em etapas (o do meio da animação):
## refaz a conta agora e de novo logo depois, com o tamanho final.
func _on_size_changed() -> void:
	relayout()
	get_tree().create_timer(0.35).timeout.connect(relayout)

## Tablet gira sozinho; celular fica em pé. Decide pelo FORMATO da tela, não pelas
## polegadas (o dpi vem errado em alguns aparelhos): celular é comprido (20:9 = 2,2;
## 16:9 = 1,78) e tablet é mais quadrado (16:10 = 1,6; 4:3 = 1,33).
static func default_mode() -> String:
	return mode_for_screen(Vector2(DisplayServer.screen_get_size()))

static func mode_for_screen(screen: Vector2) -> String:
	if screen.x <= 0.0 or screen.y <= 0.0:
		return "vertical"
	var ratio := maxf(screen.x, screen.y) / minf(screen.x, screen.y)
	return "auto" if ratio < 1.7 else "vertical"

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
	view_scale = plan["scale"]
	var was := landscape
	landscape = plan["landscape"]
	var viewport := get_viewport()
	viewport.canvas_transform = view_transform()
	if was != landscape:
		layout_changed.emit(landscape)

## Posição e tamanho do mundo na tela (o chat soma a subida do teclado em `lift`).
func view_transform(lift := 0.0) -> Transform2D:
	return Transform2D(0.0, Vector2(view_scale, view_scale), 0.0, view_offset + Vector2(0.0, -lift))

## Conta pura (testável): escala base, tipo de ajuste e deslocamento do mundo.
static func compute(window_size: Vector2) -> Dictionary:
	if window_size.y <= 0.0 or window_size.x <= window_size.y:
		return {"landscape": false, "base": PORTRAIT_BASE,
			"aspect": Window.CONTENT_SCALE_ASPECT_KEEP_WIDTH, "offset": Vector2.ZERO, "scale": 1.0,
			"visible": Vector2(PORTRAIT_BASE.x, PORTRAIT_BASE.x * window_size.y / maxf(window_size.x, 1.0))}
	# Deitado: altura fixa (LANDSCAPE_HEIGHT) e a largura que a tela der; o quarto no meio.
	var visible := Vector2(LANDSCAPE_HEIGHT * window_size.x / window_size.y, LANDSCAPE_HEIGHT)
	return {"landscape": true, "base": Vector2i(int(ROOM_WIDTH), int(LANDSCAPE_HEIGHT)),
		"aspect": Window.CONTENT_SCALE_ASPECT_KEEP_HEIGHT, "scale": ROOM_SCALE,
		"offset": Vector2(roundf((visible.x - ROOM_WIDTH * ROOM_SCALE) / 2.0), 0.0), "visible": visible}
