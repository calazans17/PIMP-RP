extends Node
## Primeira cena: aplica a atualização baixada (se tiver) e abre o quarto.
## Ela e o Atualizador NÃO mudam por atualização (já estão carregados quando o
## pacote entra); mudança neles precisa de APK novo.

const ROOM := "res://world/room.tscn"

func _ready() -> void:
	var updater := get_node_or_null("/root/Atualizador")
	if updater != null:
		updater.apply_pack()
	get_tree().change_scene_to_file.call_deferred(ROOM)
