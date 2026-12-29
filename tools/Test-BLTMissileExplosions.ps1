param([string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')

# Exercise the production impact handler while intercepting only its engine-dependent explosion call.
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$buildDirectory = Join-Path $repository 'BannerlordTwitch\build\Release\BLTAdoptAHero\bin\Win64_Shipping_Client'
$script:missileAssemblyDirectories = @($buildDirectory, (Join-Path $GameDirectory 'bin\Win64_Shipping_Client'))
$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)
    $filename = ([Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll'
    foreach ($directory in $script:missileAssemblyDirectories) {
        $candidate = Join-Path $directory $filename
        if (Test-Path -LiteralPath $candidate) { return [Reflection.Assembly]::LoadFrom($candidate) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$harmony = $null
try {
    $assembly = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'BLTAdoptAHero.dll'))
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory '0Harmony.dll'))
    $libraryPath = Join-Path $GameDirectory 'bin\Win64_Shipping_Client\TaleWorlds.Library.dll'
    $null = [Reflection.Assembly]::LoadFrom($libraryPath)
    $native = [Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'))
    $netstandardPath = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\netstandard.dll'
    Add-Type -ReferencedAssemblies @([object].Assembly.Location, $libraryPath, $netstandardPath) -TypeDefinition @'
using TaleWorlds.Library;
public static class MissileExplosionProbe
{
    public static int Calls;
    public static Vec3 Position;
    public static bool IsAt(Vec3 expected) { return Position.Distance(expected) < 0.001f; }
    public static bool Prefix(MatrixFrame globalFrame)
    {
        Calls++;
        Position = globalFrame.origin;
        return false;
    }
}
'@
    $powerType = $assembly.GetType('BLTAdoptAHero.Powers.AddDamagePower', $true)
    $handler = $powerType.GetMethod('OnDoMissileHit', [Reflection.BindingFlags]'NonPublic,Instance')
    $explode = $powerType.GetMethod('DoAoE', [Reflection.BindingFlags]'NonPublic,Instance')
    $harmony = [HarmonyLib.Harmony]::new('BLT.Tests.MissileExplosion')
    $prefix = [HarmonyLib.HarmonyMethod]::new([MissileExplosionProbe].GetMethod('Prefix'))
    $null = $harmony.Patch($explode, $prefix)
    $power = [Activator]::CreateInstance($powerType)
    $parameterType = $assembly.GetType('BLTAdoptAHero.BLTHeroPowersMissionBehavior+MissileHitParams', $true)
    $collisionType = $native.GetType('TaleWorlds.MountAndBlade.AttackCollisionData', $true)
    $positionField = $collisionType.GetField('<CollisionGlobalPosition>k__BackingField', [Reflection.BindingFlags]'NonPublic,Instance')
    if ($null -eq $positionField) { throw 'Collision position adapter no longer matches the native game.' }
    $detachedAgent = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($native.GetType('TaleWorlds.MountAndBlade.Agent', $true))
    $testCount = 0
    foreach ($impact in @(
        @{ Name = 'ground'; Victim = $null; Position = [TaleWorlds.Library.Vec3]::new(125, 260, 7) },
        @{ Name = 'body'; Victim = $detachedAgent; Position = [TaleWorlds.Library.Vec3]::new(130, 263, 8.5) },
        @{ Name = 'inactive victim'; Victim = $detachedAgent; Position = [TaleWorlds.Library.Vec3]::new(140, 273, 9) },
        @{ Name = 'scenery'; Victim = $null; Position = [TaleWorlds.Library.Vec3]::new(-90, 33, 12) }
    )) {
        $collision = [Activator]::CreateInstance($collisionType)
        $positionField.SetValue($collision, $impact.Position.PSObject.BaseObject)
        $parameters = [Activator]::CreateInstance($parameterType)
        $parameterType.GetField('collisionData').SetValue($parameters, $collision)
        foreach ($ranged in @($true, $false)) {
            foreach ($onlyOnHit in @($false, $true)) {
                $power.Ranged = $ranged
                $power.AoE.OnlyOnHit = $onlyOnHit
                [MissileExplosionProbe]::Calls = 0
                $victimArgument = if ($null -eq $impact.Victim) { $null } else { $impact.Victim.PSObject.BaseObject }
                $null = $handler.Invoke($power, [object[]]@($null, $victimArgument, $parameters.PSObject.BaseObject))
                $expectedCalls = if ($ranged -and !$onlyOnHit) { 1 } else { 0 }
                if ([MissileExplosionProbe]::Calls -ne $expectedCalls) {
                    throw "Wrong explosion count for $($impact.Name), ranged=$ranged, onlyOnHit=$onlyOnHit"
                }
                if ($expectedCalls -eq 1 -and ![MissileExplosionProbe]::IsAt($impact.Position)) {
                    throw "Explosion moved away from the world collision point for $($impact.Name)"
                }
                $testCount++
                Write-Output "PASS: $($impact.Name), ranged=$ranged, onlyOnHit=$onlyOnHit, explosions=$expectedCalls"
            }
        }
    }
    Write-Output "Passed $testCount impact routing checks. Particle rendering and battle damage require an in-game test."
}
finally {
    if ($null -ne $harmony) { $harmony.UnpatchAll('BLT.Tests.MissileExplosion') }
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
