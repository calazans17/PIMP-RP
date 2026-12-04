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
| `Tasks/ProjectQueue.cs` | Fila de pedidos de projeto (`data/projetos/`) pro agente do PC |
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
chamada real) e o WebSocket ponta a ponta com o cérebro offline. Rodam no
GitHub Actions a cada push.
