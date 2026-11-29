# Pimpolho — Fase 1 (corpo visual + voz)

Esse é o começo da implementação, seguindo o dossiê v3, mas cortando escopo pro
que faz sentido agora: **sem VPS, sem Core, sem skills**. Só o app Godot,
provando duas coisas — que o Pimpolho parece vivo (flutua, pisca, anda
sozinho pela tela, muda de estado) e que dá pra gravar sua voz e tocar de
volta por ele.

Está tudo dentro de `pimpolho-app/` — uma pasta só, como você pediu. `docs/`
guarda o dossiê completo pra referência.

## Fora de escopo por enquanto

Core, IA, memória, internet, skills, experiências dinâmicas, destinos fixos
no quarto (janela/PC). Isso é propositalmente igual ao "Fora de escopo" da
Sprint 0 do dossiê (seção 13) + o que o plano do Life System v0.1 deixou pra
depois.

## Primeira vez abrindo — passo a passo

1. Abra o **Godot Engine 4** (o Godot Project Manager, a tela que lista seus projetos).
2. Clique em **Importar** (Import).
3. Aponte pra pasta `pimpolho-app/` (não `pimpolho/` — é um nível abaixo) e
   selecione o arquivo `project.godot` dentro dela.
4. Se o Godot perguntar se quer "converter" o projeto pra versão dele, pode
   aceitar — é só a versão do arquivo de configuração, não muda nada do que
   escrevemos.
5. Com o projeto aberto, aperte **F5** (rodar o projeto) ou **F6** (rodar só a
   cena atual). Uma janela 1280x720 deve abrir com o Pimpolho flutuando perto
   do centro-baixo da tela, piscando e — depois de alguns segundos — andando
   sozinho de um lado pro outro. Não tem nenhum painel/botão na tela de
   propósito (ver "Sem HUD" abaixo); os atalhos de teste ficam só no teclado.

Se aparecerem avisos amarelos no console na primeira vez que abrir (sobre
layout de UI, por exemplo), pode ignorar — são só ajustes que o editor faz
sozinho ao processar arquivos de cena escritos à mão pela primeira vez.

## O que já dá pra testar

- **Vida própria (Life System v0.1)**: deixe a cena rodando e tire a mão do
  mouse/teclado por um minuto. De tempos em tempos (a cada ~2.5 a 5.5s, na
  maior parte das vezes sem fazer nada visível) o Pimpolho pisca, olha de
  lado, dá uma "quicada" diferente na flutuação, boceja, ou **anda pra outro
  ponto da tela** — sem você apertar nenhum botão. Se ele ficar muito tempo
  parado no estado Idle, começa a bocejar/piscar mais devagar e, depois de
  90s ocioso, adormece sozinho (troca pro estado Sleeping automaticamente).
  Ver seção própria abaixo.
- **Flutuar, piscar e andar**: automático, assim que a cena roda.
- **Sem HUD na tela** (de propósito — "criatura, não dashboard"): os atalhos
  de teste continuam existindo, só que via teclado em vez de botão, e o
  feedback aparece no console de **Output** do editor do Godot (o painel de
  baixo), não na janela do jogo:
  - `R` — grava/para de gravar do microfone.
  - `P` — repete a última gravação, pela "boca" do Pimpolho.
  - `1`–`5` — troca o estado operacional na mão (Idle, Listening, Thinking,
    Speaking, Sleeping) — útil pra ver o Life System reagindo (ex: aperte
    `5` e veja ele já começar direto no conjunto de gestos de dormir).

O Godot vai pedir permissão de microfone na primeira vez que você apertar
`R` (no Windows costuma ser um prompt do próprio sistema operacional). Se não
funcionar, o problema mais comum é permissão negada (Configurações >
Privacidade > Microfone).

## Sobre o Life System v0.1

Isso é a resposta pra pergunta "se eu só olhar pra ele parado, ele parece
vivo?". Fica em `pimpolho/life/`, separado de propósito de tudo que já
existia, em três camadas que não se conhecem por dentro:

