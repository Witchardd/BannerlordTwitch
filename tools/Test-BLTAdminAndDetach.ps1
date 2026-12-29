param([string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$buildDirectory = Join-Path $repository 'BannerlordTwitch\build\Release\BLTAdoptAHero\bin\Win64_Shipping_Client'
$gameBin = Join-Path $GameDirectory 'bin\Win64_Shipping_Client'
$script:adminTestDirectories = @($buildDirectory, $gameBin)
$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)
    $filename = ([Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll'
    foreach ($directory in $script:adminTestDirectories) {
        $candidate = Join-Path $directory $filename
        if (Test-Path -LiteralPath $candidate) { return [Reflection.Assembly]::LoadFrom($candidate) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$harmony = $null
$script:adminCheckCount = 0
function Assert-AdminCheck([bool]$condition, [string]$label) {
    if (!$condition) { throw "FAILED: $label" }
    $script:adminCheckCount++
    Write-Output "PASS: $label"
}
try {
    $assembly = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'BLTAdoptAHero.dll'))
    $campaignBehavior = $assembly.GetType('BLTAdoptAHero.BLTAdoptAHeroCampaignBehavior', $true)
    $parse = $campaignBehavior.GetMethod('ParseCompensation', [Reflection.BindingFlags]'NonPublic,Static')
    function Parse-Grant([string[]]$values) {
        $arguments = [Collections.Generic.List[string]]::new()
        foreach ($value in $values) { $arguments.Add($value) }
        return $parse.Invoke($null, [object[]]@(,$arguments.PSObject.BaseObject))
    }
    $request = Parse-Grant @('all','8000000','100000','auto')
    Assert-AdminCheck (!$request.Apply -and $request.Gold -eq 8000000 -and $request.Xp -eq 100000) 'Bulk compensation defaults to preview with exact gold and XP amounts'
    $request = Parse-Grant @('@Viewer','0','100000','Riding','apply')
    Assert-AdminCheck ($request.Apply -and $request.Target -eq 'Viewer' -and $request.Skill -eq 'Riding') 'A specific viewer and skill can be explicitly awarded XP only'
    $request = Parse-Grant @('all','8000000','0','apply')
    Assert-AdminCheck ($request.Apply -and $request.Skill -eq 'auto' -and $request.Xp -eq 0) 'Gold-only grants accept an explicit apply action'
    foreach ($bad in @(
        @('all','-1','1000'), @('all','1000','-1'), @('all','0','0'),
        @('all','2147483648','1'), @('all','1000','500','apply','apply'), @('all','1000')
    )) {
        $rejected = $false
        try { $null = Parse-Grant $bad } catch { $rejected = $true }
        Assert-AdminCheck $rejected ('Invalid grant rejected: ' + ($bad -join ' '))
    }
    $split = $campaignBehavior.GetMethod('SplitCompensationXp', [Reflection.BindingFlags]'NonPublic,Static')
    $shares = $split.Invoke($null,[object[]]@(100001,3))
    Assert-AdminCheck (($shares | Measure-Object -Sum).Sum -eq 100001 -and ($shares | Measure-Object -Maximum).Maximum - ($shares | Measure-Object -Minimum).Minimum -le 1) 'Class-skill XP distribution preserves the full total without multiplying the award'

    $null = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory '0Harmony.dll'))
    $native = [Reflection.Assembly]::LoadFrom((Join-Path $gameBin 'TaleWorlds.MountAndBlade.dll'))
    $facade = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\netstandard.dll'
    $references = @([object].Assembly.Location, $facade, (Join-Path $buildDirectory '0Harmony.dll')) + @('TaleWorlds.MountAndBlade.dll','TaleWorlds.Core.dll','TaleWorlds.Library.dll','TaleWorlds.Engine.dll','TaleWorlds.DotNet.dll' | ForEach-Object { Join-Path $gameBin $_ })
    Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System;
using System.Reflection;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using System.Runtime.Serialization;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using TaleWorlds.MountAndBlade;
using TaleWorlds.Core;
using TaleWorlds.Library;
public static class DetachmentProbe
{
    public class RTSLogic
    {
        public RTSControl ControlTroopLogic = new RTSControl();
    }
    public class RTSControl
    {
        public bool Spectator = true;
        public bool Fail;
        public bool ForceControlAgent(Agent agent)
        {
            if(Fail) throw new InvalidOperationException("Simulated RTS failure");
            Spectator=false;
            agent.Controller=AgentControllerType.Player;
            return true;
        }
    }
    private sealed class AnimationStub : RealProxy
    {
        public AnimationStub(Type type) : base(type) { }
        public override IMessage Invoke(IMessage message)
        {
            var call=(IMethodCallMessage)message;
            var result=((MethodInfo)call.MethodBase).ReturnType;
            object value=result==typeof(void) || !result.IsValueType ? null : Activator.CreateInstance(result);
            return new ReturnMessage(value,null,0,call.LogicalCallContext,call);
        }
    }
    public static void InstallAnimationStub(Type apiType)
    {
        var field=apiType.GetField("IMBAnimation",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
        field.SetValue(null,new AnimationStub(field.FieldType).GetTransparentProxy());
    }
    public static int DetachCalls, AttachCalls;
    public static int ReissuedOrders;
    public static Agent EngageEnemy;
    public static int EngageCalls;
    public static bool LastEngageForced;
    public static bool FindEnemy(ref Agent __result) { __result=EngageEnemy; return false; }
    public static bool ApplyEngage(Agent __0, bool __2) { EngageCalls++; LastEngageForced=__2; return false; }
    public static bool Paused = true;
    public static Agent.WatchState WatchState;
    private static Dictionary<Agent,AgentControllerType> Controllers = new Dictionary<Agent,AgentControllerType>();
    public static bool FailDetach;
    public static Formation LastLeft;
    private static FieldInfo FormationField = typeof(Agent).GetField("_formation", BindingFlags.Instance|BindingFlags.NonPublic);
    private static FieldInfo DetachmentField = typeof(Agent).GetField("_detachment", BindingFlags.Instance|BindingFlags.NonPublic);
    private static FieldInfo UnitsField = typeof(Formation).GetField("_detachedUnits", BindingFlags.Instance|BindingFlags.NonPublic);
    public static Formation NewFormation()
    {
        var f = (Formation)FormatterServices.GetUninitializedObject(typeof(Formation));
        GC.SuppressFinalize(f);
        UnitsField.SetValue(f, new MBList<Agent>());
        typeof(Formation).GetField("_looseDetachedUnits",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(f,new MBList<Agent>());
        return f;
    }
    public static Agent NewAgent(Formation f)
    {
        var a = (Agent)FormatterServices.GetUninitializedObject(typeof(Agent));
        GC.SuppressFinalize(a); FormationField.SetValue(a,f); Controllers[a]=AgentControllerType.AI; return a;
    }
    public static void Transfer(Agent a, Formation f)
    {
        ((MBList<Agent>)UnitsField.GetValue(a.Formation)).Remove(a);
        FormationField.SetValue(a,f); DetachmentField.SetValue(a,null);
    }
    public static bool SetDetachment(Agent __instance, IDetachment __0) { DetachmentField.SetValue(__instance,__0); return false; }
    public static bool GetController(Agent __instance, ref AgentControllerType __result) { __result=Controllers[__instance]; return false; }
    public static bool SetController(Agent __instance, AgentControllerType __0)
    {
        if(__0==AgentControllerType.Player && __instance.IsDetachedFromFormation)
        {
            __instance.Detachment.RemoveAgent(__instance);
            Attach(__instance.Formation,__instance);
        }
        Controllers[__instance]=__0; return false;
    }
    public static bool SetPaused(bool __0) { Paused=__0; return false; }
    public static bool SetWatch(Agent.WatchState __0) { WatchState=__0; return false; }
    public static bool NoCommonAI(ref CommonAIComponent __result) { __result=null; return false; }
    public static bool RidingOrder(ref RidingOrder __result) { __result=default(RidingOrder); return false; }
    public static bool Reissue() { ReissuedOrders++; return false; }
    public static bool IsActive(ref bool __result) { __result=true; return false; }
    public static bool NoOp() { return false; }
    public static bool NoAI(ref HumanAIComponent __result) { __result=null; return false; }
    public static bool GetFlags(ref Agent.AIScriptedFrameFlags __result) { __result=Agent.AIScriptedFrameFlags.None; return false; }
    public static bool Detach(Formation __instance, Agent __0)
    {
        DetachCalls++;
        if(FailDetach) throw new InvalidOperationException("Formation transfer in progress");
        var units=(MBList<Agent>)UnitsField.GetValue(__instance);
        if(units.Contains(__0)) throw new InvalidOperationException("Double detach");
        units.Add(__0); return false;
    }
    public static bool Attach(Formation __instance, Agent __0)
    {
        AttachCalls++; ((MBList<Agent>)UnitsField.GetValue(__instance)).Remove(__0);
        DetachmentField.SetValue(__0,null); return false;
    }
    public static bool Leave(Formation __instance, IDetachment __0)
    {
        LastLeft=__instance; __0.OnFormationLeave(__instance); return false;
    }
    // Run the game's actual detached-vs-grid removal branch. Stop before campaign, team,
    // and engine notifications, which require a running renderer and battle.
    public static IEnumerable<CodeInstruction> RemovalBookkeeping(IEnumerable<CodeInstruction> instructions)
    {
        foreach(var instruction in instructions)
        {
            var method=instruction.operand as MethodInfo;
            if(method!=null && method.DeclaringType==typeof(Agent) && method.Name=="get_Character")
            {
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Ret);
                yield break;
            }
            yield return instruction;
        }
    }
}
'@
    $harmony = [HarmonyLib.Harmony]::new('BLT.Tests.DetachLifecycle')
    # Native agent static initialization asks for animation indices; no renderer runs in this test process.
    [DetachmentProbe]::InstallAnimationStub($native.GetType('TaleWorlds.MountAndBlade.MBAPI',$true))
    function Patch-Probe([Reflection.MethodBase]$original,[string]$probeName) {
        $prefix = [HarmonyLib.HarmonyMethod]::new([DetachmentProbe].GetMethod($probeName))
        $null = $harmony.Patch($original,$prefix)
    }
    $agentType = $native.GetType('TaleWorlds.MountAndBlade.Agent', $true)
    $formationType = $native.GetType('TaleWorlds.MountAndBlade.Formation', $true)
    Patch-Probe ($agentType.GetMethod('IsActive')) 'IsActive'
    Patch-Probe ($agentType.GetProperty('Detachment').SetMethod) 'SetDetachment'
    Patch-Probe ($agentType.GetProperty('Controller').GetMethod) 'GetController'
    Patch-Probe ($agentType.GetProperty('Controller').SetMethod) 'SetController'
    Patch-Probe ($agentType.GetProperty('CommonAIComponent').GetMethod) 'NoCommonAI'
    Patch-Probe ($agentType.GetMethod('SetIsAIPaused')) 'SetPaused'
    Patch-Probe ($agentType.GetMethod('SetWatchState')) 'SetWatch'
    Patch-Probe ($agentType.GetMethod('ClearTargetFrame')) 'NoOp'
    Patch-Probe ($agentType.GetMethod('ForceAiBehaviorSelection')) 'NoOp'
    Patch-Probe ($agentType.GetMethod('SetRidingOrder')) 'NoOp'
    Patch-Probe ($formationType.GetProperty('RidingOrder').GetMethod) 'RidingOrder'
    Patch-Probe ($native.GetType('TaleWorlds.MountAndBlade.MovementOrder').GetMethod('OnUnitJoinOrLeave')) 'Reissue'
    Patch-Probe ($agentType.GetProperty('HumanAIComponent').GetMethod) 'NoAI'
    Patch-Probe ($agentType.GetMethod('GetScriptedFlags')) 'GetFlags'
    foreach ($method in @('SetDetachmentWeight','DisableScriptedMovement','DisableScriptedCombatMovement','SetAutomaticTargetSelection','SetScriptedFlags','SetScriptedCombatFlags','SetTargetFormationIndex','InvalidateTargetAgent','TryRemoveAllDetachmentScores')) {
        Patch-Probe ($agentType.GetMethod($method)) 'NoOp'
    }
    Patch-Probe ($formationType.GetMethod('JoinDetachment')) 'NoOp'
    Patch-Probe ($formationType.GetMethod('LeaveDetachment')) 'Leave'
    Patch-Probe ($formationType.GetMethod('DetachUnit')) 'Detach'
    Patch-Probe ($formationType.GetMethod('AttachUnit')) 'Attach'
    $core = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'BannerlordTwitch.dll'))
    Patch-Probe ($core.GetType('BannerlordTwitch.Util.Log').GetMethod('Exception')) 'NoOp'
    $behaviorType = $assembly.GetType('BLTAdoptAHero.BLTHeroDetachmentBehavior', $true)
    $behavior = [Activator]::CreateInstance($behaviorType,$true)
    $oldFormation = [DetachmentProbe]::NewFormation()
    $newFormation = [DetachmentProbe]::NewFormation()
    $agent = [DetachmentProbe]::NewAgent($oldFormation)
    $detach = $behaviorType.GetMethod('Detach')
    $attach = $behaviorType.GetMethod('Attach')
    $isDetached = $behaviorType.GetMethod('IsDetached')
    $detachFailure = $detach.Invoke($behavior,[object[]]@($agent))
    Assert-AdminCheck ($null -eq $detachFailure -and [DetachmentProbe]::DetachCalls -eq 1 -and $isDetached.Invoke($behavior,[object[]]@($agent))) 'Detach removes a hero from native formation bookkeeping exactly once'
    $detachFailure = $detach.Invoke($behavior,[object[]]@($agent))
    Assert-AdminCheck ($detachFailure -eq 'Already detached' -and [DetachmentProbe]::DetachCalls -eq 1) 'Repeated detach does not duplicate native removals'
    [DetachmentProbe]::Transfer($agent,$newFormation)
    Assert-AdminCheck (!$isDetached.Invoke($behavior,[object[]]@($agent))) 'External formation transfer invalidates stale BLT ownership'
    $detachFailure = $detach.Invoke($behavior,[object[]]@($agent))
    Assert-AdminCheck ($null -eq $detachFailure -and $agent.Formation -eq $newFormation -and [DetachmentProbe]::LastLeft -eq $oldFormation -and $isDetached.Invoke($behavior,[object[]]@($agent))) 'Detach recovers in the new formation and unregisters from the old parent'
    $null = $attach.Invoke($behavior,[object[]]@($agent))
    Assert-AdminCheck (!$isDetached.Invoke($behavior,[object[]]@($agent)) -and !$agent.IsDetachedFromFormation -and $agent.Formation -eq $newFormation) 'Attach clears BLT and native ownership without moving the hero back to the old formation'
    [DetachmentProbe]::FailDetach = $true
    $detachFailure = $detach.Invoke($behavior,[object[]]@($agent))
    Assert-AdminCheck ($null -ne $detachFailure -and !$isDetached.Invoke($behavior,[object[]]@($agent))) 'Native detach failures report an error instead of false success'
    [DetachmentProbe]::FailDetach = $false
    $detachFailure = $detach.Invoke($behavior,[object[]]@($agent))
    Assert-AdminCheck ($null -eq $detachFailure -and $isDetached.Invoke($behavior,[object[]]@($agent))) 'Detachment remains usable after a failed transfer attempt'
    $nativeRemove = $formationType.GetMethod('RemoveUnit',[Reflection.BindingFlags]'Public,NonPublic,Instance')
    $null = $harmony.Patch($nativeRemove,$null,$null,[HarmonyLib.HarmonyMethod]::new([DetachmentProbe].GetMethod('RemovalBookkeeping')))
    $previousLeft = [DetachmentProbe]::LastLeft
    $behaviorType.GetMethod('OnAgentRemoved').Invoke($behavior,[object[]]@($agent,$null,[TaleWorlds.Core.AgentState]::Unconscious,[Activator]::CreateInstance([TaleWorlds.MountAndBlade.KillingBlow])))
    Assert-AdminCheck ($agent.IsDetachedFromFormation -and $newFormation.DetachedUnits.Contains($agent) -and [DetachmentProbe]::LastLeft -eq $previousLeft) 'Early knockout callback preserves native detached membership and defers unregistering'
    $nativeRemove.Invoke($newFormation,[object[]]@($agent))
    Assert-AdminCheck (!$agent.IsDetachedFromFormation -and !$newFormation.DetachedUnits.Contains($agent)) 'Actual native removal takes the detached branch without touching invalid grid indices'
    $behaviorType.GetMethod('OnMissionTick').Invoke($behavior,[object[]]@([single]0.1))
    Assert-AdminCheck ([DetachmentProbe]::LastLeft -eq $newFormation -and !$isDetached.Invoke($behavior,[object[]]@($agent))) 'Next tick retires the empty detachment after native knockout removal'
    $behaviorType.GetMethod('OnMissionTick').Invoke($behavior,[object[]]@([single]0.1))
    Assert-AdminCheck (!$agent.IsDetachedFromFormation -and !$newFormation.DetachedUnits.Contains($agent)) 'Later ticks do not reattach or remove a knocked-out hero twice'
    $controlled = [DetachmentProbe]::NewAgent($newFormation)
    $null = $detach.Invoke($behavior,[object[]]@($controlled))
    $controlled.Controller = [TaleWorlds.Core.AgentControllerType]::Player
    $beforeControlTick = [DetachmentProbe]::DetachCalls
    $behaviorType.GetMethod('OnMissionTick').Invoke($behavior,[object[]]@([single]0.1))
    Assert-AdminCheck ([DetachmentProbe]::DetachCalls -eq $beforeControlTick -and !$controlled.IsDetachedFromFormation) 'BLT ticks leave player-controlled heroes attached and do not fight RTS control'
    $failureWhileControlled = $detach.Invoke($behavior,[object[]]@($controlled))
    Assert-AdminCheck ($null -ne $failureWhileControlled -and [DetachmentProbe]::DetachCalls -eq $beforeControlTick) 'Viewer detach commands reject a hero currently controlled by the player'
    $reviveType = $assembly.GetType('BLTAdoptAHero.RevivePlayerMissionBehavior',$true)
    $beforeRestoreOrders = [DetachmentProbe]::ReissuedOrders
    $reviveType.GetMethod('ReturnBorrowedAgentToAI',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,[object[]]@($controlled))
    Assert-AdminCheck ($controlled.Controller -eq [TaleWorlds.Core.AgentControllerType]::AI -and ![DetachmentProbe]::Paused -and [DetachmentProbe]::WatchState -eq [TaleWorlds.MountAndBlade.Agent+WatchState]::Alarmed) 'Revive handoff restores AI control, clears pause, and wakes the borrowed hero for combat'
    Assert-AdminCheck ([DetachmentProbe]::ReissuedOrders -eq $beforeRestoreOrders + 1 -and $controlled.Formation -eq $newFormation) 'AI handoff reissues existing movement orders without transferring the hero to another formation'
    $behaviorType.GetMethod('ResumeAfterPlayerControl',[Reflection.BindingFlags]'NonPublic,Instance').Invoke($behavior,[object[]]@($controlled))
    Assert-AdminCheck ($isDetached.Invoke($behavior,[object[]]@($controlled)) -and [DetachmentProbe]::DetachCalls -eq $beforeControlTick + 1) 'Returning a borrowed BLT restores its tracked detachment exactly once'
    $rts = [DetachmentProbe+RTSLogic]::new()
    $restoreRTS = $reviveType.GetMethod('RestoreRTSControl',[Reflection.BindingFlags]'NonPublic,Static')
    $restoreRTS.Invoke($null,[object[]]@($rts,$controlled))
    Assert-AdminCheck (!$rts.ControlTroopLogic.Spectator -and $controlled.Controller -eq [TaleWorlds.Core.AgentControllerType]::Player) 'Revive uses the RTS troop handoff to leave spectator mode and restore player control'
    $rejected = $false
    try { $restoreRTS.Invoke($null,[object[]]@([object]::new(),$controlled)) } catch { $rejected=$true }
    Assert-AdminCheck $rejected 'Unsupported RTS interfaces fail explicitly instead of reporting a successful revive'
    $rts.ControlTroopLogic.Fail = $true
    $rejected = $false
    try { $restoreRTS.Invoke($null,[object[]]@($rts,$controlled)) } catch { $rejected=$_.Exception.GetBaseException().Message -eq 'Simulated RTS failure' }
    Assert-AdminCheck $rejected 'RTS camera handoff errors propagate to the revive rollback and cancellation path'
    Patch-Probe ($behaviorType.GetMethod('FindClosestEnemy',[Reflection.BindingFlags]'NonPublic,Static')) 'FindEnemy'
    Patch-Probe ($behaviorType.GetMethod('ApplyEngage',[Reflection.BindingFlags]'NonPublic,Static')) 'ApplyEngage'
    $engage = $behaviorType.GetMethod('Engage')
    $rangedHero = [DetachmentProbe]::NewAgent($newFormation)
    [DetachmentProbe]::EngageEnemy = [DetachmentProbe]::NewAgent($oldFormation)
    $beforeEngageDetach = [DetachmentProbe]::DetachCalls
    $failure = $engage.Invoke($behavior,[object[]]@($rangedHero))
    Assert-AdminCheck ($null -eq $failure -and $isDetached.Invoke($behavior,[object[]]@($rangedHero)) -and [DetachmentProbe]::DetachCalls -eq $beforeEngageDetach + 1) 'Engage automatically detaches an attached hero exactly once'
    $failure = $engage.Invoke($behavior,[object[]]@($rangedHero))
    Assert-AdminCheck ($null -eq $failure -and [DetachmentProbe]::DetachCalls -eq $beforeEngageDetach + 1 -and [DetachmentProbe]::LastEngageForced) 'Repeated Engage reissues the order without duplicate formation removals'
    $beforeEngageTick = [DetachmentProbe]::EngageCalls
    $behaviorType.GetMethod('OnMissionTick').Invoke($behavior,[object[]]@([single]0.1))
    Assert-AdminCheck ([DetachmentProbe]::EngageCalls -eq $beforeEngageTick + 1 -and ![DetachmentProbe]::LastEngageForced) 'Engage continues through normal mission ticks'
    [DetachmentProbe]::Transfer($rangedHero,$oldFormation)
    $behaviorType.GetMethod('OnMissionTick').Invoke($behavior,[object[]]@([single]0.1))
    Assert-AdminCheck ($isDetached.Invoke($behavior,[object[]]@($rangedHero)) -and $rangedHero.Formation -eq $oldFormation) 'Engage survives an external formation transfer and repairs its detachment'
    $rangedHero.Controller = [TaleWorlds.Core.AgentControllerType]::Player
    $beforeControlledEngage = [DetachmentProbe]::EngageCalls
    $failure = $engage.Invoke($behavior,[object[]]@($rangedHero))
    $behaviorType.GetMethod('OnMissionTick').Invoke($behavior,[object[]]@([single]0.1))
    Assert-AdminCheck ($null -ne $failure -and [DetachmentProbe]::EngageCalls -eq $beforeControlledEngage) 'Viewer Engage orders and ticks leave a player-controlled hero alone'
    $rangedHero.Controller = [TaleWorlds.Core.AgentControllerType]::AI
    $behaviorType.GetMethod('ResumeAfterPlayerControl',[Reflection.BindingFlags]'NonPublic,Instance').Invoke($behavior,[object[]]@($rangedHero))
    Assert-AdminCheck ([DetachmentProbe]::EngageCalls -eq $beforeControlledEngage + 1 -and [DetachmentProbe]::LastEngageForced) 'Returning RTS control to AI resumes Engage'
    [DetachmentProbe]::EngageEnemy = $null
    $idleHero = [DetachmentProbe]::NewAgent($newFormation)
    $beforeIdleDetach = [DetachmentProbe]::DetachCalls
    $failure = $engage.Invoke($behavior,[object[]]@($idleHero))
    Assert-AdminCheck ($null -ne $failure -and [DetachmentProbe]::DetachCalls -eq $beforeIdleDetach -and !$isDetached.Invoke($behavior,[object[]]@($idleHero))) 'Engage with no active enemies reports failure without detaching the hero'
    Write-Output "Passed $script:adminCheckCount admin/formation checks. RTS battle AI requires an in-game test."
}
catch { Write-Output $_.Exception.ToString(); throw }
finally {
    if ($null -ne $harmony) { $harmony.UnpatchAll('BLT.Tests.DetachLifecycle') }
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
