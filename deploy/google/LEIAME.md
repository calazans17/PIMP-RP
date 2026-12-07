# Pimpolho no Google Cloud (máquina grátis e2-micro)

Servidor ligado 24h, sem dormir, de graça dentro do nível gratuito do Google.
É apertado (1 GB de memória, CPU fraca): a conversa fica parecida com o Render,
mas sem o "acordando..." e com as rotinas no horário certo. O instalador cria
3 GB de memória extra no disco (swap) e usa o modelo de voz leve.

**Pra não pagar nada**, siga os valores abaixo à risca: região dos EUA, máquina
`e2-micro`, disco **Standard** de até 30 GB. Qualquer outra escolha sai do grátis.

## 1. Conta e projeto (uns 5 min)

1. Entre em <https://console.cloud.google.com> com sua conta Google.
2. Aceite os termos e ative o **período de teste / faturamento** (pede o cartão;
   o nível grátis do e2-micro não cobra).
3. No topo, **Selecionar projeto → Novo projeto** → nome `pimpolho` → **Criar**.

## 2. Alerta de gasto (2 min — sua garantia)

Menu ☰ → **Faturamento → Orçamentos e alertas → Criar orçamento**:
- Nome `pimpolho`, valor **R$ 1** (ou US$ 1), alertas em 50%, 90% e 100%.
- Qualquer centavo cobrado, chega e-mail.

## 3. Criar a máquina (uns 5 min)

Menu ☰ → **Compute Engine → Instâncias de VM** (se pedir, **Ativar** a API e espere) →
**Criar instância**:

| Campo | Valor |
|---|---|
| Nome | `pimpolho` |
| Região | **us-central1 (Iowa)** (ou us-east1 / us-west1; só essas são grátis) |
| Zona | qualquer uma |
| Série / Tipo de máquina | **E2** → **e2-micro** (2 vCPU compartilhadas, 1 GB) |
| Disco de inicialização → **Mudar** | **Ubuntu**, versão **Ubuntu 24.04 LTS (x86/64)**; tipo **Disco permanente padrão (Standard)**; tamanho **30 GB** |
| Firewall | marque **Permitir tráfego HTTP** e **Permitir tráfego HTTPS** |

**Criar**. Espere o ✅ verde.

> O resumo à direita pode mostrar um preço mensal estimado: é o preço "cheio";
> o desconto do nível grátis entra na fatura. O alerta do passo 2 confirma que ficou em zero.

**IP fixo** (senão o endereço muda se a máquina reiniciar): Menu ☰ →
**Rede VPC → Endereços IP** → na linha da `pimpolho`, **⋮ → Promover para endereço IP estático**
→ nome `pimpolho` → **Reservar**. (Grátis enquanto estiver ligado à máquina rodando.)

## 4. Instalar o Pimpolho (um comando, uns 20-30 min)

Na lista de VMs, clique em **SSH** na linha da `pimpolho` (abre um terminal no navegador;
aceite **Autorizar**). Cole e dê Enter:

```
curl -fsSL https://raw.githubusercontent.com/calazans17/PIMP-RP/main/deploy/oracle/instalar.sh | bash
```

Ele pede:
- **CLAUDE_CODE_OAUTH_TOKEN**: o token da assinatura (`sk-ant-oat01-...`).
- **GH_TOKEN**: o token do GitHub (pra ele se desenvolver). Enter pula.

O que você cola não aparece na tela (é normal). A primeira montagem demora (máquina fraca);
pode deixar a aba aberta e ir fazer outra coisa. No fim aparece:

```
/core wss://34-123-45-67.sslip.io/ws 3f9c...
```

Digite essa linha no chat do app. Pronto.

## Voz com emoção (Google Chirp 3 HD, grátis até 1 milhão de letras/mês)

A voz padrão (Piper) é limitada. A do Google é natural e expressiva:

1. No mesmo projeto `pimpolho`: <https://console.cloud.google.com/apis/library/texttospeech.googleapis.com> → **Ativar**.
2. <https://console.cloud.google.com/apis/credentials> → **Criar credenciais → Chave de API**.
   Em **Editar chave → Restrições de API**, marque só **Cloud Text-to-Speech API** e salve.
3. Coloque a chave **no servidor**, nunca na conversa:
   - Render: **Environment → Add** `GOOGLE_TTS_KEY` = a chave → **Save**.
   - Máquina do Google: o instalador pergunta. Se já instalou: `nano ~/PIMP-RP/deploy/oracle/.env`,
     adicione `GOOGLE_TTS_KEY=a-chave` e rode `cd ~/PIMP-RP/deploy/oracle && sudo docker compose up -d`.
4. Pra trocar de voz, `Speech__GoogleVoice=pt-BR-Chirp3-HD-NOME` (padrão `Puck`; outras: `Achird`,
   `Fenrir`, `Orus`, `Charon`, `Zephyr`, `Aoede`...). Se a chave falhar ou a cota acabar, ele volta pro Piper sozinho.

Confira em `/health`: `"voz_motor": "google"`.

## Dia a dia

- **Ver se está vivo**: `https://SEU-ENDERECO.sslip.io/health` no navegador.
- **Ver o que ele está fazendo**: botão SSH → `sudo docker compose -f ~/PIMP-RP/deploy/oracle/docker-compose.yml logs -f core`.
- **Atualiza sozinho**: a cada 15 min ele puxa o main; se o cérebro mudou, reconstrói (a máquina
  fica uns minutos mais lenta nessa hora).
- **Internet de saída grátis**: 1 GB/mês (cada fala com voz gasta ~80 KB → ~10 mil falas).
  Se um dia passar, o alerta avisa e o custo é de centavos.
- **Desligar de vez**: Instâncias de VM → ⋮ → **Excluir**, e solte o IP estático
  (Rede VPC → Endereços IP → **Liberar**): IP reservado sem máquina é cobrado.
