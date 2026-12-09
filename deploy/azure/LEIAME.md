# Pimpolho na Azure (Azure for Students, máquina B1s grátis)

Servidor ligado 24h, sem dormir (adeus "acordando a nuvem..."), dentro do que o plano
de estudante dá de graça: **750 horas por mês de uma B1s Linux** (dá o mês inteiro).
A voz da Thalita vem do Speech (Free F0), então a máquina pequena (1 processador, 1 GB)
dá conta: o instalador cria memória extra no disco (swap) e usa o ouvido leve.

**Pra não gastar crédito**, siga os valores abaixo à risca (tamanho **B1s**, disco
**64 GB Premium SSD**, desligamento automático **desligado**).

## 1. Alerta de gasto (2 min — sua garantia)

Portal (<https://portal.azure.com>) → busque **Orçamentos** (Gerenciamento de Custos) →
**+ Adicionar** → escopo **Azure for Students** → nome `pimpolho`, valor **5** (US$),
alertas em 50% e 100% com teu e-mail. Se algo começar a gastar crédito, chega aviso.

## 2. Criar a máquina (uns 10 min)

Busque **Máquinas virtuais** → **+ Criar** → **Máquina virtual do Azure**.

**Básico**

| Campo | Valor |
|---|---|
| Assinatura | Azure for Students |
| Grupo de recursos | `pimpolho` (o mesmo da voz) |
| Nome da máquina virtual | `pimpolho` |
| Região | **(South America) Brazil South**. Se der erro de política/cota, use **East US 2** |
| Opções de disponibilidade | Nenhuma redundância de infraestrutura necessária |
| Tipo de segurança | Padrão |
| Imagem | **Ubuntu Server 24.04 LTS - x64 Gen2** |
| Tamanho | **Standard_B1s** (1 vcpu, 1 GiB) — tem a etiqueta de serviço gratuito. Se não aparecer: "Ver todos os tamanhos" e busque B1s |
| Tipo de autenticação | **Senha** |
| Nome de usuário | `pimpolho` |
| Senha | uma senha forte só pra isso (anote num lugar seguro) |
| Portas de entrada públicas | Permitir as selecionadas: **SSH (22), HTTP (80), HTTPS (443)** |

**Discos**: Tamanho do disco do SO → **64 GiB (P6)**; tipo **SSD Premium**
(é o disco que o plano grátis cobre). Marque **Excluir com a VM**.

**Rede**: deixe o padrão (cria IP público). Marque **Excluir IP público e NIC quando a VM for excluída**.

**Gerenciamento**: **Desligamento automático → desmarcado** (senão ele desliga toda noite).

**Monitoramento**: Diagnóstico de inicialização → **Desabilitar**.

**Revisar + criar** → confira **B1s** → **Criar**. Quando terminar: **Ir para o recurso** e
copie o **Endereço IP público**.

## 3. Entrar na máquina

No PowerShell do Windows:

```
ssh pimpolho@IP_DA_MAQUINA
```

Responda `yes` na primeira vez e digite a senha (não aparece na tela, é normal).

## 4. Instalar o Pimpolho (um comando, uns 20-30 min na primeira vez)

```
curl -fsSL https://raw.githubusercontent.com/calazans17/PIMP-RP/main/deploy/oracle/instalar.sh | bash
```

Ele pede (o que você cola não aparece na tela):

- **CLAUDE_CODE_OAUTH_TOKEN**: o token da assinatura (`sk-ant-oat01-...`, o mesmo do Render/PC).
- **GH_TOKEN**: o token do GitHub (pra ele se desenvolver). Enter pula.
- **AZURE_SPEECH_KEY**: a CHAVE 1 do Speech (portal → `pimpolho-voz` → Chaves e Ponto de
  Extremidade → botão copiar). Região: Enter (`brazilsouth`).

No fim aparece a linha `/core wss://....sslip.io/ws SENHA`. Digite **no chat do app**
(não mande essa linha pra ninguém: tem a senha). Em `https://....sslip.io/health` tem que
aparecer `voz_motor: "azure"`.

## 5. Dia a dia

Igual ao `deploy/oracle/LEIAME.md` (mesmo kit): atualiza sozinho a cada 15 min a partir do
`main`; logs com `cd ~/PIMP-RP/deploy/oracle && sudo docker compose logs -f core`; trocar
um token editando o `.env` dessa pasta e `sudo docker compose up -d`. E-mail e agenda: seção
"E-mail" do `deploy/oracle/LEIAME.md` (login do Claude dentro do container).

Com a máquina da Azure no ar, o Render pode ser **suspenso** (painel do Render → serviço →
Settings → Suspend). O PC de casa vira a reserva: `/reserva wss://pc-....ts.net/ws SENHA_DO_PC`.
