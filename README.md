# Pimpolho — app Godot (Life System v0.5)

Implementação do Pimpolho seguindo o dossiê v3 (`docs/Pimpolho_1_0_Dossie_Completo_v3.pdf`),
com escopo cortado pro que faz sentido agora: **sem VPS, sem Core, sem skills**.
Só o app Godot, provando que o Pimpolho parece vivo: flutua, pisca, anda,
sente cansaço, curiosidade e carência, escolhe sozinho o que fazer, usa a cama
e o brinquedo do quarto, e grava/toca sua voz.

Está tudo dentro de `pimpolho-app/`. `docs/` guarda o dossiê, e `tools/` o
script que gera as expressões.

## Onde estamos no roadmap

| Roadmap (dossiê, seção 14) | Status |
| --- | --- |
| 0.1 Nascimento | Quase pronto — falta o APK rodando no celular |
| 0.2 Interage | Começou — necessidades, humor, cama e brinquedo |
| 0.3 Escuta | Protótipo — grava e repete a voz, sem STT |
| 0.4 em diante | Fora de escopo de propósito (Core, IA, memória, skills, Agent) |

## Primeira vez abrindo — passo a passo

1. Abra o **Godot Engine 4.7** (o Project Manager, a tela que lista seus projetos).
2. Clique em **Importar** (Import).
3. Aponte pra pasta `pimpolho-app/` e selecione o `project.godot` dentro dela.
4. Se o Godot perguntar se quer "converter" o projeto, pode aceitar.
5. Aperte **F5**. Uma janela 1280x720 abre com o quarto, a cama, o brinquedo,
   o Pimpolho e o HUD de debug no canto.

Avisos amarelos no console na primeira abertura (layout de UI etc.) podem ser
ignorados — é o editor processando cenas escritas à mão.

## Controles

| Tecla | O que faz |
| --- | --- |
| `1`–`5` | Troca o estado na mão: Idle, Listening, Thinking, Speaking, Sleeping |
| `R` | Grava / para de gravar do microfone |
| `P` | Repete a última gravação pela "boca" do Pimpolho |
| `F3` | Modo observação: esconde o HUD ("criatura, não dashboard") |

O **HUD de debug** tem os mesmos botões de estado e gravação, um seletor de
expressão, e mostra ao vivo `STATE`, `ACTION` (última decisão do cérebro),
`TARGET` (objeto em uso), as três necessidades e o humor. Os botões `+/-10`
mexem nas necessidades pra testar sem esperar o tempo passar.

Hoje a única "interação do usuário" é entrar em **Listening** (tecla `2`): é
isso que recupera o social. Sem isso, ele fica Triste em ~4,5 min.

O Godot pede permissão de microfone na primeira vez que você aperta `R`. Se
não gravar, confira Configurações > Privacidade > Microfone no Windows.

## Como o Life System funciona

Cinco camadas, cada uma sem conhecer o interior das outras:

| Camada | Arquivo | Papel |
| --- | --- | --- |
| Estado | `core/state/pimpolho_states.gd`, `pimpolho/state_machine.gd` | O que ele está FAZENDO (Idle, Listening, Thinking, Speaking, Sleeping) |
| Necessidades | `pimpolho/life/pimpolho_needs.gd` | Energia, curiosidade e social (0–100), que mudam sozinhas com o tempo. O humor é derivado delas, não guardado |
| Cérebro | `pimpolho/life/pimpolho_decision_system.gd` | Escolhe a próxima ação numa roleta com pesos modulados pelas necessidades. Só números entram, uma decisão sai — não sabe nada de Godot |
| Executor | `pimpolho/life/life_controller.gd` | Atualiza necessidades, pergunta ao cérebro a cada 2,5–5,5 s, aplica a decisão, mantém o rosto no humor atual, salva as necessidades em `user://pimpolho_needs.json` |
| Visual | `pimpolho/pimpolho.gd` | Como cada gesto é animado (`blink`, `look_*`, `yawn`, `walk_to`, `move_to`, pose de dormir, brincar…) |
| Ambiente | `world/interactive_object.gd` | Objetos que satisfazem uma necessidade (cama → energia, brinquedo → curiosidade). O executor PERGUNTA ao ambiente (`InteractiveObject.find_for`) em vez de ter `if cama` |

**Prioridade:** usuário → Listening → Thinking → Speaking → necessidade →
autonomia. O cérebro só decide quando o estado é Idle e ele não está ocupado
com um objeto.

