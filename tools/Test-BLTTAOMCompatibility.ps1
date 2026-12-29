param([string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550')
$ErrorActionPreference='Stop'
$build=Join-Path (Split-Path $PSScriptRoot -Parent) 'BannerlordTwitch/build/Release/BLTAdoptAHero/bin/Win64_Shipping_Client'
$script:taomTestDirs=@($build,(Join-Path $GameDirectory 'bin/Win64_Shipping_Client'))
$script:taomTestDirs += @('Native','SandBox','SandBoxCore','CustomBattle' | ForEach-Object { Join-Path $GameDirectory ('Modules/'+$_+'/bin/Win64_Shipping_Client') })
$resolver=[ResolveEventHandler]{param($sender,$eventArgs)
 foreach($directory in $script:taomTestDirs){
  $path=Join-Path $directory (([Reflection.AssemblyName]::new($eventArgs.Name)).Name+'.dll')
  if(Test-Path -LiteralPath $path){return [Reflection.Assembly]::LoadFrom($path)}
 }
 return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$flags=[Reflection.BindingFlags]'NonPublic,Instance'
$static=[Reflection.BindingFlags]'NonPublic,Static'
$checks=0
function Assert-TAOM([bool]$ok,[string]$label){if(!$ok){throw "FAILED: $label"};$script:checks++;Write-Output "PASS: $label"}
try{
 $assembly=[Reflection.Assembly]::LoadFrom((Join-Path $build 'BLTAdoptAHero.dll'))
 Assert-TAOM (@($assembly.GetReferencedAssemblies() | Where-Object Name -Like 'NavalDLC*').Count -eq 0) 'BLT hero assembly no longer requires War Sails assemblies to load'
 try { $types=$assembly.GetTypes() }
 catch {
  $failure=$_.Exception.GetBaseException()
  if($failure -is [Reflection.ReflectionTypeLoadException]){$failure.LoaderExceptions | ForEach-Object Message | Sort-Object -Unique | Write-Output}
  throw
 }
 Assert-TAOM ($types.Count -gt 100) 'BLT type discovery succeeds without loading War Sails'
 $null=[Reflection.Assembly]::LoadFrom((Join-Path $build '0Harmony.dll'))
 $patchType=$assembly.GetType('BLTAdoptAHero.BLTSummonBehavior+Patch_IsAnyTeamsUnfilled',$true)
 $harmony=[HarmonyLib.Harmony]::new('BLT.Tests.OptionalNaval')
 $null=$harmony.CreateClassProcessor($patchType).Patch()
 $tradePatch=$assembly.GetType('BLTAdoptAHero.BLT_Suppress_OnShipOwnerChanged_Exception',$true)
 $null=$harmony.CreateClassProcessor($tradePatch).Patch()
 Assert-TAOM (@([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -like 'NavalDLC*' }).Count -eq 0) 'Optional naval Harmony patch skips safely with War Sails absent'
 foreach($module in @('BannerlordTwitch','BLTAdoptAHero','BLTBuffet','BLTConfigure')){
  [xml]$manifest=Get-Content -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) ('BannerlordTwitch/'+$module+'/_Module/SubModule.xml'))
  $naval=$manifest.Module.DependedModules.DependedModule | Where-Object Id -eq NavalDLC
  $metadata=$manifest.Module.DependedModuleMetadatas.DependedModuleMetadata | Where-Object id -eq NavalDLC
  Assert-TAOM ($naval.Optional -eq 'true' -and $metadata.optional -eq 'true') "$module declares War Sails optional in both launcher formats"
 }
 $compat=$assembly.GetType('BLTAdoptAHero.TaomCompatibility',$true)
 Assert-TAOM (!$compat.GetProperty('Enabled',$static).GetValue($null)) 'Compatibility stays disabled when TAOM is not loaded'
 $canUse=$compat.GetMethod('CanUseItem',$static)
 Assert-TAOM ($canUse.Invoke($null,[object[]]@($null,$null))) 'Non-TAOM equipment checks preserve existing behavior'
 $catalogType=$compat.GetNestedType('RaceItemCatalog',[Reflection.BindingFlags]'NonPublic')
 $catalog=[Activator]::CreateInstance($catalogType,$true)
 $add=$catalogType.GetMethod('Add',$flags)
 $allows=$catalogType.GetMethod('Allows',$flags)
 $creatureOnly=$catalogType.GetMethod('IsCreatureOnly',$flags)
 foreach($entry in @(@(0,'human_armor'),@(1,'dwarf_armor'),@(0,'shared_hood'),@(1,'shared_hood'),@(9,'troll_club'))){$null=$add.Invoke($catalog,[object[]]@($entry[0],$entry[1]))}
 Assert-TAOM ($allows.Invoke($catalog,[object[]]@(1,'dwarf_armor'))) 'Race-specific armor is accepted for its own race'
 Assert-TAOM (!$allows.Invoke($catalog,[object[]]@(0,'dwarf_armor'))) 'Race-specific armor is rejected for a different race'
 Assert-TAOM ($allows.Invoke($catalog,[object[]]@(0,'shared_hood')) -and $allows.Invoke($catalog,[object[]]@(1,'shared_hood'))) 'Shared armor remains available to races whose outfits reference it'
 Assert-TAOM (!$allows.Invoke($catalog,[object[]]@(1,'unknown_armor'))) 'Unknown armor fails closed rather than guessing its fit'
 $races=[Collections.Generic.HashSet[int]]::new();$null=$races.Add(0);$null=$races.Add(1)
 Assert-TAOM ($creatureOnly.Invoke($catalog,[object[]]@('troll_club',$races))) 'Creature-only weapons are excluded from humanoid equipment'
 Assert-TAOM (!$creatureOnly.Invoke($catalog,[object[]]@('crafted_sword',$races))) 'Uncatalogued ordinary weapons retain normal usability checks'
 $core=[Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin/Win64_Shipping_Client/TaleWorlds.Core.dll'))
 $campaignAssembly=[Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin/Win64_Shipping_Client/TaleWorlds.CampaignSystem.dll'))
 $characterType=$campaignAssembly.GetType('TaleWorlds.CampaignSystem.CharacterObject',$true)
 $basic=$core.GetType('TaleWorlds.Core.BasicCharacterObject',$true)
 $itemType=$core.GetType('TaleWorlds.Core.ItemObject',$true)
 $armorType=$core.GetType('TaleWorlds.Core.ArmorComponent',$true)
 $character=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($characterType)
 $basic.GetField('<Race>k__BackingField',$flags).SetValue($character,1)
 function New-Armor([string]$id){
  $item=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($itemType)
  $itemType.GetProperty('StringId').SetValue($item,$id)
  $armor=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($armorType)
  $itemType.GetField('<ItemComponent>k__BackingField',$flags).SetValue($item,$armor)
  return $item
 }
 $compat.GetField('catalog',$static).SetValue($null,$catalog)
 $compat.GetField('humanoidRaces',$static).SetValue($null,$races)
 $compat.GetField('enabled',$static).SetValue($null,$true)
 Assert-TAOM ($canUse.Invoke($null,[object[]]@($character,(New-Armor 'dwarf_armor')))) 'Production selector accepts a matching dwarf outfit item'
 Assert-TAOM (!$canUse.Invoke($null,[object[]]@($character,(New-Armor 'human_armor')))) 'Production selector rejects human-only armor for a dwarf'
 Assert-TAOM (!$canUse.Invoke($null,[object[]]@($character,(New-Armor 'unknown_armor')))) 'Production selector rejects unknown armor'
 $horseType=$core.GetType('TaleWorlds.Core.HorseComponent',$true)
 $monsterType=$core.GetType('TaleWorlds.Core.Monster',$true)
 function New-Mount([string]$id,[string]$monsterId){
  $item=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($itemType)
  $itemType.GetProperty('StringId').SetValue($item,$id)
  $horse=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($horseType)
  $monster=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($monsterType)
  $monsterType.GetProperty('StringId').SetValue($monster,$monsterId)
  $horseType.GetField('<Monster>k__BackingField',$flags).SetValue($horse,$monster)
  $itemType.GetField('<ItemComponent>k__BackingField',$flags).SetValue($item,$horse)
  return $item
 }
 $null=$add.Invoke($catalog,[object[]]@(1,'ordinary_horse'))
 $null=$add.Invoke($catalog,[object[]]@(1,'special_elephant'))
 Assert-TAOM ($canUse.Invoke($null,[object[]]@($character,(New-Mount 'ordinary_horse' 'horse')))) 'Standard mounts referenced by the rider race remain available'
 Assert-TAOM (!$canUse.Invoke($null,[object[]]@($character,(New-Mount 'special_elephant' 'elephant')))) 'Special creature mounts stay excluded even when an outfit references them'
 $taom=Join-Path $GameDirectory 'Modules/TAOM/ModuleData'
 [xml]$wanderers=Get-Content -LiteralPath (Join-Path $taom 'taom_wanderers.xml')
 $rosters=@{}
 [xml]$nativeOutfits=Get-Content -LiteralPath (Join-Path $GameDirectory 'Modules/SandBoxCore/ModuleData/sandboxcore_equipment_sets.xml')
 foreach($roster in $nativeOutfits.SelectNodes('//EquipmentRoster')){$rosters[$roster.id]=$roster}
 foreach($file in Get-ChildItem -LiteralPath (Join-Path $taom 'equipmentsets') -Filter '*.xml'){
  [xml]$outfits=Get-Content -LiteralPath $file.FullName
  foreach($roster in $outfits.SelectNodes('//EquipmentRoster')){$rosters[$roster.id]=$roster}
 }
 $all=$wanderers.SelectNodes('//NPCCharacter')
 $resolved=0
 foreach($wanderer in $all){
  foreach($reference in $wanderer.SelectNodes('./Equipments/EquipmentSet')){
   if($rosters.ContainsKey($reference.id) -and $rosters[$reference.id].SelectNodes('.//Equipment').Count -gt 0){$resolved++;break}
  }
 }
 Assert-TAOM ($all.Count -gt 300 -and $resolved -eq $all.Count) "Installed wanderers have resolvable equipment rosters ($resolved/$($all.Count))"
 $raceNames=@($all | ForEach-Object {if($_.race){$_.race}else{'human'}} | Sort-Object -Unique)
 Assert-TAOM ($raceNames -contains 'dwarf' -and $raceNames -contains 'orc' -and $raceNames -contains 'human') 'Installed templates provide human, dwarf, and orc adoption sources'
 Write-Output "Passed $checks TAOM checks. Runtime adoption, spawning, retinue, and save/reload still require an in-game test."
}finally{[AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)}
