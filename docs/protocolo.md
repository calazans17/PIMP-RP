# Protocolo Godot ↔ Core (Cérebro v0)

WebSocket em `ws://<host>:5080/ws`. Cada mensagem é um JSON de texto com um
campo `type`. O Godot **mostra e reage**; o Core **pensa e decide** (dossiê,
seção 3).

## Godot → Core

| type | Campos | Quando |
| --- | --- | --- |
| `hello` | `token`, `client`, `backup` (opcional) | Logo que conecta. Obrigatório se o Core tiver `Token` configurado. `backup`: a cópia da memória que o app guardou (ver ação `backup`). |
| `user_message` | `id`, `text`, `status` | O usuário escreveu pro Pimpolho. |
| `audio_message` | `id`, `audio`, `sample_rate`, `channels`, `status`, `escuta` (opcional) | O usuário falou. `audio` = PCM 16 bits little-endian em base64 (o Godot manda mono 16 kHz, até 30 s). `escuta`: `palavra` (modo ouvinte: só vale se tiver o nome "Pimpolho") ou `conversa` (modo ouvinte logo depois de ele responder: só barulho é ignorado). |
| `audio_stream` | `id`, `fase` (`inicio`, `pedaco`, `fim`, `cancelar`), `audio` (no `pedaco`: PCM 16 bits mono 16 kHz em base64), `escuta` (no `inicio`), `status` (no `fim`) | Escuta em tempo real: o app manda a fala em pedaços enquanto a pessoa fala. O Core vai devolvendo `transcript_parcial` e, no `fim`, segue igual ao `audio_message` (`transcript` + resposta). `cancelar` = era barulho curto, descarta. Só usar se o `welcome` trouxer `audio_stream` em `recursos`. |
| `confirm` | `request_id`, `approved` | Resposta a um `confirm_request`. |
| `reset` | — | Esquece a conversa (`/reset` no chat). |

`status` é o retrato do Pimpolho naquele instante (`LifeController.get_status()`):

```json
{"state": "idle", "emotion": "normal", "mood": "feliz",
 "energy": 72, "curiosity": 30, "social": 55,
 "action": "wander", "target": ""}
```

## Core → Godot

| type | Campos | Significado |
| --- | --- | --- |
| `welcome` | `brain`, `version`, `stt`, `recursos` (opcional) | Conectou. `recursos` lista o que este Core sabe a mais (ex: `audio_stream`). `brain` é `claude` ou `offline`; `stt` é o status da voz (`pronto`, `baixando modelo`, `desligado`, `erro: ...`). |
| `transcript` | `reply_to`, `text`, `ignorado` (opcional) | O que o Core entendeu de um `audio_message` (vazio = não entendeu). Depois vem a resposta normal. Com `ignorado: true` (modo ouvinte, não era pro Pimpolho) não vem resposta, só o `done`. |
| `transcript_parcial` | `reply_to`, `text` | Escuta em tempo real: o que o Core entendeu até agora de um `audio_stream` (o app mostra como legenda e troca a cada novo). O `transcript` final vem depois do `fim`. |
| `action` | `reply_to`, `name`, `args` | Faça isto (tabela abaixo). Sem `reply_to` = o Core falando por conta própria (ex: aviso do agente de código). |
| `confirm_request` | `reply_to`, `request_id`, `title`, `summary` | Ação AMARELA: mostre e pergunte. Sem resposta em 30 s, conta como "não". |
| `done` | `reply_to` | Acabou a resposta àquela mensagem. |
| `error` | `reply_to`, `message` | Algo deu errado (token, JSON, mensagem vazia...). |

## Ações (= ferramentas do Claude)

