using System;
using System.Collections.Generic;
using System.Linq;
using BLTAdoptAHero.Achievements;
using BLTAdoptAHero.Migration;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace BLTAdoptAHero
{
    public partial class BLTAdoptAHeroCampaignBehavior
    {
        private string migrationCampaignId = Guid.NewGuid().ToString("N");
        private Dictionary<string, string> migrationImports = new();
        private bool migrationIncomplete;
        private Dictionary<string, List<string>> migrationOmittedItems = new();

        internal string MigrationCampaignId => migrationCampaignId;
        internal bool MigrationIncomplete => migrationIncomplete;
        internal bool WasMigrated(string origin) => migrationImports.ContainsKey(origin);
        internal IEnumerable<string> GetMigrationOmittedItems(string origin)
            => migrationOmittedItems.TryGetValue(origin, out var items) ? items : Enumerable.Empty<string>();
        internal bool HasMigrationOwner(string owner) => heroData.Any(e => !e.Key.IsDead && !e.Value.IsRetiredOrDead &&
            string.Equals(e.Value.Owner ?? e.Key.FirstName?.ToString(), owner, StringComparison.OrdinalIgnoreCase));

        internal IEnumerable<(Hero hero, MigratingHero data)> ExportMigratingHeroes()
        {
            foreach (var entry in heroData.Where(e => !e.Key.IsDead && !e.Value.IsRetiredOrDead))
            {
                var hero = entry.Key;
                var data = entry.Value;
                yield return (hero, new MigratingHero
                {
                    Origin = data.MigrationOrigin ?? migrationCampaignId + ":" + hero.StringId,
                    Owner = data.Owner ?? hero.FirstName?.ToString(),
                    Name = hero.Name?.ToString(),
                    LegacyName = data.LegacyName,
                    Gold = data.Gold,
                    SpentGold = data.SpentGold,
                    Iteration = data.Iteration,
                    EquipmentTier = data.EquipmentTier,
                    EquipmentClassId = data.EquipmentClassID,
                    ClassId = data.ClassID,
                    ClassLevel = BLTAdoptAHeroModule.HeroClassConfig.GetHeroClassLevel(hero),
                    PurchasedRetinueSlots = data.PurchasedRetinueSlots,
                    Retinue = data.Retinue.Select(r => new MigratingRetinue { TroopId = r.TroopType?.StringId, Level = r.Level }).ToList(),
                    Retinue2 = data.Retinue2.Select(r => new MigratingRetinue { TroopId = r.TroopType?.StringId, Level = r.Level }).ToList(),
                    TotalStats = new(data.AchievementStats.TotalStats),
                    ClassStats = data.AchievementStats.ClassStats.Select(s => new MigratingClassStat
                    { ClassId = s.Key.Item1, Statistic = s.Key.Item2, Value = s.Value }).ToList(),
                    Achievements = data.AchievementStats.Achievements.ToList(),
                    AchievementPowers = GetHeroAchievementPassivePowers(hero).ToList(),
                });
            }
        }

        internal IEnumerable<EquipmentElement> GetMigrationCustomItems(Hero hero) => GetHeroData(hero).CustomItems;

        internal void BeginMigration() => migrationIncomplete = true;
        internal void CompleteMigration() => migrationIncomplete = false;

        internal void RestoreMigratingHero(Hero hero, MigratingHero data, List<EquipmentElement> items,
            HashSet<string> omittedItemIds)
        {
            var restored = new HeroData
            {
                Owner = data.Owner,
                LegacyName = data.LegacyName,
                MigrationOrigin = data.Origin,
                IsCreatedHero = true,
                Gold = data.Gold,
                SpentGold = data.SpentGold,
                Iteration = data.Iteration,
                EquipmentTier = data.EquipmentTier,
                EquipmentClassID = data.EquipmentClassId,
                ClassID = data.ClassId,
                PurchasedRetinueSlots = data.PurchasedRetinueSlots,
                Retinue = data.Retinue.Select(r => new HeroData.RetinueData
                { TroopType = CharacterMigration.FindTroop(r.TroopId), Level = r.Level }).ToList(),
                Retinue2 = data.Retinue2.Select(r => new HeroData.Retinue2Data
                { TroopType = CharacterMigration.FindTroop(r.TroopId), Level = r.Level }).ToList(),
                CustomItems = items,
                AchievementStats = new AchievementStatsData
                {
                    TotalStats = new(data.TotalStats),
                    ClassStats = data.ClassStats.ToDictionary(s => (s.ClassId, s.Statistic), s => s.Value),
                    Achievements = data.Achievements.ToList()
                }
            };
            heroData.Add(hero, restored);
            SetHeroAdoptedName(hero, data.Owner);
            hero.SetName(new TaleWorlds.Localization.TextObject(data.Name),
                new TaleWorlds.Localization.TextObject(data.Owner));
            heroAchievementPassivePowers[hero] = new HashSet<Guid>(data.AchievementPowers);
            migrationImports.Add(data.Origin, hero.StringId);
            migrationOmittedItems[data.Origin] = data.BattleEquipment.Concat(data.CivilianEquipment).Concat(data.CustomItems)
                .Select(e => e.ItemId).Where(omittedItemIds.Contains).Distinct().ToList();
        }
    }
}
