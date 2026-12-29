param(
    [string]$ConfigDirectory = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Mount and Blade II Bannerlord\Configs'),
    [string]$OriginalDefinitionsPath,
    [string]$YamlDotNetAssemblyPath,
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$OriginalDefinitionsPath) { $OriginalDefinitionsPath = Join-Path $PSScriptRoot 'presets\BLT-grounded-classes-and-powers.yaml' }
$sourcePath = Join-Path $ConfigDirectory 'Bannerlord-Twitch-v4-p1.yaml'
$targetPath = Join-Path $ConfigDirectory 'Bannerlord-Twitch-v4-p2.yaml'
$originalPath = $OriginalDefinitionsPath
$sourceHash = (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash
$current = [IO.File]::ReadAllText($sourcePath)
$original = [IO.File]::ReadAllText($originalPath)

function Get-ConfigBlock([string]$text, [string]$id) {
    $pattern = '(?ms)^- Config:\r?\n(?:(?!^- Config:|^[A-Za-z][A-Za-z0-9]*:).)*?^  Id: ' + [regex]::Escape($id) + '(?:\r?\n|$)'
    $matches = [regex]::Matches($text, $pattern)
    if ($matches.Count -ne 1) { throw "Expected exactly one $id section, found $($matches.Count)." }
    return $matches[0].Value
}

$ids = @('Adopt A Hero - Class Config', 'Adopt A Hero - Power Config')
$result = $current
$restored = $null
$oldBlocks = @{}
$newBlocks = @{}
foreach ($id in $ids) {
    $oldBlocks[$id] = Get-ConfigBlock $current $id
    $newBlocks[$id] = Get-ConfigBlock $original $id
    $result = $result.Replace($oldBlocks[$id], $newBlocks[$id])
}
$restored = $result
foreach ($id in $ids) {
    if ((Get-ConfigBlock $result $id) -cne $newBlocks[$id]) { throw "Original section was not preserved: $id" }
    $restored = $restored.Replace($newBlocks[$id], $oldBlocks[$id])
}
if ($restored -cne $current) { throw 'Content outside the class and power sections changed.' }

# Parse without reserializing: preserve every other section exactly, including
# current command/reward IDs, costs, fulfillment settings, and upgrade catalogs.
if (!$YamlDotNetAssemblyPath) {
    $candidates = @(
        (Join-Path $repo 'BannerlordTwitch\bin\Win64_Shipping_Client\YamlDotNet.dll'),
        (Join-Path $repo 'BannerlordTwitch\packages\YamlDotNet.15.3.0\lib\net47\YamlDotNet.dll')
    )
    $YamlDotNetAssemblyPath = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$YamlDotNetAssemblyPath) { throw 'Cannot find YamlDotNet.dll. Run this tool from the extracted BLT package or pass -YamlDotNetAssemblyPath.' }
Add-Type -Path $YamlDotNetAssemblyPath
function Read-Yaml([string]$text) {
    $stream = New-Object YamlDotNet.RepresentationModel.YamlStream
    $reader = New-Object IO.StringReader($text)
    try { $stream.Load($reader) } finally { $reader.Dispose() }
    if ($stream.Documents.Count -ne 1) { throw 'Expected one YAML document.' }
    return ,$stream.Documents[0].RootNode
}
function Get-Node($map, [string]$key) {
    return ,$map.Children[(New-Object YamlDotNet.RepresentationModel.YamlScalarNode($key))]
}
function Get-GlobalConfig($root, [string]$id) {
    $found = @((Get-Node $root 'GlobalConfigs').Children | Where-Object { (Get-Node $_ 'Id').Value -eq $id })
    if ($found.Count -ne 1) { throw "Invalid YAML global config: $id" }
    return Get-Node $found[0] 'Config'
}
$root = Read-Yaml $result
$classes = (Get-Node (Get-GlobalConfig $root $ids[0]) 'ClassDefs').Children
$powers = (Get-Node (Get-GlobalConfig $root $ids[1]) 'PowerDefs').Children
if ($classes.Count -ne 12) { throw "Expected 12 original classes, found $($classes.Count)." }
$powerIds = @{}
foreach ($power in $powers) {
    $powerId = (Get-Node $power 'ID').Value
    if ($powerIds.ContainsKey($powerId)) { throw "Duplicate original power: $powerId" }
    $powerIds[$powerId] = $true
}
$classIds = @{}
foreach ($class in $classes) {
    $classId = (Get-Node $class 'ID').Value
    if ($classIds.ContainsKey($classId)) { throw "Duplicate original class: $classId" }
    $classIds[$classId] = $true
    foreach ($groupName in @('PassivePower', 'ActivePower')) {
        $group = Get-Node $class $groupName
        foreach ($item in (Get-Node $group 'Powers').Children) {
            $powerId = (Get-Node $item 'PowerID').Value
            if (!$powerIds.ContainsKey($powerId)) { throw "Original class references missing power: $powerId" }
        }
    }
}
$commandCount = (Get-Node $root 'Commands').Children.Count
$rewardCount = (Get-Node $root 'Rewards').Children.Count

$state = Join-Path $PSScriptRoot ('.state\grounded-profile-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $state -Force | Out-Null
$stagedPath = Join-Path $state 'Bannerlord-Twitch-v4-p2.yaml'
[IO.File]::WriteAllText($stagedPath, $result, (New-Object Text.UTF8Encoding($false)))
Copy-Item -LiteralPath $sourcePath -Destination (Join-Path $state 'Bannerlord-Twitch-v4-p1.yaml.backup')
if ((Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -ne $sourceHash -or
    (Get-FileHash -LiteralPath (Join-Path $state 'Bannerlord-Twitch-v4-p1.yaml.backup') -Algorithm SHA256).Hash -ne $sourceHash) {
    throw 'Profile 1 changed during preparation. Run again to use its latest settings.'
}

if ($Install) {
    $existed = Test-Path -LiteralPath $targetPath
    $targetBackup = Join-Path $state 'Bannerlord-Twitch-v4-p2.yaml.previous'
    if ($existed) {
        $lock = [IO.File]::Open($targetPath, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $lock.Dispose()
        Copy-Item -LiteralPath $targetPath -Destination $targetBackup
    }
    try {
        Copy-Item -LiteralPath $stagedPath -Destination $targetPath
        if ((Get-FileHash -LiteralPath $targetPath -Algorithm SHA256).Hash -ne
            (Get-FileHash -LiteralPath $stagedPath -Algorithm SHA256).Hash) { throw 'Profile 2 verification failed.' }
        if ((Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -ne $sourceHash) {
            throw 'Profile 1 changed externally during installation. Re-run with its latest settings.'
        }
    } catch {
        if ($existed) { Copy-Item -LiteralPath $targetBackup -Destination $targetPath }
        else { Remove-Item -LiteralPath $targetPath }
        throw
    }
}

[pscustomobject]@{
    Installed = [bool]$Install
    OriginalClasses = $classes.Count
    OriginalPowers = $powers.Count
    PreservedCommands = $commandCount
    PreservedRewards = $rewardCount
    Profile1Unchanged = ((Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -eq $sourceHash)
    OtherSettingsUnchanged = ($restored -ceq $current)
    Profile2 = $(if ($Install) { $targetPath } else { $stagedPath })
    BackupDirectory = $state
} | Format-List
