# Pimpolho — Life System v0.5 + Cérebro v0

Implementação do Pimpolho seguindo o dossiê v3 (`docs/Pimpolho_1_0_Dossie_Completo_v3.pdf`).

- **`pimpolho-app/`** — o app Godot (o rosto). Ele parece vivo sozinho: flutua,
  pisca, anda, sente cansaço, curiosidade e carência, escolhe o que fazer, usa
  a cama e o brinquedo, e grava/toca sua voz.
- **`pimpolho-core/`** — o Core em C# (o cérebro). Recebe o que você disse + o
  status do Pimpolho e pergunta ao **Claude** o que ele deve fazer: falar,
  mudar de emoção, ir até a cama, dormir, mostrar um painel, registrar um
  pedido de projeto. Ver [`pimpolho-core/README.md`](pimpolho-core/README.md).
- `docs/` guarda o dossiê e o [protocolo Godot ↔ Core](docs/protocolo.md);
  `tools/`, o script que gera as expressões.

O Pimpolho **não é uma IA independente**: o Claude é o cérebro dele, e tudo
que o Claude decide passa por um portão no Core (níveis VERDE/AMARELO/VERMELHO
do dossiê) antes de virar ação. Sem Core rodando, ele continua vivo só com o
Life System local.

## Onde estamos no roadmap

| Roadmap (dossiê, seção 14) | Status |
| --- | --- |
| 0.1 Nascimento | Quase pronto — falta o APK rodando no celular |
| 0.2 Interage | Começou — necessidades, humor, cama e brinquedo |
| 0.3 Escuta | Protótipo — grava e repete a voz, sem STT |
| 0.4 Pensa | **Cérebro v0** — Core C# + Claude por tool use, conversa por texto, confirmação de ações AMARELAS, teto de gasto |
| 0.5 Faz | **Agente de código** — pedidos de projeto viram pull request (Claude Code numa cópia isolada) |
| 0.6 Fala | **Voz** — Whisper local no Core (você → texto) e TTS nativo do aparelho (ele → voz) |
| 0.7 em diante | Próximo: memória |

## Primeira vez abrindo — passo a passo

1. Abra o **Godot Engine 4.7** (o Project Manager, a tela que lista seus projetos).
2. Clique em **Importar** (Import).
3. Aponte pra pasta `pimpolho-app/` e selecione o `project.godot` dentro dela.
4. Se o Godot perguntar se quer "converter" o projeto, pode aceitar.
5. Aperte **F5**. Uma janela em pé (formato de celular, 720x1280 por dentro)
   abre com o quarto, a cama, o brinquedo e o Pimpolho. O HUD de debug começa
   escondido: **F3** (ou `/debug` no chat) mostra.

Avisos amarelos no console na primeira abertura (layout de UI etc.) podem ser
ignorados — é o editor processando cenas escritas à mão.

## Controles

| Tecla | O que faz |
| --- | --- |
| `1`–`5` | Troca o estado na mão: Idle, Listening, Thinking, Speaking, Sleeping |
| `R` | Grava / para de gravar do microfone |
| `P` | Repete a última gravação pela "boca" do Pimpolho |
| `F3` | Mostra/esconde o HUD de debug (no celular: `/debug` no chat) |
| `Enter` | Abre a caixa de conversa (precisa do Core rodando) |
| `Espaço` (segurar) | Fala com ele: solta pra mandar. No celular: botão 🎙 |

Na caixa de conversa: `/core ws://IP:5080/ws [token]` troca o endereço do
Core (ex: celular apontando pro PC), `/voz off` deixa ele só no balão e
`/reset` faz ele esquecer a conversa.

O **HUD de debug** tem os mesmos botões de estado e gravação, um seletor de
expressão, e mostra ao vivo `STATE`, `ACTION` (última decisão do cérebro),
`TARGET` (objeto em uso), as três necessidades e o humor. Os botões `+/-10`
mexem nas necessidades pra testar sem esperar o tempo passar.

Conversar com ele (ou entrar em **Listening**, tecla `2`) recupera o social.
Sem ninguém por perto, ele fica Triste em ~4,5 min.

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

## Conversando com ele (Cérebro v0)

1. Rode o Core: `cd pimpolho-core && dotnet run --project src/Pimpolho.Core`
   (sem credencial da API ele sobe no modo offline; ver o README do Core).