| name | args | Nível | No Godot |
| --- | --- | --- | --- |
| `falar` | `texto` (≤ 300) | VERDE | Balão + estado SPEAKING por um tempo. Com `risada: true` (o texto tinha "haha"/"hehe"/"kkk"), o app toca a risadinha de robô antes da voz; o Core já tirou a risada do áudio |
| `backup` | `memoria` (lista de fatos), `conversa` (últimas trocas) | — | Não é ferramenta: o Core manda depois de cada resposta; o app guarda e devolve no `hello` (campo `backup`), pra memória sobreviver a um servidor que perdeu o disco. |
| `comando_app` | `comando`: `ouvir_ligar`, `ouvir_desligar`, `atualizar`, `servidor_principal`, `servidor_reserva` ou `servidor_auto` | VERDE | Liga/desliga o modo ouvinte, procura versão nova do app e reabre, ou escolhe o servidor (principal, reserva ou automático). |
| `alarme` | `tipo` (`timer`, `alarme`, `lembrete`, `cancelar`), `segundos`, `horario` (HH:mm), `data` (dd/MM/yyyy), `texto` | VERDE | Marca no celular (fica em `user://alarmes.json` e toca com o app aberto, mesmo sem o Core). O app manda a lista em `status.alarmes`. |
| `voz_audio` | `texto`, `audio` (WAV base64, opcional) | — | Não é ferramenta: o Core manda logo depois de um `falar` com `voz: "servidor"`, com a voz gerada pelo Piper, um por pedaço da fala (uma frase por pedaço; o `falar` traz `partes` = quantos vêm, e o app segue "falando" até o último). Sem `audio`, fica só o balão, mas conta como pedaço. Sem `audio`, fica só o balão |
| `mostrar_emocao` | `emocao`, `segundos?` (1–30) | VERDE | Expressão temporária |
| `ir_ate` | `lugar`: cama, brinquedo, centro, esquerda, direita | VERDE | Anda até lá |
| `fazer_acao` | `acao`: dormir, acordar, brincar, bocejar, olhar_em_volta, gesto | VERDE | Usa o Life System |
| `mostrar_painel` | `titulo`, `texto` (≤ 2000) | VERDE | Painel de texto |
| `alerta` | `tipo` (`aviso`, `pr`, `pendencia`, `rotina`), `titulo`, `texto` (≤ 2000), `quando` (ISO 8601) | — | Não é ferramenta: o Core manda junto com cada aviso por conta própria (depois do `falar`/`mostrar_painel`). O app guarda em `user://alertas.json` e lista no painel do botão de sino, com selo de não vistos. |
| `projetos` | `itens`: lista de `{titulo, estado (em_andamento\|pr_aberto\|falhou), url}` | — | Não é ferramenta: as pendências da fila de projetos. O Core manda a lista inteira ao conectar e a cada mudança de estado (lista vazia limpa). O app mostra no topo do painel de alertas e soma no selo do sino. |
| `pedir_projeto` | `titulo`, `descricao`, `repositorio?` | AMARELO | Não chega como ação: o Core pede confirmação e grava em `data/projetos/` pro agente de código |
| `ver_projetos` | — | VERDE | Não chega como ação: o Claude lê a fila e responde com `falar` |

Emoções: normal, feliz, confuso, orgulhoso, irritado, triste, assustado,
sonolento, focado, erro.

## Segurança

- O nível de cada ferramenta está no **código** do Core (`ToolCatalog.cs`), não
  no prompt. VERDE executa, AMARELO só com confirmação na tela, VERMELHO é
  sempre recusado por conversa.
- Todo argumento é validado no Core (tipo, opções, tamanho, campos extras)
  antes de virar ação, mesmo com o modo strict da API ligado.
- Teto de gasto diário (`DailyBudgetUsd`). Acabou, o Pimpolho avisa e para de
  chamar a API até o dia seguinte.
- `Token` opcional pra quando o Core escuta na rede (celular → PC).

## Ciclo de uma mensagem

```
usuário digita (ou segura Espaço / toca 🎙) -> LISTENING
manda           -> THINKING   (dormindo: continua dormindo; o cérebro decide acordar)
action falar    -> SPEAKING por ~0,06 s/letra (2 a 8 s) -> IDLE
done            -> se ainda THINKING, volta pra IDLE
```
