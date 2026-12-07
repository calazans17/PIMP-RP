# Pimpolho no PC de casa (Windows 10/11)

Grátis, sem cartão e mais forte que servidor grátis. O celular acha o PC de
qualquer lugar (até do trabalho) por um endereço seguro do **Tailscale Funnel**.
O PC precisa ficar ligado, e depois de reiniciar precisa entrar no Windows
pro Docker abrir. Quando quiser ir pra uma VPS, o `backup.ps1` leva tudo junto.

Precisa: Windows 10/11, 8 GB de memória ou mais (16 é folgado), uns 15 GB livres.

## Instalar (uns 20-30 min na 1ª vez)

1. Abra o **PowerShell** (menu Iniciar → digite "PowerShell" → Enter).
2. Cole e dê Enter:
   ```
   irm https://raw.githubusercontent.com/calazans17/PIMP-RP/main/deploy/casa/instalar.ps1 | iex
   ```
3. Na 1ª vez ele instala **Docker Desktop, Git e Tailscale** (o Windows pergunta se
   pode; diga sim) e pede pra **reiniciar**. Depois de reiniciar:
   - abra o **Docker Desktop**, aceite os termos (pode pular o login) e espere
     aparecer **Engine running** embaixo, à esquerda;
   - rode o mesmo comando do passo 2 de novo.
4. Ele pede o **token da assinatura** (o `sk-ant-oat01-...` do `claude setup-token`) e,
   se quiser, o **token do GitHub**. O que você cola não aparece na tela; é normal.
5. O navegador abre pra entrar no **Tailscale** (conta Google serve). Se aparecer um
   link pra **habilitar o Funnel**, abra, aprove e volte pro PowerShell.
6. No fim aparece:
   ```
   /core wss://seu-pc.algo.ts.net/ws 3f9c...
   ```
   Digite essa linha no chat do app. Pronto.

O instalador também deixa o PC **sem dormir quando está na tomada** (senão o
Pimpolho dorme junto) e agenda a **atualização automática** a cada 30 min.

E mais duas coisas pra não pesar nos jogos:
- **Limite do Docker**: no máximo 4 GB de memória e 2 núcleos (arquivo `.wslconfig`).
- **Modo jogo**: quando a placa de vídeo fica ocupada por 1 minuto (jogo), o Pimpolho
  se pausa sozinho; 5 minutos depois de ela liberar, ele volta. Pausado, o app mostra
  "acordando..." e as rotinas esperam. O registro fica em `modo-jogo.log`.

Confira no Docker Desktop → Settings → General que **"Start Docker Desktop when you
sign in"** está marcado.

## E-mail (pelo conector do Gmail do Claude)

1. No claude.ai: **Configurações → Conectores → Gmail → Conectar**.
2. No PowerShell:
   ```
   cd $env:USERPROFILE\PIMP-RP\deploy\casa
   $linhas = @(Get-Content .env) -notmatch '^CLAUDE_CODE_OAUTH_TOKEN='
   $linhas += 'Pimpolho__Email=true'
   [IO.File]::WriteAllLines("$PWD\.env", $linhas)
   docker compose up -d
   docker compose exec -it core claude
   ```
3. Dentro do Claude: `/login`, entre com a conta da assinatura, cole o código, depois
   `/mcp` pra ver o Gmail na lista e `/exit`.
4. `docker compose restart core`.

## Dia a dia

- **Ver o que ele está fazendo**: Docker Desktop → Containers → pimpolho → core (Logs),
  ou `docker compose logs -f core` nesta pasta.
- **Atualizar agora**: `.\atualizar.ps1 -Forcar` nesta pasta.
- **Trocar um token**: edite o `.env` desta pasta (Bloco de Notas) e rode `docker compose up -d`.
- **Levar pra uma VPS**: `.\backup.ps1` gera `pimpolho-backup.tgz` (memória, rotinas,
  login); na VPS, depois do `instalar.sh`, rode `restaurar.sh pimpolho-backup.tgz`
  (ver `deploy/oracle/LEIAME.md`). O backup tem seu login: trate como senha.
