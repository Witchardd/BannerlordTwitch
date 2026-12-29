using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Util;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace BLTAdoptAHero
{
    // Optional integration: no assembly reference to TAOM and no changes to its shared troop data.
    internal static class TaomCompatibility
    {
        internal sealed class RaceItemCatalog
        {
            private readonly Dictionary<int, HashSet<string>> items = new();
            private readonly Dictionary<string, HashSet<int>> itemRaces = new(StringComparer.Ordinal);
            internal void Add(int race, string item)
            {
                if (string.IsNullOrEmpty(item)) return;
                if (!items.TryGetValue(race, out var set)) items[race] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(item);
                if (!itemRaces.TryGetValue(item, out var races)) itemRaces[item] = races = new HashSet<int>();
                races.Add(race);
            }
            internal bool Allows(int race, string item)
                => item != null && items.TryGetValue(race, out var set) && set.Contains(item);
            internal bool IsCreatureOnly(string item, HashSet<int> supportedRaces)
                => item != null && itemRaces.TryGetValue(item, out var races) && !races.Any(supportedRaces.Contains);
        }

        private static bool? enabled;
        internal static bool Enabled => enabled ??= AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "TAOM");
        private static Campaign campaign;
        private static MBObjectManager objects;
        private static RaceItemCatalog catalog;
        private static HashSet<int> humanoidRaces;

        private static void EnsureCatalog()
        {
            if (catalog != null && ReferenceEquals(campaign, Campaign.Current) && ReferenceEquals(objects, MBObjectManager.Instance)) return;
            var races = new HashSet<int>(CampaignHelpers.AllWandererTemplates.Select(c => c.Race));
            if (races.Count == 0) throw new InvalidOperationException("TAOM wanderer data is not ready. Try again after the campaign has loaded.");
            var next = new RaceItemCatalog();
            foreach (var character in CharacterObject.All.Where(c => c.Culture != null && (c.IsTemplate || !c.IsHero)))
            {
                // Use original NPC/template outfits, never a viewer's modified hero equipment.
                foreach (var equipment in character.BattleEquipments.Concat(character.CivilianEquipments))
                    foreach (var slot in equipment.YieldFilledEquipmentSlots())
                        next.Add(character.Race, slot.element.Item?.StringId);
            }
            catalog = next;
            humanoidRaces = races;
            campaign = Campaign.Current;
            objects = MBObjectManager.Instance;
        }

        internal static IEnumerable<CharacterObject> AdoptionTemplates(CultureObject culture)
        {
            var templates = culture == null ? CampaignHelpers.AllWandererTemplates : CampaignHelpers.GetWandererTemplates(culture);
            if (!Enabled) return templates;
            EnsureCatalog();
            return templates.Where(c => humanoidRaces.Contains(c.Race) && c.BattleEquipments.Any());
        }

        internal static void PreserveAdoptionRace(Hero hero, CharacterObject template)
        {
            if (Enabled && hero.CharacterObject.Race != template.Race)
                hero.CharacterObject.UpdatePlayerCharacterBodyProperties(hero.BodyProperties, template.Race, hero.IsFemale);
        }

        internal static bool CanUseItem(CharacterObject character, ItemObject item)
        {
            if (!Enabled) return true;
            if (character == null || item == null) return false;
            EnsureCatalog();
            // Weapons retain BLT's skill/gender rules. Armor, harnesses, and mounts require
            // an outfit reference for this race, including shared gear referenced by both races.
            if (item.HorseComponent != null && !StandardMount(item)) return false;
            return item.ArmorComponent == null && item.HorseComponent == null
                ? !catalog.IsCreatureOnly(item.StringId, humanoidRaces)
                : catalog.Allows(character.Race, item.StringId);
        }

        internal static bool SupportedTroop(CharacterObject troop)
        {
            if (!Enabled) return troop != null;
            if (troop == null) return false;
            EnsureCatalog();
            return humanoidRaces.Contains(troop.Race) && troop.BattleEquipments.Any() &&
                (troop.IsHero || troop.BattleEquipments.All(e => e[EquipmentIndex.Horse].IsEmpty || StandardMount(e[EquipmentIndex.Horse].Item)));
        }

        private static bool StandardMount(ItemObject item)
            => item?.HorseComponent?.Monster?.StringId is "horse" or "camel";

        internal static bool CanSpawnMounted(CharacterObject troop)
        {
            if (!Enabled) return true;
            return troop != null && troop.BattleEquipments.All(e => e[EquipmentIndex.Horse].IsEmpty || CanUseItem(troop, e[EquipmentIndex.Horse].Item));
        }

        internal static string SpawnError(CharacterObject troop)
        {
            if (!Enabled) return null;
            if (!SupportedTroop(troop)) return "This TAOM race has no supported wanderer template for BLT summoning.";
            if (troop.IsHero && troop.HeroObject != null &&
                troop.HeroObject.BattleEquipment.YieldFilledEquipmentSlots().Any(s => !CanUseItem(troop, s.element.Item)))
                return "Your TAOM equipment does not match your race. Use !equip on the campaign map before summoning.";
            return null;
        }
    }
}
