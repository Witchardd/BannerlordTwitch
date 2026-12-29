using System;
using System.Linq;
using BannerlordTwitch.Util;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace BLTAdoptAHero
{
    internal static class AnnoDominiCompatibility
    {
        private static bool? enabled;
        internal static bool Enabled => enabled ??= AppDomain.CurrentDomain.GetAssemblies()
            .Any(a => a.GetName().Name is "AD1401.Core" or "AD1401");

        internal static Settlement AdoptionTown(CultureObject culture)
        {
            var towns = Settlement.All.Where(s => s.IsTown);
            // A newly adopted historical character should start in their own culture's
            // territory, rather than a random town across the conversion's larger map.
            return (Enabled ? towns.Where(s => s.Culture == culture).SelectRandom() : null)
                ?? towns.SelectRandom();
        }

        internal static bool HasRetinueUpgradePath(CharacterObject troop)
        {
            if (troop?.UpgradeTargets == null) return false;
            // AD's levy/household roots can have short or asymmetric branches. Inspect
            // every branch; the first branch alone does not describe an entire tree.
            return Enabled ? troop.UpgradeTargets.Any(t => t != null)
                : troop.UpgradeTargets.Any(t => t?.UpgradeTargets?.Any() == true);
        }
    }
}
