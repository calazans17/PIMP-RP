#!/usr/bin/env bash
# Liga a atualização automática: um timer do sistema (systemd) roda o atualizar.sh como root
# a cada 5 minutos. Substitui o antigo agendamento do cron, que rodava como o usuário e parava
# quando a pasta ficava do root. Rodar uma vez: sudo bash ~/PIMP-RP/deploy/oracle/ligar-atualizacao.sh
# (--sem-atualizar: só liga o timer, sem a reconstrução na hora; o instalar.sh usa assim).
set -euo pipefail
if [ "$(id -u)" -ne 0 ]; then exec sudo bash "$0" "$@"; fi
KIT="$(cd "$(dirname "$0")" && pwd)"
chmod +x "$KIT/atualizar.sh"

cat > /etc/systemd/system/pimpolho-atualizar.service <<UNIT
[Unit]
Description=Pimpolho: puxa o main e reconstrói se o Core mudou
After=network-online.target docker.service
Wants=network-online.target

[Service]
Type=oneshot
ExecStart=$KIT/atualizar.sh
StandardOutput=append:/var/log/pimpolho-atualizar.log
StandardError=append:/var/log/pimpolho-atualizar.log
UNIT

cat > /etc/systemd/system/pimpolho-atualizar.timer <<UNIT
[Unit]
Description=Pimpolho: atualização automática a cada 5 minutos

[Timer]
OnBootSec=2min
OnUnitActiveSec=5min
Persistent=true

[Install]
WantedBy=timers.target
UNIT

systemctl daemon-reload
systemctl enable --now pimpolho-atualizar.timer >/dev/null

# Tira o agendamento antigo (cron) de todo mundo, pra não rodarem dois.
for usuario in root ${SUDO_USER:-}; do
  if crontab -u "$usuario" -l >/dev/null 2>&1; then
    crontab -u "$usuario" -l | grep -v 'deploy/oracle/atualizar.sh' | crontab -u "$usuario" - || true
  fi
done

if [ "${1:-}" != "--sem-atualizar" ]; then
  echo "==> Atualizando agora (pode levar alguns minutos)..."
  "$KIT/atualizar.sh" --forcar
fi
echo
echo "Pronto! A atualização automática tá ligada (a cada 5 min)."
echo "Próxima: $(systemctl list-timers pimpolho-atualizar.timer --no-legend | awk '{print $1, $2, $3}')"
echo "Histórico: sudo tail -20 /var/log/pimpolho-atualizar.log"
