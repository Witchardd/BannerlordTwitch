param(
    [Parameter(Mandatory=$true)][string]$BuildDirectory,
    [Parameter(Mandatory=$true)][string]$ValidationReport,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '.state\releases' }
[xml]$properties = Get-Content -LiteralPath (Join-Path $repo 'BannerlordTwitch\BLTProperties.targets') -Raw
$version = ($properties.Project.PropertyGroup | Where-Object ModuleVersion).ModuleVersion
$gameVersion = ($properties.Project.PropertyGroup | Where-Object GameVersion).GameVersion
if (!$version -or !$gameVersion) { throw 'Missing release version properties.' }
if (!(Test-Path -LiteralPath $ValidationReport)) { throw 'A validation report is required.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$stage = Join-Path $OutputDirectory ('package-' + $version + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $stage | Out-Null
$modules = @('BannerlordTwitch','BLTAdoptAHero','BLTBuffet','BLTConfigure')
foreach ($module in $modules) {
    $source = (Resolve-Path -LiteralPath (Join-Path $BuildDirectory $module)).Path
    [xml]$manifest = Get-Content -LiteralPath (Join-Path $source 'SubModule.xml') -Raw
    if ($manifest.Module.Version.value -ne ('v' + $version)) { throw "Wrong version in $module manifest." }
    foreach ($file in Get-ChildItem -LiteralPath $source -File -Recurse) {
        $relative = $file.FullName.Substring($source.Length).TrimStart('\','/')
        if ($file.Extension -eq '.pdb' -or $file.Name -eq 'Bannerlord-Twitch-Auth.yaml') { continue }
        if ($relative -match '^bin[\\/]' -and (
            $file.Extension -eq '.xml' -or
            $file.Name -match '^(TaleWorlds\.|SandBox\.|SandBox\.dll|StoryMode\.|NavalDLC\.|Native\.dll)')) { continue }
        if ($file.Name -match '(?i)(\.local\.|\.backup$|\.bak$|Bannerlord-Twitch-v4-p[0-9]|active-profile|migration.*\.json$)') {
            throw "Local data unexpectedly present in build output: $relative"
        }
        $target = Join-Path (Join-Path $stage $module) $relative
        New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
    $dll = Join-Path $stage ($module + '\bin\Win64_Shipping_Client\' + $module + '.dll')
    if (!(Test-Path -LiteralPath $dll)) { throw "Missing module assembly: $module" }
    if ([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3) -ne $version) {
        throw "Wrong assembly version in $module."
    }
}

$tools = Join-Path $stage 'tools'
New-Item -ItemType Directory -Path $tools | Out-Null
foreach ($name in @('README.md','Start-BLTDashboardTunnel.ps1','Stop-BLTDashboardTunnel.ps1','BLTDashboardTunnel.example.json','New-BLTGroundedProfile.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $tools $name)
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'presets') -Destination (Join-Path $tools 'presets') -Recurse
Copy-Item -LiteralPath (Join-Path $repo 'docs') -Destination (Join-Path $stage 'docs') -Recurse
foreach ($name in @('README.md','LICENSE')) { Copy-Item -LiteralPath (Join-Path $repo $name) -Destination (Join-Path $stage $name) }
Copy-Item -LiteralPath $ValidationReport -Destination (Join-Path $stage 'VALIDATION.txt')

$hashes = foreach ($file in Get-ChildItem -LiteralPath $stage -File -Recurse | Sort-Object FullName) {
    $relative = $file.FullName.Substring($stage.Length).TrimStart('\','/').Replace('\','/')
    '{0}  {1}' -f (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $relative
}
[IO.File]::WriteAllLines((Join-Path $stage 'SHA256SUMS.txt'), $hashes, (New-Object Text.UTF8Encoding($false)))

$archive = Join-Path $OutputDirectory ('BLT-v' + $version + '-For-Game-Version-v' + $gameVersion + '.zip')
if (Test-Path -LiteralPath $archive) { throw "Archive already exists: $archive" }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($module in $modules) {
        if (!$zip.GetEntry($module + '/SubModule.xml') -and !$zip.GetEntry($module + '\SubModule.xml')) {
            throw "Missing module manifest in archive: $module"
        }
    }
    if ($zip.Entries.Count -ne @($hashes).Count + 1) { throw 'Archive entry count does not match the validated package.' }
    if (@($zip.Entries | Where-Object FullName -Match '(?i)(\.local\.|Auth\.yaml|\.backup|\.bak$|Bannerlord-Twitch-v4-p[0-9]|active-profile|\.pdb$)').Count) {
        throw 'Archive contains excluded private/development files.'
    }
} finally { $zip.Dispose() }
$digest = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumFile = $archive + '.sha256'
[IO.File]::WriteAllText($checksumFile, ($digest + '  ' + [IO.Path]::GetFileName($archive) + "`r`n"), (New-Object Text.UTF8Encoding($false)))
[pscustomobject]@{ Archive=$archive; SHA256=$digest; Checksum=$checksumFile; StagingDirectory=$stage } | Format-List
