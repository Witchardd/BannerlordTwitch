param(
    [string]$GameDirectory = 'E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord 261550'
)

# Offline contract tests. These exercise the production archive reader without starting a campaign.
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$buildDirectory = Join-Path $repository 'BannerlordTwitch\build\Release\BLTAdoptAHero\bin\Win64_Shipping_Client'
$script:migrationAssemblyDirectories = @($buildDirectory, (Join-Path $GameDirectory 'bin\Win64_Shipping_Client'))
$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)
    $filename = ([Reflection.AssemblyName]::new($eventArgs.Name)).Name + '.dll'
    foreach ($directory in $script:migrationAssemblyDirectories) {
        $candidate = Join-Path $directory $filename
        if (Test-Path -LiteralPath $candidate) { return [Reflection.Assembly]::LoadFrom($candidate) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$archivePath = Join-Path ([IO.Path]::GetTempPath()) ('blt-migration-test-' + [guid]::NewGuid().ToString('N') + '.json')
$script:migrationTestCount = 0
try {
    $assembly = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'BLTAdoptAHero.dll'))
    $service = $assembly.GetType('BLTAdoptAHero.Migration.CharacterMigration', $true)
    $read = $service.GetMethod('ReadArchive', [Reflection.BindingFlags]'NonPublic,Static')
    $jsonAssembly = [Reflection.Assembly]::LoadFrom((Join-Path $buildDirectory 'Newtonsoft.Json.dll'))
    $jsonType = $jsonAssembly.GetType('Newtonsoft.Json.JsonConvert', $true)
    $settingsType = $jsonAssembly.GetType('Newtonsoft.Json.JsonSerializerSettings', $true)
    $serialize = $jsonType.GetMethod('SerializeObject', [type[]]@([object], $settingsType))
    $settings = $service.GetField('JsonSettings', [Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
    $fixture = @'
{
  "Version": 1, "SourceCampaignId": "old-campaign", "GameVersion": "test", "RulesFingerprint": "test",
  "Heroes": [{
    "Origin": "old-campaign:hero1", "Owner": "viewer", "Name": "Viewer [BLT]", "LegacyName": null,
    "CultureId": "empire", "IsFemale": false, "Race": 0, "Age": 27.125, "Body": "appearance",
    "Iteration": 1, "EquipmentTier": 5, "ClassLevel": 2,
    "ClassId": "11111111-1111-1111-1111-111111111111", "EquipmentClassId": "11111111-1111-1111-1111-111111111111",
    "Level": 30, "TotalXp": 16777217, "Gold": 16777219, "SpentGold": 123456789,
    "UnspentAttributes": 2, "UnspentFocus": 3, "PurchasedRetinueSlots": 4,
    "Skills": [{ "Id": "Riding", "Level": 182, "Xp": 12345.625, "Focus": 5 }],
    "Attributes": { "vigor": 10 }, "Perks": ["perk1"],
    "Retinue": [{ "TroopId": "archer", "Level": 3 }],
    "Retinue2": [{ "TroopId": "cavalry", "Level": 5 }],
    "TotalStats": { "TotalKills": 1234 },
    "ClassStats": [{ "ClassId": "11111111-1111-1111-1111-111111111111", "Statistic": "TotalKills", "Value": 500 }],
    "Achievements": ["22222222-2222-2222-2222-222222222222"],
    "AchievementPowers": ["22222222-2222-2222-2222-222222222222"],
    "BattleEquipment": [{ "Slot": 0, "ItemId": "crafted", "ModifierId": "custom1" }],
    "CivilianEquipment": [], "CustomItems": [{ "Slot": -1, "ItemId": "crafted", "ModifierId": "custom1" }]
  }],
  "Items": { "crafted": { "Id": "crafted", "Name": "Viewer's Sword", "CraftingTemplateId": "sword", "CultureId": null, "Pieces": [null, { "Id": "blade", "Scale": 109 }, null, null], "ContentFingerprint": "test" } },
  "Modifiers": { "custom1": { "StringId": "custom1", "Name": "Custom", "CustomName": null, "Damage": 15, "Speed": 0, "MissileSpeed": 0, "Armor": 0, "HitPoints": 0, "StackCount": 0, "MountSpeed": 0.25, "Maneuver": 0, "ChargeDamage": 0, "MountHitPoints": 0 } }
}
'@
    function Read-TestArchive([string]$json) {
        [IO.File]::WriteAllText($archivePath, $json, [Text.UTF8Encoding]::new($false))
        return $read.Invoke($null, [object[]]@($archivePath.PSObject.BaseObject))
    }
    function Assert-Migration([bool]$condition, [string]$description) {
        if (!$condition) { throw "FAILED: $description" }
        $script:migrationTestCount++
        Write-Output "PASS: $description"
    }
    function Assert-Rejected([string]$json, [string]$description) {
        $rejected = $false
        try { $null = Read-TestArchive $json } catch { $rejected = $true }
        Assert-Migration $rejected $description
    }

    foreach ($adapter in @('SetSkillXp', 'SetTotalXp', 'SetFocus', 'PerkValues')) {
        $method = $service.GetField($adapter, [Reflection.BindingFlags]'NonPublic,Static').GetValue($null)
        Assert-Migration ($null -ne $method) "Native development adapter exists: $adapter"
    }

    $coreAssembly = [Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin\Win64_Shipping_Client\TaleWorlds.Core.dll'))
    $elementType = $coreAssembly.GetType('TaleWorlds.Core.WeaponDesignElement', $true)
    $pieceTypes = $coreAssembly.GetType('TaleWorlds.Core.CraftingPiece+PieceTypes', $true)
    $capturePiece = $service.GetMethod('CaptureCraftingPiece', [Reflection.BindingFlags]'NonPublic,Static')
    foreach ($slot in @('Blade', 'Guard', 'Handle', 'Pommel')) {
        $pieceTypeValue = [Enum]::Parse($pieceTypes, $slot)
        $placeholder = $elementType.GetMethod('GetInvalidPieceForType').Invoke($null, [object[]]@($pieceTypeValue.PSObject.BaseObject))
        Assert-Migration ($null -ne $placeholder.CraftingPiece -and !$placeholder.IsValid) "Native unused $slot slot uses a non-null invalid piece"
        $capturedPiece = $capturePiece.Invoke($null, [object[]]@($placeholder.PSObject.BaseObject))
        Assert-Migration ($null -eq $capturedPiece) "Export preserves unused $slot slot as an empty recipe slot"
    }
    $nativePieceType = $coreAssembly.GetType('TaleWorlds.Core.CraftingPiece', $true)
    $nativePiece = [Activator]::CreateInstance($nativePieceType, $true)
    $nativePieceType.GetProperty('IsValid').SetValue($nativePiece, $true, $null)
    $nativePieceType.GetProperty('StringId').SetValue($nativePiece, 'regression_blade', $null)
    $validElement = $elementType.GetMethod('CreateUsablePiece').Invoke($null, [object[]]@($nativePiece.PSObject.BaseObject, 109))
    $validCapture = $capturePiece.Invoke($null, [object[]]@($validElement.PSObject.BaseObject))
    Assert-Migration ($validCapture.Id -eq 'regression_blade' -and $validCapture.Scale -eq 109) 'Real crafting pieces retain their content ID and scale'

    $result = Read-TestArchive $fixture
    $itemType = $coreAssembly.GetType('TaleWorlds.Core.ItemObject', $true)
    $stockItem = [Activator]::CreateInstance($itemType, [object[]]@('regression_stock_weapon'))
    $localizationAssembly = [Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin\Win64_Shipping_Client\TaleWorlds.Localization.dll'))
    $textType = $localizationAssembly.GetType('TaleWorlds.Localization.TextObject', $true)
    $stockName = [Activator]::CreateInstance($textType, [object[]]@("Stock Weapon", $null))
    $itemType.GetProperty('Name').SetValue($stockItem, $stockName, $null)
    $fingerprint = $service.GetMethod('ItemFingerprint', [Reflection.BindingFlags]'NonPublic,Static').Invoke($null, [object[]]@($stockItem.PSObject.BaseObject))
    $canReuse = $service.GetMethod('CanReuseItem', [Reflection.BindingFlags]'NonPublic,Static')
    $record = $result.Item1.Items['crafted']
    $record.Id = 'regression_stock_weapon'
    $record.Name = 'Stock Weapon'
    $record.ContentFingerprint = $fingerprint
    foreach ($cultureId in @($null, 'neutral')) {
        $record.CultureId = $cultureId
        $reusable = $canReuse.Invoke($null, [object[]]@($record.PSObject.BaseObject, $stockItem.PSObject.BaseObject))
        Assert-Migration $reusable "Existing matching stock weapon can be reused despite recipe culture '$cultureId'"
    }
    $record.ContentFingerprint = 'changed-statistics'
    Assert-Migration (!$canReuse.Invoke($null, [object[]]@($record.PSObject.BaseObject, $stockItem.PSObject.BaseObject))) 'Changed stock item statistics still prevent reuse'
    # Start the remaining format checks from an unmodified archive fixture.
    $result = Read-TestArchive $fixture
    $missingReason = $service.GetMethod('GetUnavailableItemReason', [Reflection.BindingFlags]'NonPublic,Static')
    $exists = [Func[string,bool]] { param($id) return $true }
    $absent = [Func[string,bool]] { param($id) return $false }
    $itemRecord = $result.Item1.Items['crafted']
    $recipe = $itemRecord.Pieces
    $itemRecord.Pieces = $null
    $reason = $missingReason.Invoke($null, [object[]]@($itemRecord.PSObject.BaseObject, $false, $exists, $exists, $exists))
    Assert-Migration ($reason -match 'not installed') 'Missing armor is classified for an empty equipment slot'
    $itemRecord.Pieces = $recipe
    $reason = $missingReason.Invoke($null, [object[]]@($itemRecord.PSObject.BaseObject, $false, $exists, $exists, $exists))
    Assert-Migration ($null -eq $reason) 'Generated weapons with all required assets remain importable'
    $reason = $missingReason.Invoke($null, [object[]]@($itemRecord.PSObject.BaseObject, $false, $absent, $exists, $exists))
    Assert-Migration ($reason -match 'missing crafting template') 'A removed weapon template is classified for omission'
    $reason = $missingReason.Invoke($null, [object[]]@($itemRecord.PSObject.BaseObject, $false, $exists, $absent, $exists))
    Assert-Migration ($reason -match 'missing crafting piece') 'Removed mod weapon parts are classified for omission'
    $reason = $missingReason.Invoke($null, [object[]]@($itemRecord.PSObject.BaseObject, $false, $exists, $exists, $absent))
    Assert-Migration ($reason -match 'missing crafting culture') 'Unreconstructable cultureless recipes are classified for omission'
    $reason = $missingReason.Invoke($null, [object[]]@($itemRecord.PSObject.BaseObject, $true, $absent, $absent, $absent))
    Assert-Migration ($null -eq $reason) 'Existing stock weapons bypass missing recipe dependencies'

    $dictionaryType = [Collections.Generic.Dictionary``2]
    $itemsType = $dictionaryType.MakeGenericType([string], $itemType)
    $modifiersType = $dictionaryType.MakeGenericType([string], $coreAssembly.GetType('TaleWorlds.Core.ItemModifier', $true))
    $availableItems = [Activator]::CreateInstance($itemsType)
    $availableModifiers = [Activator]::CreateInstance($modifiersType)
    $entry = $result.Item1.Heroes[0].BattleEquipment[0]
    $restoreElement = $service.GetMethod('RestoreElement', [Reflection.BindingFlags]'NonPublic,Static')
    $emptyElement = $restoreElement.Invoke($null, [object[]]@($entry.PSObject.BaseObject, $availableItems.PSObject.BaseObject, $availableModifiers.PSObject.BaseObject))
    Assert-Migration ($emptyElement.IsEmpty) 'Missing equipment restores as a native empty slot before modifier lookup'
    $entry.ModifierId = $null
    $availableItems.Add('crafted', $stockItem)
    $keptElement = $restoreElement.Invoke($null, [object[]]@($entry.PSObject.BaseObject, $availableItems.PSObject.BaseObject, $availableModifiers.PSObject.BaseObject))
    Assert-Migration (!$keptElement.IsEmpty -and $keptElement.Item.StringId -eq 'regression_stock_weapon') 'Available equipment is retained alongside missing equipment'
    $equipmentType = $coreAssembly.GetType('TaleWorlds.Core.Equipment', $true)
    $equipment = [Activator]::CreateInstance($equipmentType)
    $omitted = [Collections.Generic.HashSet[string]]::new()
    $null = $omitted.Add('crafted')
    $verifyEquipment = $service.GetMethod('VerifyEquipment', [Reflection.BindingFlags]'NonPublic,Static')
    $null = $verifyEquipment.Invoke($null, [object[]]@($equipment.PSObject.BaseObject, $result.Item1.Heroes[0].BattleEquipment.PSObject.BaseObject, $result.Item1.PSObject.BaseObject, $omitted.PSObject.BaseObject))
    Assert-Migration $true 'Verification accepts intentionally empty missing-item slots'
    $rejected = $false
    try {
        $null = $verifyEquipment.Invoke($null, [object[]]@($equipment.PSObject.BaseObject, $result.Item1.Heroes[0].BattleEquipment.PSObject.BaseObject, $result.Item1.PSObject.BaseObject, [Collections.Generic.HashSet[string]]::new()))
    } catch { $rejected = $true }
    Assert-Migration $rejected 'Verification still rejects missing equipment that was not intentionally omitted'
    $elementTypeForSlot = $coreAssembly.GetType('TaleWorlds.Core.EquipmentElement', $true)
    $equipmentType.GetMethod('set_Item', [type[]]@([int], $elementTypeForSlot)).Invoke($equipment, [object[]]@(0, $keptElement.PSObject.BaseObject))
    $rejected = $false
    try {
        $null = $verifyEquipment.Invoke($null, [object[]]@($equipment.PSObject.BaseObject, $result.Item1.Heroes[0].BattleEquipment.PSObject.BaseObject, $result.Item1.PSObject.BaseObject, $omitted.PSObject.BaseObject))
    } catch { $rejected = $true }
    Assert-Migration $rejected 'Verification detects an unexpected item in an intentionally empty slot'

    $result = Read-TestArchive $fixture
    $hero = $result.Item1.Heroes[0]
    $campaignAssembly = [Reflection.Assembly]::LoadFrom((Join-Path $GameDirectory 'bin\Win64_Shipping_Client\TaleWorlds.CampaignSystem.dll'))
    $heroType = $campaignAssembly.GetType('TaleWorlds.CampaignSystem.Hero', $true)
    $developerType = $campaignAssembly.GetType('TaleWorlds.CampaignSystem.CharacterDevelopment.HeroDeveloper', $true)
    # These detached native objects require no live campaign; only their stored development values are touched.
    $nativeHero = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($heroType)
    $nativeDeveloper = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($developerType)
    $heroType.GetField('_heroDeveloper', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($nativeHero, $nativeDeveloper)
    $restoreLevel = $service.GetMethod('RestoreLevelAndPoints', [Reflection.BindingFlags]'NonPublic,Static')
    $null = $restoreLevel.Invoke($null, [object[]]@($nativeHero.PSObject.BaseObject, $hero.PSObject.BaseObject))
    Assert-Migration ($nativeHero.Level -eq 30) 'Native hero level is restored after reset, independently of XP'
    Assert-Migration ($nativeDeveloper.TotalXp -eq 16777217) 'Native total XP retains its exact saved value'
    Assert-Migration ($nativeDeveloper.UnspentAttributePoints -eq 2 -and $nativeDeveloper.UnspentFocusPoints -eq 3) 'Native unspent points are restored without level-up rewards'
    $attributeType = $coreAssembly.GetType('TaleWorlds.Core.CharacterAttribute', $true)
    $controlAttribute = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($attributeType)
    $attributeOwnerType = $coreAssembly.GetType('TaleWorlds.Core.PropertyOwner`1', $true).MakeGenericType($attributeType)
    $attributeOwner = [Activator]::CreateInstance($attributeOwnerType)
    $attributeOwner.SetPropertyValue($controlAttribute, 4)
    $heroType.GetField('_characterAttributes', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($nativeHero, $attributeOwner)
    $perkType = $campaignAssembly.GetType('TaleWorlds.CampaignSystem.CharacterDevelopment.PerkObject', $true)
    $nativePerk = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($perkType)
    $restorePerk = $service.GetMethod('RestorePerk', [Reflection.BindingFlags]'NonPublic,Static')
    # No CampaignEventDispatcher is available here: replaying OnPerkOpened would throw.
    $null = $restorePerk.Invoke($null, [object[]]@($nativeHero.PSObject.BaseObject, $nativePerk.PSObject.BaseObject))
    Assert-Migration ($nativeHero.GetPerkValue($nativePerk)) 'Native perk flag is restored without dispatching a perk-opening event'
    Assert-Migration ($nativeHero.GetAttributeValue($controlAttribute) -eq 4) 'Restoring a perk does not grant another Control attribute bonus'
    Assert-Migration ($nativeDeveloper.UnspentFocusPoints -eq 3 -and $nativeDeveloper.UnspentAttributePoints -eq 2) 'Restoring a perk does not grant extra development points'
    $null = $restorePerk.Invoke($null, [object[]]@($nativeHero.PSObject.BaseObject, $nativePerk.PSObject.BaseObject))
    Assert-Migration ($nativeHero.GetPerkValue($nativePerk) -and $nativeHero.GetAttributeValue($controlAttribute) -eq 4) 'Restoring an already present perk is idempotent'
    Assert-Migration ($hero.TotalXp -eq 16777217 -and $hero.Gold -eq 16777219 -and $hero.SpentGold -eq 123456789) 'Integer XP and gold retain precision above 2^24'
    Assert-Migration ($hero.Skills[0].Xp -eq 12345.625 -and $hero.Skills[0].Focus -eq 5 -and $hero.Attributes['vigor'] -eq 10) 'Partial skill XP, focus, and attributes survive parsing'
    Assert-Migration ($hero.Retinue[0].Level -eq 3 -and $hero.Retinue2[0].Level -eq 5 -and $hero.PurchasedRetinueSlots -eq 4) 'Both retinue rosters and purchased slots survive parsing'
    Assert-Migration ($hero.ClassStats[0].Value -eq 500 -and $hero.AchievementPowers.Count -eq 1) 'Class statistics and achievement power entitlements survive parsing'
    Assert-Migration ($result.Item1.Items['crafted'].Pieces[1].Scale -eq 109 -and $result.Item1.Modifiers['custom1'].Damage -eq 15) 'Crafted designs and custom modifier bonuses survive parsing'
    $roundTrip = $serialize.Invoke($null, [object[]]@($result.Item1.PSObject.BaseObject, $settings.PSObject.BaseObject))
    $again = Read-TestArchive $roundTrip
    Assert-Migration ($again.Item1.Heroes[0].Gold -eq $hero.Gold -and $again.Item1.Heroes[0].Skills[0].Xp -eq $hero.Skills[0].Xp) 'Typed archive survives a JSON round trip'
    $firstHash = (Read-TestArchive $fixture).Item2
    Assert-Migration ($firstHash -eq (Read-TestArchive $fixture).Item2 -and $firstHash -ne (Read-TestArchive ($fixture + ' ')).Item2) 'Preview hash identifies the exact archive bytes'

    Assert-Rejected ($fixture.Replace('"Version": 1', '"Version": 99')) 'Unsupported archive versions are rejected'
    Assert-Rejected ($fixture.Replace('"Version": 1,', '')) 'Missing format version is rejected'
    Assert-Rejected ($fixture.Replace('"Gold": 16777219,', '')) 'Missing balances cannot silently reset to zero'
    Assert-Rejected ($fixture.Replace('"Xp": 12345.625,', '')) 'Missing partial skill XP cannot silently reset to zero'
    Assert-Rejected ($fixture.Replace('"Damage": 15,', '')) 'Missing custom item bonuses cannot silently reset to zero'
    Assert-Rejected ($fixture.Replace('"Gold": 16777219', '"Gold": -1')) 'Negative character balances are rejected'
    Assert-Rejected ($fixture.Replace('"Xp": 12345.625', '"Xp": "NaN"')) 'Non-finite skill XP is rejected'
    Assert-Rejected ($fixture.Replace('"Slot": 0', '"Slot": 999')) 'Invalid equipment slots are rejected'
    Assert-Rejected ($fixture.Replace('"ItemId": "crafted"', '"ItemId": "missing"')) 'Missing equipment definitions are rejected'
    Assert-Rejected ($fixture.Replace('"Scale": 109', '"Scale": 0')) 'Invalid crafting scales are rejected'
    Assert-Rejected ($fixture.Replace('"ClassStats": [{', '"ClassStats": [null, {')) 'Null class statistics are rejected'
    Assert-Rejected ($fixture.Replace('"Version": 1,', '"Version": 1, "Version": 1,')) 'Duplicate JSON property names are rejected'
    Assert-Rejected ($fixture.Replace('"Heroes": [{', '"Heroes": [{ "Owner": "duplicate",')) 'Duplicate nested property names are rejected'
    $duplicated = $fixture | ConvertFrom-Json
    $secondHero = ($fixture | ConvertFrom-Json).Heroes[0]
    $secondHero.Owner = 'VIEWER'
    $secondHero.Origin = 'different-origin'
    $duplicated.Heroes = @($duplicated.Heroes[0], $secondHero)
    Assert-Rejected ($duplicated | ConvertTo-Json -Depth 20) 'Viewer names are unique without regard to case'
    $typed = Read-TestArchive ($fixture.Replace('"Version": 1,', '"Version": 1, "$type": "System.IO.FileInfo, mscorlib",'))
    Assert-Migration ($typed.Item1.GetType().FullName -eq 'BLTAdoptAHero.Migration.MigrationArchive') 'JSON type metadata cannot construct another runtime type'
    Write-Output "Passed $script:migrationTestCount offline migration checks. Native import and save/reload require a running campaign."
}
finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
    if (Test-Path -LiteralPath $archivePath) { Remove-Item -LiteralPath $archivePath }
}
