param([string]$GameDirectory='E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$script:annoTestDirs=@((Join-Path $repo 'BannerlordTwitch/build/Release/BLTAdoptAHero/bin/Win64_Shipping_Client'),(Join-Path $GameDirectory 'bin/Win64_Shipping_Client'))
$resolver=[ResolveEventHandler]{param($sender,$eventArgs)
 foreach($dir in $script:annoTestDirs){$path=Join-Path $dir (([Reflection.AssemblyName]::new($eventArgs.Name)).Name+'.dll');if(Test-Path -LiteralPath $path){return [Reflection.Assembly]::LoadFrom($path)}}
 return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$checks=0
function Assert-Anno([bool]$ok,[string]$label){if(!$ok){throw "FAILED: $label"};$script:checks++;Write-Output "PASS: $label"}
try{
 $assembly=[Reflection.Assembly]::LoadFrom((Join-Path $script:annoTestDirs[0] 'BLTAdoptAHero.dll'))
 Assert-Anno (@($assembly.GetReferencedAssemblies() | Where-Object Name -Like 'AD1*').Count -eq 0) 'BLT has no mandatory dependency on Anno Domini DLLs'
 $compat=$assembly.GetType('BLTAdoptAHero.AnnoDominiCompatibility',$true)
 $static=[Reflection.BindingFlags]'NonPublic,Static'
 Assert-Anno (!$compat.GetProperty('Enabled',$static).GetValue($null)) 'Anno Domini behavior is disabled outside that conversion'
 $campaign=[Reflection.Assembly]::LoadFrom((Join-Path $script:annoTestDirs[1] 'TaleWorlds.CampaignSystem.dll'))
 $type=$campaign.GetType('TaleWorlds.CampaignSystem.CharacterObject',$true)
 $field=$type.GetField('<UpgradeTargets>k__BackingField',[Reflection.BindingFlags]'NonPublic,Instance')
 function New-Troop($children){$t=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($type);$array=[Array]::CreateInstance($type,@($children).Count);for($i=0;$i -lt $array.Length;$i++){$array.SetValue($children[$i],$i)};$field.SetValue($t,$array);return $t}
 $leaf=New-Troop @()
 $child=New-Troop @($leaf)
 $asymmetric=New-Troop @($leaf,$child)
 $path=$compat.GetMethod('HasRetinueUpgradePath',$static)
 Assert-Anno ($path.Invoke($null,[object[]]@($asymmetric))) 'Retinue selection accepts a valid second branch when the first branch is terminal'
 Assert-Anno (!$path.Invoke($null,[object[]]@($child))) 'Default retinue selection retains its two-step progression requirement'
 $compat.GetField('enabled',$static).SetValue($null,$true)
 Assert-Anno ($path.Invoke($null,[object[]]@($child))) 'Anno Domini short levy/household trees can be recruited'
 Assert-Anno (!$path.Invoke($null,[object[]]@($leaf)) -and !$path.Invoke($null,[object[]]@($null))) 'Null and terminal non-militia roots cannot produce broken upgrades'
 foreach($module in @('BannerlordTwitch','BLTAdoptAHero','BLTBuffet','BLTConfigure')){
  [xml]$manifest=Get-Content -LiteralPath (Join-Path $repo ('BannerlordTwitch/'+$module+'/_Module/SubModule.xml'))
  foreach($id in @('AD1401P','AD1401.WarSails')){
   $dep=$manifest.Module.DependedModules.DependedModule | Where-Object Id -eq $id
   $meta=$manifest.Module.DependedModuleMetadatas.DependedModuleMetadata | Where-Object id -eq $id
   Assert-Anno ($dep.Optional -eq 'true' -and $meta.optional -eq 'true' -and $meta.order -eq 'LoadBeforeThis') "$module loads after optional $id"
  }
 }
 $data=Join-Path $GameDirectory 'Modules/AD1401P/ModuleData'
 $cultures=@{}
 foreach($f in Get-ChildItem (Join-Path $data spcultures) -Filter '*.xml'){[xml]$xml=Get-Content $f.FullName;foreach($node in $xml.SelectNodes('//Culture')){$cultures[$node.id]=$node}}
 $troops=@{}
 foreach($dir in @('trooptrees','spnpccharacters','spnpccharactertemplates')){
  foreach($f in Get-ChildItem (Join-Path $data $dir) -Filter '*.xml'){[xml]$xml=Get-Content $f.FullName;foreach($node in $xml.SelectNodes('//NPCCharacter')){$troops[$node.id]=$node}}
 }
 $wanderers=@()
 foreach($f in Get-ChildItem (Join-Path $data spspecialcharacters) -Filter '*.xml'){[xml]$xml=Get-Content $f.FullName;$wanderers+=@($xml.SelectNodes('//NPCCharacter') | Where-Object occupation -eq Wanderer)}
 $main=@($cultures.Values | Where-Object is_main_culture -eq 'true')
 Assert-Anno ($main.Count -eq 34) 'Installed conversion provides 34 main historical cultures'
 Assert-Anno ($wanderers.Count -eq 353) 'Installed conversion provides 353 wanderer templates'
 $missing=@($wanderers | Where-Object {!$cultures.ContainsKey($_.culture.Replace('Culture.','')) -or $_.is_template -ne 'true'})
 Assert-Anno ($missing.Count -eq 0) 'Every wanderer has a resolvable culture and is marked as an adoption template'
 $missingRoots=@()
 foreach($culture in $main){foreach($attribute in @('basic_troop','elite_basic_troop')){
  $id=$culture.GetAttribute($attribute).Replace('NPCCharacter.','')
  if(!$troops.ContainsKey($id)){$missingRoots+=$id}
 }}
 Assert-Anno ($missingRoots.Count -eq 0) 'All main-culture basic and household troop roots resolve for retinue recruitment'
 $missingTrees=@()
 foreach($troop in $troops.Values){foreach($target in $troop.SelectNodes('./upgrade_targets/upgrade_target')){if(!$troops.ContainsKey($target.id.Replace('NPCCharacter.',''))){$missingTrees+=$target.id}}}
 Assert-Anno ($missingTrees.Count -eq 0) 'Every installed historical troop upgrade target resolves'
 Write-Output "Passed $checks Anno Domini compatibility checks. A real AD1401 campaign is still required for gameplay validation."
}finally{[AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)}
