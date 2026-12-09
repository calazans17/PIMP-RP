# Relatório de testes do Pimpolho — 09/12/2026

Como usar: baixe, preencha (marque `[x]` e escreva em **Resultado**), e me mande de
volta (pode colar o texto no chat ou mandar prints). Onde aparecer dado de cartão ou
documento num print, cubra antes.

Legenda: ✅ funcionou · ⚠️ funcionou com problema · ❌ não funcionou · ⏭️ não testei

---

## 0. Pendências (o que está com você e por quê)

O cérebro agora mora na VM da Azure (RC, Chile), ligada 24h. O Render e a máquina do
Google saíram do plano.

| # | Pendência | Pra quê | Status |
|---|-----------|---------|--------|
| P1 | Instalar o APK **uma última vez** | Depois disso tudo chega pelo botão **Atualizar** | [x] feito |
| P5 | Token do GitHub no servidor com escrita | Auto-desenvolvimento | [x] feito (chapéu, alertas) |
| P7 | Servidor 24h: VM da Azure + `/core ...` no app | Sem dormir, mais rápido | [x] feito (09/12) |
| P8 | Voz da Azure (Thalita) no `.env` da VM | Voz natural | [x] feito; falta testar com fone |
| P12 | Apagar a chave SSH que vazou | Segurança | [x] feito |
| P4 | **E-mail:** Gmail no claude.ai → `/login` dentro do container → tirar o token → `Pimpolho__Email=true` | Ler e resumir e-mails | [ ] **próximo** |
| P13 | Achar o tom do robozinho (`Speech__AzurePitch` / `Speech__AzureRate` no `.env`) e me passar os números | Virar o padrão no código | [ ] |
| P14 | Azure: desligamento automático **desativado** e alerta de orçamento (US$ 15/mês) | Não cair sem aviso | [ ] |
| P15 | Suspender o Render | Não sobrar coisa velha ligada | [ ] |
| P16 | Testar `/ouvir on` umas horas com a casa normal (e da cama) | Ver se a VM aguenta e se o microfone pega de longe | [ ] |
| P17 | Lâmpada Elgin: passar pro app Smart Life e criar o projeto em iot.tuya.com (Western America) | Controle da luz | [ ] |
| P10 | Testar no aparelho: alarme/timer, tablet deitado (`/tela`), quarto nerd | Confirmar no mundo real | [ ] |
| P11 | Confirmar que o token do GitHub colado no chat lá atrás foi **revogado**; trocar a senha do Core do PC | Segurança | [ ] |
| P6 | Me passar `usuario/repo` do **inventário** e do **robô Shopee** | Pro Pimpolho mexer neles | [ ] |
| P3 | (Opcional) PC de casa como reserva: `/reserva wss://...` | Reserva se a VM cair | [ ] |

## Lista de coisas pra fazer no Pimpolho (comigo)

Na ordem combinada: primeiro o e-mail, depois a luz, depois a música.

| # | O quê | Precisa de você | Status |
|---|-------|-----------------|--------|
| F1 | **Lâmpada Elgin (Tuya):** "apaga a luz", "luz azul", "luz em 30%", rotina "às 23h diminui a luz" | P17 + `TUYA_ACCESS_ID` / `TUYA_ACCESS_SECRET` no `.env` da VM | [ ] |
| F2 | **Spotify (Premium):** "toca Racionais no PC", pausar, pular, volume, escolher onde toca | Criar app em developer.spotify.com (te guio) | [ ] |
| F3 | Tom de robozinho como padrão | P13 | [ ] |
| F4 | Plano B do ouvido: reconhecimento de voz da Azure (cota grátis) se a VM ficar lenta | Resultado do P16 | [ ] |
| F5 | Resumo da manhã ("Jarvis"): clima, agenda, e-mails, notícias | P4 | [ ] |
| F6 | Tablet na estante: Android com 4 GB, caixinha de conferência USB se o microfone não pegar da cama | Comprar | [ ] |

Ideias pra depois: alarme tocando com o app fechado (notificação do Android, precisa APK
novo), base de acessórios.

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
