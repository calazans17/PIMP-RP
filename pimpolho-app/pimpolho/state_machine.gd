extends Node
## Máquina de estados do Pimpolho.
##
## Por enquanto é só um "quadro-negro" com o estado atual + um sinal de troca.
## No dossiê (seção 3), isso é o que separa "o Godot mostra e reage" de
## "o Core pensa e decide" — mesmo sem Core ainda, já deixamos esse ponto
## de costura pronto: no futuro é o Core quem vai chamar change_state(),
## por enquanto é o HUD de debug (botões manuais).
class_name PimpolhoStateMachine

signal state_changed(new_state: PimpolhoState.State)

var current_state: PimpolhoState.State = PimpolhoState.State.IDLE

func change_state(new_state: PimpolhoState.State) -> void:
	if new_state == current_state:
		return
	current_state = new_state
	state_changed.emit(new_state)
