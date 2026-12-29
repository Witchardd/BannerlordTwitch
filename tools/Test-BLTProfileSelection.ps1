param([string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$build = Join-Path $repo 'BannerlordTwitch\build\Release\BannerlordTwitch\bin\Win64_Shipping_Client'
$script:profileTestDirs = @($build, (Join-Path $GameDirectory 'bin\Win64_Shipping_Client'))
$resolver = [ResolveEventHandler]{param($sender, $eventArgs)
    foreach ($dir in $script:profileTestDirs) {
        $path = Join-Path $dir (([Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll')
        if (Test-Path -LiteralPath $path) { return [Reflection.Assembly]::LoadFrom($path) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$harmony = $null
$temp = Join-Path $PSScriptRoot ('.state\profile-selection-test-' + [guid]::NewGuid().ToString('N') + '.txt')
$checks = 0
function Assert-Profile([bool]$ok, [string]$label) {
    if (!$ok) { throw "FAILED: $label" }
    $script:checks++
    Write-Output "PASS: $label"
}
try {
    $core = [Reflection.Assembly]::LoadFrom((Join-Path $build 'BannerlordTwitch.dll'))
    $library = [Reflection.Assembly]::LoadFrom((Join-Path $script:profileTestDirs[1] 'TaleWorlds.Library.dll'))
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $build '0Harmony.dll'))
    $netstandard = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\netstandard.dll'
    Add-Type -ReferencedAssemblies @($library.Location, $netstandard, [object].Assembly.Location) -TypeDefinition @'
using System;
using System.IO;
using TaleWorlds.Library;
public static class ProfileFileProbe {
    public static string Path;
    public static bool FailWrites;
    public static bool ConfigPath(string __0, ref PlatformFilePath __result) {
        if (__0 != "Bannerlord-Twitch-active-profile.txt") throw new Exception("Unexpected profile path");
        __result = default(PlatformFilePath);
        return false;
    }
    public static bool Exists(ref bool __result) { __result = File.Exists(Path); return false; }
    public static bool Read(ref string __result) { __result = File.ReadAllText(Path); return false; }
    public static bool Write(string __1) {
        if (FailWrites) throw new IOException("Simulated preference write failure");
        File.WriteAllText(Path, __1);
        return false;
    }
}
'@
    [ProfileFileProbe]::Path = $temp
    $harmony = [HarmonyLib.Harmony]::new('BLT.Tests.ProfileSelection')
    $fs = $core.GetType('BannerlordTwitch.Util.FileSystem', $true)
    foreach ($pair in @(@('GetConfigPath','ConfigPath'), @('FileExists','Exists'), @('GetFileContentString','Read'), @('SaveFileString','Write'))) {
        $null = $harmony.Patch($fs.GetMethod($pair[0]), [HarmonyLib.HarmonyMethod]::new([ProfileFileProbe].GetMethod($pair[1])))
    }
    $settings = $core.GetType('BannerlordTwitch.Settings', $true)
    $active = $settings.GetProperty('ActiveProfile')
    $started = $settings.GetProperty('GameStarted')
    $cache = $settings.GetField('activeProfile', [Reflection.BindingFlags]'Static,NonPublic')
    function Reset-Profile { $cache.SetValue($null, $null) }
    function Select-Profile([int]$number) { $active.SetValue($null, $number) }
    function Current-Profile { return $active.GetValue($null) }
    $started.SetValue($null, $false)
    Reset-Profile
    Assert-Profile ((Current-Profile) -eq 1) 'First launch with no saved selection uses Profile 1'
    Select-Profile 2
    Assert-Profile ((Current-Profile) -eq 2 -and [IO.File]::ReadAllText($temp) -eq '2') 'Selecting Profile 2 saves it to disk'
    Reset-Profile
    Assert-Profile ((Current-Profile) -eq 2) 'A fresh settings cache restores Profile 2 after restart'
    Select-Profile 3
    Reset-Profile
    Assert-Profile ((Current-Profile) -eq 3) 'Profile 3 also survives restart'
    Select-Profile 1
    Reset-Profile
    Assert-Profile ((Current-Profile) -eq 1) 'Explicitly switching back to Profile 1 persists'
    foreach ($invalid in @(0,4)) {
        $rejected = $false
        try { Select-Profile $invalid } catch { $rejected = $true }
        Assert-Profile ($rejected -and (Current-Profile) -eq 1 -and [IO.File]::ReadAllText($temp) -eq '1') "Invalid profile $invalid cannot replace the current selection"
    }
    [ProfileFileProbe]::FailWrites = $true
    $rejected = $false
    try { Select-Profile 2 } catch { $rejected = $true }
    Assert-Profile ($rejected -and (Current-Profile) -eq 1) 'Failed disk writes leave the in-memory selection unchanged'
    [ProfileFileProbe]::FailWrites = $false
    Select-Profile 2
    $started.SetValue($null, $true)
    $rejected = $false
    try { Select-Profile 1 } catch { $rejected = $true }
    Assert-Profile ($rejected -and (Current-Profile) -eq 2 -and [IO.File]::ReadAllText($temp) -eq '2') 'An active campaign cannot switch to another profile'
    $started.SetValue($null, $false)
    [IO.File]::WriteAllText($temp, 'unexpected')
    Reset-Profile
    $rejected = $false
    try { $null = Current-Profile } catch { $rejected = $true }
    Assert-Profile $rejected 'A damaged saved selection reports failure instead of silently selecting Profile 1'
    [IO.File]::WriteAllText($temp, "2`r`n")
    Reset-Profile
    Assert-Profile ((Current-Profile) -eq 2) 'Saved selections tolerate surrounding whitespace'
    Write-Output "$checks profile persistence checks passed."
} finally {
    if ($harmony) { $harmony.UnpatchAll('BLT.Tests.ProfileSelection') }
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
