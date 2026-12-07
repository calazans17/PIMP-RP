# Puxa o main e, se o Core mudou, reconstrói e reinicia o Pimpolho.
# O instalar.ps1 agenda isto a cada 30 min. Na mão: .\atualizar.ps1 -Forcar
param([switch]$Forcar)

$Kit = $PSScriptRoot
$Dir = Resolve-Path (Join-Path $Kit '..\..')
$log = Join-Path $Kit 'atualizar.log'

if (Test-Path (Join-Path $Kit 'pausado-jogo.flag')) { exit 0 }  # modo jogo: atualiza depois

docker info *> $null
if ($LASTEXITCODE -ne 0) { exit 0 }  # Docker ainda não abriu (PC acabou de ligar)

$antes = git -C $Dir rev-parse HEAD
git -C $Dir pull -q --ff-only
$depois = git -C $Dir rev-parse HEAD
$mudou = $antes -ne $depois -and (git -C $Dir diff --name-only $antes $depois -- pimpolho-core deploy/casa)
if (-not $Forcar -and -not $mudou) { exit 0 }

"$(Get-Date -Format s) atualizando $antes -> $depois" | Add-Content $log
Push-Location $Kit
docker compose up -d --build *>> $log
docker image prune -f *> $null
Pop-Location
