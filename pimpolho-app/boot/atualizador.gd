extends Node
## Atualização sem reinstalar o APK (autoload "Atualizador").
##
## A cada mudança no app, o CI (.github/workflows/android.yml) exporta um pacote
## (.pck, com scripts, cenas e imagens) e publica no branch "atualizacoes" do
## repositório, junto de um versao.json {versao, nativo, sha256}. O app confere
## de tempos em tempos, baixa, confere o sha256 e guarda em user://. Na próxima
## vez que abrir, a boot.tscn carrega o pacote por cima do que veio no APK.
##
## "nativo" muda quando a mudança não cabe num pacote (versão do Godot,
## permissões do Android, plugins): aí o app avisa que precisa de APK novo.
## APK instalado mais novo que o pacote: o pacote é ignorado e apagado.

signal update_ready(version: int)
signal apk_needed(version: int)

const BASE_URL := "https://raw.githubusercontent.com/calazans17/PIMP-RP/atualizacoes/"
const INFO_PATH := "user://atualizacao.json"
const CHECK_EVERY := 30 * 60.0

## Versão que veio no APK (o CI grava o número do build em res://versao.txt).
var builtin_version := 0
var builtin_native := 1
## Versão rodando agora (do pacote, se ele foi carregado).
var running_version := 0
## Baixada e esperando o app reabrir.
var pending_version := 0

var _busy := false
var _info := {}

func _ready() -> void:
	# Lidos ANTES do pacote entrar (depois, res:// já mostra os arquivos dele).
	builtin_version = read_int("res://versao.txt", 0)
	builtin_native = read_int("res://nativo.txt", 1)
	running_version = builtin_version
	if not enabled():
		return
	get_tree().create_timer(8.0).timeout.connect(check_now)
	var timer := Timer.new()
	timer.wait_time = CHECK_EVERY
	timer.autostart = true
	timer.timeout.connect(check_now)
	add_child(timer)

## Só no celular: no editor/PC e nos testes, nada de baixar pacote.
func enabled() -> bool:
	return OS.has_feature("android") and builtin_version > 0

static func read_int(path: String, fallback: int) -> int:
	if not FileAccess.file_exists(path):
		return fallback
	var text := FileAccess.get_file_as_string(path).strip_edges()
	return text.to_int() if text.is_valid_int() else fallback

## O pacote serve pra este APK? Mais novo que ele e do mesmo "nativo".
static func pack_fits(info: Dictionary, builtin: int, native: int) -> bool:
	return int(info.get("versao", 0)) > builtin and int(info.get("nativo", -1)) == native

static func pack_path(version: int) -> String:
	return "user://atualizacao-%d.pck" % version

## Chamado pela boot.tscn antes de abrir o quarto.
func apply_pack() -> void:
	var info := _load_info()
	var version := int(info.get("versao", 0))
	var path := pack_path(version)
	if version > 0 and pack_fits(info, builtin_version, builtin_native) and FileAccess.file_exists(path):
		if ProjectSettings.load_resource_pack(ProjectSettings.globalize_path(path), true):
			running_version = version
			print("⬆️ Rodando a atualização %d (APK %d)." % [version, builtin_version])
		else:
			push_warning("Não consegui carregar a atualização %d." % version)
	_cleanup(running_version if running_version != builtin_version else 0)

## Confere se tem versão nova e baixa em segundo plano.
func check_now() -> void:
	if _busy or not enabled():
		return
	_busy = true
	var http := HTTPRequest.new()
	add_child(http)
	http.request_completed.connect(func(result, code, _headers, body):
		http.queue_free()
		if result != HTTPRequest.RESULT_SUCCESS or code != 200:
			_busy = false
			return
		var info = JSON.parse_string(body.get_string_from_utf8())
		if not info is Dictionary:
			_busy = false
			return
		_on_info(info)
	)
	if http.request(BASE_URL + "versao.json?t=%d" % Time.get_unix_time_from_system()) != OK:
		http.queue_free()
		_busy = false

func _on_info(info: Dictionary) -> void:
	var version := int(info.get("versao", 0))
	if version <= maxi(running_version, pending_version):
		_busy = false
		return
	if int(info.get("nativo", -1)) != builtin_native:
		_busy = false
		apk_needed.emit(version)
		return
	var tmp := "user://atualizacao.tmp"
	var http := HTTPRequest.new()
	http.download_file = tmp
	add_child(http)
	http.request_completed.connect(func(result, code, _headers, _body):
		http.queue_free()
		_busy = false
		if result != HTTPRequest.RESULT_SUCCESS or code != 200:
			DirAccess.remove_absolute(tmp)
			return
		if FileAccess.get_sha256(tmp) != str(info.get("sha256", "")):
			push_warning("Atualização %d chegou corrompida; tento de novo depois." % version)
			DirAccess.remove_absolute(tmp)
			return
		var path := pack_path(version)
		DirAccess.remove_absolute(path)
		DirAccess.rename_absolute(tmp, path)
		_save_info(info)
		pending_version = version
		print("⬆️ Atualização %d baixada; entra quando o app reabrir." % version)
		update_ready.emit(version)
	)
	if http.request(BASE_URL + "pimpolho.pck?v=%d" % version) != OK:
		http.queue_free()
		_busy = false

func describe() -> String:
	var text := "Versão rodando: %d\nVeio no APK: %d (nativo %d)" % [running_version, builtin_version, builtin_native]
	if pending_version > 0:
		text += "\nBaixada, entra ao reabrir: %d" % pending_version
	return text

func _load_info() -> Dictionary:
	if not FileAccess.file_exists(INFO_PATH):
		return {}
	var info = JSON.parse_string(FileAccess.get_file_as_string(INFO_PATH))
	return info if info is Dictionary else {}

func _save_info(info: Dictionary) -> void:
	var file := FileAccess.open(INFO_PATH, FileAccess.WRITE)
	if file != null:
		file.store_string(JSON.stringify(info))

## Apaga pacotes velhos (nunca o que está em uso, que o Godot mantém aberto).
func _cleanup(keep: int) -> void:
	var dir := DirAccess.open("user://")
	if dir == null:
		return
	for file in dir.get_files():
		if file.begins_with("atualizacao-") and file.ends_with(".pck") and file != pack_path(keep).get_file():
			dir.remove(file)
	if keep == 0 and int(_load_info().get("versao", 0)) <= builtin_version:
		dir.remove(INFO_PATH.get_file())
