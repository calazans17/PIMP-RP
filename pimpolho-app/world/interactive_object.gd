class_name InteractiveObject
extends Node2D
## Um objeto do ambiente que o Pimpolho pode usar pra satisfazer uma
## necessidade (Life System v0.5) — a cama, o brinquedo, e qualquer outro que
## vier depois, todos com a MESMA arquitetura. Do jeito que o Pedro pediu:
## "não quero um código tipo `if cama`" — então em vez do cérebro/executor
## conhecerem posições fixas ("a cama está em X=300"), eles PERGUNTAM ao
## ambiente quais objetos existem (ver `find_for`, que varre o grupo
## `GROUP` da árvore) e cada objeto se descreve através dos campos abaixo.
## Adicionar um objeto novo no futuro (outro brinquedo, uma tigela de comida
## quando isso existir) não deveria pedir NENHUMA mudança em
## life_controller.gd nem em pimpolho_decision_system.gd — só instanciar
## mais um InteractiveObject na cena.
##
## Fase 2 (infra de quarto, 30/09/2026): o visual de hoje (Bed/Toy em
## world/room.tscn) é só Polygon2D de placeholder — de propósito nenhum
## campo ou função aqui depende de COMO o objeto é desenhado. Trocar por
## sprites de verdade depois é só substituir os nós-filho visuais dentro de
## cada InteractiveObject na cena (ex: um Sprite2D no lugar dos Polygon2D);
## `interaction_position()`, `find_for`, `occupy`/`release` e os campos
## exportados continuam exatamente iguais, e nada em life_controller.gd
## precisa mudar.

## Nome do grupo Godot usado como "diretório" do ambiente — todo
## InteractiveObject entra nele sozinho em `_ready()` (ver abaixo).
const GROUP := "interactive_object"

## Qual necessidade esse objeto satisfaz (ver pimpolho_needs.gd:Kind).
## Social fica de fora de propósito (satisfeita pelo usuário, não por móvel).
@export var need: PimpolhoNeeds.Kind = PimpolhoNeeds.Kind.ENERGY

## Nome legível, só pra log/debug ("Cama", "Brinquedo").
@export var display_name := "Objeto"

## Quanto tempo (segundos) uma interação "de propósito" com este objeto dura
## antes de acabar sozinha (a cama não usa isso — o sono já tem sua própria
## duração via sleep_min/max_duration do LifeController; é pro brinquedo).
@export var interaction_duration := 4.0

## Verdadeiro enquanto o Pimpolho está usando (ou a caminho de usar) este
## objeto — impede dois "planos" disputarem o mesmo objeto ao mesmo tempo.
var is_occupied := false

## Onde o Pimpolho deve se posicionar pra interagir — um Marker2D filho
## chamado "InteractionPoint", opcional (sem ele, usa a própria posição do
## objeto).
@onready var _interaction_point: Marker2D = get_node_or_null("InteractionPoint")

func _ready() -> void:
	add_to_group(GROUP)

func interaction_position() -> Vector2:
	if _interaction_point != null:
		return _interaction_point.global_position
	return global_position

func occupy() -> void:
	is_occupied = true

func release() -> void:
	is_occupied = false

## Feedback visual GENÉRICO de "sendo usado agora" (Fase 3, 21/10/2026) —
## qualquer InteractiveObject pode receber isso enquanto o Pimpolho interage
## de propósito com ele. Hoje só o brinquedo chama isso (ver
## life_controller.gd:_go_play_with) — a cama não usa, o sono já é
## representado no próprio Pimpolho (pimpolho.gd:_enter_sleep_pose). Fica
## deliberadamente genérico (só escala, sem saber se é bola, osso ou
## qualquer outra coisa) pra não reintroduzir um `if cama`/`if brinquedo`
## em lugar nenhum: um objeto novo no futuro já nasce sabendo "vibrar"
## assim, sem precisar de nenhuma mudança de código aqui ou no executor.
var _feedback_tween: Tween

func play_interaction_feedback() -> void:
	if _feedback_tween != null and _feedback_tween.is_valid():
		_feedback_tween.kill()
	_feedback_tween = create_tween().set_loops()
	_feedback_tween.tween_property(self, "scale", Vector2(1.12, 0.9), 0.18)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)
	_feedback_tween.tween_property(self, "scale", Vector2(0.92, 1.1), 0.18)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_feedback_tween.tween_property(self, "scale", Vector2.ONE, 0.18)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	_feedback_tween.tween_interval(0.3)

## Chamado por quem iniciou `play_interaction_feedback()` (o executor já sabe
## a duração — `interaction_duration` — então é ele quem decide quando
## parar, em vez deste objeto guardar seu próprio cronômetro duplicado).
func stop_interaction_feedback() -> void:
	if _feedback_tween != null and _feedback_tween.is_valid():
		_feedback_tween.kill()
	var settle := create_tween()
	settle.tween_property(self, "scale", Vector2.ONE, 0.2)\
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT)

## "Pergunta ao ambiente": qual objeto livre satisfaz essa necessidade agora?
## Devolve null se não existir nenhum (ou todos estiverem ocupados) — quem
## chama trata isso como "sem objeto pra essa necessidade ainda" e cai pro
## comportamento antigo (ver life_controller.gd:_go_to_sleep).
static func find_for(tree: SceneTree, kind: PimpolhoNeeds.Kind) -> InteractiveObject:
	for node in tree.get_nodes_in_group(GROUP):
		var obj := node as InteractiveObject
		if obj != null and obj.need == kind and not obj.is_occupied:
			return obj
	return null
