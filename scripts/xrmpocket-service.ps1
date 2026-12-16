# Beheer van de XrmPocket-service (poort 4108).
# Gebruik: powershell -NoProfile -ExecutionPolicy Bypass -File scripts\xrmpocket-service.ps1 [start|stop|restart|status]
# De service draait als verborgen proces, zonder cmd-venster.

param(
    [ValidateSet('start', 'stop', 'restart', 'status')]
    [string]$Action = 'status'
)

$ErrorActionPreference = 'Stop'
$port = 4108
$appDir = 'C:\Users\jdts\opencode\savaco\xrmpocket\backend\XrmPocket.Api'
$dll = Join-Path $appDir 'bin\Debug\net10.0\XrmPocket.Api.dll'
$logDir = Join-Path $env:LOCALAPPDATA 'Temp\opencode'
$out = Join-Path $logDir 'xrmpocket-api.out'
$err = Join-Path $logDir 'xrmpocket-api.err'

function Get-Listener {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
}

function Stop-Service {
    $listener = Get-Listener
    if ($listener) {
        Stop-Process -Id $listener.OwningProcess -Force
        Start-Sleep -Seconds 2
        Write-Output "Gestopt (proces $($listener.OwningProcess))."
    } else {
        Write-Output 'Draaide al niet.'
    }
}

function Start-Service {
    if (Get-Listener) {
        Write-Output 'Draait al.'
        return
    }
    if (-not (Test-Path $dll)) { throw "Niet gebouwd: $dll. Bouw eerst de backend." }
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
    Start-Process -FilePath 'dotnet' -ArgumentList "`"$dll`"", '--urls', "http://0.0.0.0:$port" `
        -WorkingDirectory $appDir -WindowStyle Hidden -RedirectStandardOutput $out -RedirectStandardError $err | Out-Null
    for ($i = 0; $i -lt 30 -and -not (Get-Listener); $i++) { Start-Sleep -Seconds 1 }
    if (Get-Listener) { Write-Output 'Gestart.' } else { throw "Start mislukt. Zie $err" }
}

function Show-Status {
    $listener = Get-Listener
    if (-not $listener) { Write-Output 'Niet actief.'; return }
    Write-Output "Actief op $($listener.LocalAddress):$port (proces $($listener.OwningProcess))."
    try {
        $health = Invoke-WebRequest -Uri "http://127.0.0.1:$port/api/health" -UseBasicParsing -TimeoutSec 10
        Write-Output "Health: $($health.StatusCode)"
    } catch {
        Write-Output "Health-controle mislukt: $($_.Exception.Message)"
    }
}

switch ($Action) {
    'start' { Start-Service }
    'stop' { Stop-Service }
    'restart' { Stop-Service; Start-Service }
    'status' { Show-Status }
}
