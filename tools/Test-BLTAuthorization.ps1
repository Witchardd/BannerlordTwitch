param([string]$AuthPath='C:\Users\richa\Documents\Mount and Blade II Bannerlord\Configs\Bannerlord-Twitch-Auth.yaml')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$bin=Join-Path $repo 'BannerlordTwitch/build/Release/BLTConfigure/bin/Win64_Shipping_Client'
$core=Join-Path $repo 'BannerlordTwitch/build/Release/BannerlordTwitch/bin/Win64_Shipping_Client'
Add-Type -Path (Join-Path $core 'YamlDotNet.dll')
$null=[Reflection.Assembly]::LoadFrom((Join-Path $core 'Newtonsoft.Json.dll'))
$assembly=[Reflection.Assembly]::LoadFrom((Join-Path $bin 'BLTConfigure.dll'))
$helper=$assembly.GetType('BLTConfigure.TwitchAuthHelper',$true)
$validate=$helper.GetMethod('ValidateAPIToken')
function Check-Token([string]$token){$task=$validate.Invoke($null,[object[]]@($token));return $task.GetAwaiter().GetResult()}
$empty=Check-Token ''
if($empty.IsAuthorized -or !$empty.Message.Contains('no token')){throw 'Empty-token check failed'}
Write-Output 'PASS: Empty token receives a clear authorization message'
$auth=[YamlDotNet.Serialization.DeserializerBuilder]::new().Build().Deserialize([IO.StringReader]::new([IO.File]::ReadAllText($AuthPath)))
# Exercise simultaneous requests: credentials must remain scoped to their own request.
$goodTask=$validate.Invoke($null,[object[]]@([string]$auth['AccessToken']))
$badTask=$validate.Invoke($null,[object[]]@('blt-invalid-test-token'))
$good=$goodTask.GetAwaiter().GetResult()
$bad=$badTask.GetAwaiter().GetResult()
if(!$good.IsAuthorized){throw ('Saved-token validation failed: '+$good.Message)}
Write-Output 'PASS: Saved token is accepted by the actual Configure validation helper'
if($bad.IsAuthorized -or !$bad.Message.Contains('Twitch rejected')){throw ('Invalid-token validation failed: '+$bad.Message)}
Write-Output 'PASS: Simultaneous invalid token is rejected without interfering with the valid token'
