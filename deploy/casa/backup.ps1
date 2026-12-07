# Copia tudo que o Pimpolho sabe (memória, rotinas, avisos, projetos, login do Claude)
# pra um arquivo pimpolho-backup.tgz nesta pasta. Pra levar pra uma VPS:
#   1. .\backup.ps1
#   2. scp .\pimpolho-backup.tgz ubuntu@IP:~/
#   3. Na VPS: ~/PIMP-RP/deploy/oracle/restaurar.sh ~/pimpolho-backup.tgz

$Kit = $PSScriptRoot
Push-Location $Kit
docker compose stop core
docker run --rm -v pimpolho_dados:/dados -v pimpolho_claude:/claude -v "${Kit}:/backup" alpine `
    tar czf /backup/pimpolho-backup.tgz -C / dados claude
docker compose start core
Pop-Location
Write-Host "Backup em $(Join-Path $Kit 'pimpolho-backup.tgz')" -ForegroundColor Green
Write-Host 'Atenção: ele tem o login do Claude. Guarde como senha e apague depois de restaurar.'
