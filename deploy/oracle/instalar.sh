#!/usr/bin/env bash
# Instala o Pimpolho Core no servidor (Ubuntu: Google Cloud, Oracle, qualquer VPS; ARM ou x86).
# Rode uma vez, logado por SSH:
#   curl -fsSL https://raw.githubusercontent.com/calazans17/PIMP-RP/main/deploy/oracle/instalar.sh | bash
# Ele pede os tokens (digitados não aparecem na tela) e no fim mostra o endereço e a senha pro app.
set -euo pipefail

REPO_URL="https://github.com/calazans17/PIMP-RP.git"
DIR="$HOME/PIMP-RP"
KIT="$DIR/deploy/oracle"

# Máquina pequena (ex: e2-micro grátis do Google, 1 GB): sem memória extra no
# disco (swap) a construção do Docker trava por falta de memória.
MEM_MB=$(awk '/MemTotal/ {print int($2/1024)}' /proc/meminfo)
if [ "$MEM_MB" -lt 2500 ] && ! swapon --show | grep -q .; then
  echo "==> Máquina com ${MEM_MB} MB: criando 3 GB de memória extra no disco (swap)..."
  sudo fallocate -l 3G /swapfile || sudo dd if=/dev/zero of=/swapfile bs=1M count=3072
  sudo chmod 600 /swapfile
  sudo mkswap /swapfile >/dev/null
  sudo swapon /swapfile
  grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab >/dev/null
  echo 'vm.swappiness=20' | sudo tee /etc/sysctl.d/99-pimpolho.conf >/dev/null
  sudo sysctl -q -p /etc/sysctl.d/99-pimpolho.conf || true
fi

echo "==> Instalando Docker e git..."
export DEBIAN_FRONTEND=noninteractive
sudo -E apt-get update -qq
sudo -E apt-get install -y -qq docker.io git curl openssl iptables-persistent cron
sudo -E apt-get install -y -qq docker-compose-v2 || sudo -E apt-get install -y -qq docker-compose-plugin
sudo systemctl enable --now docker

echo "==> Abrindo as portas 80 e 443 no firewall do Ubuntu..."
# Na Oracle a lista INPUT já vem com regras (entra na posição 5, antes do REJECT); na Azure
# ela vem vazia e a posição 5 não existe: aí entra no começo.
for port in 80 443; do
  sudo iptables -C INPUT -p tcp --dport "$port" -j ACCEPT 2>/dev/null || \
    sudo iptables -I INPUT 5 -p tcp -m state --state NEW --dport "$port" -j ACCEPT 2>/dev/null || \
    sudo iptables -I INPUT 1 -p tcp -m state --state NEW --dport "$port" -j ACCEPT
done
sudo netfilter-persistent save >/dev/null 2>&1 || true

echo "==> Baixando o código..."
if [ -d "$DIR/.git" ]; then git -C "$DIR" pull -q; else git clone -q "$REPO_URL" "$DIR"; fi

cd "$KIT"
if [ ! -f .env ]; then
  echo
  echo "Cole o token da assinatura (o do 'claude setup-token', começa com sk-ant-oat01-)."
  read -rsp "CLAUDE_CODE_OAUTH_TOKEN: " CLAUDE_TOKEN </dev/tty; echo
  echo "Cole o token do GitHub (pro Pimpolho mexer em projetos). Enter pra pular."
  read -rsp "GH_TOKEN: " GH </dev/tty; echo
  echo "Cole a chave da voz da Azure (Speech, CHAVE 1 do portal; voz da Thalita). Enter pra pular."
  read -rsp "AZURE_SPEECH_KEY: " AZURE </dev/tty; echo
  if [ -n "$AZURE" ]; then
    read -rp "Região do Speech [brazilsouth]: " AZURE_REGIAO </dev/tty
    AZURE_REGIAO="${AZURE_REGIAO:-brazilsouth}"
    VOZ=""
  else
    echo "Cole a chave da voz do Google (Text-to-Speech, voz com emoção). Enter pra pular."
    read -rsp "GOOGLE_TTS_KEY: " VOZ </dev/tty; echo
  fi
  IP="$(curl -fsS https://api.ipify.org || curl -fsS https://ifconfig.me)"
  SENHA="$(openssl rand -hex 16)"
  umask 077
  {
    echo "CLAUDE_CODE_OAUTH_TOKEN=$CLAUDE_TOKEN"
    echo "PIMPOLHO__TOKEN=$SENHA"
    [ -n "$GH" ] && echo "GH_TOKEN=$GH"
    [ -n "$VOZ" ] && echo "GOOGLE_TTS_KEY=$VOZ"
    if [ -n "$AZURE" ]; then echo "AZURE_SPEECH_KEY=$AZURE"; echo "AZURE_SPEECH_REGION=$AZURE_REGIAO"; fi
    echo "DOMINIO=${IP//./-}.sslip.io"
    # Pouca memória: modelo de voz (ouvido) leve.
    if [ "$MEM_MB" -lt 2500 ]; then echo "SPEECH_MODEL=tiny"; fi
  } > .env
fi

DOMINIO="$(grep '^DOMINIO=' .env | cut -d= -f2)"
export DOMINIO
echo "==> Construindo e subindo (a 1ª vez demora uns 5-10 minutos; numa máquina pequena, até uns 30)..."
sudo --preserve-env=DOMINIO docker compose up -d --build

echo "==> Ligando a atualização automática (a cada 5 min puxa o main e reconstrói se mudou)..."
chmod +x "$KIT/atualizar.sh" "$KIT/ligar-atualizacao.sh"
# Timer do sistema, como root (o cron do usuário parava quando a pasta ficava do root).
# A construção de cima já subiu tudo: só liga o timer.
sudo bash "$KIT/ligar-atualizacao.sh" --sem-atualizar

echo "==> Esperando ficar pronto..."
for _ in $(seq 1 60); do
  if curl -fsS "https://$DOMINIO/health" >/dev/null 2>&1; then break; fi
  sleep 5
done
curl -fsS "https://$DOMINIO/health" && echo || echo "(ainda subindo; veja: sudo docker compose -f $KIT/docker-compose.yml logs -f)"

SENHA="$(grep '^PIMPOLHO__TOKEN=' .env | cut -d= -f2)"
echo
echo "======================================================"
echo " Pronto! No chat do app, digite:"
echo "   /core wss://$DOMINIO/ws $SENHA"
echo "======================================================"
