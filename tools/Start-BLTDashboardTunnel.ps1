param(
    [string]$ConfigPath = (Join-Path $PSScriptRoot 'BLTDashboardTunnel.local.json'),
    [int]$WaitTimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'

function Get-MergedConfig {
    param(
        [string]$Path,
        [string]$ExamplePath
    )

    $default = Get-Content -LiteralPath $ExamplePath -Raw | ConvertFrom-Json
    if (-not (Test-Path -LiteralPath $Path)) {
        return $default
    }

    $local = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json

    foreach ($property in $local.PSObject.Properties) {
        if ($property.Name -eq 'namedTunnel' -and $property.Value) {
            foreach ($namedProperty in $property.Value.PSObject.Properties) {
                $default.namedTunnel.$($namedProperty.Name) = $namedProperty.Value
            }
            continue
        }

        $default.$($property.Name) = $property.Value
    }

    return $default
}

function Wait-ForOrigin {
    param(
        [string]$OriginUrl,
        [int]$TimeoutSeconds
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -UseBasicParsing $OriginUrl -Method Head -TimeoutSec 5
            if ($response.StatusCode -ge 200 -and $response.StatusCode -lt 500) {
                return
            }
        }
        catch {
        }

        Start-Sleep -Seconds 2
    }

    throw "Timed out waiting for dashboard origin at $OriginUrl"
}

function Stop-ExistingCloudflared {
    param(
        [string]$PidFile
    )

    if (-not (Test-Path -LiteralPath $PidFile)) {
        return
    }

    try {
        $existingPid = Get-Content -LiteralPath $PidFile -ErrorAction Stop | Select-Object -First 1
        if ($existingPid) {
            $process = Get-Process -Id ([int]$existingPid) -ErrorAction SilentlyContinue
            if ($process) {
                Stop-Process -Id $process.Id -Force
            }
        }
    }
    catch {
    }

    Remove-Item -LiteralPath $PidFile -ErrorAction SilentlyContinue
}

function Get-QuickTunnelUrl {
    param(
        [string]$ErrorLogPath,
        [int]$TimeoutSeconds,
        [string]$DashboardPath
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path -LiteralPath $ErrorLogPath) {
            $match = Select-String -Path $ErrorLogPath -Pattern 'https://[a-z0-9.-]+\.trycloudflare\.com' -AllMatches -ErrorAction SilentlyContinue |
                Select-Object -Last 1
            if ($match -and $match.Matches.Count -gt 0) {
                return ($match.Matches[0].Value.TrimEnd('/') + $DashboardPath)
            }
        }

        Start-Sleep -Seconds 1
    }

    throw "Timed out waiting for quick tunnel URL."
}

function Start-CloudflaredProcess {
    param(
        [string]$FilePath,
        [string[]]$Arguments,
        [string]$StdOutPath,
        [string]$StdErrPath
    )

    function Quote-Argument {
        param([string]$Value)

        if ($null -eq $Value) {
            return '""'
        }

        if ($Value -notmatch '[\s"]') {
            return $Value
        }

        return '"' + ($Value -replace '"', '\"') + '"'
    }

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $FilePath
    $startInfo.Arguments = (($Arguments | ForEach-Object { Quote-Argument $_ }) -join ' ')

    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $startInfo

    $stdoutWriter = [System.IO.StreamWriter]::new($StdOutPath, $false)
    $stderrWriter = [System.IO.StreamWriter]::new($StdErrPath, $false)

    $process.add_OutputDataReceived({
        param($sender, $args)
        if ($null -ne $args.Data) {
            $stdoutWriter.WriteLine($args.Data)
            $stdoutWriter.Flush()
        }
    })

    $process.add_ErrorDataReceived({
        param($sender, $args)
        if ($null -ne $args.Data) {
            $stderrWriter.WriteLine($args.Data)
            $stderrWriter.Flush()
        }
    })

    if (-not $process.Start()) {
        $stdoutWriter.Dispose()
        $stderrWriter.Dispose()
        throw "Failed to start cloudflared process."
    }

    $process.BeginOutputReadLine()
    $process.BeginErrorReadLine()
    return $process
}

$examplePath = Join-Path $PSScriptRoot 'BLTDashboardTunnel.example.json'
$config = Get-MergedConfig -Path $ConfigPath -ExamplePath $examplePath

$stateDir = Join-Path $PSScriptRoot '.state'
$null = New-Item -ItemType Directory -Path $stateDir -Force

$stdoutLog = Join-Path $stateDir 'cloudflared.stdout.log'
$stderrLog = Join-Path $stateDir 'cloudflared.stderr.log'
$pidFile = Join-Path $stateDir 'cloudflared.pid'
$urlFile = Join-Path $stateDir 'dashboard-public-url.txt'

Stop-ExistingCloudflared -PidFile $pidFile
Remove-Item -LiteralPath $stdoutLog,$stderrLog,$urlFile -ErrorAction SilentlyContinue

$cloudflaredPath = $config.cloudflaredPath
if (-not (Test-Path -LiteralPath $cloudflaredPath)) {
    throw "cloudflared.exe not found at '$cloudflaredPath'"
}

Wait-ForOrigin -OriginUrl $config.originUrl -TimeoutSeconds $WaitTimeoutSeconds

$mode = [string]$config.mode
$dashboardPath = [string]$config.dashboardPath
if ([string]::IsNullOrWhiteSpace($dashboardPath)) {
    $dashboardPath = '/dashboard.html'
}

if ($mode -eq 'named') {
    $named = $config.namedTunnel
    $publicUrl = [string]$named.publicUrl

    if ([string]::IsNullOrWhiteSpace($publicUrl)) {
        throw "namedTunnel.publicUrl must be set in BLTDashboardTunnel.local.json"
    }

    if (-not [string]::IsNullOrWhiteSpace([string]$named.token)) {
        $arguments = @('tunnel', 'run', '--token', [string]$named.token, '--no-autoupdate')
    }
    elseif (-not [string]::IsNullOrWhiteSpace([string]$named.configPath) -and -not [string]::IsNullOrWhiteSpace([string]$named.tunnelName)) {
        $arguments = @('tunnel', '--config', [string]$named.configPath, 'run', [string]$named.tunnelName, '--no-autoupdate')
    }
    else {
        throw "Named mode requires either namedTunnel.token or namedTunnel.configPath + namedTunnel.tunnelName."
    }

    $process = Start-CloudflaredProcess -FilePath $cloudflaredPath -Arguments $arguments -StdOutPath $stdoutLog -StdErrPath $stderrLog
    Set-Content -LiteralPath $pidFile -Value $process.Id
    Set-Content -LiteralPath $urlFile -Value $publicUrl
}
else {
    $arguments = @('tunnel', '--url', [string]$config.originUrl, '--no-autoupdate')
    $process = Start-CloudflaredProcess -FilePath $cloudflaredPath -Arguments $arguments -StdOutPath $stdoutLog -StdErrPath $stderrLog
    Set-Content -LiteralPath $pidFile -Value $process.Id
    $publicUrl = Get-QuickTunnelUrl -ErrorLogPath $stderrLog -TimeoutSeconds 30 -DashboardPath $dashboardPath
    Set-Content -LiteralPath $urlFile -Value $publicUrl
}

[pscustomobject]@{
    Mode = $mode
    OriginUrl = [string]$config.originUrl
    PublicUrl = $publicUrl
    Pid = $process.Id
    UrlFile = $urlFile
}
