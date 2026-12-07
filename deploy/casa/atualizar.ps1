# Puxa o main e, se o Core mudou, reconstrói e reinicia o Pimpolho.
# O instalar.ps1 agenda isto a cada 30 min. Na mão: .\atualizar.ps1 -Forcar
param([switch]$Forcar)

$Kit = $PSScriptRoot
$Dir = Resolve-Path (Join-Path $Kit '..\..')
$log = Join-Path $Kit 'atualizar.log'

if (Test-Path (Join-Path $Kit 'pausado-jogo.flag')) { exit 0 }  # modo jogo: atualiza depois

docker info *> $null
if ($LASTEXITCODE -ne 0) { exit 0 }  # Docker ainda não abriu (PC acabou de ligar)

# Compara com a última versão que CONSTRUIU de verdade (não só com a que baixou): se um
# build falhar (internet caiu no meio), a próxima rodada tenta de novo em vez de desistir.
$marca = Join-Path $Kit 'construido.txt'
git -C $Dir pull -q --ff-only
$depois = git -C $Dir rev-parse HEAD
$antes = if (Test-Path $marca) { (Get-Content $marca -Raw).Trim() } else { '' }
$mudou = $antes -ne $depois -and (-not $antes -or (git -C $Dir diff --name-only $antes $depois -- pimpolho-core deploy/casa))
if (-not $Forcar -and -not $mudou) { exit 0 }

"$(Get-Date -Format s) atualizando $antes -> $depois" | Add-Content $log
Push-Location $Kit
docker compose up -d --build *>> $log
if ($LASTEXITCODE -eq 0) { $depois | Set-Content $marca } else { "$(Get-Date -Format s) build falhou, tento de novo na próxima" | Add-Content $log }
docker image prune -f *> $null
Pop-Location