2. F5 no Godot. O canto da caixa de conversa mostra `● claude`, `● offline`
   ou `○ sem Core`.
3. Enter, escreva, Enter — ou segure **Espaço** e fale. Ele fica em Listening
   enquanto você digita/fala, Thinking enquanto o Claude decide, e Speaking
   enquanto fala (balão + voz). Com voz, aparece "Você: ..." com o que ele
   entendeu.

"Pimpolho, desenvolve um projeto de X" abre um pedido de confirmação na tela;
confirmando, o pedido vai pra fila do **agente de código**: no seu PC, ele
roda o Claude Code numa cópia isolada do repositório e abre um pull request
pra você aprovar; o Pimpolho avisa e mostra o link. Como ligar: README do Core.

No Godot, o cérebro mora em `core/brain/` (`brain_client.gd` = conexão,
`brain_actions.gd` = ações → Pimpolho) e a conversa em `ui/chat.gd`.

## Testes

`pimpolho-app/tests/test_main.tscn` roda o código real do projeto, headless,
com o tempo acelerado 60x: necessidades, cérebro, objetos, ciclo de sono,
acordar na mão, ciclo de brincar, fallbacks, área andável, HUD e as ações
vindas do Core (simulado, sem rede).

```
godot --headless --path pimpolho-app --import
godot --headless --path pimpolho-app res://tests/test_main.tscn
```

Sai com código 0 se tudo passou. O Core tem a própria suíte
(`cd pimpolho-core && dotnet test`). O GitHub Actions
(`.github/workflows/tests.yml`) roda as duas a cada push.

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
├── docs/                        # dossiê v3 + protocolo.md
├── tools/gen_expressions.py     # gera os PNGs de expressão (Python + Pillow)
├── .github/workflows/tests.yml  # CI: testes do Godot (headless) e do Core
├── .github/workflows/android.yml # CI: APK de debug como artefato
├── render.yaml                  # Core na nuvem (Render, grátis) — ver pimpolho-core/README.md
├── android/debug.keystore       # chave de debug fixa (senha "android", só pra teste)
├── pimpolho-core/               # o cérebro: ASP.NET + Claude (ver README próprio)
└── pimpolho-app/                # projeto Godot (abra este no editor)
    ├── project.godot
    ├── default_bus_layout.tres  # bus "Record" com AudioEffectRecord
    ├── core/state/              # PimpolhoState, PimpolhoEmotion, emoção padrão por estado
    ├── core/brain/              # conexão com o Core e tradução das ações
    ├── pimpolho/
    │   ├── pimpolho.tscn / .gd  # o personagem (visual + gestos)
    │   ├── state_machine.gd
    │   ├── life/                # needs, cérebro, executor
    │   └── sprites/expressions/
    ├── world/
    │   ├── room.tscn / .gd      # cena principal: Background / InteractiveObjects / Pimpolho / Foreground / UI
    │   └── interactive_object.gd
    ├── ui/hud.tscn / .gd        # HUD de debug (escondido; F3 ou /debug)
    ├── ui/chat.gd               # caixa de conversa, balão, painel, confirmação
    ├── audio/voice_recorder.gd
    ├── tests/                   # suíte headless
    └── experiences/             # (vazio, reservado)
```

## Próximos passos

O plano está no doc "Pimpolho — Próximos passos". Resumo:

1. **APK no celular** — o GitHub Actions já gera (aba Actions > APK Android >
   artefato `pimpolho-apk`); falta instalar e conversar com o Core no PC.
   O APK é assinado sempre com a mesma chave de debug (`android/debug.keystore`),
   então versão nova instala por cima da anterior.
2. **Memória** — o que ele aprende sobre você, em arquivos que você consegue ler e editar.

## Sobre o Godot

Uma **Scene** (`.tscn`) é uma árvore de nós reutilizável — `room.tscn` é a
cena principal e usa `pimpolho.tscn` dentro dela. Um **Node** é uma peça
dessa árvore (sprite, botão, player de áudio). Um script `.gd` (GDScript,
parecido com Python) fica "grudado" num nó e dá comportamento a ele.
`$NomeDoNo` e `%NomeUnico` são formas de um script pegar outro nó da mesma
cena.
