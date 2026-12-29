param([string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$buildDirectory = Join-Path $repository 'BannerlordTwitch\build\Release\BLTAdoptAHero\bin\Win64_Shipping_Client'
$script:reviveTestDirectories = @($buildDirectory,(Join-Path $GameDirectory 'bin\Win64_Shipping_Client'),(Join-Path $GameDirectory 'Modules\SandBox\bin\Win64_Shipping_Client'))
$resolver = [ResolveEventHandler] {
    param($sender,$eventArgs)
    $filename = ([Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll'
    foreach ($directory in $script:reviveTestDirectories) {
        $candidate = Join-Path $directory $filename
        if (Test-Path -LiteralPath $candidate) { return [Reflection.Assembly]::LoadFrom($candidate) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$harmony = $null
$script:reviveCheckCount = 0
function Assert-Revive([bool]$condition,[string]$description) {
    if (!$condition) { throw "FAILED: $description" }
    $script:reviveCheckCount++
    Write-Output "PASS: $description"
}
try {
    $assembly = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'BLTAdoptAHero.dll'))
    $behaviorType = $assembly.GetType('BLTAdoptAHero.RevivePlayerMissionBehavior',$true)
    $eligibilityType = $behaviorType.GetNestedType('Eligibility',[Reflection.BindingFlags]'NonPublic')
    $privateStatic = [Reflection.BindingFlags]'NonPublic,Static'
    $privateInstance = [Reflection.BindingFlags]'NonPublic,Instance'
    $check = $behaviorType.GetMethod('GetIneligibilityReason',$privateStatic)
    function New-Eligibility {
        $state = [Activator]::CreateInstance($eligibilityType,$true)
        foreach ($field in @('CampaignActive','SupportedBattle','Ready','KnockoutRecorded','HasAgentSlot')) { $eligibilityType.GetField($field).SetValue($state,$true) }
        return $state
    }
    $state = New-Eligibility
    Assert-Revive ($null -eq $check.Invoke($null,[object[]]@($state.PSObject.BaseObject))) 'An eligible battlefield knockout can be revived'
    foreach ($flag in @('CampaignActive','SupportedBattle','Ready','KnockoutRecorded','HasAgentSlot','Ending','HeroDead','PlayerActive','Pending','Used')) {
        $state = New-Eligibility
        $oldValue = $eligibilityType.GetField($flag).GetValue($state)
        $eligibilityType.GetField($flag).SetValue($state,!$oldValue)
        Assert-Revive ($null -ne $check.Invoke($null,[object[]]@($state.PSObject.BaseObject))) "Ineligible state rejected: $flag"
    }
    $health = $behaviorType.GetMethod('RestoredHealth',$privateStatic)
    Assert-Revive ($health.Invoke($null,[object[]]@([single]200,50)) -eq 100) 'Default revive restores 50 percent of maximum health'
    Assert-Revive ($health.Invoke($null,[object[]]@([single]60,100)) -eq 60) 'Configured full health is capped at maximum health'
    Assert-Revive ($health.Invoke($null,[object[]]@([single]60,1)) -eq 1) 'A small health percentage still restores at least one HP'
    foreach ($values in @(@([single]0,50),@([single]100,0),@([single]100,101),@([single]::NaN,50),@([single]::PositiveInfinity,50))) {
        $rejected = $false
        try { $null = $health.Invoke($null,[object[]]@($values[0],$values[1])) } catch { $rejected = $true }
        Assert-Revive $rejected 'Invalid health settings are rejected'
    }

    # Keep the production queue, checks, callbacks, and mission-end behavior; replace only live game queries/spawning.
    Add-Type -TypeDefinition @'
using System;
using System.Reflection;
public static class RevivePlayerProbe
{
    public static object Template;
    public static bool Read(object __instance, bool executing, ref object __result)
    {
        __result=Snapshot(__instance,executing); return false;
    }
    public static int Spawns, Successes, Failures;
    public static int Gold=100000, Charges;
    public static int Balance() { return Gold; }
    public static void Spend(int amount) { Gold-=amount; Charges++; }
    public static bool SpawnFailure, ThrowSuccess, ThrowFailure;
    public static object Snapshot(object behavior, bool executing)
    {
        var type=Template.GetType();
        var value=Activator.CreateInstance(type,true);
        foreach(var field in type.GetFields()) field.SetValue(value,field.GetValue(Template));
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        type.GetField("Pending").SetValue(value,!executing &&
            (behavior.GetType().GetField("pending",flags).GetValue(behavior)!=null ||
             (bool)behavior.GetType().GetField("reviving",flags).GetValue(behavior)));
        type.GetField("Used").SetValue(value,behavior.GetType().GetField("used",flags).GetValue(behavior));
        return value;
    }
    public static bool Spawn(object __instance, object __0)
    {
        Spawns++;
        if(SpawnFailure) throw new InvalidOperationException("Simulated spawn failure");
        var payment=__0.GetType().GetField("Payment").GetValue(__0);
        if(payment!=null) payment.GetType().GetMethod("Commit",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(payment,null);
        __instance.GetType().GetField("used",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(__instance,true);
        __0.GetType().GetMethod("NotifySuccess").Invoke(__0,new object[]{"Revived"});
        return false;
    }
    public static void Success(string message) { Successes++; if(ThrowSuccess) throw new Exception("Notification failed"); }
    public static void Failure(string message) { Failures++; if(ThrowFailure) throw new Exception("Notification failed"); }
    public static bool NoOp() { return false; }
    public static void Reset() { Spawns=Successes=Failures=Charges=0; Gold=100000; SpawnFailure=ThrowSuccess=ThrowFailure=false; }
}
'@
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory '0Harmony.dll'))
    $harmony = [HarmonyLib.Harmony]::new('BLT.Tests.RevivePlayer')
    $null = $harmony.Patch($behaviorType.GetMethod('ReadEligibility',$privateInstance),[HarmonyLib.HarmonyMethod]::new([RevivePlayerProbe].GetMethod('Read')))
    $null = $harmony.Patch($behaviorType.GetMethod('PerformRevive',$privateInstance),[HarmonyLib.HarmonyMethod]::new([RevivePlayerProbe].GetMethod('Spawn')))
    $core = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'BannerlordTwitch.dll'))
    $null = $harmony.Patch($core.GetType('BannerlordTwitch.Util.Log').GetMethod('Exception'),[HarmonyLib.HarmonyMethod]::new([RevivePlayerProbe].GetMethod('NoOp')))
    $null = $harmony.Patch($core.GetType('BannerlordTwitch.Util.Log').GetMethod('Error'),[HarmonyLib.HarmonyMethod]::new([RevivePlayerProbe].GetMethod('NoOp')))
    $success = [Delegate]::CreateDelegate([Action[string]],[RevivePlayerProbe].GetMethod('Success'))
    $failure = [Delegate]::CreateDelegate([Action[string]],[RevivePlayerProbe].GetMethod('Failure'))
    $queue = $behaviorType.GetMethod('TryQueue',$privateInstance)
    $tick = $behaviorType.GetMethod('OnMissionTick')
    $end = $behaviorType.GetMethod('OnEndMission',$privateInstance)
    function New-ReviveBehavior {
        [RevivePlayerProbe]::Reset()
        [RevivePlayerProbe]::Template = New-Eligibility
        return [Activator]::CreateInstance($behaviorType,$true)
    }
    function Queue-Revive($behavior,$payment=$null) { return $queue.Invoke($behavior,[object[]]@(50,$success,$failure,$payment)) }
    $paymentType = $behaviorType.GetNestedType('Payment',[Reflection.BindingFlags]'NonPublic')
    $balance = [Delegate]::CreateDelegate([Func[int]],[RevivePlayerProbe].GetMethod('Balance'))
    $spend = [Delegate]::CreateDelegate([Action[int]],[RevivePlayerProbe].GetMethod('Spend'))
    function New-Payment([int]$cost=50000) { return $paymentType.GetConstructors($privateInstance)[0].Invoke([object[]]@($cost,$balance,$spend)) }
    $behavior = New-ReviveBehavior
    Assert-Revive ($null -eq (Queue-Revive $behavior) -and [RevivePlayerProbe]::Spawns -eq 0) 'A valid request queues without spawning inside the redemption callback'
    Assert-Revive ($null -ne (Queue-Revive $behavior)) 'A simultaneous second redemption is rejected'
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Spawns -eq 1 -and [RevivePlayerProbe]::Successes -eq 1 -and [RevivePlayerProbe]::Failures -eq 0) 'The mission tick completes one queued revive exactly once'
    Assert-Revive ($null -ne (Queue-Revive $behavior)) 'A successful revive consumes the once-per-battle allowance'
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Spawns -eq 1) 'Later mission ticks cannot replay a completed request'
    $behavior = New-ReviveBehavior
    $null = Queue-Revive $behavior
    $eligibilityType.GetField('Ending').SetValue([RevivePlayerProbe]::Template,$true)
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Spawns -eq 0 -and [RevivePlayerProbe]::Failures -eq 1) 'A battle ending after redemption is rechecked and cancelled before spawning'
    $behavior = New-ReviveBehavior
    [RevivePlayerProbe]::SpawnFailure = $true
    $null = Queue-Revive $behavior
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Failures -eq 1 -and [RevivePlayerProbe]::Successes -eq 0) 'A failed spawn cancels the redemption exactly once'
    [RevivePlayerProbe]::SpawnFailure = $false
    Assert-Revive ($null -eq (Queue-Revive $behavior)) 'A failed spawn permits a later retry'
    $behavior = New-ReviveBehavior
    $null = Queue-Revive $behavior
    $null = $end.Invoke($behavior,@())
    $null = $end.Invoke($behavior,@())
    Assert-Revive ([RevivePlayerProbe]::Failures -eq 1 -and [RevivePlayerProbe]::Spawns -eq 0) 'Mission exit cancels a pending redemption only once'
    $behavior = New-ReviveBehavior
    [RevivePlayerProbe]::ThrowSuccess = $true
    $null = Queue-Revive $behavior
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Successes -eq 1 -and [RevivePlayerProbe]::Failures -eq 0 -and $null -ne (Queue-Revive $behavior)) 'A completion-notification failure cannot trigger a refund or a second revive'
    $behavior = New-ReviveBehavior
    $payment = New-Payment
    Assert-Revive ($null -eq (Queue-Revive $behavior $payment) -and [RevivePlayerProbe]::Gold -eq 100000) 'A paid redemption queues without deducting gold before revival'
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Gold -eq 50000 -and [RevivePlayerProbe]::Charges -eq 1 -and [RevivePlayerProbe]::Successes -eq 1) 'Successful revival charges exactly 50000 gold from the supplied payer'
    $paymentType.GetMethod('Commit',$privateInstance).Invoke($payment,@())
    Assert-Revive ([RevivePlayerProbe]::Gold -eq 50000 -and [RevivePlayerProbe]::Charges -eq 1) 'Payment commit cannot double-charge on repeated completion'
    $behavior = New-ReviveBehavior
    [RevivePlayerProbe]::Gold = 49999
    Assert-Revive ($null -ne (Queue-Revive $behavior (New-Payment)) -and [RevivePlayerProbe]::Charges -eq 0) 'Insufficient BLT gold rejects redemption without charging or spawning'
    $behavior = New-ReviveBehavior
    $null = Queue-Revive $behavior (New-Payment)
    [RevivePlayerProbe]::Gold = 100
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Spawns -eq 0 -and [RevivePlayerProbe]::Gold -eq 100 -and [RevivePlayerProbe]::Failures -eq 1) 'Balance changes before the next tick cancel safely without a partial charge'
    $behavior = New-ReviveBehavior
    [RevivePlayerProbe]::SpawnFailure = $true
    $null = Queue-Revive $behavior (New-Payment)
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Charges -eq 0 -and [RevivePlayerProbe]::Gold -eq 100000 -and [RevivePlayerProbe]::Failures -eq 1) 'Failed revival preserves all payer gold and cancels the redemption'
    $behavior = New-ReviveBehavior
    $null = Queue-Revive $behavior (New-Payment)
    $null = $end.Invoke($behavior,@())
    Assert-Revive ([RevivePlayerProbe]::Charges -eq 0 -and [RevivePlayerProbe]::Gold -eq 100000) 'Mission exit before revival never charges BLT gold'
    $behavior = New-ReviveBehavior
    [RevivePlayerProbe]::ThrowSuccess = $true
    $null = Queue-Revive $behavior (New-Payment)
    $null = $tick.Invoke($behavior,[object[]]@([single]0.1))
    Assert-Revive ([RevivePlayerProbe]::Charges -eq 1 -and [RevivePlayerProbe]::Gold -eq 50000 -and [RevivePlayerProbe]::Failures -eq 0) 'A Twitch completion notification failure cannot refund or charge a successful revive twice'
    Write-Output "Passed $script:reviveCheckCount revive checks. Live agent spawning, camera control, and battle results still require an in-game test."
}
finally {
    if ($null -ne $harmony) { $harmony.UnpatchAll('BLT.Tests.RevivePlayer') }
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
