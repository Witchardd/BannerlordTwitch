using System;
using System.Collections.Generic;
using BLTAdoptAHero.Achievements;

namespace BLTAdoptAHero.Migration
{
    internal sealed class MigrationArchive
    {
        public int Version { get; set; } = 1;
        public string ArchiveId { get; set; } = Guid.NewGuid().ToString("N");
        public string SourceCampaignId { get; set; }
        public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;
        public string GameVersion { get; set; }
        public string BltVersion { get; set; }
        public string RulesFingerprint { get; set; }
        public List<MigratingHero> Heroes { get; set; } = new();
        public Dictionary<string, MigratingItem> Items { get; set; } = new();
        public Dictionary<string, BLTCustomItemsCampaignBehavior.ItemModifierData> Modifiers { get; set; } = new();
    }

    internal sealed class MigratingHero
    {
        public string Origin { get; set; }
        public string Owner { get; set; }
        public string Name { get; set; }
        public string LegacyName { get; set; }
        public string CultureId { get; set; }
        public bool IsFemale { get; set; }
        public int Race { get; set; }
        public float Age { get; set; }
        public string Body { get; set; }
        public int Level { get; set; }
        public int TotalXp { get; set; }
        public int UnspentFocus { get; set; }
        public int UnspentAttributes { get; set; }
        public List<MigratingSkill> Skills { get; set; } = new();
        public Dictionary<string, int> Attributes { get; set; } = new();
        public List<string> Perks { get; set; } = new();
        public int Gold { get; set; }
        public int SpentGold { get; set; }
        public int Iteration { get; set; }
        public int EquipmentTier { get; set; }
        public Guid ClassId { get; set; }
        public Guid EquipmentClassId { get; set; }
        public int ClassLevel { get; set; }
        public int PurchasedRetinueSlots { get; set; }
        public List<MigratingRetinue> Retinue { get; set; } = new();
        public List<MigratingRetinue> Retinue2 { get; set; } = new();
        public List<MigratingEquipment> BattleEquipment { get; set; } = new();
        public List<MigratingEquipment> CivilianEquipment { get; set; } = new();
        public List<MigratingEquipment> CustomItems { get; set; } = new();
        public Dictionary<AchievementStatsData.Statistic, int> TotalStats { get; set; } = new();
        public List<MigratingClassStat> ClassStats { get; set; } = new();
        public List<Guid> Achievements { get; set; } = new();
        public List<Guid> AchievementPowers { get; set; } = new();
    }

    internal sealed class MigratingSkill
    {
        public string Id { get; set; }
        public int Level { get; set; }
        public float Xp { get; set; }
        public int Focus { get; set; }
    }

    internal sealed class MigratingRetinue
    {
        public string TroopId { get; set; }
        public int Level { get; set; }
    }

    internal sealed class MigratingClassStat
    {
        public Guid ClassId { get; set; }
        public AchievementStatsData.Statistic Statistic { get; set; }
        public int Value { get; set; }
    }

    internal sealed class MigratingEquipment
    {
        public int Slot { get; set; }
        public string ItemId { get; set; }
        public string ModifierId { get; set; }
    }

    internal sealed class MigratingItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string CraftingTemplateId { get; set; }
        public string CultureId { get; set; }
        public List<MigratingPiece> Pieces { get; set; }
        public string ContentFingerprint { get; set; }
    }

    internal sealed class MigratingPiece
    {
        public string Id { get; set; }
        public int Scale { get; set; }
    }
}
