#!/usr/bin/env bash
# Instala o Pimpolho Core no servidor (Ubuntu da Oracle Cloud, ARM ou x86).
# Rode uma vez, logado por SSH:
#   curl -fsSL https://raw.githubusercontent.com/calazans17/PIMP-RP/main/deploy/oracle/instalar.sh | bash
# Ele pede os tokens (digitados não aparecem na tela) e no fim mostra o endereço e a senha pro app.
set -euo pipefail

REPO_URL="https://github.com/calazans17/PIMP-RP.git"
DIR="$HOME/PIMP-RP"
KIT="$DIR/deploy/oracle"

echo "==> Instalando Docker e git..."
export DEBIAN_FRONTEND=noninteractive
sudo -E apt-get update -qq
sudo -E apt-get install -y -qq docker.io git curl openssl iptables-persistent cron
sudo -E apt-get install -y -qq docker-compose-v2 || sudo -E apt-get install -y -qq docker-compose-plugin
sudo systemctl enable --now docker

echo "==> Abrindo as portas 80 e 443 no firewall do Ubuntu..."
for port in 80 443; do
  sudo iptables -C INPUT -p tcp --dport "$port" -j ACCEPT 2>/dev/null || \
    sudo iptables -I INPUT 5 -p tcp -m state --state NEW --dport "$port" -j ACCEPT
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
  echo "Seu Gmail (pro Pimpolho ler e enviar e-mail). Enter pra pular."
  read -rp "Email: " EMAIL </dev/tty
  if [ -n "$EMAIL" ]; then
    echo "Senha de app do Google (myaccount.google.com/apppasswords), não a senha normal."
    read -rsp "Senha de app: " EMAIL_SENHA </dev/tty; echo
  fi
  IP="$(curl -fsS https://api.ipify.org || curl -fsS https://ifconfig.me)"
  SENHA="$(openssl rand -hex 16)"
  umask 077
  {
    echo "CLAUDE_CODE_OAUTH_TOKEN=$CLAUDE_TOKEN"
    echo "PIMPOLHO__TOKEN=$SENHA"
    [ -n "$GH" ] && echo "GH_TOKEN=$GH"
    [ -n "$EMAIL" ] && echo "Email__Address=$EMAIL" && echo "Email__AppPassword=${EMAIL_SENHA// /}"
    echo "DOMINIO=${IP//./-}.sslip.io"
  } > .env
fi

DOMINIO="$(grep '^DOMINIO=' .env | cut -d= -f2)"
export DOMINIO
echo "==> Construindo e subindo (a 1ª vez demora uns 5-10 minutos)..."
sudo --preserve-env=DOMINIO docker compose up -d --build

echo "==> Ligando a atualização automática (a cada 15 min puxa o main e reconstrói se mudou)..."
chmod +x "$KIT/atualizar.sh"
( crontab -l 2>/dev/null | grep -v 'deploy/oracle/atualizar.sh'; \
  echo "*/15 * * * * $KIT/atualizar.sh >> $HOME/pimpolho-atualizar.log 2>&1" ) | crontab -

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