- **Estado** (`core/state/pimpolho_states.gd` + `pimpolho/state_machine.gd`) —
  já existia: o que o Pimpolho está *fazendo* agora (Idle, Listening,
  Thinking, Speaking, Sleeping). Não mudou nessa rodada.
- **Comportamento** (`pimpolho/life/behavior.gd` + `life_controller.gd`) —
  novo: de tempos em tempos, decide *qual gesto* disparar, olhando pro
  estado atual e há quanto tempo o Pimpolho está ocioso. Usa uma "roleta"
  com peso por gesto, um cooldown mínimo pra cada um (pra não repetir o
  mesmo gesto toda hora) e uma memória curta dos últimos 2 gestos usados
  (pra não repetir o mesmíssimo gesto duas vezes seguidas). Não sabe *como*
  cada gesto é desenhado.
- **Visual** (`pimpolho/pimpolho.gd`) — os gestos em si (`blink()`,
  `double_blink()`, `look_left()`, `look_right()`, `look_up()`,
  `float_shift()`, `yawn()`, `walk_to(x)`), cada um só uma função que sabe se
  animar sozinha via Tween. Não sabe quando vai ser chamada nem por quê —
  nem sequer *pra onde* andar: `walk_to(x)` só sabe deslizar até o `x` que
  alguém pedir.

O `LifeController` é um nó (`pimpolho.tscn > Pimpolho > LifeController`) com
alguns parâmetros ajustáveis direto no editor do Godot (aba Inspector, sem
precisar mexer em código):

- `Min Tick Interval` / `Max Tick Interval` — intervalo entre "batidas" em
  que ele rola a roleta (padrão 2.5–5.5s).
- `Auto Sleep Enabled` — liga/desliga o Pimpolho dormir sozinho depois de
  ficar muito tempo ocioso (padrão ligado).
- `Auto Sleep After Seconds` — quantos segundos contínuos em Idle até
  adormecer sozinho (padrão 90s).
- `Wander Margin` — distância mínima até a borda da tela que o gesto
  "andar" (`wander`) respeita ao escolher um novo ponto pra onde ir (padrão
  140px).

Cada gesto também só é permitido em certos estados (ex: `look_left` só em
Idle/Thinking, `blink` em quase todos, `yawn`/`double_blink`/`look_up`/
`wander` só em Idle) — isso está na lista `_behaviors` dentro de
`life_controller.gd`. Pra ajustar frequência/quais gestos existem em quais
estados, é só mexer nessa lista; não precisa tocar em `pimpolho.gd` nem em
`state_machine.gd`.

O gesto `wander` é o único que muda de *lugar* (os outros só mudam a pose no
mesmo lugar): o `LifeController` escolhe um `x` aleatório dentro da tela
(respeitando `Wander Margin`) e chama `pimpolho.walk_to(x)` — o Pimpolho
desliza até lá enquanto continua flutuando/piscando por cima, e vira de lado
(`flip_h`) na direção em que está indo. É uma versão simplificada da
locomoção que o dossiê original imagina pra fase de "quarto vivo" (andar até
a janela, até o PC, etc.) — aqui ele só vagueia pela tela, sem destinos
específicos ainda, porque o quarto ainda não tem esses pontos de interesse.

Ainda fora de escopo (igual o dossiê original): microfone "inteligente"
decidindo quando ouvir, TTS/STT de verdade, Core/IA, memória persistente,
destinos fixos no quarto (ir até a janela/PC) — isso é fase seguinte, de
"quarto vivo" de verdade.

## Sobre a arte

