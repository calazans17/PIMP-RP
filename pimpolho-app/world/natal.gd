extends Node2D
class_name PimpolhoNatal
## Tema de Natal: pinheirinho com luzes e bolas no canto entre a janela e a
## escrivaninha, festão de luzinhas no varão da cortina e neve caindo lá fora
## (só no vidro da janela). Tudo desenhado em código, como as luzinhas nerd
## (world/nerd_lights.gd), pra chegar pelo pacote de atualização sem APK novo.
## Só aparece na época (1º/dez a 6/jan, Dia de Reis): depois some sozinho, sem
## precisar de outro pedido pra tirar. O gorro do Pimpolho vem de vestir_gorro().

## Pinheirinho: base no rodapé, no vão entre a cortina (x 396) e a mesa (x 472).
const ARVORE_X := 434.0
const ARVORE_BASE := 792.0
## Vidro da janela (onde a neve cai) e a cruz da moldura, que a neve não cobre.
const VIDRO := Rect2(100, 136, 244, 308)
const CRUZ_X := Vector2(218, 232)
const CRUZ_Y := Vector2(288, 302)
## Varão da cortina, onde pendura o festão de luzinhas.
const VARAO := Vector2(36, 112)
const VARAO_FIM := 408.0
## Enfeites da parede, nos vãos que a arte deixa livres (nada em cima de móvel):
## guirlanda acima das prateleiras, bolinhas penduradas na prateleira de cima, meias
## na de baixo (à esquerda do quadro), presentes ao pé da árvore e flocos de papel
## colados na parede, debaixo da janela.
const GUIRLANDA := Vector2(560, 104)
const BOLAS_Y := 248.0
const BOLAS_X := [468.0, 548.0, 648.0]
const MEIAS_Y := 388.0
const MEIAS_X := [448.0, 480.0]
const FLOCOS_PAREDE := [Vector2(132, 556), Vector2(236, 604), Vector2(332, 548), Vector2(84, 652)]
const FLOCOS := 26
const CORES_LUZ := [Color8(236, 84, 84), Color8(244, 214, 96), Color8(96, 224, 140), Color8(96, 204, 236)]

var _t := 0.0
## Cada floco: x, fase (onde começa na queda), velocidade e balanço.
var _flocos: Array[Vector4] = []

## Época de Natal: dezembro inteiro até o Dia de Reis (6 de janeiro).
static func epoca(data: Dictionary) -> bool:
	var mes := int(data.get("month", 0))
	var dia := int(data.get("day", 0))
	return mes == 12 or (mes == 1 and dia <= 6)

const GORRO_VERMELHO := Color(0.82, 0.13, 0.16)
const GORRO_BRANCO := Color(0.97, 0.96, 0.94)
const GORRO_PONTA := Vector2(24, -21)

## Contorno do gorro: cone que tomba pro lado, com a ponta caída. Tem que ser um
## polígono SIMPLES (sem lados se cruzando): o de antes se cruzava, o Godot não
## conseguia triangular e simplesmente não desenhava o vermelho (só a barra e o pompom).
static func gorro_cone() -> PackedVector2Array:
	return PackedVector2Array([Vector2(-16, 0), Vector2(16, 0), Vector2(13, -12), Vector2(18, -17),
		GORRO_PONTA, Vector2(20, -26), Vector2(10, -28), Vector2(0, -26), Vector2(-8, -20), Vector2(-14, -10)])

static func gorro_barra() -> PackedVector2Array:
	return PackedVector2Array([Vector2(-19, -4), Vector2(19, -4), Vector2(19, 4), Vector2(-19, 4)])

static func gorro_pompom() -> PackedVector2Array:
	var pontos := PackedVector2Array()
	for i in 10:
		pontos.append(GORRO_PONTA + Vector2.from_angle(TAU * i / 10.0) * 5.0)
	return pontos

## Troca a cartola pelo gorro de Papai Noel. O gorro entra DENTRO do nó do chapéu,
## então herda posição, inclinação e o espelhamento quando ele vira de lado.
static func vestir_gorro(chapeu: Node2D) -> void:
	if chapeu == null or chapeu.has_node("Gorro"):
		return
	for parte in chapeu.get_children():
		if parte is CanvasItem:
			(parte as CanvasItem).visible = false
	var gorro := Node2D.new()
	gorro.name = "Gorro"
	chapeu.add_child(gorro)
	for parte in [["Vermelho", gorro_cone(), GORRO_VERMELHO], ["Barra", gorro_barra(), GORRO_BRANCO],
			["Pompom", gorro_pompom(), GORRO_BRANCO]]:
		var poligono := Polygon2D.new()
		poligono.name = parte[0]
		poligono.polygon = parte[1]
		poligono.color = parte[2]
		gorro.add_child(poligono)

