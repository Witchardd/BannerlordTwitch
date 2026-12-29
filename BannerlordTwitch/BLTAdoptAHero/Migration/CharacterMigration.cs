using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Util;
using BLTAdoptAHero.UI;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace BLTAdoptAHero.Migration
{
    public sealed class MigrationPreview
    {
        public bool CanImport { get; internal set; }
        public string FileHash { get; internal set; }
        public string Report { get; internal set; }
        public string DestinationCampaignId { get; internal set; }
    }

    // Called on the game thread. Archives contain values and content IDs, never save-object references.
    public static class CharacterMigration
    {
        private static readonly JsonSerializerSettings JsonSettings = new()
        {
            TypeNameHandling = TypeNameHandling.None,
            MaxDepth = 64,
            FloatParseHandling = FloatParseHandling.Double,
            Converters = { new Newtonsoft.Json.Converters.StringEnumConverter { AllowIntegerValues = false } }
        };
        private static readonly MethodInfo SetSkillXp = AccessTools.Method(typeof(HeroDeveloper), "SetSkillXp",
            new[] { typeof(PropertyObject), typeof(float) });
        private static readonly MethodInfo SetTotalXp = AccessTools.PropertySetter(typeof(HeroDeveloper), "TotalXp");
        private static readonly MethodInfo SetFocus = AccessTools.Method(typeof(HeroDeveloper), "SetFocus",
            new[] { typeof(SkillObject), typeof(int) });
        private static readonly FieldInfo PerkValues = AccessTools.Field(typeof(Hero), "_heroPerks");

        private static BLTAdoptAHeroCampaignBehavior RequireCampaign()
        {
            var behavior = BLTAdoptAHeroCampaignBehavior.Current;
            if (behavior == null || Mission.Current != null || PartyBase.MainParty?.MapEvent != null)
                throw new InvalidOperationException("Load a campaign and return to the campaign map first.");
            if (behavior.MigrationIncomplete)
                throw new InvalidOperationException("An import did not finish. Reload the save made before that import before continuing.");
            if (SetSkillXp == null || SetTotalXp == null || SetFocus == null || PerkValues == null ||
                BLTCustomItemsCampaignBehavior.Current == null)
                throw new InvalidOperationException("Character migration is unavailable with this game version.");
            return behavior;
        }

        public static string Export(string path, string viewer = null)
        {
            var behavior = RequireCampaign();
            var archive = new MigrationArchive
            {
                SourceCampaignId = behavior.MigrationCampaignId,
                GameVersion = GameVersion,
                BltVersion = typeof(CharacterMigration).Assembly.GetName().Version.ToString(),
                RulesFingerprint = RulesFingerprint()
            };
            foreach (var (hero, record) in behavior.ExportMigratingHeroes())
            {
                if (!string.IsNullOrWhiteSpace(viewer) &&
                    !string.Equals(record.Owner, viewer.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                record.CultureId = hero.Culture?.StringId;
                record.IsFemale = hero.IsFemale;
                record.Race = hero.CharacterObject.Race;
                record.Age = hero.Age;
                record.Body = hero.BodyProperties.ToString();
                record.Level = hero.Level;
                record.TotalXp = hero.HeroDeveloper.TotalXp;
                record.UnspentFocus = hero.HeroDeveloper.UnspentFocusPoints;
                record.UnspentAttributes = hero.HeroDeveloper.UnspentAttributePoints;
                record.Skills = CampaignHelpers.AllSkillObjects.Select(s => new MigratingSkill
                {
                    Id = s.StringId, Level = hero.GetSkillValue(s),
                    Xp = hero.HeroDeveloper.GetSkillXp(s), Focus = hero.HeroDeveloper.GetFocus(s)
                }).ToList();
                record.Attributes = CampaignHelpers.AllAttributes.ToDictionary(a => a.StringId, hero.GetAttributeValue);
                record.Perks = PerkObject.All.Where(hero.GetPerkValue).Select(p => p.StringId).ToList();
                record.BattleEquipment = CaptureEquipment(hero.BattleEquipment, archive);
                record.CivilianEquipment = CaptureEquipment(hero.CivilianEquipment, archive);
                record.CustomItems = behavior.GetMigrationCustomItems(hero)
                    .Select(e => CaptureElement(e, -1, archive)).ToList();
                archive.Heroes.Add(record);
            }
            ValidateShape(archive);
            if (archive.Heroes.Count == 0) throw new InvalidOperationException("No matching living adopted BLT characters were found.");
            var json = JsonConvert.SerializeObject(archive, Formatting.Indented, JsonSettings);
            var destination = Path.GetFullPath(path);
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var bytes = Encoding.UTF8.GetBytes(json);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(destination)) File.Replace(temporary, destination, destination + ".previous");
                else File.Move(temporary, destination);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return $"Exported {archive.Heroes.Count} BLT characters, {archive.Items.Count} item definitions, and {archive.Modifiers.Count} custom modifiers.\n{destination}";
        }

        public static MigrationPreview Preview(string path)
        {
            var behavior = RequireCampaign();
            var (archive, hash) = ReadArchive(path);
            return Inspect(archive, hash, behavior);
        }

        public static string Import(string path, string expectedHash, string destinationCampaignId)
        {
            var behavior = RequireCampaign();
            if (behavior.MigrationCampaignId != destinationCampaignId)
                throw new InvalidOperationException("The destination campaign changed. Preview the import again.");
            var (archive, hash) = ReadArchive(path);
            if (hash != expectedHash) throw new InvalidOperationException("The archive changed. Preview it again.");
            var preview = Inspect(archive, hash, behavior);
            if (!preview.CanImport) throw new InvalidOperationException(preview.Report);
            var records = archive.Heroes.Where(h => !AlreadyPresent(h, behavior)).ToList();
            var omittedItems = new HashSet<string>(FindUnavailableItems(archive).Keys);
            behavior.BeginMigration();
            int completed = 0;
            try
            {
                var modifiers = archive.Modifiers.ToDictionary(m => m.Key,
                    m => BLTCustomItemsCampaignBehavior.Current.ImportMigrationModifier(m.Value));
                var items = archive.Items.Where(i => !omittedItems.Contains(i.Key))
                    .ToDictionary(i => i.Key, i => RestoreItem(i.Value));
                foreach (var record in records)
                {
                    var template = FindTemplate(record);
                    var hero = HeroCreator.CreateSpecialHero(template);
                    hero.IsFemale = record.IsFemale;
                    hero.SetNewOccupation(Occupation.Wanderer);
                    hero.CompanionOf = null;
                    hero.Clan = null;
                    hero.SetBirthDay(CampaignTime.YearsFromNow(-record.Age));
                    if (!BodyProperties.FromString(record.Body, out var body))
                        throw new InvalidDataException("Invalid character appearance.");
                    hero.CharacterObject.UpdatePlayerCharacterBodyProperties(body, record.Race, record.IsFemale);
                    RestoreDevelopment(hero, record);
                    EquipHero.RemoveAllEquipment(hero);
                    RestoreEquipment(hero.BattleEquipment, record.BattleEquipment, items, modifiers);
                    RestoreEquipment(hero.CivilianEquipment, record.CivilianEquipment, items, modifiers);
                    var customItems = record.CustomItems.Select(e => RestoreElement(e, items, modifiers))
                        .Where(e => !e.IsEmpty).ToList();
                    behavior.RestoreMigratingHero(hero, record, customItems, omittedItems);
                    hero.ChangeState(Hero.CharacterStates.Active);
                    var settlement = Settlement.All.First(s => s.IsTown && s.Culture?.StringId == record.CultureId);
                    EnterSettlementAction.ApplyForCharacterOnly(hero, settlement);
                    hero.IsKnownToPlayer = true;
                    VerifyHero(hero, record, behavior, archive);
                    completed++;
                }
                behavior.CompleteMigration();
                CampaignDashboardHub.NotifyUpdated();
                int omittedEntries = records.Sum(h => h.BattleEquipment.Concat(h.CivilianEquipment).Concat(h.CustomItems)
                    .Count(e => omittedItems.Contains(e.ItemId)));
                return $"Imported and checked {completed} BLT characters. Skipped {archive.Heroes.Count - completed} existing or previously imported characters.\n" +
                    (omittedEntries == 0 ? "" : $"Left {omittedEntries} missing equipment/storage entries empty. Viewers can use !equip to replace equipment.\n") +
                    "Save the campaign under a new name, reload it, and use Verify Import to check persistence.";
            }
            catch (Exception ex)
            {
                // Native campaign object creation cannot be rolled back atomically.
                // Keep the saved incomplete marker set, even if someone saves this partial state.
                Log.Exception("BLT character migration", ex, noRethrow: true);
                throw new InvalidOperationException($"Import stopped after {completed} characters. Reload the pre-import save without saving this partial state.\n{ex.GetBaseException().Message}", ex);
            }
        }

        public static string Verify(string path)
        {
            var behavior = RequireCampaign();
            var (archive, _) = ReadArchive(path);
            var failures = new List<string>();
            int checkedCount = 0;
            foreach (var record in archive.Heroes)
            {
                if (!behavior.WasMigrated(record.Origin)) continue;
                var hero = behavior.GetAdoptedHero(record.Owner);
                try
                {
                    if (hero == null) throw new InvalidDataException("Imported character is missing or retired.");
                    VerifyHero(hero, record, behavior, archive);
                    checkedCount++;
                }
                catch (Exception ex) { failures.Add(record.Owner + ": " + ex.Message); }
            }
            if (checkedCount == 0 && failures.Count == 0)
                return "None of the characters in this archive have been imported into this campaign. Nothing was verified.";
            return $"Verified {checkedCount} imported characters against this archive. Differences: {failures.Count}.\n" +
                string.Join("\n", failures) + "\nVerify immediately after reloading the import save, before further gameplay changes progression.";
        }

        private static MigrationPreview Inspect(MigrationArchive archive, string hash, BLTAdoptAHeroCampaignBehavior behavior)
        {
            var issues = new List<string>();
            var unavailableItems = FindUnavailableItems(archive);
            if (archive.SourceCampaignId == behavior.MigrationCampaignId) issues.Add("This is the source campaign. Import into a different campaign.");
            if (archive.GameVersion != GameVersion) issues.Add("The game assembly version differs from the export.");
            if (archive.RulesFingerprint != RulesFingerprint()) issues.Add("BLT classes, powers, or achievement rules differ. Use the source campaign's BLT configuration.");
            foreach (var item in archive.Items.Values)
            {
                if (unavailableItems.ContainsKey(item.Id)) continue;
                // Stock weapons also expose crafting recipes. Reuse matching destination items,
                // including cultureless/neutral stock weapons, rather than recreating them as campaign crafts.
                var found = FindItem(item.Id);
                if (found != null)
                {
                    if (!CanReuseItem(item, found)) issues.Add("Item definition changed: " + item.Name + " [" + item.Id + "]");
                    continue;
                }
            }
            foreach (var record in archive.Heroes)
            {
                if (FindCulture(record.CultureId) == null || FindTemplate(record) == null)
                    issues.Add(record.Owner + ": no compatible culture and race template.");
                if (!Settlement.All.Any(s => s.IsTown && s.Culture?.StringId == record.CultureId))
                    issues.Add(record.Owner + ": no town of the character's culture.");
                if (!BodyProperties.FromString(record.Body, out _)) issues.Add(record.Owner + ": invalid appearance data.");
                foreach (var troop in record.Retinue.Concat(record.Retinue2))
                    if (FindTroop(troop.TroopId) == null || FindTroop(troop.TroopId).IsHero)
                        issues.Add("Missing retinue troop: " + troop.TroopId);
                foreach (var skill in record.Skills)
                    if (!CampaignHelpers.AllSkillObjects.Any(s => s.StringId == skill.Id))
                        issues.Add("Missing skill: " + skill.Id);
                if (!new HashSet<string>(record.Skills.Select(s => s.Id)).SetEquals(
                    CampaignHelpers.AllSkillObjects.Select(s => s.StringId)) ||
                    !new HashSet<string>(record.Attributes.Keys).SetEquals(CampaignHelpers.AllAttributes.Select(a => a.StringId)))
                    issues.Add(record.Owner + ": skill or attribute definitions differ from this campaign.");
                if (record.Skills.All(s => s.Level == 0))
                    issues.Add(record.Owner + ": a zero-skill wanderer cannot safely survive a game reload.");
                foreach (var attribute in record.Attributes.Keys)
                    if (!CampaignHelpers.AllAttributes.Any(a => a.StringId == attribute))
                        issues.Add("Missing attribute: " + attribute);
                foreach (var perk in record.Perks)
                    if (!PerkObject.All.Any(p => p.StringId == perk)) issues.Add("Missing perk: " + perk);
                foreach (var classId in record.ClassStats.Select(s => s.ClassId).Concat(new[] { record.ClassId, record.EquipmentClassId }).Distinct())
                    if (classId != Guid.Empty && BLTAdoptAHeroModule.HeroClassConfig.GetClass(classId) == null)
                        issues.Add("Missing or disabled class: " + classId);
                foreach (var id in record.Achievements.Concat(record.AchievementPowers).Distinct())
                    if (BLTAdoptAHeroModule.CommonConfig.GetAchievement(id) == null) issues.Add("Missing achievement: " + id);
                foreach (var equipment in record.BattleEquipment.Concat(record.CivilianEquipment).Concat(record.CustomItems))
                    if (!unavailableItems.ContainsKey(equipment.ItemId) &&
                        !string.IsNullOrEmpty(equipment.ModifierId) && !archive.Modifiers.ContainsKey(equipment.ModifierId) &&
                        MBObjectManager.Instance.GetObject<ItemModifier>(equipment.ModifierId) == null)
                        issues.Add("Missing item modifier: " + equipment.ModifierId);
            }
            int skipped = archive.Heroes.Count(h => AlreadyPresent(h, behavior));
            int available = archive.Heroes.Count - skipped;
            var report = $"Exported {archive.ExportedUtc:u}\nCharacters: {archive.Heroes.Count}\nReady to import: {available}\nExisting / already imported: {skipped}\n" +
                "Scope: individual BLT characters, development, equipment, retinue, gold, statistics, and achievements.\n" +
                "Family, clans, armies, parties, and holdings start fresh.\n\n";
            var distinctIssues = issues.Distinct().ToList();
            report += distinctIssues.Count == 0 ? "Compatibility checks passed." :
                "Import blocked:\n" + string.Join("\n", distinctIssues);
            if (unavailableItems.Count > 0)
                report += "\n\nMissing equipment (does not block import):\n" + string.Join("\n", unavailableItems.Select(i =>
                    archive.Items[i.Key].Name + " [" + i.Key + "]: " + i.Value)) +
                    "\nThese equipment slots will be empty; missing stored custom items will be omitted. Viewers can use !equip to replace equipment.";
            return new MigrationPreview
            {
                CanImport = distinctIssues.Count == 0 && available > 0, FileHash = hash,
                Report = report, DestinationCampaignId = behavior.MigrationCampaignId
            };
        }

        private static bool AlreadyPresent(MigratingHero record, BLTAdoptAHeroCampaignBehavior behavior)
            => behavior.WasMigrated(record.Origin) || behavior.HasMigrationOwner(record.Owner);

        private static Dictionary<string, string> FindUnavailableItems(MigrationArchive archive)
            => archive.Items.Values.Select(item => (item, reason: GetUnavailableItemReason(item, FindItem(item.Id) != null,
                    id => MBObjectManager.Instance.GetObject<CraftingTemplate>(id) != null,
                    id => MBObjectManager.Instance.GetObject<CraftingPiece>(id) != null,
                    id => FindCulture(id) != null)))
                .Where(i => i.reason != null).ToDictionary(i => i.item.Id, i => i.reason);

        private static string GetUnavailableItemReason(MigratingItem item, bool itemExists,
            Func<string, bool> templateExists, Func<string, bool> pieceExists, Func<string, bool> cultureExists)
        {
            if (itemExists) return null;
            if (item.Pieces == null) return "Item is not installed";
            var missing = new List<string>();
            if (!templateExists(item.CraftingTemplateId)) missing.Add("missing crafting template: " + item.CraftingTemplateId);
            foreach (var piece in item.Pieces.Where(p => p != null))
                if (!pieceExists(piece.Id)) missing.Add("missing crafting piece: " + piece.Id);
            if (!cultureExists(item.CultureId)) missing.Add("missing crafting culture: " + (item.CultureId ?? "(none)"));
            return missing.Count == 0 ? null : string.Join("; ", missing);
        }

        internal static CharacterObject FindTroop(string id) => string.IsNullOrWhiteSpace(id) ? null : MBObjectManager.Instance.GetObject<CharacterObject>(id);
        private static CultureObject FindCulture(string id) => string.IsNullOrWhiteSpace(id) ? null : MBObjectManager.Instance.GetObject<CultureObject>(id);
        private static ItemObject FindItem(string id) => string.IsNullOrWhiteSpace(id) ? null : MBObjectManager.Instance.GetObject<ItemObject>(id);
        private static CharacterObject FindTemplate(MigratingHero record)
            => FindCulture(record.CultureId) is { } culture
                ? CampaignHelpers.GetWandererTemplates(culture).Where(t => t.Race == record.Race)
                    .OrderByDescending(t => t.IsFemale == record.IsFemale).FirstOrDefault() : null;
        private static string GameVersion => System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Hero).Assembly.Location).FileVersion;

        private static string RulesFingerprint()
            => Hash(Encoding.UTF8.GetBytes(YamlHelpers.Serialize(BLTAdoptAHeroModule.HeroClassConfig) +
                YamlHelpers.Serialize(GlobalHeroPowerConfig.Get()) +
                YamlHelpers.Serialize(BLTAdoptAHeroModule.CommonConfig.Achievements)));

        private static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        private static (MigrationArchive archive, string hash) ReadArchive(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 64L * 1024 * 1024) throw new InvalidDataException("Select a BLT migration archive smaller than 64 MB.");
            var bytes = File.ReadAllBytes(path);
            var json = Encoding.UTF8.GetString(bytes);
            using var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = 64 };
            var document = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            foreach (var key in new[] { "Version", "SourceCampaignId", "Heroes", "Items", "Modifiers", "GameVersion", "RulesFingerprint" })
                if (document[key] == null) throw new InvalidDataException("Missing archive field: " + key);
            // Missing JSON members must not silently become default balances, empty inventories, or lost progression.
            foreach (var hero in document["Heroes"] as JArray ?? throw new InvalidDataException("Invalid character list."))
            {
                RequireFields(hero, typeof(MigratingHero));
                foreach (var skill in hero["Skills"] as JArray ?? throw new InvalidDataException("Invalid skill list."))
                    RequireFields(skill, typeof(MigratingSkill));
                foreach (var roster in new[] { "Retinue", "Retinue2" })
                    foreach (var troop in hero[roster] as JArray ?? throw new InvalidDataException("Invalid retinue list."))
                        RequireFields(troop, typeof(MigratingRetinue));
                foreach (var list in new[] { "BattleEquipment", "CivilianEquipment", "CustomItems" })
                    foreach (var equipment in hero[list] as JArray ?? throw new InvalidDataException("Invalid equipment list."))
                        RequireFields(equipment, typeof(MigratingEquipment));
                foreach (var statistic in hero["ClassStats"] as JArray ?? throw new InvalidDataException("Invalid class statistics."))
                    RequireFields(statistic, typeof(MigratingClassStat));
            }
            foreach (var item in document["Items"] as JObject ?? throw new InvalidDataException("Invalid item definitions."))
            {
                RequireFields(item.Value, typeof(MigratingItem));
                if (item.Value["Pieces"] is JArray pieces)
                    foreach (var piece in pieces.Where(p => p.Type != JTokenType.Null))
                        RequireFields(piece, typeof(MigratingPiece));
            }
            foreach (var modifier in document["Modifiers"] as JObject ?? throw new InvalidDataException("Invalid modifier definitions."))
                RequireFields(modifier.Value, typeof(BLTCustomItemsCampaignBehavior.ItemModifierData));
            var archive = document.ToObject<MigrationArchive>(JsonSerializer.Create(JsonSettings));
            ValidateShape(archive);
            return (archive, Hash(bytes));
        }

        private static void RequireFields(JToken record, Type type)
        {
            if (record is not JObject value) throw new InvalidDataException("Invalid " + type.Name + " record.");
            foreach (var property in type.GetProperties())
                if (value[property.Name] == null)
                    throw new InvalidDataException("Missing " + type.Name + " field: " + property.Name);
        }

        private static void ValidateShape(MigrationArchive archive)
        {
            if (archive == null || archive.Version != 1 || string.IsNullOrWhiteSpace(archive.SourceCampaignId) ||
                archive.Heroes == null || archive.Items == null || archive.Modifiers == null ||
                archive.Heroes.Count > 10000 || archive.Heroes.Any(h => h == null))
                throw new InvalidDataException("Invalid or unsupported migration archive.");
            if (archive.Heroes.Select(h => h.Origin).Distinct().Count() != archive.Heroes.Count ||
                archive.Heroes.Select(h => h.Owner?.Trim().ToLowerInvariant()).Distinct().Count() != archive.Heroes.Count)
                throw new InvalidDataException("The archive contains duplicate characters or viewer names.");
            foreach (var hero in archive.Heroes)
            {
                if (string.IsNullOrWhiteSpace(hero.Owner) || hero.Owner != hero.Owner.Trim() ||
                    string.IsNullOrWhiteSpace(hero.Name) || string.IsNullOrWhiteSpace(hero.Origin) ||
                    hero.Gold < 0 || hero.SpentGold < 0 || hero.Level < 0 || hero.Level > 10000 ||
                    hero.UnspentAttributes < 0 || hero.UnspentFocus < 0 || hero.PurchasedRetinueSlots < 0 ||
                    !Finite(hero.Age) || hero.TotalXp < 0 || hero.Age < 0 ||
                    hero.Skills == null || hero.Attributes == null || hero.Perks == null || hero.Retinue == null ||
                    hero.Retinue2 == null || hero.ClassStats == null || hero.TotalStats == null ||
                    hero.Achievements == null || hero.AchievementPowers == null || hero.CustomItems == null ||
                    hero.BattleEquipment == null || hero.CivilianEquipment == null)
                    throw new InvalidDataException("Invalid character record: " + hero.Owner);
                if (hero.Skills.Any(s => s == null || s.Level < 0 || s.Focus < 0 || !Finite(s.Xp) || s.Xp < 0) ||
                    hero.Attributes.Values.Any(v => v < 0) ||
                    hero.Retinue.Concat(hero.Retinue2).Any(r => r == null || r.Level < 0 || string.IsNullOrEmpty(r.TroopId)) ||
                    hero.Skills.Select(s => s.Id).Distinct().Count() != hero.Skills.Count ||
                    hero.ClassStats.Any(s => s == null || s.Value < 0) ||
                    hero.ClassStats.Select(s => (s.ClassId, s.Statistic)).Distinct().Count() != hero.ClassStats.Count)
                    throw new InvalidDataException("Invalid development or retinue data: " + hero.Owner);
                foreach (var equipment in hero.BattleEquipment.Concat(hero.CivilianEquipment).Concat(hero.CustomItems))
                    if (equipment == null || !archive.Items.ContainsKey(equipment.ItemId ?? string.Empty))
                        throw new InvalidDataException("Missing item definition in archive.");
                foreach (var equipment in hero.BattleEquipment.Concat(hero.CivilianEquipment))
                    if (equipment.Slot < 0 || equipment.Slot >= (int)EquipmentIndex.NumEquipmentSetSlots)
                        throw new InvalidDataException("Invalid equipment slot.");
                if (hero.BattleEquipment.Select(e => e.Slot).Distinct().Count() != hero.BattleEquipment.Count ||
                    hero.CivilianEquipment.Select(e => e.Slot).Distinct().Count() != hero.CivilianEquipment.Count ||
                    hero.ClassStats.Any(s => s == null || s.Value < 0) || hero.TotalStats.Values.Any(v => v < 0))
                    throw new InvalidDataException("Duplicate equipment slots or invalid statistics.");
            }
            foreach (var entry in archive.Items)
            {
                var item = entry.Value;
                var label = (item?.Name ?? "Unnamed item") + " [" + entry.Key + "]";
                if (item == null || item.Id != entry.Key)
                    throw new InvalidDataException("Invalid item definition: " + label);
                if (item.Pieces == null) continue;
                if (item.Pieces.Count != (int)CraftingPiece.PieceTypes.NumberOfPieceTypes ||
                    string.IsNullOrEmpty(item.CraftingTemplateId))
                    throw new InvalidDataException("Invalid crafting template or piece count: " + label);
                for (int index = 0; index < item.Pieces.Count; index++)
                {
                    var piece = item.Pieces[index];
                    if (piece != null && (string.IsNullOrWhiteSpace(piece.Id) || piece.Scale < 1 || piece.Scale > 1000))
                        throw new InvalidDataException($"Invalid crafting piece {index} (ID '{piece.Id}', scale {piece.Scale}): {label}");
                }
            }
            foreach (var entry in archive.Modifiers)
            {
                var modifier = entry.Value;
                if (modifier == null || !Finite(modifier.MountSpeed) || !Finite(modifier.Maneuver) ||
                    !Finite(modifier.ChargeDamage) || !Finite(modifier.MountHitPoints))
                    throw new InvalidDataException("Invalid custom modifier: " + (modifier?.CustomName ?? modifier?.Name) + " [" + entry.Key + "]");
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static List<MigratingEquipment> CaptureEquipment(Equipment equipment, MigrationArchive archive)
        {
            var result = new List<MigratingEquipment>();
            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
                if (!equipment[slot].IsEmpty) result.Add(CaptureElement(equipment[slot], slot, archive));
            return result;
        }

        private static MigratingEquipment CaptureElement(EquipmentElement element, int slot, MigrationArchive archive)
        {
            var item = element.Item ?? throw new InvalidDataException("An owned item has no base item.");
            if (!archive.Items.ContainsKey(item.StringId))
            {
                var record = new MigratingItem
                {
                    Id = item.StringId, Name = item.Name.ToString(), CultureId = item.Culture?.StringId,
                    ContentFingerprint = ItemFingerprint(item)
                };
                if (item.IsCraftedWeapon)
                {
                    var design = item.WeaponDesign ?? throw new InvalidDataException("A crafted weapon has no design.");
                    record.CraftingTemplateId = design.Template.StringId;
                    record.Pieces = design.UsedPieces.Select(CaptureCraftingPiece).ToList();
                }
                archive.Items.Add(item.StringId, record);
            }
            var modifier = BLTCustomItemsCampaignBehavior.Current.ExportMigrationModifier(element.ItemModifier);
            if (modifier != null) archive.Modifiers[element.ItemModifier.StringId] = modifier;
            return new MigratingEquipment { Slot = slot, ItemId = item.StringId, ModifierId = element.ItemModifier?.StringId };
        }

        private static MigratingPiece CaptureCraftingPiece(WeaponDesignElement piece)
            // Unused native slots contain non-null sentinel CraftingPieces with IsValid == false.
            // Keep their positions empty so import recreates the proper sentinel for each piece type.
            => piece?.CraftingPiece == null || !piece.IsValid ? null : new MigratingPiece
            { Id = piece.CraftingPiece.StringId, Scale = piece.ScalePercentage };

        private static string ItemFingerprint(ItemObject item)
            => Hash(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new
            {
                item.Weight, item.Value, item.ItemType, item.ItemFlags,
                Armor = item.ArmorComponent == null ? null : new
                {
                    item.ArmorComponent.HeadArmor, item.ArmorComponent.BodyArmor, item.ArmorComponent.LegArmor,
                    item.ArmorComponent.ArmArmor, item.ArmorComponent.ManeuverBonus, item.ArmorComponent.SpeedBonus,
                    item.ArmorComponent.ChargeBonus, item.ArmorComponent.MaterialType
                },
                Horse = item.HorseComponent == null ? null : new
                {
                    item.HorseComponent.Speed, item.HorseComponent.Maneuver, item.HorseComponent.ChargeDamage,
                    item.HorseComponent.HitPoints, item.HorseComponent.HitPointBonus, item.HorseComponent.BodyLength,
                    Monster = item.HorseComponent.Monster?.StringId
                },
                Weapons = item.Weapons?.Select(w => new
                {
                    w.WeaponClass, w.SwingDamage, w.ThrustDamage, w.SwingSpeed, w.ThrustSpeed, w.MissileSpeed,
                    w.SwingDamageType, w.ThrustDamageType, w.WeaponLength, w.Accuracy, w.Handling,
                    w.MaxDataValue, w.BodyArmor, w.AmmoClass, w.ItemUsage
                })
            })));

        private static ItemObject RestoreItem(MigratingItem item)
        {
            var existing = FindItem(item.Id);
            if (existing != null)
            {
                if (!CanReuseItem(item, existing))
                    throw new InvalidDataException("Item definition changed: " + item.Name + " [" + item.Id + "]");
                return existing;
            }
            if (item.Pieces == null) return FindItem(item.Id);
            var pieces = item.Pieces.Select((p, index) => p == null
                ? WeaponDesignElement.GetInvalidPieceForType((CraftingPiece.PieceTypes)index) :
                WeaponDesignElement.CreateUsablePiece(MBObjectManager.Instance.GetObject<CraftingPiece>(p.Id), p.Scale)).ToArray();
            var design = new WeaponDesign(MBObjectManager.Instance.GetObject<CraftingTemplate>(item.CraftingTemplateId),
                new TextObject(item.Name), pieces, Guid.NewGuid().ToString("N"));
            var restored = Crafting.InitializePreCraftedWeaponOnLoad(new ItemObject(Guid.NewGuid().ToString("N")),
                design, new TextObject(item.Name), FindCulture(item.CultureId));
            if (restored == null || restored == DefaultItems.Trash || ItemFingerprint(restored) != item.ContentFingerprint)
                throw new InvalidDataException("Crafted weapon reconstruction did not match: " + item.Name);
            restored = MBObjectManager.Instance.RegisterObject(restored);
            CampaignEventDispatcher.Instance.OnNewItemCrafted(restored, null, false);
            return restored;
        }

        private static bool CanReuseItem(MigratingItem record, ItemObject existing)
            => existing != null && existing.StringId == record.Id &&
                existing.Name?.ToString() == record.Name && ItemFingerprint(existing) == record.ContentFingerprint;

        private static EquipmentElement RestoreElement(MigratingEquipment equipment,
            Dictionary<string, ItemObject> items, Dictionary<string, ItemModifier> modifiers)
        {
            if (!items.TryGetValue(equipment.ItemId, out var item)) return EquipmentElement.Invalid;
            ItemModifier modifier = null;
            if (!string.IsNullOrEmpty(equipment.ModifierId) && !modifiers.TryGetValue(equipment.ModifierId, out modifier))
                modifier = MBObjectManager.Instance.GetObject<ItemModifier>(equipment.ModifierId);
            return new EquipmentElement(item, modifier);
        }

        private static void RestoreEquipment(Equipment destination, List<MigratingEquipment> source,
            Dictionary<string, ItemObject> items, Dictionary<string, ItemModifier> modifiers)
        {
            foreach (var entry in source) destination[entry.Slot] = RestoreElement(entry, items, modifiers);
        }

        private static void RestoreDevelopment(Hero hero, MigratingHero record)
        {
            hero.HeroDeveloper.ClearHero();
            hero.ClearAttributes();
            hero.ClearPerks();
            foreach (var skill in CampaignHelpers.AllSkillObjects)
                SetFocus.Invoke(hero.HeroDeveloper, new object[] { skill, 0 });
            foreach (var attribute in record.Attributes)
                hero.HeroDeveloper.AddAttribute(CampaignHelpers.AllAttributes.First(a => a.StringId == attribute.Key),
                    attribute.Value, checkUnspentPoints: false);
            foreach (var skill in record.Skills)
            {
                var definition = CampaignHelpers.AllSkillObjects.First(s => s.StringId == skill.Id);
                hero.HeroDeveloper.SetInitialSkillLevel(definition, skill.Level);
                SetSkillXp.Invoke(hero.HeroDeveloper, new object[] { definition, skill.Xp });
                SetFocus.Invoke(hero.HeroDeveloper, new object[] { definition, skill.Focus });
            }
            foreach (var perk in record.Perks)
                RestorePerk(hero, PerkObject.All.First(p => p.StringId == perk));
            RestoreLevelAndPoints(hero, record);
        }

        private static void RestorePerk(Hero hero, PerkObject perk)
        {
            // Even SetPerkValueInternal dispatches OnPerkOpened, granting attribute/focus bonuses again.
            // The archive already includes those bonuses. Restore the flag without replaying events.
            var values = (PropertyOwner<PerkObject>)PerkValues.GetValue(hero);
            if (values == null)
            {
                values = new PropertyOwner<PerkObject>();
                PerkValues.SetValue(hero, values);
            }
            values.SetPropertyValue(perk, 1);
        }

        private static void RestoreLevelAndPoints(Hero hero, MigratingHero record)
        {
            // SetInitialLevel only seeds TotalXp; it does not restore Hero.Level after ClearHero.
            // Restore both values directly, without replaying level-up rewards or rounding the saved XP.
            hero.Level = record.Level;
            SetTotalXp.Invoke(hero.HeroDeveloper, new object[] { record.TotalXp });
            hero.HeroDeveloper.UnspentAttributePoints = record.UnspentAttributes;
            hero.HeroDeveloper.UnspentFocusPoints = record.UnspentFocus;
        }

        private static void VerifyHero(Hero hero, MigratingHero record, BLTAdoptAHeroCampaignBehavior behavior, MigrationArchive archive)
        {
            BodyProperties.FromString(record.Body, out var originalBody);
            if (hero.Name.ToString() != record.Name || hero.Culture?.StringId != record.CultureId ||
                hero.CharacterObject.Race != record.Race || hero.IsFemale != record.IsFemale ||
                Math.Abs(hero.Age - record.Age) > 0.01f ||
                !hero.BodyProperties.StaticProperties.Equals(originalBody.StaticProperties) ||
                Math.Abs(hero.BodyProperties.Weight - originalBody.Weight) > 0.0001f ||
                Math.Abs(hero.BodyProperties.Build - originalBody.Build) > 0.0001f)
                throw new InvalidDataException("Character identity or appearance differs.");
            var developmentDifferences = new[]
            {
                (name: "Level", expected: record.Level, actual: hero.Level),
                (name: "Total XP", expected: record.TotalXp, actual: hero.HeroDeveloper.TotalXp),
                (name: "Unspent attributes", expected: record.UnspentAttributes, actual: hero.HeroDeveloper.UnspentAttributePoints),
                (name: "Unspent focus", expected: record.UnspentFocus, actual: hero.HeroDeveloper.UnspentFocusPoints),
                (name: "BLT gold", expected: record.Gold, actual: behavior.GetHeroGold(hero)),
                (name: "Class level", expected: record.ClassLevel, actual: BLTAdoptAHeroModule.HeroClassConfig.GetHeroClassLevel(hero))
            }.Where(v => v.expected != v.actual).ToList();
            if (developmentDifferences.Count > 0)
                throw new InvalidDataException(record.Owner + ": " + string.Join("; ", developmentDifferences
                    .Select(v => $"{v.name}: expected {v.expected}, actual {v.actual}")));
            foreach (var skill in record.Skills)
            {
                var definition = CampaignHelpers.AllSkillObjects.First(s => s.StringId == skill.Id);
                if (hero.GetSkillValue(definition) != skill.Level ||
                    hero.HeroDeveloper.GetFocus(definition) != skill.Focus ||
                    Math.Abs(hero.HeroDeveloper.GetSkillXp(definition) - skill.Xp) > 0.01f)
                    throw new InvalidDataException($"{record.Owner}: {skill.Id} differs: level expected {skill.Level}, actual {hero.GetSkillValue(definition)}; " +
                        $"focus expected {skill.Focus}, actual {hero.HeroDeveloper.GetFocus(definition)}; XP expected {skill.Xp}, actual {hero.HeroDeveloper.GetSkillXp(definition)}.");
            }
            foreach (var attribute in record.Attributes)
            {
                int actual = hero.GetAttributeValue(CampaignHelpers.AllAttributes.First(a => a.StringId == attribute.Key));
                if (actual != attribute.Value)
                    throw new InvalidDataException($"{record.Owner}: attribute {attribute.Key}: expected {attribute.Value}, actual {actual}.");
            }
            if (!new HashSet<string>(PerkObject.All.Where(hero.GetPerkValue).Select(p => p.StringId)).SetEquals(record.Perks))
                throw new InvalidDataException("Selected perks differ.");

            var restored = behavior.ExportMigratingHeroes().First(e => e.hero == hero).data;
            if (restored.SpentGold != record.SpentGold || restored.Iteration != record.Iteration ||
                restored.LegacyName != record.LegacyName || restored.ClassId != record.ClassId ||
                restored.EquipmentClassId != record.EquipmentClassId || restored.EquipmentTier != record.EquipmentTier ||
                restored.PurchasedRetinueSlots != record.PurchasedRetinueSlots)
                throw new InvalidDataException("BLT investment or class metadata differs.");
            if (!SameJson(restored.Retinue, record.Retinue) || !SameJson(restored.Retinue2, record.Retinue2) ||
                !SameJson(restored.TotalStats.OrderBy(s => s.Key), record.TotalStats.OrderBy(s => s.Key)) ||
                !SameJson(restored.ClassStats.OrderBy(s => s.ClassId).ThenBy(s => s.Statistic),
                    record.ClassStats.OrderBy(s => s.ClassId).ThenBy(s => s.Statistic)) ||
                !new HashSet<Guid>(restored.Achievements).SetEquals(record.Achievements) ||
                !new HashSet<Guid>(restored.AchievementPowers).SetEquals(record.AchievementPowers))
                throw new InvalidDataException("Retinue, statistics, achievements, or passive-power entitlements differ.");
            var omittedItems = new HashSet<string>(behavior.GetMigrationOmittedItems(record.Origin));
            VerifyEquipment(hero.BattleEquipment, record.BattleEquipment, archive, omittedItems);
            VerifyEquipment(hero.CivilianEquipment, record.CivilianEquipment, archive, omittedItems);
            var customItems = behavior.GetMigrationCustomItems(hero).ToList();
            var expectedCustomItems = record.CustomItems.Where(e => !omittedItems.Contains(e.ItemId)).ToList();
            if (customItems.Count != expectedCustomItems.Count)
                throw new InvalidDataException("Owned custom-item count differs.");
            for (int index = 0; index < customItems.Count; index++)
                VerifyElement(customItems[index], expectedCustomItems[index], archive);
        }

        private static bool SameJson(object left, object right)
            => JsonConvert.SerializeObject(left, JsonSettings) == JsonConvert.SerializeObject(right, JsonSettings);

        private static void VerifyEquipment(Equipment equipment, List<MigratingEquipment> expected, MigrationArchive archive,
            HashSet<string> omittedItems)
        {
            int filled = Enumerable.Range(0, (int)EquipmentIndex.NumEquipmentSetSlots).Count(i => !equipment[i].IsEmpty);
            if (filled != expected.Count(e => !omittedItems.Contains(e.ItemId)))
                throw new InvalidDataException("Equipment slot count differs.");
            foreach (var entry in expected)
            {
                if (omittedItems.Contains(entry.ItemId))
                {
                    if (!equipment[entry.Slot].IsEmpty)
                        throw new InvalidDataException("An intentionally omitted equipment slot is no longer empty.");
                }
                else VerifyElement(equipment[entry.Slot], entry, archive);
            }
        }

        private static void VerifyElement(EquipmentElement equipment, MigratingEquipment expected, MigrationArchive archive)
        {
            var definition = archive.Items[expected.ItemId];
            if (equipment.IsEmpty || equipment.Item.Name.ToString() != definition.Name ||
                ItemFingerprint(equipment.Item) != definition.ContentFingerprint)
                throw new InvalidDataException("Equipment differs: " + definition.Name);
            if (archive.Modifiers.TryGetValue(expected.ModifierId ?? string.Empty, out var source))
            {
                var restored = BLTCustomItemsCampaignBehavior.Current.ExportMigrationModifier(equipment.ItemModifier);
                if (restored == null) throw new InvalidDataException("Custom modifier was not registered: " + definition.Name);
                var copy = JsonConvert.DeserializeObject<BLTCustomItemsCampaignBehavior.ItemModifierData>(
                    JsonConvert.SerializeObject(source));
                copy.StringId = null;
                restored.StringId = null;
                if (!SameJson(copy, restored)) throw new InvalidDataException("Custom item bonuses differ: " + definition.Name);
            }
            else if (equipment.ItemModifier?.StringId != expected.ModifierId)
                throw new InvalidDataException("Item modifier differs: " + definition.Name);
        }
    }
}