**Ações do cérebro:** `idle`, `wander` (anda; com curiosidade ≥ 60 vai brincar
com o brinquedo), `look_around`, `gesture`, `yawn`, `sleep` (vai até a cama,
ou dorme onde estiver se não houver cama livre). Piscar não passa pelo cérebro
— é reflexo, com timer próprio.

**Humor:** energia < 25 → Sonolento; social < 25 → Triste; curiosidade > 75 →
Focado; energia e social > 60 → Feliz; senão Normal.

**Ajustes sem mexer em código** (Inspector, nó `Pimpolho > LifeController`):
intervalo entre decisões, duração do sono, `walkable_area` (onde ele pode
andar), `toy_curiosity_threshold`, intervalo de piscadas e de autosave.

**Adicionar um objeto novo:** instanciar um nó com `interactive_object.gd`
dentro de `Room/InteractiveObjects`, escolher a `need` e posicionar um filho
`Marker2D` chamado `InteractionPoint`. Nada no executor nem no cérebro precisa
mudar.

## Testes

`pimpolho-app/tests/test_main.tscn` roda o código real do projeto, headless,
com o tempo acelerado 60x: necessidades, cérebro, objetos, ciclo de sono,
acordar na mão, ciclo de brincar, fallbacks, área andável e HUD.

```
godot --headless --path pimpolho-app --import
godot --headless --path pimpolho-app res://tests/test_main.tscn
```

Sai com código 0 se tudo passou. O GitHub Actions
(`.github/workflows/tests.yml`) roda isso a cada push.

## Sobre a arte

`pimpolho-app/pimpolho/sprites/expressions/` tem 10 PNGs (normal + as 9
emoções do dossiê) gerados por `tools/gen_expressions.py` — mesmo corpo em
todos, só olhos e boca mudam. Ainda é placeholder; o rosto final pode mudar
(dossiê, seção 5). Pra ajustar, edite o script e rode
`python tools/gen_expressions.py` (precisa de `pip install pillow`).

O piscar funciona em cima de qualquer expressão: `EyelidL`/`EyelidR` (filhos
do `Sprite2D`) cobrem os olhos por um instante. Se a arte mudar a posição do
rosto, ajuste esses nós (ou `EYE_L`/`EYE_R` no script).

Cama e brinquedo são `Polygon2D` de placeholder; trocar por sprites é só
substituir os filhos visuais — a lógica não depende do desenho.

`pimpolho_placeholder.png` não é mais usado e pode ser apagado.

## Estrutura de pastas

```
.
├── docs/                        # dossiê v3
├── tools/gen_expressions.py     # gera os PNGs de expressão (Python + Pillow)
├── .github/workflows/tests.yml  # CI: testes headless
└── pimpolho-app/                # projeto Godot (abra este no editor)
    ├── project.godot
    ├── default_bus_layout.tres  # bus "Record" com AudioEffectRecord
    ├── core/state/              # PimpolhoState, PimpolhoEmotion, emoção padrão por estado
    ├── pimpolho/
    │   ├── pimpolho.tscn / .gd  # o personagem (visual + gestos)
    │   ├── state_machine.gd
    │   ├── life/                # needs, cérebro, executor
    │   └── sprites/expressions/
    ├── world/
    │   ├── room.tscn / .gd      # cena principal: Background / InteractiveObjects / Pimpolho / Foreground / UI
    │   └── interactive_object.gd
    ├── ui/hud.tscn / .gd        # HUD de debug (F3 esconde)
    ├── audio/voice_recorder.gd
    ├── tests/                   # suíte headless
    └── experiences/             # (vazio, reservado)
```

## Próximos passos

O plano detalhado (tasks APP-010 a APP-023) está no doc "Pimpolho — Próximos
passos". Resumo: gerar o primeiro APK Android (fecha a Sprint 0), telemetria
de FPS/RAM no HUD, e depois a 0.2 "Interage" — tocar no Pimpolho, acordar por
energia, janela como terceiro objeto.

## Sobre o Godot

Uma **Scene** (`.tscn`) é uma árvore de nós reutilizável — `room.tscn` é a
cena principal e usa `pimpolho.tscn` dentro dela. Um **Node** é uma peça
dessa árvore (sprite, botão, player de áudio). Um script `.gd` (GDScript,
parecido com Python) fica "grudado" num nó e dá comportamento a ele.
`$NomeDoNo` e `%NomeUnico` são formas de um script pegar outro nó da mesma
cena.
