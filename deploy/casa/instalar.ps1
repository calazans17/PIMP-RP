# Instala o Pimpolho Core no PC de casa (Windows 10/11).
# No PowerShell (não precisa ser administrador; o Windows pede permissão quando precisar):
#   irm https://raw.githubusercontent.com/calazans17/PIMP-RP/main/deploy/casa/instalar.ps1 | iex
# Na 1a vez ele instala Docker Desktop, Git e Tailscale e pede pra reiniciar o PC:
# reinicie, abra o Docker Desktop uma vez e rode o mesmo comando de novo.
# No fim ele mostra a linha /core pra digitar no app.

$ErrorActionPreference = 'Stop'
$RepoUrl = 'https://github.com/calazans17/PIMP-RP.git'
$Dir = Join-Path $env:USERPROFILE 'PIMP-RP'
$Kit = Join-Path $Dir 'deploy\casa'

# No Windows PowerShell 5.1, programa que escreve no stderr com a saída redirecionada vira
# erro fatal quando ErrorActionPreference = Stop. Quiet roda calado e só diz se deu certo.
function Quiet([scriptblock]$block) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $block *> $null } catch { }
    $ErrorActionPreference = $prev
    return $LASTEXITCODE -eq 0
}
function Has($cmd) { [bool](Get-Command $cmd -ErrorAction SilentlyContinue) }
function Refresh-Path {
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' +
                [Environment]::GetEnvironmentVariable('Path', 'User')
}
function Install($id, $name) {
    Write-Host "==> Instalando $name..." -ForegroundColor Cyan
    winget install -e --id $id --accept-source-agreements --accept-package-agreements --silent
    Refresh-Path
}
function Plain($secure) {
    [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
}

# --- 1. Programas ----------------------------------------------------------------
$restart = $false
if (-not (Has git)) { Install 'Git.Git' 'Git' }
if (-not (Has tailscale)) {
    Install 'Tailscale.Tailscale' 'Tailscale'
    $ts = Join-Path $env:ProgramFiles 'Tailscale'
    if (-not (Has tailscale) -and (Test-Path $ts)) { $env:Path += ";$ts" }
}
if (-not (Has docker)) {
    Install 'Docker.DockerDesktop' 'Docker Desktop'
    $restart = $true
}

# Limite da máquina virtual do Docker (WSL2): sem isso ela pode pegar metade da RAM
# e demora a devolver. 4 GB / 2 núcleos sobram pro Pimpolho e deixam o resto pros jogos.
$wslconfig = Join-Path $env:USERPROFILE '.wslconfig'
if (-not (Test-Path $wslconfig)) {
    [IO.File]::WriteAllLines($wslconfig, @(
        '[wsl2]', 'memory=4GB', 'processors=2', '', '[experimental]', 'autoMemoryReclaim=gradual'))
    Write-Host '==> Limite do Docker: 4 GB de memória e 2 núcleos (vale depois de reiniciar).' -ForegroundColor Cyan
} elseif (-not (Select-String -Path $wslconfig -Pattern '^\s*memory\s*=' -Quiet)) {
    Write-Host "Você já tem um $wslconfig sem limite de memória; adicione 'memory=4GB' na seção [wsl2]." -ForegroundColor Yellow
}
if ($restart) {
    Write-Host ''
    Write-Host 'Docker Desktop instalado. Agora:' -ForegroundColor Yellow
    Write-Host '  1. Reinicie o PC.'
    Write-Host '  2. Abra o Docker Desktop, aceite os termos e espere aparecer "Engine running".'
    Write-Host '  3. Rode este mesmo comando de novo.'
    return
}

if (-not (Quiet { docker info })) {
    Write-Host '==> Abrindo o Docker Desktop...' -ForegroundColor Cyan
    Start-Process (Join-Path $env:ProgramFiles 'Docker\Docker\Docker Desktop.exe')
    $ready = $false
    for ($i = 0; $i -lt 60 -and -not $ready; $i++) {
        Start-Sleep 5
        $ready = Quiet { docker info }
    }
    if (-not $ready) { throw 'O Docker Desktop não ficou pronto. Abra ele, espere "Engine running" e rode de novo.' }
}

# --- 2. Código -------------------------------------------------------------------
Write-Host '==> Baixando o código...' -ForegroundColor Cyan
if (Test-Path (Join-Path $Dir '.git')) { git -C $Dir pull -q } else { git clone -q $RepoUrl $Dir }

# --- 3. Segredos (só neste PC, no arquivo .env) ------------------------------------
$EnvFile = Join-Path $Kit '.env'
if (-not (Test-Path $EnvFile)) {
    Write-Host ''
    Write-Host 'Cole o token da assinatura (o do "claude setup-token", começa com sk-ant-oat01-).'
    Write-Host 'O que você cola não aparece na tela; é normal.'
    $token = Plain (Read-Host 'CLAUDE_CODE_OAUTH_TOKEN' -AsSecureString)
    Write-Host 'Token do GitHub (pro Pimpolho mexer em projetos). Enter pra pular.'
    $gh = Plain (Read-Host 'GH_TOKEN' -AsSecureString)
    $senha = -join ((1..32) | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
    $lines = @("CLAUDE_CODE_OAUTH_TOKEN=$($token.Trim())", "PIMPOLHO__TOKEN=$senha")
    if ($gh.Trim() -ne '') { $lines += "GH_TOKEN=$($gh.Trim())" }
    [IO.File]::WriteAllLines($EnvFile, $lines)  # UTF-8 sem BOM (o Docker não gosta de BOM)
}

# --- 4. Sobe o Pimpolho -------------------------------------------------------------
Write-Host '==> Construindo e subindo (a 1a vez demora uns 5-10 minutos)...' -ForegroundColor Cyan
Push-Location $Kit
docker compose up -d --build
$ok = $LASTEXITCODE -eq 0
Pop-Location
if (-not $ok) { throw 'O docker compose falhou. Manda o print do erro pro Claude.' }

Write-Host '==> Esperando ficar pronto...' -ForegroundColor Cyan
$health = $null
for ($i = 0; $i -lt 60; $i++) {
    try { $health = Invoke-RestMethod 'http://localhost:8080/health' -TimeoutSec 5; break } catch { Start-Sleep 5 }
}
if ($null -eq $health) { throw 'Não respondeu em http://localhost:8080/health. Veja: docker compose logs core' }

# --- 5. Endereço seguro pro celular (Tailscale Funnel) -------------------------------
Write-Host '==> Ligando o endereço seguro (Tailscale)...' -ForegroundColor Cyan
if (-not (Quiet { tailscale status })) {
    Write-Host 'Vai abrir o navegador pra você entrar no Tailscale (pode usar a conta Google).' -ForegroundColor Yellow
    tailscale up
}
Write-Host 'Se aparecer um link pra "enable Funnel", abra, aprove e volte aqui.' -ForegroundColor Yellow
tailscale funnel --bg 8080
$dns = ((tailscale status --json | ConvertFrom-Json).Self.DNSName).TrimEnd('.')

# --- 6. Não dormir + atualização automática ----------------------------------------
Write-Host '==> PC na tomada não dorme mais (senão o Pimpolho dorme junto)...' -ForegroundColor Cyan
Quiet { powercfg /change standby-timeout-ac 0 } | Out-Null
Quiet { powercfg /change hibernate-timeout-ac 0 } | Out-Null

$update = Join-Path $Kit 'atualizar.ps1'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' `
    -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$update`""
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 30)
try {
    Register-ScheduledTask -TaskName 'Pimpolho - atualizar' -Action $action -Trigger $trigger -Force | Out-Null
    # Modo jogo: pausa sozinho quando a placa de vídeo está ocupada, volta quando libera.
    $jogo = Join-Path $Kit 'modo-jogo.ps1'
    $jogoAction = New-ScheduledTaskAction -Execute 'powershell.exe' `
        -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$jogo`""
    $jogoSettings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries
    Register-ScheduledTask -TaskName 'Pimpolho - modo jogo' -Action $jogoAction `
        -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME) -Settings $jogoSettings -Force | Out-Null
    Start-ScheduledTask -TaskName 'Pimpolho - modo jogo'
} catch {
    Write-Host "Não consegui agendar a atualização automática ($($_.Exception.Message)). Rode atualizar.ps1 quando quiser." -ForegroundColor Yellow
}

$senha = ((Get-Content $EnvFile | Where-Object { $_ -like 'PIMPOLHO__TOKEN=*' }) -split '=', 2)[1]
Write-Host ''
Write-Host '======================================================' -ForegroundColor Green
Write-Host ' Pronto! No chat do app, digite:' -ForegroundColor Green
Write-Host "   /core wss://$dns/ws $senha" -ForegroundColor Green
Write-Host '======================================================' -ForegroundColor Green
Write-Host "Saúde: https://$dns/health"
