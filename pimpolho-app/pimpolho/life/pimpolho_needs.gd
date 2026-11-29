class_name PimpolhoNeeds
extends RefCounted
## Sistema de necessidades do Life System v0.4 — três barras 0–100 que dão um
## "motivo interno" pras decisões do cérebro (ver pimpolho_decision_system.gd),
## em vez dele só jogar dados.
##
## Deliberadamente burro igual o resto do Life System: só guarda os números e
## sabe como eles sobem/descem sozinhos com o tempo — não sabe nada de Godot
## além do estritamente necessário (nada de Node, Tween, sprite; só
## matemática). Quem decide QUANDO chamar `update`/`on_explore`/
## `on_user_interaction`, e o que fazer com o resultado de `mood()`, é o
## life_controller.gd (o executor).
##
## Humor NÃO é uma quarta barra guardada — é só a leitura das outras três num
## dado momento (`mood()` é uma função, não uma variável). Por isso ele nunca
## dessincroniza das necessidades que o originaram.

const MIN_VALUE := 0.0
const MAX_VALUE := 100.0

## Quais necessidades existem, como vocabulário compartilhado — objetos do
## ambiente (ver world/interactive_object.gd, Life System v0.5) se
## identificam por "qual necessidade eu satisfaço" através desse enum, em vez
## do cérebro/executor precisarem de um `if` por objeto (`if é cama...`).
## Social fica de fora de propósito: não tem objeto associado a ela (o
## dossiê do v0.5 deixou explícito — social é satisfeita pelo usuário, não
## por um móvel).
enum Kind { ENERGY, CURIOSITY, SOCIAL }

## Cada necessidade satura (0→100 ou 100→0) em aproximadamente esse tempo se
## nada mais mexer nela — dá pra sentir o efeito numa sessão de alguns
## minutos, sem precisar esperar "um dia inteiro" pra ver diferença.
const ENERGY_AWAKE_SECONDS_TO_EMPTY := 10.0 * 60.0
const ENERGY_ASLEEP_SECONDS_TO_FULL := 30.0
const CURIOSITY_SECONDS_TO_FULL := 4.0 * 60.0
const SOCIAL_SECONDS_TO_EMPTY := 6.0 * 60.0

## Quanto uma ação pontual mexe na necessidade na hora (fora da variação
## contínua de `update`).
const CURIOSITY_DROP_ON_EXPLORE := 18.0
const SOCIAL_BOOST_ON_INTERACTION := 30.0
const CURIOSITY_DROP_ON_INTERACTION := 10.0

## Brincar de propósito com um objeto (o brinquedo do v0.5 — ver
## world/interactive_object.gd) sacia bem mais que só passar andando perto
## (`on_explore`, usado pelo wander comum).
const CURIOSITY_DROP_ON_PLAY := 60.0

var energy := 80.0
var curiosity := 30.0
var social := 70.0

## Chamado a cada frame (ver life_controller.gd:_process). Dormindo, energia
## recupera e as outras duas ficam paradas (ele não fica mais curioso nem
## mais carente enquanto tá apagado). Acordado, energia cai, curiosidade sobe
## (ficou parado sem explorar) e social cai (ninguém interagiu ainda).
func update(delta: float, is_sleeping: bool) -> void:
	if is_sleeping:
		energy = clamp(energy + (MAX_VALUE / ENERGY_ASLEEP_SECONDS_TO_FULL) * delta, MIN_VALUE, MAX_VALUE)
		return
	energy = clamp(energy - (MAX_VALUE / ENERGY_AWAKE_SECONDS_TO_EMPTY) * delta, MIN_VALUE, MAX_VALUE)
	curiosity = clamp(curiosity + (MAX_VALUE / CURIOSITY_SECONDS_TO_FULL) * delta, MIN_VALUE, MAX_VALUE)
	social = clamp(social - (MAX_VALUE / SOCIAL_SECONDS_TO_EMPTY) * delta, MIN_VALUE, MAX_VALUE)

## Ações "exploratórias" (wander/look_around) saciam curiosidade na hora —
## sem isso ela só subiria, nunca desceria, e ia virar sempre 100.
func on_explore() -> void:
	curiosity = clamp(curiosity - CURIOSITY_DROP_ON_EXPLORE, MIN_VALUE, MAX_VALUE)

## Interagiu de propósito com um objeto de curiosidade (chegou lá e "brincou"
## por `interaction_duration` segundos — ver world/interactive_object.gd),
## não só passou perto. Sacia bem mais que `on_explore`.
func on_play() -> void:
	curiosity = clamp(curiosity - CURIOSITY_DROP_ON_PLAY, MIN_VALUE, MAX_VALUE)

## Usuário interagiu com ele (por hoje: o estado virou Listening) — recupera
## social, e a curiosidade cai um pouco (a "novidade" do momento foi a
## própria conversa). Isso é o que faz ele "não voltar igual" pro Idle depois
## de uma interação.
func on_user_interaction() -> void:
	social = clamp(social + SOCIAL_BOOST_ON_INTERACTION, MIN_VALUE, MAX_VALUE)
	curiosity = clamp(curiosity - CURIOSITY_DROP_ON_INTERACTION, MIN_VALUE, MAX_VALUE)

## 0.0 (cheio de energia) a 1.0 (crítico) — é o que faz "sleep"/"yawn"
## pesarem mais na roleta do cérebro (ver pimpolho_decision_system.gd) em vez
## de ser só um cronômetro de tempo ocioso como no v0.3.
func sleepiness() -> float:
	return 1.0 - (energy / MAX_VALUE)

## 0.0 (nem um pouco curioso) a 1.0 (no teto) — usado pra pesar wander/
## look_around a favor.
func curiosity_factor() -> float:
	return curiosity / MAX_VALUE

## Prioridade deliberada: energia crítica fala mais alto que o resto (fica
## sonolento antes de qualquer outra coisa), depois carência social (fica
## triste), depois curiosidade alta (fica focado), senão feliz se as duas
## primeiras estiverem bem, senão normal. Não é uma média ponderada de
## propósito — humor "misturado" (tipo 0.3 triste + 0.7 feliz) não tem uma
## expressão própria pra mostrar, então cada regra abaixo já resolve pro caso
## mais gritante primeiro.
func mood() -> PimpolhoEmotion.Emotion:
	if energy < 25.0:
		return PimpolhoEmotion.Emotion.SLEEPY
	if social < 25.0:
		return PimpolhoEmotion.Emotion.SAD
	if curiosity > 75.0:
		return PimpolhoEmotion.Emotion.FOCUSED
	if energy > 60.0 and social > 60.0:
		return PimpolhoEmotion.Emotion.HAPPY
	return PimpolhoEmotion.Emotion.NORMAL

## Pra persistência simples (ver life_controller.gd:_save_needs/_load_needs) —
## um Dictionary serializável direto em JSON.
func to_dict() -> Dictionary:
	return {"energy": energy, "curiosity": curiosity, "social": social}

func from_dict(data: Dictionary) -> void:
	energy = clamp(float(data.get("energy", energy)), MIN_VALUE, MAX_VALUE)
	curiosity = clamp(float(data.get("curiosity", curiosity)), MIN_VALUE, MAX_VALUE)
	social = clamp(float(data.get("social", social)), MIN_VALUE, MAX_VALUE)
