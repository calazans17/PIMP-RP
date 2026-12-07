# Relatório de testes do Pimpolho — 07/12/2026

Como usar: baixe, preencha (marque `[x]` e escreva em **Resultado**), e me mande de
volta (pode colar o texto no chat ou mandar prints). Onde aparecer dado de cartão ou
documento num print, cubra antes.

Legenda: ✅ funcionou · ⚠️ funcionou com problema · ❌ não funcionou · ⏭️ não testei

---

## 0. Pendências (o que está com você e por quê)

| # | Pendência | Pra quê | Status |
|---|-----------|---------|--------|
| P1 | Instalar o APK **uma última vez** (build do GitHub Actions "APK" mais recente) | É o APK que traz o sistema de atualização; depois disso as mudanças chegam pelo botão **Atualizar**, sem reinstalar | [x] feito (v22 → v24) |
| P2 | Mandar o `/health` (abrir `https://pimpolho-core.onrender.com/health` no navegador e copiar o trecho `tempos_ms`) | Ver onde está a lentidão: ouvir, cérebro ou voz | [ ] |
| P3 | Instalar o Core no PC de casa (`deploy/casa/LEIAME.md`) | Servidor 24h grátis, mais rápido que o Render e sem dormir | [ ] |
| P4 | E-mail: conectar o Gmail no claude.ai e fazer o `/login` no PC de casa (passo "E-mail" do LEIAME) | O conector do Gmail só funciona com login, não com o token | [ ] (depende do P3) |
| P5 | (Opcional) Token do GitHub no servidor | Pro agente de projetos criar/alterar repositórios | [ ] |
| P6 | Me passar repositório/linguagem do **inventário** e do **robô Shopee** | Pra eu ver como rodar junto no mesmo PC/servidor | [ ] |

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
