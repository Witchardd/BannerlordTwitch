param()

$ErrorActionPreference = 'Stop'

$stateDir = Join-Path $PSScriptRoot '.state'
$pidFile = Join-Path $stateDir 'cloudflared.pid'

if (-not (Test-Path -LiteralPath $pidFile)) {
    Write-Output 'No tracked dashboard tunnel is running.'
    return
}

try {
    $pidValue = Get-Content -LiteralPath $pidFile | Select-Object -First 1
    if ($pidValue) {
        $process = Get-Process -Id ([int]$pidValue) -ErrorAction SilentlyContinue
        if ($process) {
            Stop-Process -Id $process.Id -Force
            Write-Output "Stopped dashboard tunnel process $($process.Id)."
        }
        else {
            Write-Output "Dashboard tunnel process $pidValue was already stopped."
        }
    }
}
finally {
    Remove-Item -LiteralPath $pidFile -ErrorAction SilentlyContinue
}
