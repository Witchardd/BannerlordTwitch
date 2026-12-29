$ErrorActionPreference='Stop'
$build=Join-Path (Split-Path $PSScriptRoot -Parent) 'BannerlordTwitch/build/Release/BannerlordTwitch/bin/Win64_Shipping_Client'
$script:eventSubRecoveryBin=$build
$resolver=[ResolveEventHandler]{param($sender,$eventArgs)
 $path=Join-Path $script:eventSubRecoveryBin (([Reflection.AssemblyName]::new($eventArgs.Name)).Name+'.dll')
 if(Test-Path -LiteralPath $path){return [Reflection.Assembly]::LoadFrom($path)}
 return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$harmony=$null
$checks=0
function Assert-Recovery([bool]$ok,[string]$label){if(!$ok){throw "FAILED: $label"};$script:checks++;Write-Output "PASS: $label"}
try{
 $core=[Reflection.Assembly]::LoadFrom((Join-Path $build 'BannerlordTwitch.dll'))
 $null=[Reflection.Assembly]::LoadFrom((Join-Path $build '0Harmony.dll'))
 $eventSub=[Reflection.Assembly]::LoadFrom((Join-Path $build 'TwitchLib.EventSub.Websockets.dll'))
 Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
public static class EventSubRetryProbe {
 public static int Attempts, InitialAttempts, Delays, Disconnects, Mode;
 public static bool HoldDelay;
 public static TaskCompletionSource<bool> Pending;
 static List<string> messages=new List<string>();
 public static void Reset(){Attempts=InitialAttempts=Delays=Disconnects=Mode=0;HoldDelay=false;Pending=null;lock(messages)messages.Clear();}
 public static bool Reconnect(ref Task<bool> __result){
  int count=Interlocked.Increment(ref Attempts);
  if(Pending!=null)__result=Pending.Task;
  else if(Mode==2 && count==1)__result=Task.FromException<bool>(new InvalidOperationException("outer error",new System.IO.IOException("connection reset")));
  else __result=Task.FromResult(Mode==0 || count>1 && Mode!=3);
  return false;
 }
 public static bool Connect(ref Task<bool> __result){Interlocked.Increment(ref InitialAttempts);__result=Task.FromResult(false);return false;}
 public static bool Disconnect(ref Task<bool> __result){Interlocked.Increment(ref Disconnects);__result=Task.FromResult(true);return false;}
 public static bool Delay(CancellationToken __0,ref Task __result){Interlocked.Increment(ref Delays);__result=HoldDelay?Task.Delay(Timeout.Infinite,__0):Task.CompletedTask;return false;}
 public static bool Log(string __0){lock(messages)messages.Add(__0);return false;}
 public static string[] Messages(){lock(messages)return messages.ToArray();}
 public static bool WaitForAttempt(){return SpinWait.SpinUntil(()=>Attempts>0,2000);}
 public static bool WaitForDelay(){return SpinWait.SpinUntil(()=>Delays>0,2000);}
}
'@
 $harmony=[HarmonyLib.Harmony]::new('BLT.Tests.EventSubRecovery')
 $wrapper=$core.GetType('BannerlordTwitch.Twitch.TwitchEventSubSocket',$true)
 $client=$eventSub.GetType('TwitchLib.EventSub.Websockets.EventSubWebsocketClient',$true)
 $private=[Reflection.BindingFlags]'NonPublic,Instance'
 function Patch-Recovery($method,[string]$probe){$null=$harmony.Patch($method,[HarmonyLib.HarmonyMethod]::new([EventSubRetryProbe].GetMethod($probe)))}
 Patch-Recovery ($client.GetMethod('ReconnectAsync')) 'Reconnect'
 Patch-Recovery ($client.GetMethod('ConnectAsync')) 'Connect'
 Patch-Recovery ($client.GetMethod('DisconnectAsync')) 'Disconnect'
 Patch-Recovery ($wrapper.GetMethod('WaitToRetry',[Reflection.BindingFlags]'NonPublic,Static')) 'Delay'
 $log=$core.GetType('BannerlordTwitch.Util.Log',$true)
 foreach($name in @('Trace','Info','Error','LogFeedSystem')){Patch-Recovery ($log.GetMethod($name)) 'Log'}
 function New-Socket {
  [EventSubRetryProbe]::Reset()
  $socket=$wrapper.GetConstructors()[0].Invoke([object[]]@($null))
  $wrapper.GetField('_isStarted',$private).SetValue($socket,$true)
  $wrapper.GetField('_lifetime',$private).SetValue($socket,[Threading.CancellationTokenSource]::new())
  return $socket
 }
 function Disconnect-Event($socket){return $wrapper.GetMethod('OnWebsocketDisconnected',$private).Invoke($socket,[object[]]@($null,[EventArgs]::Empty))}
 function Wait-Recovery($socket){$task=$wrapper.GetField('_reconnectTask',$private).GetValue($socket);if(!$task.Wait(2000)){throw 'Recovery worker did not finish'};return $task}
 function Stop-Socket($socket){$task=$wrapper.GetMethod('StopAsync').Invoke($socket,[object[]]@([Threading.CancellationToken]::None));if(!$task.Wait(2000)){throw 'Stop did not finish'}}

 $socket=New-Socket
 [EventSubRetryProbe]::Pending=[Threading.Tasks.TaskCompletionSource[bool]]::new()
 $callback=Disconnect-Event $socket
 Assert-Recovery ($callback.IsCompleted -and [EventSubRetryProbe]::WaitForAttempt()) 'Disconnect callback completes while reconnect is still pending'
 $null=Disconnect-Event $socket
 Assert-Recovery ([EventSubRetryProbe]::Attempts -eq 1) 'Overlapping disconnect events share one recovery worker'
 [EventSubRetryProbe]::Pending.SetResult($true)
 $null=Wait-Recovery $socket
 Assert-Recovery ([EventSubRetryProbe]::Attempts -eq 1 -and [EventSubRetryProbe]::Delays -eq 0) 'Successful reconnect exits without scheduling another attempt'
 Stop-Socket $socket

 $socket=New-Socket
 [EventSubRetryProbe]::Mode=1
 $null=Disconnect-Event $socket
 $null=Wait-Recovery $socket
 Assert-Recovery ([EventSubRetryProbe]::Attempts -eq 2 -and [EventSubRetryProbe]::Delays -eq 1) 'False reconnect result backs off once and retries successfully'
 Stop-Socket $socket

 $socket=New-Socket
 [EventSubRetryProbe]::Mode=2
 $null=Disconnect-Event $socket
 $null=Wait-Recovery $socket
 Assert-Recovery ([EventSubRetryProbe]::Attempts -eq 2 -and [EventSubRetryProbe]::Delays -eq 1) 'A reconnect exception does not terminate recovery'
 $messages=[EventSubRetryProbe]::Messages() -join "`n"
 Assert-Recovery ($messages.Contains('outer error') -and $messages.Contains('connection reset')) 'Logs preserve the outer error and underlying connection failure'
 Stop-Socket $socket

 $socket=New-Socket
 [EventSubRetryProbe]::Mode=3
 [EventSubRetryProbe]::HoldDelay=$true
 $null=Disconnect-Event $socket
 Assert-Recovery ([EventSubRetryProbe]::WaitForDelay()) 'Failed reconnect enters a cancellable retry delay'
 Stop-Socket $socket
 $null=Wait-Recovery $socket
 $null=Disconnect-Event $socket
 Assert-Recovery ([EventSubRetryProbe]::Attempts -eq 1) 'Stopping BLT cancels the delay and prevents further reconnects'

 $socket=New-Socket
 [EventSubRetryProbe]::Pending=[Threading.Tasks.TaskCompletionSource[bool]]::new()
 $null=Disconnect-Event $socket
 $null=[EventSubRetryProbe]::WaitForAttempt()
 Stop-Socket $socket
 [EventSubRetryProbe]::Pending.SetResult($true)
 $null=Wait-Recovery $socket
 Assert-Recovery ([EventSubRetryProbe]::Disconnects -eq 2 -and [EventSubRetryProbe]::Attempts -eq 1) 'A connection completing after shutdown is closed rather than resurrected'

 $socket=New-Socket
 $wrapper.GetField('_isStarted',$private).SetValue($socket,$false)
 $task=$wrapper.GetMethod('StartAsync').Invoke($socket,[object[]]@([Threading.CancellationToken]::None))
 if(!$task.Wait(2000)){throw 'Initial connection did not finish'}
 $null=Wait-Recovery $socket
 Assert-Recovery ([EventSubRetryProbe]::InitialAttempts -eq 1 -and [EventSubRetryProbe]::Attempts -eq 1) 'Initial connection failure also starts automatic recovery'
 Stop-Socket $socket
 Write-Output "Passed $checks EventSub recovery checks without network requests or authentication."
}finally{
 if($null -ne $harmony){$harmony.UnpatchAll('BLT.Tests.EventSubRecovery')}
 [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
