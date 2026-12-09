extends Node
class_name PimpolhoAlarmClock
## Timers, alarmes e lembretes do dono, guardados e tocados NO CELULAR: tocam na
## hora mesmo com o servidor dormindo ou sem internet (só precisa do app aberto).
## O cérebro marca pela ação "alarme"; o app manda a lista no status pra ele saber.

signal rang(alarm: Dictionary)
signal changed

const SAVE_PATH := "user://alarmes.json"
## Alarme que passou da hora com o app fechado: toca ao abrir se for recente; senão some.
const LATE_LIMIT := 6 * 3600
const MAX_ALARMS := 30

## Cada um: {id, tipo, quando (unix, UTC), texto}
var alarms: Array[Dictionary] = []
var save_path := SAVE_PATH
var _next_id := 1

func _ready() -> void:
	load_alarms()
	var timer := Timer.new()
	timer.wait_time = 1.0
	timer.timeout.connect(func(): check(Time.get_unix_time_from_system()))
	add_child(timer)
	timer.start()

## Aplica a ação "alarme" do Core. Devolve o alarme criado, {} se cancelou, ou null se não deu.
func handle(args: Dictionary, now_utc: float = -1.0, now_local: Dictionary = {}) -> Variant:
	if now_utc < 0.0:
		now_utc = Time.get_unix_time_from_system()
	if now_local.is_empty():
		now_local = Time.get_datetime_dict_from_system()
	var kind := str(args.get("tipo", ""))
	var text := str(args.get("texto", "")).strip_edges()
	if kind == "cancelar":
		cancel(text)
		return {}
	if kind not in ["timer", "alarme", "lembrete"]:
		return null
	var when := due_time(kind, float(args.get("segundos", 0)), str(args.get("horario", "")),
		str(args.get("data", "")), now_utc, now_local)
	if when <= now_utc:
		return null
	return add(kind, when, text if text != "" else _default_text(kind))

## Quando tocar (unix UTC). Timer: agora + segundos. Alarme/lembrete: o horário (hora local
## do celular) na data dada, ou na próxima vez que ele chegar. -1 se não entendeu.
static func due_time(kind: String, seconds: float, hour_text: String, date_text: String,
		now_utc: float, now_local: Dictionary) -> float:
	if kind == "timer" or (seconds > 0 and hour_text == ""):
		return now_utc + seconds if seconds > 0 else -1.0
	var hm := hour_text.strip_edges().split(":")
	if hm.size() != 2 or not hm[0].is_valid_int() or not hm[1].is_valid_int():
		return -1.0
	var target := {
		"year": int(now_local["year"]), "month": int(now_local["month"]), "day": int(now_local["day"]),
		"hour": clampi(int(hm[0]), 0, 23), "minute": clampi(int(hm[1]), 0, 59), "second": 0,
	}
	var dmy := date_text.strip_edges().split("/")
	var dated := dmy.size() == 3 and dmy[0].is_valid_int() and dmy[1].is_valid_int() and dmy[2].is_valid_int()
	if dated:
		target["day"] = int(dmy[0])
		target["month"] = int(dmy[1])
		target["year"] = int(dmy[2])
	# Diferença entre "relógios locais" somada ao agora em UTC: dá certo em qualquer fuso.
	var local_now := Time.get_unix_time_from_datetime_dict(now_local)
	var delta := Time.get_unix_time_from_datetime_dict(target) - local_now
	if not dated and delta <= 0:
		delta += 86400  # já passou hoje: amanhã
	return now_utc + delta

func add(kind: String, when: float, text: String) -> Dictionary:
	var alarm := {"id": _next_id, "tipo": kind, "quando": when, "texto": text.left(120)}
	_next_id += 1
	alarms.append(alarm)
	alarms.sort_custom(func(a, b): return a["quando"] < b["quando"])
	while alarms.size() > MAX_ALARMS:
		alarms.pop_back()
	_save()
	changed.emit()
	return alarm

## "todos" (ou vazio) apaga tudo; senão os que têm esse texto. Só se nenhum texto bater
## é que vale o tipo ("cancela o timer"): antes, "lembrete do boleto" apagava TODOS os
## lembretes só por começar com "lembrete". Devolve quantos.
func cancel(what: String) -> int:
	var key := what.strip_edges().to_lower()
	var before := alarms.size()
	if key == "" or key == "todos" or key == "tudo":
		alarms.clear()
	else:
		# Palavras que dizem QUAL (boleto, miojo); o nome do tipo não conta.
		var words: Array[String] = []
		for w in key.split(" ", false):
			if w.length() >= 4 and w.trim_suffix("s") not in ["timer", "alarme", "lembrete"]:
				words.append(w)
		var by_text := func(a) -> bool:
			var t := str(a["texto"]).to_lower()
			return key in t or t in key or words.any(func(w): return w in t)
		var kept := alarms.filter(func(a): return not by_text.call(a))
		if kept.size() == alarms.size():
			kept = alarms.filter(func(a): return str(a["tipo"]) not in key)
		alarms = kept
	if alarms.size() != before:
		_save()
		changed.emit()
	return before - alarms.size()

## Toca os que chegaram na hora (e solta os velhos demais, de quando o app estava fechado).
func check(now_utc: float) -> void:
	var due: Array[Dictionary] = []
	for a in alarms:
		if float(a["quando"]) <= now_utc:
			due.append(a)
	if due.is_empty():
		return
	alarms = alarms.filter(func(a): return float(a["quando"]) > now_utc)
	_save()
	changed.emit()
	for a in due:
		var late := now_utc - float(a["quando"])
		if late <= LATE_LIMIT:
			var copy := a.duplicate()
			copy["atrasado"] = late > 120
			rang.emit(copy)

## Resumo curto pro cérebro: "timer: miojo às 14:32; alarme: acordar às 07:00 (08/12)".
func describe(now_utc: float = -1.0) -> String:
	if now_utc < 0.0:
		now_utc = Time.get_unix_time_from_system()
	var parts: Array[String] = []
	for a in alarms:
		parts.append("%s: %s às %s" % [a["tipo"], a["texto"], _local_label(float(a["quando"]), now_utc)])
	return "; ".join(parts)

func _local_label(when_utc: float, now_utc: float) -> String:
	var offset := Time.get_unix_time_from_datetime_dict(Time.get_datetime_dict_from_system()) - now_utc
	var d := Time.get_datetime_dict_from_unix_time(int(when_utc + offset))
	var today := Time.get_datetime_dict_from_unix_time(int(now_utc + offset))
	var label := "%02d:%02d" % [d["hour"], d["minute"]]
	if d["day"] != today["day"] or d["month"] != today["month"]:
		label += " (%02d/%02d)" % [d["day"], d["month"]]
	return label

static func _default_text(kind: String) -> String:
	return {"timer": "O tempo acabou!", "alarme": "Hora de acordar!"}.get(kind, "Lembrete!")

func load_alarms() -> void:
	alarms.clear()
	if not FileAccess.file_exists(save_path):
		return
	var data = JSON.parse_string(FileAccess.get_file_as_string(save_path))
	if data is Array:
		for a in data:
			if a is Dictionary and a.has("quando") and a.has("texto"):
				var alarm := {"id": int(a.get("id", 0)), "tipo": str(a.get("tipo", "lembrete")),
					"quando": float(a["quando"]), "texto": str(a["texto"])}
				alarms.append(alarm)
				_next_id = maxi(_next_id, alarm["id"] + 1)

func _save() -> void:
	var file := FileAccess.open(save_path, FileAccess.WRITE)
	if file != null:
		file.store_string(JSON.stringify(alarms))
