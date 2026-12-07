# Modo jogo: o Pimpolho se pausa sozinho quando a placa de vídeo fica ocupada (jogo)
# e volta quando ela fica livre. O instalar.ps1 liga isto quando você entra no Windows.
# Na mão: .\modo-jogo.ps1   (Ctrl+C pra parar)
param(
    [int]$Limite = 40,             # % de uso da placa de vídeo que conta como "jogando"
    [int]$SegundosParaPausar = 60, # ocupada por tanto tempo -> pausa
    [int]$MinutosParaVoltar = 5    # livre por tanto tempo -> volta
)

$Kit = $PSScriptRoot
$log = Join-Path $Kit 'modo-jogo.log'
$flag = Join-Path $Kit 'pausado-jogo.flag'  # o atualizar.ps1 não religa o Pimpolho no meio do jogo

# Uso do motor 3D da placa de vídeo (a classe CIM tem o mesmo nome em qualquer idioma do Windows).
function Uso-Gpu {
    try {
        $soma = (Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -ErrorAction Stop |
            Where-Object { $_.Name -like '*engtype_3D' } |
            Measure-Object -Property UtilizationPercentage -Sum).Sum
        return [math]::Min(100, [int]$soma)
    } catch { return 0 }
}

function Compose($acao) {
    Push-Location $Kit
    docker compose $acao core *> $null
    Pop-Location
    "$(Get-Date -Format s) $acao (placa de vídeo: $(Uso-Gpu)%)" | Add-Content $log
}

Remove-Item $flag -ErrorAction SilentlyContinue
$pausado = $false
$ocupadaDesde = $null
$livreDesde = $null
while ($true) {
    if ((Uso-Gpu) -ge $Limite) {
        $livreDesde = $null
        if ($null -eq $ocupadaDesde) { $ocupadaDesde = Get-Date }
        if (-not $pausado -and ((Get-Date) - $ocupadaDesde).TotalSeconds -ge $SegundosParaPausar) {
            Compose 'stop'
            New-Item -ItemType File -Force $flag | Out-Null
            $pausado = $true
        }
    } else {
        $ocupadaDesde = $null
        if ($pausado) {
            if ($null -eq $livreDesde) { $livreDesde = Get-Date }
            if (((Get-Date) - $livreDesde).TotalMinutes -ge $MinutosParaVoltar) {
                Compose 'start'
                Remove-Item $flag -ErrorAction SilentlyContinue
                $pausado = $false
            }
        }
    }
    Start-Sleep 15
}
