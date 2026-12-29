param(
 [ValidateSet('TAOM','BLT')][string]$Logging='TAOM',
 [string]$GameDirectory='E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550'
)
$ErrorActionPreference='Stop'
$script:apiTestBin=Join-Path (Split-Path $PSScriptRoot -Parent) 'BannerlordTwitch/build/Release/BannerlordTwitch/bin/Win64_Shipping_Client'
$script:loggingTestDll=if($Logging -eq 'TAOM'){
 Join-Path $GameDirectory 'Modules/TAOM.Dependencies/bin/Win64_Shipping_Client/Microsoft.Extensions.Logging.Abstractions.dll'
}else{Join-Path $script:apiTestBin 'Microsoft.Extensions.Logging.Abstractions.dll'}
$resolver=[ResolveEventHandler]{param($sender,$eventArgs)
 $name=([Reflection.AssemblyName]::new($eventArgs.Name)).Name
 if($name -eq 'Microsoft.Extensions.Logging.Abstractions'){return [Reflection.Assembly]::LoadFrom($script:loggingTestDll)}
 $path=Join-Path $script:apiTestBin ($name+'.dll')
 if(Test-Path -LiteralPath $path){return [Reflection.Assembly]::LoadFrom($path)}
 return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
try{
 $loggingAssembly=[Reflection.Assembly]::LoadFrom($script:loggingTestDll)
 $core=[Reflection.Assembly]::LoadFrom((Join-Path $script:apiTestBin 'BannerlordTwitch.dll'))
 $apiAssembly=[Reflection.Assembly]::LoadFrom((Join-Path $script:apiTestBin 'TwitchLib.Api.dll'))
 $apiType=$apiAssembly.GetType('TwitchLib.Api.TwitchAPI',$true)
 $constructor=$apiType.GetConstructors()[0]
 $actualLogging=$constructor.GetParameters()[0].ParameterType.Assembly.GetName().Version
 if($actualLogging -ne $loggingAssembly.GetName().Version){throw 'Test did not reproduce the selected logging version'}
 $factory=$core.GetType('BannerlordTwitch.TwitchApiFactory',$true).GetMethod('Create',[Reflection.BindingFlags]'NonPublic,Static')
 # Construct clients only: no authentication, settings files, API calls, or network requests.
 foreach($clientType in @('BannerlordTwitch.CustomTwitchHttpClient','BannerlordTwitch.Dummy.AffiliateSpoofingHttpCallHandler')){
  $clientConstructor=$core.GetType($clientType,$true).GetConstructors()[0]
  $defaults=@($clientConstructor.GetParameters() | ForEach-Object DefaultValue)
  $client=$clientConstructor.Invoke($defaults)
  $api=$factory.Invoke($null,[object[]]@($client))
  if($api.GetType() -ne $apiType -or $null -eq $api.Settings -or $null -eq $api.Helix){throw 'Twitch API initialization failed'}
  Write-Output "PASS: $clientType initializes Twitch API with $Logging logging $actualLogging"
 }
 $rejected=$false
 try{$null=$factory.Invoke($null,[object[]]@($null))}catch{$rejected=$_.Exception.GetBaseException() -is [ArgumentNullException]}
 if(!$rejected){throw 'Null HTTP client was not rejected'}
 Write-Output 'PASS: Null HTTP client rejected without constructing an API client'
 $factoryType=$core.GetType('BannerlordTwitch.TwitchApiFactory',$true)
 $chat=$factoryType.GetMethod('CreateChatClient',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,[object[]]@($null))
 if($chat.GetType().FullName -ne 'TwitchLib.Client.TwitchClient'){throw 'Chat client initialization failed'}
 Write-Output "PASS: Chat client initializes with $Logging logging without connecting"
 $eventSub=$factoryType.GetMethod('CreateEventSubClient',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@())
 if($eventSub.GetType().FullName -ne 'TwitchLib.EventSub.Websockets.EventSubWebsocketClient'){throw 'EventSub initialization failed'}
 Write-Output "PASS: EventSub client initializes with $Logging logging without connecting"
}finally{[AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)}