`pimpolho-app/pimpolho/sprites/expressions/` tem 10 PNGs gerados por script
(`pimpolho_normal.png`, `pimpolho_happy.png`, etc.) — mesmo corpo/silhueta em
todos, só olhos e boca mudam numa área de rosto fixa. Ainda é placeholder
(gerado por código, não desenhado à mão), mas já dá pra sentir a
personalidade de cada expressão. Não é a arte final (dossiê, seção 5: "o
rosto do Pimpolho ainda pode mudar") — é o próximo nível de polish antes da
arte definitiva.

O script que gera essas imagens está em `tools/gen_expressions.py` (não faz
parte do projeto Godot, é só a "receita" de como os PNGs foram feitos — fica
fora de `pimpolho-app/` de propósito). Precisa de Python 3 com Pillow
(`pip install pillow`) pra rodar. Se quiser ajustar cores, proporções ou
adicionar uma expressão nova, mexer nesse script e rodar de novo
(`python tools/gen_expressions.py`) é bem mais fácil do que editar os PNGs
à mão — e mantém as 10 expressões consistentes entre si.

O piscar agora funciona em cima de qualquer expressão: dois retângulos
(`EyelidL`/`EyelidR`, filhos do `Sprite2D`) da mesma cor do corpo cobrem
rapidinho a área dos olhos e saem — não fazem parte do PNG. Se uma arte nova
mudar a posição ou o tamanho do rosto, ajuste a posição/tamanho desses dois
nós no editor 2D (ou os valores `EYE_L`/`EYE_R` no script de geração, pra
manter tudo consistente).

O arquivo antigo `pimpolho_placeholder.png` não é mais usado — pode apagar
se quiser, ficou órfão depois dessa atualização.

Nessa rodada os olhos ficaram um pouco mais redondos/curtos (menos "fenda
comprida") pra chegar mais perto da referência que você mandou — mexa em
`EYE_L`/`EYE_R` em `tools/gen_expressions.py` se achar que ainda precisa
ajustar.

## Estrutura de pastas

```
pimpolho/
├── docs/                        # dossiê completo, pra referência
├── tools/
│   └── gen_expressions.py       # gera os PNGs de expressão (Python + Pillow)
└── pimpolho-app/                # projeto Godot (abra este no editor)
    ├── project.godot
    ├── default_bus_layout.tres  # bus "Record" com AudioEffectRecord
    ├── core/
    │   ├── state/                # PimpolhoState + PimpolhoEmotion (enums compartilhados)
    │   ├── events/                # (vazio, reservado)
    │   └── networking/            # (vazio, reservado — futuro Core)
    ├── pimpolho/
    │   ├── pimpolho.tscn / .gd    # o personagem (visual + gestos)
    │   ├── state_machine.gd
    │   ├── life/                  # Life System v0.1 (comportamento autônomo)
    │   │   ├── behavior.gd        # descreve um gesto (peso, cooldown, estados)
    │   │   └── life_controller.gd # roleta que decide quando disparar cada um
    │   └── sprites/expressions/   # 10 PNGs (normal + 9 emoções do dossiê)
    ├── world/
    │   └── room.tscn / .gd        # cena principal (quarto, agora 1280x720)
    ├── ui/
    │   └── hud.tscn / .gd         # órfão — painel de debug antigo, não usado
    ├── audio/
    │   └── voice_recorder.gd      # grava e devolve o áudio do microfone
    └── experiences/               # (vazio, reservado — futuras experiências dinâmicas)
```

## Próximos passos sugeridos

1. **Rodar e sentir** — F5, ver se a flutuação/piscar parece natural, ajustar
   tempos no `pimpolho.gd` se quiser (`1.2` segundos por trecho do float,
   `randf_range(2.5, 6.0)` entre piscadas).
2. **`git init`** dentro de `pimpolho-app/` e primeiro commit — o `.gitignore`
   já está pronto (ignora `.godot/`, builds Android, etc.).
3. Só depois disso, se quiser: configurar o Android SDK/JDK (dossiê, seção
   12) pra exportar um primeiro APK e testar no celular — sem pressa, isso
   não bloqueia continuar melhorando a parte visual antes.

## Sobre o Godot (já que é sua primeira vez)

Um resumo rápido de vocabulário pra não se perder no editor:
uma **Scene** (`.tscn`) é uma árvore de nós reutilizável — `room.tscn` é a
cena principal, e ela usa `pimpolho.tscn` dentro dela. Um
**Node** é uma peça funcional dessa árvore (um sprite, um botão, um player de
áudio). Um script `.gd` (GDScript, parecido com Python) fica "grudado" em um
nó e dá comportamento a ele. `$NomeDoNo` e `%NomeUnico` são formas de um
script pegar a referência de outro nó na mesma cena.
