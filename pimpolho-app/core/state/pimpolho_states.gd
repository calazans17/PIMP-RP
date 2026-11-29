## Estados possíveis do Pimpolho.
##
## Fica em core/state/ porque, segundo o dossiê (seção 3), "estado" é um domínio
## compartilhado — outros scripts (HUD, futura IA) vão ler/escrever esse enum
## sem precisar depender do script do personagem em si.
class_name PimpolhoState

enum State {
	IDLE,
	LISTENING,
	THINKING,
	SPEAKING,
	SLEEPING,
}