## O mesmo gorro desenhado direto no _draw de quem chamar (o gatinho, que não tem nós).
## Antes, ajuste a posição/tamanho com draw_set_transform.
static func desenhar_gorro(tela: CanvasItem) -> void:
	tela.draw_colored_polygon(gorro_cone(), GORRO_VERMELHO)
	tela.draw_colored_polygon(gorro_barra(), GORRO_BRANCO)
	tela.draw_colored_polygon(gorro_pompom(), GORRO_BRANCO)

func _ready() -> void:
	# Semente fixa: a neve tem sempre o mesmo "desenho", sem sortear a cada abertura.
	var rng := RandomNumberGenerator.new()
	rng.seed = 1225
	for i in FLOCOS:
		_flocos.append(Vector4(rng.randf_range(VIDRO.position.x, VIDRO.end.x - 4.0),
			rng.randf() * VIDRO.size.y, rng.randf_range(18.0, 40.0), rng.randf_range(2.0, 6.0)))

func _process(delta: float) -> void:
	_t += delta
	queue_redraw()

func _draw() -> void:
	_desenhar_neve()
	_desenhar_festao()
	_desenhar_enfeites_parede()
	_desenhar_arvore()
	_desenhar_presentes()

func _desenhar_enfeites_parede() -> void:
	var branco := Color(1, 1, 1, 0.55)
	# Flocos de papel: um "asterisco" de pixel, meio transparente pra não brigar com o quarto.
	for p: Vector2 in FLOCOS_PAREDE:
		draw_rect(Rect2(p + Vector2(-2, -10), Vector2(4, 20)), branco)
		draw_rect(Rect2(p + Vector2(-10, -2), Vector2(20, 4)), branco)
		for d in [Vector2(-6, -6), Vector2(2, -6), Vector2(-6, 2), Vector2(2, 2)]:
			draw_rect(Rect2(p + d, Vector2(4, 4)), branco)
	# Guirlanda: anel de folhinhas com frutinhas vermelhas e um laço embaixo.
	for i in 16:
		var a := TAU * i / 16.0
		var p := (GUIRLANDA + Vector2.from_angle(a) * 20.0).snapped(Vector2(4, 4))
		draw_rect(Rect2(p - Vector2(4, 4), Vector2(8, 8)), Color8(44, 120, 72) if i % 2 == 0 else Color8(32, 92, 56))
		if i % 4 == 1:
			draw_rect(Rect2(p - Vector2(2, 2), Vector2(4, 4)), Color8(236, 84, 84))
	var laco := GUIRLANDA + Vector2(0, 20)
	draw_rect(Rect2(laco + Vector2(-10, -4), Vector2(8, 8)), Color8(210, 40, 48))
	draw_rect(Rect2(laco + Vector2(2, -4), Vector2(8, 8)), Color8(210, 40, 48))
	draw_rect(Rect2(laco + Vector2(-2, -2), Vector2(4, 12)), Color8(176, 30, 40))
	# Bolinhas penduradas na prateleira de cima, balançando de leve.
	for j in BOLAS_X.size():
		var x: float = BOLAS_X[j]
		var fio := 8.0 + (j % 2) * 8.0
		var balanco := roundf(sin(_t * 1.5 + j) * 1.0) * 2.0
		draw_line(Vector2(x + 2, BOLAS_Y), Vector2(x + 2 + balanco, BOLAS_Y + fio), Color8(220, 200, 120), 1.0)
		var cor: Color = CORES_LUZ[j % CORES_LUZ.size()]
		var bola := Vector2(x - 2 + balanco, BOLAS_Y + fio)
		draw_rect(Rect2(bola, Vector2(8, 8)), cor)
		draw_rect(Rect2(bola + Vector2(2, -2), Vector2(4, 2)), Color8(220, 200, 120))
		draw_rect(Rect2(bola + Vector2(2, 2), Vector2(2, 2)), Color(1, 1, 1, 0.7))
	# Meias penduradas na prateleira de baixo: punho branco, corpo vermelho/verde e o pé.
	for k in MEIAS_X.size():
		var m := Vector2(MEIAS_X[k], MEIAS_Y)
		var cor := Color8(200, 40, 48) if k == 0 else Color8(44, 120, 72)
		draw_rect(Rect2(m + Vector2(6, -4), Vector2(4, 4)), Color8(96, 62, 46))
		draw_rect(Rect2(m + Vector2(2, 6), Vector2(12, 16)), cor)
		draw_rect(Rect2(m + Vector2(2, 18), Vector2(20, 8)), cor)
		draw_rect(Rect2(m, Vector2(16, 6)), GORRO_BRANCO)

