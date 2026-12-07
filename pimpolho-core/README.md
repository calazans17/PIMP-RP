# Pimpolho Core — o cérebro (Cérebro v0)

Servidor ASP.NET (C#, .NET 8) que recebe o que o usuário disse + o status do
Pimpolho pelo WebSocket, pergunta ao **Claude** o que fazer (tool use) e manda
as ações de volta pro Godot. Protocolo: [`docs/protocolo.md`](../docs/protocolo.md).

```
Godot (rosto)  --user_message + status-->  Core  --ferramentas-->  Claude
               <--action / confirm_request--     <--tool_use------
```

## Rodar

Precisa do [.NET 8 SDK](https://dotnet.microsoft.com/download).

```
cd pimpolho-core
dotnet run --project src/Pimpolho.Core
```

Sobe em `http://localhost:5080` (`/health` mostra cérebro e gasto do dia).
Depois é só dar F5 no Godot: o canto da caixa de conversa mostra `● claude`
ou `● offline`. Enter abre a caixa.

### Credencial da API do Claude

Sem credencial ele roda em **modo offline** (entende só oi, dormir, brincar e
projeto) — serve pra testar o Godot sem gastar nada. Pra usar o Claude:

```
ant auth login            # login no navegador, sem copiar chave
# ou: set ANTHROPIC_API_KEY=sk-ant-...   (Windows)  /  export ANTHROPIC_API_KEY=...
```

A API é cobrada à parte da assinatura do claude.ai (console.anthropic.com).

### Celular → PC

O Core escuta só no próprio PC por padrão. Pra o APK no celular alcançar:

```
set PIMPOLHO__TOKEN=uma-senha-qualquer
dotnet run --project src/Pimpolho.Core --urls http://0.0.0.0:5080
```

E no chat do Pimpolho no celular: `/core ws://IP-DO-PC:5080/ws uma-senha-qualquer`
(fica salvo). Libere a porta 5080 no firewall do Windows se pedir.

## Voz

- **Você → ele:** o Godot grava o microfone e manda o áudio; o Core transcreve
  com o **Whisper rodando no seu PC** (whisper.cpp via Whisper.net). Grátis e
  sua voz não sai da máquina. Na primeira vez que o Core sobe, ele baixa o
  modelo (`base`, ~150 MB) pra `data/modelos/`; o `/health` mostra
  `stt: baixando modelo` até ficar `pronto`.
- **Ele → você:** a fala sai pelo TTS nativo do aparelho (Windows/Android),
  direto no Godot — não passa pelo Core.

Seção `Speech` do `appsettings.json`: `Enabled` (true), `Model` (`tiny`,
`base`, `small`, `medium` — `small` entende melhor português, ~500 MB e mais
lento), `Language` (`pt`), `MaxSeconds` (30), `ModelDir`.

Se o download falhar (rede bloqueada), baixe o `ggml-base.bin` à mão e
coloque em `data/modelos/`.

## Agente de código: "Pimpolho, desenvolve um projeto"

Quando você confirma um pedido de projeto na tela, ele vai pra fila
(`data/projetos/`). Com o agente ligado, o Core pega um pedido por vez e:

**Num repositório seu** (configurado em `Agent:Repos`):
1. baixa o estado atual do GitHub (`git fetch`);
2. cria uma **cópia isolada** (`git worktree`) num branch `pimpolho/<pedido>` a partir do main — a pasta onde você trabalha não é tocada;
3. roda o **Claude Code** nessa cópia (`claude -p`, sem shell livre: só editar arquivos e comandos de teste/build);
4. faz commit, envia o branch e abre um **pull request** com `gh`;
5. o Pimpolho avisa e mostra o link. Entrar no main é decisão sua, no merge.

**Projeto novo** (`repositorio: novo`, ou sem repositórios configurados): cria
uma pasta em `data/agente/novos/<pedido>` com git e faz um commit local.

Pergunte "como estão meus projetos?" e ele consulta a fila (`ver_projetos`).

### Ligar no seu PC

Precisa do [Claude Code](https://claude.com/claude-code) e do
[GitHub CLI](https://cli.github.com) instalados e logados (`claude` e
`gh auth login`). No `appsettings.json`:

```json
"Agent": {
  "Enabled": true,
  "Repos": {
    "pimpolho": "C:/Users/voce/code/PIMP-RP",
    "portfolio": "C:/Users/voce/code/debtrasladacao.github.io"
  }
}
```

O apelido é o que o Claude oferece na hora do pedido. Outras chaves:
`MaxTurns` (40), `TimeoutMinutes` (30), `Model` (vazio = padrão do Claude
Code), `AllowedTools` (o que o Claude Code pode fazer sem perguntar).

O Claude Code usa o seu login dele (assinatura), não a chave da API do Core.

## Configuração (`appsettings.json`, seção `Pimpolho`)

| Chave | Padrão | O que é |
| --- | --- | --- |
| `Brain` | `auto` | `auto` (Claude se tiver credencial), `claude` ou `offline` |
| `Model` | `claude-opus-5-5` | Modelo |
| `Effort` | `low` | Profundidade de raciocínio. Conversa curta: `low` é mais rápido e barato |
| `DailyBudgetUsd` | `1.0` | Teto de gasto por dia. `0` desliga o Claude |
| `MaxToolRounds` | `6` | Idas e voltas de ferramenta por mensagem |
| `MaxHistoryMessages` | `60` | Passou disso, a conversa recomeça (memória longa é a 0.6) |
| `ConfirmTimeoutSeconds` | `30` | Espera pela confirmação de ações AMARELAS |
| `Token` | vazio | Senha do `hello` |
| `DataDir` | `data` | Gasto do dia e fila de projetos |

Qualquer chave vira variável de ambiente com `PIMPOLHO__` na frente
(ex: `PIMPOLHO__DAILYBUDGETUSD=2`).

## Como está organizado

| Arquivo | Papel |
| --- | --- |
| `Brain/ToolCatalog.cs` | As ferramentas do Pimpolho, com schema e **nível de segurança** |
| `Brain/ToolExecutor.cs` | O portão: valida argumentos, aplica VERDE/AMARELO/VERMELHO |
| `Brain/ClaudeBrain.cs` | Laço com o Claude (Messages API, tool use, fallback de recusa, cache) |
| `Brain/OfflineBrain.cs` | Cérebro de reserva, por palavra-chave |
| `Brain/SystemPrompt.cs` | Personalidade e regras de fala (curto de propósito) |
| `Safety/SpendGuard.cs` | Teto de gasto diário, persistido em `data/gasto.json` |
| `Tasks/ProjectQueue.cs` | Fila de pedidos de projeto (`data/projetos/`) |
| `Agent/ProjectAgent.cs` | Faz um pedido: cópia isolada -> Claude Code -> commit -> push -> pull request |
| `Agent/AgentWorker.cs` | Pega um pedido por vez e avisa o Pimpolho quando começa e termina |
| `Speech/SpeechToText.cs` | Whisper local: baixa o modelo uma vez e transcreve |
| `Speech/AudioConvert.cs` | PCM 16 bits do Godot -> mono 16 kHz pro Whisper |
| `Sessions/SessionHub.cs` | Conexões abertas, pra o Core falar sem ser resposta (avisos do agente) |
| `Sessions/BrainSession.cs` | Uma conexão WebSocket: mensagens, confirmações, envio de ações |

Ferramenta nova = um `ToolDefinition` em `ToolCatalog.cs` + um `match` em
`pimpolho-app/core/brain/brain_actions.gd`.

Detalhes do Claude: thinking é sempre adaptativo no Opus 5.5 (controle por
`Effort`); o fallback de recusa do lado do servidor está ligado
(`fallbacks: "default"`), então se o modelo recusar por política a API tenta
outro modelo sozinha; se ainda assim recusar, o Pimpolho diz que não pode
ajudar e o turno é desfeito do histórico.

## Testes

```
dotnet test
```

Cobrem o portão (argumentos inválidos, AMARELO confirmado/recusado,
VERMELHO), o teto de gasto, o laço do Claude contra uma **API falsa** (nenhuma
chamada real), o WebSocket ponta a ponta com o cérebro offline e o agente de
código com **git de verdade** (um "GitHub" numa pasta) e scripts no lugar do
Claude Code e do gh. Rodam no
GitHub Actions a cada push.

## Cérebro pela assinatura (sem pagar API)

Com `Brain` = `assinatura` (ou `auto` sem chave da API e com
`CLAUDE_CODE_OAUTH_TOKEN` definido), cada mensagem roda o **Claude Code
oficial** (`claude -p`) logado na **sua** assinatura Pro/Max: não tem cobrança
extra, usa os mesmos limites de uso do seu plano. Só pra uso pessoal seu (é a
regra da Anthropic: assinatura não pode virar serviço pra outras pessoas).

1. Num computador com o Claude Code (`npm i -g @anthropic-ai/claude-code`, ou
   no Windows sem admin: `irm https://claude.ai/install.ps1 | iex` no PowerShell),
   rode `claude setup-token` e faça login no navegador. Ele mostra um token que
   vale 1 ano. Guarde como senha: quem tiver ele usa sua assinatura.
2. Defina `CLAUDE_CODE_OAUTH_TOKEN` com esse token (no PC: `set ...`; na nuvem:
   no painel do Render, ver abaixo).

Como funciona: um Claude Code fica aberto por conexão (`--input-format
stream-json`), então ele lembra da conversa sem reler tudo e responde em uns
2 s. A sessão é salva (`--resume`) e volta depois de reiniciar.

- **Modelo**: `SubscriptionModel` (padrão `sonnet`, rápido; `opus` pensa mais e demora).
- **Web**: pesquisa e lê páginas quando precisa (`SubscriptionTools`, padrão
  `WebSearch,WebFetch`); resultados longos vão pro painel com os links.
- **Memória**: quando você conta algo duradouro ("trabalho com .NET", "meu
  aniversário é..."), ele guarda em `{DataDir}/memoria.json` e lembra sempre.
- **Projetos**: com o agente ligado (no servidor, basta um `GH_TOKEN`), "melhora
  tal coisa em você" vira pull request no PIMP-RP (`Agent:GitHubRepos:pimpolho`)
  e "cria um site pra X" vira repositório privado novo. Você confirma na tela.
- **Rotinas**: "todo dia às 8h me manda vagas de dev .NET remoto" cria uma rotina
  (`{DataDir}/rotinas.json`, até 10). Na hora ele pesquisa sozinho; o resultado
  aparece no app (falado + painel) ou fica guardado até você abrir.

- **E-mail** pelo conector do Gmail do claude.ai (`Email` = true): a conversa
  lê e resume (só ferramentas de leitura e rascunho); enviar sai só depois de
  você confirmar o e-mail inteiro na tela, num Claude Code separado que só tem a
  ferramenta de envio. Precisa do Claude Code logado com `/login` no servidor
  (não funciona com o token do setup-token nem no Render, que perde o disco).
  Passo a passo em `deploy/oracle/LEIAME.md`.
- **Velocidade**: a conversa roda sem pensamento estendido (`SubscriptionThinking`
  = false) e o log mostra quanto cada resposta levou. Rotinas e agente pensam normal.
- **Voz**: com o Piper na imagem Docker, cada fala vai com o áudio (voz pt-BR) e o
  app toca com efeito robótico (`/voz robo off` tira). Sem o Piper (no PC), o app
  usa a voz do celular. Opções em `Speech`: `Voice`, `VoiceModel`, `VoiceLengthScale`.

Outras opções: `SubscriptionTimeoutSeconds`, `SubscriptionMaxTurns` (depois
disso começa sessão nova), `SubscriptionIdleMinutes`, `TimeZone`
(`America/Sao_Paulo`), `ClaudeCommand`.

## PC de casa (Windows) — grátis, sem cartão

Docker Desktop + Tailscale Funnel (endereço seguro pro celular achar o PC de
qualquer lugar). Um comando no PowerShell instala tudo: ver
[`deploy/casa/LEIAME.md`](../deploy/casa/LEIAME.md). Dá pra levar pra uma VPS
depois com `backup.ps1` + `restaurar.sh`.

## Servidor próprio (VPS Linux / Oracle Cloud)

Ligado 24h, sem dormir, com disco guardado e 24 GB de memória: passo a passo em
[`deploy/oracle/LEIAME.md`](../deploy/oracle/LEIAME.md). Um comando instala
tudo (Docker, HTTPS automático, atualização automática a partir do `main`).

## Rodar na nuvem (sem PC ligado)

O `render.yaml` na raiz sobe o Core no [Render](https://render.com) (plano
grátis), a partir do `Dockerfile` desta pasta:

1. Entre no Render com a conta do GitHub > **New > Blueprint** > escolha este
   repositório > cole o `CLAUDE_CODE_OAUTH_TOKEN` quando pedir > **Apply**.
   (Pra usar a API paga em vez da assinatura: em Environment, troque
   `PIMPOLHO__BRAIN` pra `claude` e adicione `ANTHROPIC_API_KEY`.)
2. Quando terminar, abra `https://pimpolho-core-XXXX.onrender.com/health`
   (o endereço aparece no painel): tem que mostrar `"brain":"assinatura"`.
3. Em **Environment**, copie o valor de `PIMPOLHO__TOKEN` (a senha gerada).
4. No app: `/core wss://pimpolho-core-XXXX.onrender.com/ws SENHA`
   (note o **wss**, com "s": na nuvem é conexão segura).

Plano grátis: dorme depois de ~15 min sem ninguém conectado e leva ~1 min pra
acordar; o disco não é guardado, então o histórico da conversa, o gasto do dia
e o modelo de voz zeram quando ele reinicia (o modelo é baixado de novo, uns
75 MB no `tiny`, que o render.yaml já usa por causa da pouca memória do grátis).
