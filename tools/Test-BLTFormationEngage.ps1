param([string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$build = Join-Path $repo 'BannerlordTwitch\build\Release\BLTAdoptAHero\bin\Win64_Shipping_Client'
$script:engageTestDirs = @($build, (Join-Path $GameDirectory 'bin\Win64_Shipping_Client'))
$resolver = [ResolveEventHandler]{param($sender, $eventArgs)
    foreach ($dir in $script:engageTestDirs) {
        $path = Join-Path $dir (([Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll')
        if (Test-Path -LiteralPath $path) { return [Reflection.Assembly]::LoadFrom($path) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$checks = 0
function Assert-Engage([bool]$ok, [string]$label) {
    if (!$ok) { throw "FAILED: $label" }
    $script:checks++
    Write-Output "PASS: $label"
}
try {
    $core = [Reflection.Assembly]::LoadFrom((Join-Path $build 'BannerlordTwitch.dll'))
    $hero = [Reflection.Assembly]::LoadFrom((Join-Path $build 'BLTAdoptAHero.dll'))
    $settings = [Activator]::CreateInstance($core.GetType('BannerlordTwitch.Settings', $true))
    $commandType = $core.GetType('BannerlordTwitch.Command', $true)
    $locType = $core.GetType('BannerlordTwitch.Localization.LocString', $true)
    function New-FormationCommand([string]$name, [bool]$enabled, [string]$handler = 'FormationCommand') {
        $command = [Activator]::CreateInstance($commandType)
        $command.Name = [Activator]::CreateInstance($locType, [object[]]@($name))
        $command.Enabled = $enabled
        $command.Handler = $handler
        $command.ModeratorOnly = $true
        return $command
    }
    $formation = New-FormationCommand 'formation' $true
    $settings.Commands.Add($formation)
    Assert-Engage ([object]::ReferenceEquals($settings.GetCommand('form'), $formation)) '!form resolves to the existing formation command'
    Assert-Engage ([object]::ReferenceEquals($settings.GetCommand('FoRm'), $formation) -and $settings.GetCommand('form').ModeratorOnly) 'Shortcut is case insensitive and preserves moderator restrictions'
    Assert-Engage ([object]::ReferenceEquals($settings.GetCommand('formation'), $formation)) 'Full formation command remains available'
    $formation.Enabled = $false
    Assert-Engage ($null -eq $settings.GetCommand('form')) 'Shortcut cannot bypass a disabled formation command'
    $formation.Enabled = $true
    $explicit = New-FormationCommand 'form' $true 'OtherHandler'
    $settings.Commands.Add($explicit)
    Assert-Engage ([object]::ReferenceEquals($settings.GetCommand('form'), $explicit)) 'An explicitly configured form command takes precedence'
    $explicit.Enabled = $false
    Assert-Engage ($null -eq $settings.GetCommand('form')) 'An explicitly disabled form command remains disabled'
    $settings.Commands.Remove($explicit) | Out-Null
    $formation.Handler = 'OtherHandler'
    Assert-Engage ($null -eq $settings.GetCommand('form')) 'Unrelated handlers do not acquire formation shortcuts'
    $formation.Handler = 'FormationCommand'
    Assert-Engage ($null -eq $settings.GetCommand('for')) 'Other command prefixes are not guessed'

    $static = [Reflection.BindingFlags]'NonPublic,Static'
    $normalize = $hero.GetType('BLTAdoptAHero.Actions.FormationCommand', $true).GetMethod('NormalizeOrder', $static)
    foreach ($pair in @(@('char','charge'), @('CHAR','charge'), @('eng','engage'), @(' Engage ','engage'), @('detach','detach'), @('4','4'), @('',''))) {
        Assert-Engage ($normalize.Invoke($null, [object[]]@($pair[0])) -eq $pair[1]) "Formation argument '$($pair[0])' resolves to '$($pair[1])'"
    }
    $behavior = $hero.GetType('BLTAdoptAHero.BLTHeroDetachmentBehavior', $true)
    $distance = $behavior.GetMethod('GetEngageDistance', $static)
    function Engage-Distance([bool]$thrown, [single]$range) { return $distance.Invoke($null, [object[]]@($thrown, $range)) }
    Assert-Engage ([math]::Abs((Engage-Distance $false 100) - 60) -lt 0.001 -and [math]::Abs((Engage-Distance $true 30) - 18) -lt 0.001) 'Bows and throwables maintain different useful firing distances'
    Assert-Engage ((Engage-Distance $false 1000) -eq 70 -and (Engage-Distance $true 1000) -eq 22) 'Extreme projectile ranges cannot send heroes to impractically distant firing positions'
    Assert-Engage ([math]::Abs((Engage-Distance $false 0) - 60) -lt 0.001 -and [math]::Abs((Engage-Distance $true ([single]::NaN)) - 18) -lt 0.001) 'Missing or invalid native ranges use finite ranged and thrown defaults'
    Assert-Engage ([math]::Abs((Engage-Distance $false 10) - 6) -lt 0.001) 'Short-range weapons are not held beyond their effective range'
    $move = $behavior.GetMethod('GetEngageMoveTarget', $static)
    function Engage-Target([single]$x, [single]$y) {
        return $move.Invoke($null, [object[]]@([TaleWorlds.Library.Vec2]::new($x,$y), [TaleWorlds.Library.Vec2]::new(0,0), [single]20))
    }
    function Vec-X($vec) { return [TaleWorlds.Library.Vec2].GetField('x').GetValue($vec) }
    function Vec-Y($vec) { return [TaleWorlds.Library.Vec2].GetField('y').GetValue($vec) }
    $target = Engage-Target 100 0
    Assert-Engage ([math]::Abs((Vec-X $target) - 20) -lt 0.001 -and (Vec-Y $target) -eq 0) 'Out-of-range heroes advance to a firing position rather than the enemy itself'
    $target = Engage-Target 5 0
    Assert-Engage ([math]::Abs((Vec-X $target) - 20) -lt 0.001) 'Heroes too close to the enemy retreat toward useful firing distance'
    Assert-Engage ($null -eq (Engage-Target 21 0)) 'A firing-distance tolerance avoids constant approach/retreat oscillation'
    $target = Engage-Target 0 0
    Assert-Engage (![single]::IsNaN((Vec-X $target)) -and ![single]::IsInfinity((Vec-X $target)) -and (Vec-X $target) -eq 20) 'Overlapping positions produce a finite retreat target'
    $target = Engage-Target -100 0
    Assert-Engage ([math]::Abs((Vec-X $target) + 20) -lt 0.001) 'Repositioning preserves the side of the enemy occupied by the hero'
    Write-Output "$checks formation shortcut and engage policy checks passed. Weapon use, pathfinding, and skirmishing require a live battle check."
} finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
