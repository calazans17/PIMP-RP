# Pimpolho numa VPS Linux (Oracle Cloud, Hostinger, Contabo...)

Os passos 2 e 3 servem pra qualquer VPS com Ubuntu. **Azure for Students (grátis)**: ver `deploy/azure/LEIAME.md`. **Google Cloud grátis**: ver `deploy/google/LEIAME.md`. A Oracle grátis exige conta
corporativa (CNPJ) no Brasil; sem isso, uma VPS paga barata funciona igual.
Veio do PC de casa? Depois do passo 3: `~/PIMP-RP/deploy/oracle/restaurar.sh ~/pimpolho-backup.tgz`.

## Oracle Cloud (grátis pra sempre)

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

## E-mail (pelo próprio Claude, com o conector do Gmail)

O Pimpolho usa o conector do Gmail que você liga no claude.ai. Nenhuma senha
do Google fica no servidor. Pra isso o Claude Code do servidor precisa estar
logado com a sua conta (o token do `setup-token` não carrega conectores):

1. No claude.ai: **Configurações → Conectores → Gmail → Conectar** (se ainda não estiver).
2. Na VM, tire o token e ligue o e-mail:
   ```
   cd ~/PIMP-RP/deploy/oracle
   sed -i '/^CLAUDE_CODE_OAUTH_TOKEN=/d' .env
   echo "Pimpolho__Email=true" >> .env
   sudo docker compose up -d
   ```
3. Faça o login uma vez, dentro do container:
   ```
   sudo docker compose exec -it core claude
   ```
   Digite `/login`, escolha a conta da assinatura (Claude Pro/Max), abra o link no
   navegador e cole o código de volta. Depois `/mcp` mostra o Gmail na lista; confira
   os nomes das ferramentas (devem começar com `mcp__claude_ai_Gmail__`). Saia com `/exit`.
   O login fica guardado no volume e sobrevive a atualizações.
4. `sudo docker compose restart core` e pronto.

Aí: "tem algo importante no meu e-mail?", "o fulano respondeu?", "manda um e-mail pra
ana@x.com dizendo que confirmo a reunião" e rotinas tipo "todo dia às 8h me resume os
e-mails da noite". Ler é livre; **enviar só depois de você confirmar o e-mail inteiro
na tela** (a conversa nem tem a ferramenta de envio). Se os nomes das ferramentas forem
outros, ajuste `Pimpolho__EmailReadTools` e `Pimpolho__EmailSendTool` no `.env`.

## Dia a dia

- **Atualizações**: a cada 5 min o servidor puxa o `main` e, se o Core mudou, reconstrói
  sozinho (timer do sistema, como root). Forçar agora: `sudo ~/PIMP-RP/deploy/oracle/atualizar.sh --forcar`.
  Histórico: `sudo tail -20 /var/log/pimpolho-atualizar.log`.
  Máquina instalada antes de dez/2026 (usava o cron, que parava quando a pasta ficava do root):
  rode uma vez `sudo bash ~/PIMP-RP/deploy/oracle/ligar-atualizacao.sh`.
- **Ver o que está acontecendo**: `cd ~/PIMP-RP/deploy/oracle && sudo docker compose logs -f core`
- **Trocar um token**: `nano ~/PIMP-RP/deploy/oracle/.env`, depois
  `cd ~/PIMP-RP/deploy/oracle && sudo docker compose up -d`.
- **Saúde**: abra `https://SEU-DOMINIO/health` no navegador.

Memória, rotinas, avisos e conversas ficam em volumes do Docker e sobrevivem a
atualizações e reinícios.
