param([string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')

$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$buildDirectory = Join-Path $repository 'BannerlordTwitch\build\Release\BLTAdoptAHero\bin\Win64_Shipping_Client'
$script:guardAssemblyDirectories = @(
    $buildDirectory,
    (Join-Path $GameDirectory 'bin\Win64_Shipping_Client'),
    (Join-Path $GameDirectory 'Modules\SandBox\bin\Win64_Shipping_Client'),
    (Join-Path $GameDirectory 'Modules\NavalDLC\bin\Win64_Shipping_Client')
)
$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)
    $filename = ([Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll'
    foreach ($directory in $script:guardAssemblyDirectories) {
        $candidate = Join-Path $directory $filename
        if (Test-Path -LiteralPath $candidate) { return [Reflection.Assembly]::LoadFrom($candidate) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
try {
    $assembly = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'BLTAdoptAHero.dll'))
    $native = [Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.dll'))
    $core = [Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin\Win64_Shipping_Client\TaleWorlds.Core.dll'))
    $sandbox = [Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll'))
    $guard = $assembly.GetType('BLTAdoptAHero.BLTSummonBehavior', $true).GetMethod('IsBattleHeroMission', [Reflection.BindingFlags]'NonPublic,Static')
    $missionType = $native.GetType('TaleWorlds.MountAndBlade.Mission', $true)
    $modeType = $core.GetType('TaleWorlds.Core.MissionMode', $true)
    $aiType = $native.GetType('TaleWorlds.MountAndBlade.Mission+MissionTeamAITypeEnum', $true)
    $behaviorListType = [Collections.Generic.List``1].MakeGenericType($native.GetType('TaleWorlds.MountAndBlade.MissionBehavior', $true))
    $privateInstance = [Reflection.BindingFlags]'NonPublic,Instance'
    $cases = @(
        @{ Name='Field battle'; Mode='Battle'; AI='FieldBattle'; Expected=$true },
        @{ Name='Deployment remains supported'; Mode='Deployment'; AI='FieldBattle'; Expected=$true },
        @{ Name='Siege'; Mode='Battle'; AI='Siege'; Expected=$true },
        @{ Name='Sally out'; Mode='Battle'; AI='SallyOut'; Expected=$true },
        @{ Name='Naval battle'; Mode='Battle'; AI='NavalBattle'; Expected=$true },
        @{ Name='Naval raid'; Mode='Battle'; AI='NavalRaid'; Expected=$true },
        @{ Name='Map messenger conversation'; Mode='Conversation'; AI='NoTeamAI'; Expected=$false },
        @{ Name='Conversation with battle flags'; Mode='Conversation'; AI='FieldBattle'; Expected=$false },
        @{ Name='Conversation before mode switch'; Mode='Battle'; AI='NoTeamAI'; Expected=$false },
        @{ Name='Conversation behavior before mode switch'; Mode='Battle'; AI='FieldBattle'; Behavior='SandBox.Conversation.MissionLogics.ConversationMissionLogic'; Expected=$false },
        @{ Name='Hideout stealth'; Mode='Stealth'; AI='NoTeamAI'; Behavior='SandBox.Missions.MissionLogics.Hideout.HideoutMissionController'; Expected=$true },
        @{ Name='Barter'; Mode='Barter'; AI='FieldBattle'; Expected=$false },
        @{ Name='Duel'; Mode='Duel'; AI='FieldBattle'; Expected=$false },
        @{ Name='Replay'; Mode='Replay'; AI='FieldBattle'; Expected=$false },
        @{ Name='Cut scene'; Mode='CutScene'; AI='FieldBattle'; Expected=$false }
    )
    $count = 0
    foreach ($case in $cases) {
        $mission = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($missionType)
        [GC]::SuppressFinalize($mission)
        $behaviors = [Activator]::CreateInstance($behaviorListType)
        if ($case.Behavior) {
            $behavior = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($sandbox.GetType($case.Behavior, $true))
            [GC]::SuppressFinalize($behavior)
            $behaviors.Add($behavior)
        }
        $missionType.GetField('<MissionBehaviors>k__BackingField', $privateInstance).SetValue($mission, $behaviors)
        $missionType.GetField('_missionMode', $privateInstance).SetValue($mission, [Enum]::Parse($modeType, $case.Mode))
        $missionType.GetField('<MissionTeamAIType>k__BackingField', $privateInstance).SetValue($mission, [Enum]::Parse($aiType, $case.AI))
        $allowed = $guard.Invoke($null, [object[]]@($mission.PSObject.BaseObject))
        if ($allowed -ne $case.Expected) { throw "FAILED: $($case.Name), expected $($case.Expected), actual $allowed" }
        $count++
        Write-Output "PASS: $($case.Name) -> battle setup=$allowed"
    }
    if ($guard.Invoke($null, [object[]]@($null))) { throw 'Missing mission must not initialize a battle hero.' }
    $count++
    Write-Output "Passed $count native mission-context checks. The courier mod encounter still needs an in-game check."
}
finally { [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver) }
