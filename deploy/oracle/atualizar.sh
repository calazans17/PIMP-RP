#!/usr/bin/env bash
# Puxa o main e, se o Core mudou, reconstrói e reinicia. O instalar.sh agenda isso a cada 15 min.
# Rodar na mão: ~/PIMP-RP/deploy/oracle/atualizar.sh [--forcar]
set -euo pipefail
DIR="$(cd "$(dirname "$0")/../.." && pwd)"
KIT="$DIR/deploy/oracle"
cd "$DIR"
antes="$(git rev-parse HEAD)"
git pull -q --ff-only
depois="$(git rev-parse HEAD)"
if [ "${1:-}" != "--forcar" ] && { [ "$antes" = "$depois" ] || git diff --quiet "$antes" "$depois" -- pimpolho-core deploy/oracle; }; then
  exit 0
fi
echo "$(date -Is) atualizando $antes -> $depois"
cd "$KIT"
DOMINIO="$(grep '^DOMINIO=' .env | cut -d= -f2)"
export DOMINIO
sudo --preserve-env=DOMINIO docker compose up -d --build
sudo docker image prune -f >/dev/null
