#!/usr/bin/env bash
# Puxa o main e, se o Core mudou, reconstrói e reinicia. O ligar-atualizacao.sh agenda isso
# (timer do sistema, como root) a cada 5 min. Rodar na mão: sudo ~/PIMP-RP/deploy/oracle/atualizar.sh [--forcar]
set -euo pipefail
DIR="$(cd "$(dirname "$0")/../.." && pwd)"
KIT="$DIR/deploy/oracle"
cd "$DIR"

# Uma atualização por vez (o timer pode disparar enquanto uma construção longa ainda roda).
# O --forcar (na mão) espera a vez em vez de desistir: senão, se o timer estivesse rodando,
# a reconstrução pedida não acontecia.
exec 9>/tmp/pimpolho-atualizar.lock
if [ "${1:-}" = "--forcar" ]; then flock 9; else flock -n 9 || exit 0; fi

# A pasta pode ser de outro usuário (clonada sem sudo, atualizada com sudo): o git recusaria.
export GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=safe.directory GIT_CONFIG_VALUE_0='*'
SUDO=""
if [ "$(id -u)" -ne 0 ]; then SUDO="sudo"; fi

antes="$(git rev-parse HEAD)"
if ! git pull -q --ff-only 2>/dev/null; then
  # Esta pasta é só do servidor (o .env fica fora do git): se algo local travar o pull,
  # alinha com o main do GitHub em vez de ficar parado pra sempre.
  echo "$(date -Is) pull travou; alinhando com o origin/main"
  git fetch -q origin main
  git reset -q --hard origin/main
fi
depois="$(git rev-parse HEAD)"
if [ "${1:-}" != "--forcar" ] && { [ "$antes" = "$depois" ] || git diff --quiet "$antes" "$depois" -- pimpolho-core deploy/oracle; }; then
  exit 0
fi
echo "$(date -Is) atualizando $antes -> $depois"
cd "$KIT"
DOMINIO="$(grep '^DOMINIO=' .env | cut -d= -f2)"
export DOMINIO
if [ -n "$SUDO" ]; then
  sudo --preserve-env=DOMINIO docker compose up -d --build
  sudo docker image prune -f >/dev/null
else
  docker compose up -d --build
  docker image prune -f >/dev/null
fi
echo "$(date -Is) pronto: $(git -C "$DIR" log -1 --format='%h %s')"
