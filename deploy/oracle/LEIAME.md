# Pimpolho na Oracle Cloud (grátis pra sempre)

Servidor seu, ligado 24h, sem dormir (o Render grátis dorme depois de 15 min),
com 4 núcleos ARM e 24 GB de memória. O Pimpolho fica mais rápido, a voz usa um
modelo melhor e as rotinas (ex: vagas toda manhã) rodam no horário certo.

## 1. Criar a conta e a máquina (uns 15 min, no navegador)

1. Crie a conta em <https://www.oracle.com/cloud/free/> (pede cartão só pra
   verificar; o plano Always Free não cobra). Região: **Brazil East (São Paulo)**.
2. Menu ☰ → **Compute → Instances → Create instance**.
   - **Image**: Canonical **Ubuntu 24.04**.
   - **Shape**: *Change shape* → **Ampere** → `VM.Standard.A1.Flex`, **4 OCPU** e **24 GB**
     (se der "out of capacity", tente 2 OCPU / 12 GB ou outro horário).
   - **Add SSH keys**: *Generate a key pair for me* → **Save private key** (guarde o arquivo `.key`).
   - **Create**. Espere ficar verde (Running) e copie o **Public IP address**.
3. Abra as portas 80 e 443: na página da instância, clique na **Subnet** →
   **Security Lists** → *Default Security List* → **Add Ingress Rules**:
   - Source CIDR `0.0.0.0/0`, IP Protocol TCP, Destination Port Range `80,443` → **Add**.

## 2. Entrar na máquina

No PowerShell (Windows) ou terminal:

```
ssh -i C:\caminho\da\chave.key ubuntu@IP_DA_MAQUINA
```

(Se reclamar de permissão da chave no Windows: botão direito no arquivo →
Propriedades → Segurança → deixe só o seu usuário com acesso.)

## 3. Instalar o Pimpolho (um comando)

```
curl -fsSL https://raw.githubusercontent.com/calazans17/PIMP-RP/main/deploy/oracle/instalar.sh | bash
```

Ele pede:

- **CLAUDE_CODE_OAUTH_TOKEN**: o token da sua assinatura (`claude setup-token`, começa com `sk-ant-oat01-`).
- **GH_TOKEN** (opcional): token do GitHub pro Pimpolho mexer em projetos (ver abaixo).

O que você digita não aparece na tela (é normal). No fim ele mostra uma linha assim:

```
/core wss://123-45-67-89.sslip.io/ws 3f9c...
```

Digite essa linha no chat do app. Pronto: o app passa a falar com o seu servidor.

## Token do GitHub (pra ele criar e melhorar projetos)

<https://github.com/settings/personal-access-tokens/new> → *Fine-grained token*:

- **Repository access**: *All repositories* (pra ele poder criar repositórios novos e
  mexer no PIMP-RP).
- **Permissions → Repository**: *Contents* Read and write, *Pull requests* Read and write,
  *Administration* Read and write (essa é só pra criar repositório novo).

Com ele, "Pimpolho, melhora tal coisa em você" vira um pull request no PIMP-RP pra você
revisar, e "cria um site pra X" vira um repositório privado novo. Nada entra no main sem você.

## E-mail (Gmail)

1. Ligue a verificação em duas etapas: <https://myaccount.google.com/signinoptions/twosv>.
2. Crie uma senha de app: <https://myaccount.google.com/apppasswords> (nome: Pimpolho).
   São 16 letras; ela só serve pro e-mail e dá pra apagar quando quiser.
3. O instalador pede o e-mail e essa senha. Se já instalou, ponha no `.env`:
   `Email__Address=voce@gmail.com` e `Email__AppPassword=abcdefghijklmnop`, depois
   `sudo docker compose up -d`.

Aí: "tem algo importante no meu e-mail?", "o fulano respondeu?", "manda um e-mail pra ana@x.com
dizendo que confirmo a reunião" (ele mostra o e-mail inteiro e você confirma antes de sair) e
rotinas tipo "todo dia às 8h me resume os e-mails da noite".

## Dia a dia

- **Atualizações**: a cada 15 min o servidor puxa o `main` e, se o Core mudou, reconstrói
  sozinho. Forçar agora: `~/PIMP-RP/deploy/oracle/atualizar.sh --forcar`.
- **Ver o que está acontecendo**: `cd ~/PIMP-RP/deploy/oracle && sudo docker compose logs -f core`
- **Trocar um token**: `nano ~/PIMP-RP/deploy/oracle/.env`, depois
  `cd ~/PIMP-RP/deploy/oracle && sudo docker compose up -d`.
- **Saúde**: abra `https://SEU-DOMINIO/health` no navegador.

Memória, rotinas, avisos e conversas ficam em volumes do Docker e sobrevivem a
atualizações e reinícios.
