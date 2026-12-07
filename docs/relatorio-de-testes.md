# Relatório de testes do Pimpolho — 07/12/2026

Como usar: baixe, preencha (marque `[x]` e escreva em **Resultado**), e me mande de
volta (pode colar o texto no chat ou mandar prints). Onde aparecer dado de cartão ou
documento num print, cubra antes.

Legenda: ✅ funcionou · ⚠️ funcionou com problema · ❌ não funcionou · ⏭️ não testei

---

## 0. Pendências (o que está com você e por quê)

| # | Pendência | Pra quê | Status |
|---|-----------|---------|--------|
| P1 | Instalar o APK **uma última vez** | Depois disso tudo chega pelo botão **Atualizar** | [x] feito |
| P5 | Token do GitHub no servidor com escrita (Contents e Pull requests: Read and write) | Auto-desenvolvimento | [x] feito — o chapéu (PR #3) foi o 1º teste real ✅ |
| P7 | **Hoje à noite:** máquina grátis do Google (`deploy/google/LEIAME.md`) e `/core ...` no app | Servidor 24h, sem dormir e sem perder fila/memória | [ ] |
| P8 | **Hoje à noite:** chave da voz do Google (`GOOGLE_TTS_KEY`) no Render e na máquina do Google | Voz natural e com emoção | [ ] |
| P9 | Depois do P7: reserva automática (Google cai → Render) | Nunca ficar sem cérebro | [ ] (comigo) |
| P2 | Depois do P7: mandar o trecho `tempos_ms` do `/health` | Ver onde ainda tem lentidão | [ ] |
| P4 | Depois do P7: e-mail — conectar o Gmail no claude.ai e fazer `/login` no servidor | O conector do Gmail só funciona com login | [ ] |
| P10 | Testar no aparelho: alarme/timer, tablet deitado (`/tela`), quarto nerd, chapéu (v41) | Confirmar no mundo real | [ ] |
| P11 | Confirmar que o token do GitHub colado no chat lá atrás foi **revogado** | Segurança | [ ] |
| P6 | Me passar `usuario/repo` do **inventário** e do **robô Shopee** | Pro Pimpolho mexer neles | [ ] |
| P3 | (Opcional) Core no PC de casa (`deploy/casa/LEIAME.md`) | Reserva extra | [ ] |

Ideias pra depois (não são pendências): alarme tocando com o app fechado (notificação do
Android, precisa APK novo), casa inteligente pelo Home Assistant, base de acessórios.

---|-----------|---------|--------|
| P1 | Instalar o APK **uma última vez** (build do GitHub Actions "APK" mais recente) | É o APK que traz o sistema de atualização; depois disso as mudanças chegam pelo botão **Atualizar**, sem reinstalar | [x] feito (v22 → v24) |
| P2 | Mandar o `/health` (abrir `https://pimpolho-core.onrender.com/health` no navegador e copiar o trecho `tempos_ms`) | Ver onde está a lentidão: ouvir, cérebro ou voz | [ ] |
| P3 | Instalar o Core no PC de casa (`deploy/casa/LEIAME.md`) | Opcional agora (o Google substitui); fica como reserva extra | [ ] |
| P4 | E-mail: conectar o Gmail no claude.ai e fazer o `/login` no PC de casa (passo "E-mail" do LEIAME) | O conector do Gmail só funciona com login, não com o token | [ ] (depende do P3) |
| P5 | Token do GitHub no servidor (um **novo**; o que foi colado no chat tem que ser revogado) | Pro agente de projetos e pro auto-desenvolvimento | [x] colocado no Render (confirmar que é o novo) |
| P6 | Me passar repositório/linguagem do **inventário** e do **robô Shopee** | Pra eu ver como rodar junto no mesmo PC/servidor | [ ] |
| P7 | **Hoje à noite:** criar a máquina grátis do Google e instalar (`deploy/google/LEIAME.md`) e mandar o `/core ...` no app | Servidor 24h sem dormir e sem perder memória | [ ] |
| P8 | **Hoje à noite:** chave da voz do Google (`GOOGLE_TTS_KEY`, passo "Voz com emoção" do mesmo LEIAME) no Render e na máquina do Google | Voz natural e com emoção | [ ] |
| P9 | Depois do P7: eu faço a **reserva** (app tenta o Google e, se cair, vai pro Render sozinho) | Nunca ficar sem cérebro | [ ] (comigo) |

---

## 1. Instalação e atualização

| Teste | Como | Esperado | Resultado |
|---|---|---|---|
| 1.1 APK instala por cima | Instale o APK novo sem desinstalar o antigo | Abre o quarto, memória/conversa mantidas | |
| 1.2 Versão | Digite `/versao` no chat | Mostra "Versão rodando" e "Veio no APK" | |
| 1.3 Botão Atualizar | Toque em **Atualizar** (canto de cima, à direita) | "Procurando..." e depois "Já estou na versão mais nova" ou "Reabrir (vN)" | |
| 1.4 Atualização entra | Se apareceu "Reabrir (vN)", toque; abra o app de novo e digite `/versao` | "Versão rodando: N" | |
| 1.5 Ele sabe a versão | Pergunte "qual a sua versão e o que tem de novo?" | Fala a versão do app e do Core e as novidades | |

## 2. Conexão

| Teste | Como | Esperado | Resultado |
|---|---|---|---|
| 2.1 Primeira mensagem com o servidor dormindo | Fique 20 min sem usar e mande "oi" | Mostra "acordando..." e responde em até ~1 min | |
| 2.2 Mensagem durante o "acordando" | Mande 2 mensagens seguidas enquanto acorda | As duas são respondidas, na ordem | |
| 2.3 Internet cai no meio | Mande algo e ligue o modo avião | Não fica "pensando" pra sempre; avisa e volta quando a rede volta | |

## 3. Conversa e velocidade

Anote o tempo aproximado do toque em enviar até o balão aparecer.

| Teste | Mensagem | Tempo | Resultado |
|---|---|---|---|
| 3.1 Simples | "oi, tudo bem?" | | |
| 3.2 Pergunta | "me explica rapidinho o que é um buraco negro" | | |
| 3.3 Pesquisa na web | "qual a previsão do tempo em São Paulo amanhã?" | | |
| 3.4 Memória | "lembra que meu time é o ___" → depois de reabrir: "qual meu time?" | | |
| 3.5 Ações | "vai dormir" / "acorda" / "vai brincar" | | |
| 3.6 Painel | "me dá uma lista de 5 filmes de ficção" | Resposta longa vai pro painel | |

## 4. Voz

| Teste | Como | Esperado | Resultado |
|---|---|---|---|
| 4.1 Voz robótica | Qualquer pergunta | Balão na hora e voz robótica logo depois | |
| 4.2 Mesma voz sempre | 5 mensagens seguidas | A voz **nunca** troca pra voz do celular | |
| 4.3 Ordem | Mensagem que gere duas falas (ex: crie uma rotina) | Áudios tocam um depois do outro, sem atropelar | |
| 4.4 Interromper | Mande outra mensagem enquanto ele fala | Para de falar e responde a nova | |
| 4.5 Falar com ele (microfone) | Toque no microfone, fale, toque no quadrado vermelho | Entende o que você disse | |
| 4.6 Sem efeito | `/voz robo off` e depois `/voz robo on` | Alterna entre voz pura e robótica | |

## 5. Rotinas e avisos

| Teste | Como | Esperado | Resultado |
|---|---|---|---|
| 5.1 Criar | "todo dia às 8h me manda vagas de dev júnior em SP" | Pede confirmação e cria | |
| 5.2 Listar | "quais minhas rotinas?" | Lista a rotina | |
| 5.3 Aviso | No dia seguinte, abra o app depois das 8h | Aparece o aviso com o resultado | |
| 5.4 Remover | "remove a rotina das vagas" | Pede confirmação e remove | |

## 6. E-mail (só depois do P4)

| Teste | Como | Esperado | Resultado |
|---|---|---|---|
| 6.1 Ler | "tenho e-mail importante hoje?" | Resume os e-mails | |
| 6.2 Enviar | "manda um e-mail pra mim mesmo dizendo oi" | Mostra a confirmação **antes** de enviar; só envia se você aprovar | |
| 6.3 Recusar | Repita e toque em **Não** | Não envia | |

## 7. PC de casa (só depois do P3)

| Teste | Como | Esperado | Resultado |
|---|---|---|---|
| 7.1 Conectar | `/core wss://...` que o instalador mostrou | Conecta, responde | |
| 7.2 Do trabalho | Use pelo 4G/Wi-Fi do trabalho | Funciona igual | |
| 7.3 Modo jogo | Abra um jogo por uns minutos | Pimpolho pausa (app mostra "acordando..."); volta 5 min depois de fechar | |
| 7.4 Reiniciar o PC | Reinicie e entre no Windows | Volta sozinho em alguns minutos | |
| 7.5 Velocidade | Repita a seção 3 | Mais rápido que no Render? | |

---

## Observações livres

O que estranhou, o que quer diferente, ideias:

-
-
