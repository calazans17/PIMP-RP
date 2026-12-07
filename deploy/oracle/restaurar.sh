#!/usr/bin/env bash
# Restaura um backup feito no PC de casa (deploy/casa/backup.ps1) nesta VPS.
# Rode DEPOIS do instalar.sh:  ~/PIMP-RP/deploy/oracle/restaurar.sh ~/pimpolho-backup.tgz
set -euo pipefail
ARQUIVO="$(realpath "${1:?Uso: restaurar.sh caminho/do/pimpolho-backup.tgz}")"
KIT="$(cd "$(dirname "$0")" && pwd)"
cd "$KIT"
DOMINIO="$(grep '^DOMINIO=' .env | cut -d= -f2)"
export DOMINIO
sudo --preserve-env=DOMINIO docker compose stop core
sudo docker run --rm -v pimpolho_dados:/dados -v pimpolho_claude:/claude -v "$(dirname "$ARQUIVO"):/backup" alpine \
  sh -c "rm -rf /dados/* /claude/* /claude/.[!.]* 2>/dev/null; tar xzf /backup/$(basename "$ARQUIVO") -C /"
sudo --preserve-env=DOMINIO docker compose start core
echo "Restaurado. Apague o backup: rm $ARQUIVO"
