class_name PimpolhoBehavior
extends RefCounted
## Um gesto que o LifeController pode escolher executar num dado momento.
##
## Deliberadamente burro: só guarda "quando pode rodar" (em quais estados
## operacionais é permitido + cooldown mínimo entre usos) e "o que fazer"
## (uma Callable pra uma função de gesto em pimpolho.gd). Não sabe nada sobre
## os outros gestos, nem sobre o quão sonolento o Pimpolho está — isso é
## responsabilidade exclusiva do LifeController (life_controller.gd).

var id: String
var weight: float
var cooldown: float
var states: Array
var action: Callable

func _init(p_id: String, p_weight: float, p_cooldown: float, p_states: Array, p_action: Callable) -> void:
	id = p_id
	weight = p_weight
	cooldown = p_cooldown
	states = p_states
	action = p_action
