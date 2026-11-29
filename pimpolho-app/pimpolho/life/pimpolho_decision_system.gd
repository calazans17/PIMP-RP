class_name PimpolhoDecisionSystem
extends RefCounted
## O "cérebro" do Life System — só decide, nunca executa nada.
##
## Papel dentro da separação que o projeto usa (ver pimpolho.gd):
##   - pimpolho.gd = VISUAL ("como fazer" cada gesto).
##   - life_controller.gd = EXECUTOR ("quando perguntar" pro cérebro, e como
##     aplicar a resposta dele em cima do Pimpolho/StateMachine).
##   - pimpolho_needs.gd = NECESSIDADES ("como ele está se sentindo" —
##     energia, curiosidade, social — três números que sobem/descem sozinhos).
##   - ESTE arquivo = CÉREBRO ("o que fazer agora", dado o relógio, o tempo
##     ocioso e as necessidades atuais — sem saber NADA de Godot, Tween,
##     sprite, StateMachine, etc.; só números entram, uma decisão sai).
##
## Vocabulário de ações (Life System v0.3): idle, wander, look_around,
## gesture, yawn, sleep. Cada uma tem um peso base (quanto ela compete na
## roleta) e um cooldown (segundos mínimos entre dois usos seguidos).
##
## Life System v0.4: os pesos deixam de ser quase fixos. Em vez de uma única
## "sonolência por tempo ocioso" (v0.3), agora várias necessidades competem
## de verdade — energia baixa pesa "yawn"/"sleep" pra cima E "wander"/
## "look_around" pra baixo (cansado não tem ânimo de explorar); curiosidade
## alta pesa "wander"/"look_around" pra cima (tem vontade de sair olhando).
## Isso começa a criar comportamento emergente sem escrever "se A, faça B".

## Uma ação que o cérebro pode escolher. Deliberadamente burra: só guarda
## "quanto compete" (peso), "de quanto em quanto tempo pode repetir"
## (cooldown) e "o que fazer se for escolhida" (uma Callable pro executor —
## normalmente vazia pra "idle", que não precisa disparar nada).
class Decision:
	var id: String
	var weight: float
	var cooldown: float
	var action: Callable

	func _init(p_id: String, p_weight: float, p_cooldown: float, p_action: Callable) -> void:
		id = p_id
		weight = p_weight
		cooldown = p_cooldown
		action = p_action

## Quantas escolhas recentes entram no filtro anti-repetição (ver `_available`).
const HISTORY_SIZE := 2

## "sleep" só entra na roleta depois de pelo menos esse tanto de tempo ocioso
## contínuo — mantido como proteção mesmo com energia entrando no jogo (v0.4):
## garante uma folga mínima acordado antes dele poder cogitar dormir de novo,
## mesmo se a energia já estiver bem baixa.
const SLEEP_MIN_IDLE_TIME := 25.0

## Quanto cada ação ganha de peso (multiplicador) conforme a SONOLÊNCIA
## (`needs.sleepiness()`, 0.0 = cheio de energia, 1.0 = crítico) sobe.
const SLEEPINESS_BOOST := {
	"yawn": 2.5,
	"sleep": 8.0,
}

## Quanto "wander"/"look_around" ganham de peso conforme a CURIOSIDADE
## (`needs.curiosity_factor()`, 0.0 a 1.0) sobe — ele quer sair explorando.
const CURIOSITY_BOOST := {
	"wander": 2.0,
	"look_around": 1.2,
}

## As mesmas duas ações de exploração perdem peso conforme a sonolência sobe
## — cansado demais não dá vontade de sair andando, mesmo curioso.
const EXPLORE_SLEEPINESS_PENALTY := ["wander", "look_around"]

## "gesture" (reação avulsa) também fica um pouco menos provável com sono —
## não é o par exploração/energia de cima, só um leve amortecedor geral.
const GESTURE_SLEEPINESS_PENALTY := 0.5

var _decisions: Array[Decision] = []
var _last_used: Dictionary = {}
var _recent_history: Array = []

## Registra uma ação na roleta. Chamado uma vez por ação, na montagem do
## cérebro (ver `life_controller.gd:_build_brain`).
func add(id: String, weight: float, cooldown: float, action: Callable) -> void:
	_decisions.append(Decision.new(id, weight, cooldown, action))

## Escolhe a próxima ação. `clock` é o relógio interno do LifeController (só
## cresce, nunca reseta — usado pra cooldown); `idle_time` é há quanto tempo
## contínuo ele está ocioso (reseta a cada troca de estado; só usado pra
## folga mínima do "sleep"); `needs` são as necessidades atuais (ver
## pimpolho_needs.gd) — é o que de fato pesa a roleta agora. Devolve null só
## se por algum motivo NADA está disponível (não devia acontecer, já que
## "idle" quase nunca sai da roleta — é só uma rede de segurança).
func decide(clock: float, idle_time: float, needs: PimpolhoNeeds) -> Decision:
	var candidates := _available(clock, idle_time)
	if candidates.is_empty():
		return null
	var chosen := _weighted_pick(candidates, needs)
	_last_used[chosen.id] = clock
	_push_history(chosen.id)
	return chosen

## Ações permitidas agora: fora de cooldown, e (só pra "sleep") com folga
## mínima de tempo ocioso já cumprida. Filtra também as usadas muito
## recentemente (anti-repetição), mas sem travar a roleta: se a lista some
## inteira nesse filtro, volta pra lista sem o filtro de histórico em vez de
## não fazer nada.
func _available(clock: float, idle_time: float) -> Array:
	var candidates: Array = []
	for decision in _decisions:
		if decision.id == "sleep" and idle_time < SLEEP_MIN_IDLE_TIME:
			continue
		var last: float = _last_used.get(decision.id, -INF)
		if clock - last < decision.cooldown:
			continue
		candidates.append(decision)

	var without_recent: Array = candidates.filter(
		func(d: Decision) -> bool: return not _recent_history.has(d.id)
	)
	return without_recent if not without_recent.is_empty() else candidates

func _weighted_pick(candidates: Array, needs: PimpolhoNeeds) -> Decision:
	var sleepiness := needs.sleepiness()
	var curiosity_factor := needs.curiosity_factor()

	var weights: Array = []
	var total := 0.0
	for decision in candidates:
		var w: float = decision.weight
		if SLEEPINESS_BOOST.has(decision.id):
			w *= 1.0 + sleepiness * SLEEPINESS_BOOST[decision.id]
		if CURIOSITY_BOOST.has(decision.id):
			w *= 1.0 + curiosity_factor * CURIOSITY_BOOST[decision.id]
		if decision.id in EXPLORE_SLEEPINESS_PENALTY:
			w *= 1.0 - sleepiness * 0.7
		elif decision.id == "gesture":
			w *= 1.0 - sleepiness * GESTURE_SLEEPINESS_PENALTY
		w = max(w, 0.01)
		weights.append(w)
		total += w

	var roll := randf() * total
	var acc := 0.0
	for i in weights.size():
		acc += weights[i]
		if roll <= acc:
			return candidates[i]
	return candidates[candidates.size() - 1]

func _push_history(id: String) -> void:
	_recent_history.push_back(id)
	if _recent_history.size() > HISTORY_SIZE:
		_recent_history.pop_front()