func _desenhar_presentes() -> void:
	# Dois pacotinhos no chão, um de cada lado do vaso da árvore.
	for p in [[Vector2(ARVORE_X - 32, ARVORE_BASE - 16), Vector2(16, 16), Color8(96, 160, 220), Color8(244, 214, 96)],
			[Vector2(ARVORE_X + 15, ARVORE_BASE - 12), Vector2(20, 12), Color8(200, 40, 48), GORRO_BRANCO]]:
		var canto: Vector2 = p[0]
		var tamanho: Vector2 = p[1]
		var fita: Color = p[3]
		draw_rect(Rect2(canto, tamanho), p[2])
		draw_rect(Rect2(canto + Vector2(tamanho.x / 2.0 - 2.0, 0), Vector2(4, tamanho.y)), fita)
		draw_rect(Rect2(canto + Vector2(0, tamanho.y / 2.0 - 2.0), Vector2(tamanho.x, 4)), fita)
		draw_rect(Rect2(canto + Vector2(tamanho.x / 2.0 - 6.0, -4), Vector2(4, 4)), fita)
		draw_rect(Rect2(canto + Vector2(tamanho.x / 2.0 + 2.0, -4), Vector2(4, 4)), fita)

func _desenhar_neve() -> void:
	for f: Vector4 in _flocos:
		var y := VIDRO.position.y + fmod(f.y + _t * f.z, VIDRO.size.y - 4.0)
		var x := clampf(f.x + sin(_t * 0.8 + f.y) * f.w, VIDRO.position.x, VIDRO.end.x - 4.0)
		if (x + 4.0 > CRUZ_X.x and x < CRUZ_X.y) or (y + 4.0 > CRUZ_Y.x and y < CRUZ_Y.y):
			continue
		draw_rect(Rect2(x, y, 4, 4), Color(1, 1, 1, 0.85))

func _desenhar_festao() -> void:
	var fio := Color8(40, 96, 60)
	var x := VARAO.x
	var i := 0
	while x < VARAO_FIM:
		# Fio caindo em "barriguinhas" entre um gancho e outro.
		var y := VARAO.y + absf(sin((x - VARAO.x) / 48.0 * PI)) * 10.0
		draw_rect(Rect2(x, y, 4, 4), fio)
		if i % 4 == 0:
			var aceso := sin(_t * 3.0 + i * 0.9) > -0.3
			var cor: Color = CORES_LUZ[(i >> 2) % CORES_LUZ.size()]
			draw_rect(Rect2(x, y + 4, 4, 4), cor if aceso else cor.darkened(0.6))
		x += 4.0
		i += 1

func _desenhar_arvore() -> void:
	var verde := Color8(44, 120, 72)
	var verde_d := Color8(32, 92, 56)
	# Vaso e tronco.
	draw_rect(Rect2(ARVORE_X - 12, ARVORE_BASE - 16, 24, 16), Color8(176, 60, 60))
	draw_rect(Rect2(ARVORE_X - 14, ARVORE_BASE - 18, 28, 4), Color8(200, 80, 76))
	draw_rect(Rect2(ARVORE_X - 4, ARVORE_BASE - 26, 8, 8), Color8(96, 62, 46))
	# Três "andares" de galhos, em degraus de pixel art (do mais largo pro mais estreito).
	var topo := ARVORE_BASE - 26.0
	var andares := [[26, 36], [20, 32], [14, 28]]
	var pico := topo
	var luzes: Array[Vector2] = []
	for a in andares:
		var largura: float = a[0]
		var altura: float = a[1]
		var degraus := int(altura / 4.0)
		for d in degraus:
			var meia := largura * (1.0 - float(d) / degraus) + 2.0
			var y := topo - 4.0 * (d + 1)
			draw_rect(Rect2(ARVORE_X - meia, y, meia * 2.0, 4), verde if d % 3 != 2 else verde_d)
			pico = y
			if d % 3 == 1:
				luzes.append(Vector2(ARVORE_X - meia + 4.0, y))
				luzes.append(Vector2(ARVORE_X + meia - 8.0, y))
				luzes.append(Vector2(ARVORE_X - 2.0 + (d % 2) * 6.0 - 3.0, y))
		topo -= altura * 0.6
	# Bolas fixas (enfeites) e luzinhas piscando, cada uma no seu ritmo.
	for j in luzes.size():
		var p := luzes[j]
		var cor: Color = CORES_LUZ[j % CORES_LUZ.size()]
		if j % 3 == 2:
			draw_rect(Rect2(p, Vector2(6, 6)), cor.darkened(0.15))
		else:
			var aceso := sin(_t * 2.2 + j * 1.7) > 0.0
			draw_rect(Rect2(p, Vector2(4, 4)), cor.lightened(0.2) if aceso else cor.darkened(0.55))
	# Estrela no topo, brilhando devagar.
	var brilho := 0.75 + 0.25 * sin(_t * 2.0)
	var estrela := Color8(244, 214, 96) * Color(brilho, brilho, brilho, 1.0)
	var cima := pico - 2.0
	draw_rect(Rect2(ARVORE_X - 2, cima - 10, 4, 12), estrela)
	draw_rect(Rect2(ARVORE_X - 6, cima - 6, 12, 4), estrela)
