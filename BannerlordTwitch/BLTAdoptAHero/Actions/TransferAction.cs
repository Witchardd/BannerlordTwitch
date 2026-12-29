using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BannerlordTwitch;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Localization;
using BannerlordTwitch.Util;
using BLTAdoptAHero;
using BLTAdoptAHero.Annotations;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace BLTAdoptAHero.Actions
{
    [LocDisplayName("{=TransferCmd}Transfer"),
     LocDescription("{=TransferDesc}Transfer a settlement to another clan (specify clan or clan leader hero)."),
     UsedImplicitly]
    public class TransferAction : HeroCommandHandlerBase
    {
        [CategoryOrder("General", 0),
         CategoryOrder("Restrictions", 1)]
        private class Settings : IDocumentable
        {
            [LocDisplayName("{=TransferEnabled}Enabled"),
             LocCategory("General", "{=GeneralCat}General"),
             LocDescription("{=TransferEnabledDesc}Enable the transfer command"),
             PropertyOrder(1), UsedImplicitly]
            public bool Enabled { get; set; } = true;

            [LocDisplayName("{=AllowKingsToForceTransfers}Allow Kings To Force Transfers"),
             LocCategory("Restrictions", "{=RestrictionsCat}Restrictions"),
             LocDescription("{=AllowKingsToForceTransfersDesc}Allow kingdom rulers to forcibly transfer settlements between clans or kingdoms"),
             PropertyOrder(3), UsedImplicitly]
            public bool AllowKingsToForceTransfers { get; set; } = true;

            public void GenerateDocumentation(IDocumentationGenerator generator)
            {
                if (!Enabled)
                {
                    generator.Value("<strong>Enabled:</strong> No");
                    return;
                }

                generator.Value("<strong>Enabled:</strong> Yes");
                generator.Value("<strong>Allow kings to force cross-kingdom transfers:</strong> {v}".Translate(("v", AllowKingsToForceTransfers ? "Yes" : "No")));
            }
        }

        public override Type HandlerConfigType => typeof(Settings);

        // Entry point
        protected override void ExecuteInternal(
            Hero adoptedHero,
            ReplyContext context,
            object config,
            Action<string> onSuccess,
            Action<string> onFailure)
        {
            if (config is not Settings settings) return;

            if (adoptedHero == null)
            {
                onFailure(AdoptAHero.NoHeroMessage);
                return;
            }

            if (!settings.Enabled)
            {
                onFailure("Transfer command is disabled.");
                return;
            }

            if (Mission.Current != null)
            {
                onFailure("Cannot transfer while a mission is active.");
                return;
            }

            if (adoptedHero.Clan == null)
            {
                onFailure("You are not in a clan.");
                return;
            }

            if (context.Args.IsEmpty())
            {
                onFailure("Usage: <settlement> <clan|hero>. Example: !transfer Pen Cannoc Dey Muroc");
                return;
            }

            var parts = context.Args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int idx = 0;
            bool explicitForce = false;

            // Optional legacy tokens. "force" is now the default behavior where rules allow it.
            while (idx < parts.Length)
            {
                if (parts[idx].Equals("force", StringComparison.OrdinalIgnoreCase))
                {
                    explicitForce = true;
                    idx++;
                    continue;
                }

                if (parts[idx].Equals("fief", StringComparison.OrdinalIgnoreCase)
                    || parts[idx].Equals("settlement", StringComparison.OrdinalIgnoreCase))
                {
                    idx++;
                    continue;
                }

                break;
            }

            // validate remaining args
            if (parts.Length - idx < 2)
            {
                onFailure("Usage: <settlement> <clan|hero>. Example: !transfer Pen Cannoc Dey Muroc");
                return;
            }

            var transferTarget = ResolveTransferTarget(parts.Skip(idx).ToArray());
            if (transferTarget == null)
            {
                onFailure("Could not match that fief and clan/hero. Try more of each name, like: !transfer Pen Cannoc Dey Muroc");
                return;
            }

            Settlement targetSettlement = transferTarget.Settlement;
            Clan targetClan = transferTarget.TargetClan;

            if (targetSettlement == null)
            {
                onFailure($"Settlement '{transferTarget.SettlementInput}' not found.");
                return;
            }

            if (targetClan == null)
            {
                onFailure($"Could not find a hero or clan named '{transferTarget.TargetInput}'.");
                return;
            }

            if (!targetSettlement.IsFortification || targetSettlement.Town == null)
            {
                onFailure($"{targetSettlement.Name} is not a town or castle and cannot be transferred.");
                return;
            }

            if (targetClan.Leader == null)
            {
                onFailure($"{targetClan.Name} has no clan leader and cannot receive a fief.");
                return;
            }

            // Permission checks for the issuer
            if (!adoptedHero.IsClanLeader)
            {
                onFailure("Only clan leaders may initiate transfers.");
                return;
            }

            // Check ownership: only the owning clan (by default) or kingdom ruler (with config) may transfer
            var owningClan = targetSettlement.OwnerClan ?? targetSettlement.Owner?.Clan;
            if (owningClan == null)
            {
                onFailure("This settlement has no owning clan and cannot be transferred.");
                return;
            }

            // If issuer's clan is the owner, allow them to transfer (they can give away their own fief)
            bool issuerOwnsSettlement = adoptedHero.Clan != null && adoptedHero.Clan == owningClan;
            foreach (Clan vassal in VassalBehavior.Current?.GetVassalClans(adoptedHero.Clan) ?? Enumerable.Empty<Clan>())
            {
                if (vassal == owningClan)
                {
                    issuerOwnsSettlement = true;
                }
            }

            // Kingdom-level allowance: if enabled, owner kingdom's ruler may transfer any owned settlement in their kingdom
            bool issuerIsOwnerKing = false;
            if (adoptedHero.Clan != null && adoptedHero.Clan.Kingdom != null)
            {
                var ownerKingdom = owningClan.Kingdom;
                if (ownerKingdom != null && ownerKingdom.Leader == adoptedHero)
                {
                    issuerIsOwnerKing = true;
                }
            }

            // If issuer neither owns the settlement nor is the owner-king allowed, block.
            if (!issuerOwnsSettlement && !issuerIsOwnerKing)
            {
                onFailure("You do not own this settlement, and you are not the ruler of the owning kingdom.");
                return;
            }

            // Kingdom crossing checks
            var owningKingdom = owningClan?.Kingdom;
            var targetKingdom = targetClan?.Kingdom;
            if (targetKingdom == null || owningKingdom == null)
            {
                onFailure("Either you or the target clan does not have a kingdom.");
                return;
            }

            bool kingdomsDiffer = false;
            if (owningKingdom != targetKingdom)
            {
                kingdomsDiffer = true;
            }

            if (kingdomsDiffer)
            {
                // Ensure only owner kingdom rulers may force a transfer between kingdoms.
                // !settings.AllowKingsToForceTransfers && !issuerIsOwnerKing
                if (settings.AllowKingsToForceTransfers)
                {
                    if (!issuerIsOwnerKing)
                    {
                        onFailure("Only the kingdom ruler can do cross-kingdom transfers.");
                        return;
                    }
                }
                else
                {
                    onFailure("Cross-kingdom transfers disabled.");
                    return;
                }
            }
            else
            {
                // same kingdom: owner king may override normal restrictions when enabled
                if (!issuerOwnsSettlement)
                {
                    if (issuerIsOwnerKing && !settings.AllowKingsToForceTransfers)
                    {
                        onFailure("Kingdom ruler forced transfers are disabled.");
                        return;
                    }
                }
            }

            // Final safety checks: cannot transfer to the same clan that already owns it, cannot transfer to mercenary clans
            if (owningClan == targetClan)
            {
                onFailure($"{targetSettlement.Name} is already owned by {targetClan.Name}.");
                return;
            }
            if (targetClan.IsUnderMercenaryService)
            {
                onFailure($"{targetClan.Name} is a Mercenary, which cannot own land.");
                return;
            }
            if (targetSettlement.Town?.Governor != null)
            {
                ChangeGovernorAction.RemoveGovernorOfIfExists(targetSettlement.Town);
            }

            // All checks passed — perform transfer using native action
            try
            {
                // Choose the most appropriate ChangeOwner action:
                // If forced by king, use ApplyByKingDecision(Hero, Settlement)
                // Otherwise use ApplyByDefault(Hero, Settlement) — this keeps it simple and stable across versions.
                var newOwnerHero = targetClan.Leader;
                bool useKingDecision = explicitForce || kingdomsDiffer || (!issuerOwnsSettlement && issuerIsOwnerKing);

                if (useKingDecision)
                {
                    try
                    {
                        ChangeOwnerOfSettlementAction.ApplyByKingDecision(newOwnerHero, targetSettlement);
                    }
                    catch
                    {
                        // fallback to default apply if KingDecision isn't available for some reason
                        ChangeOwnerOfSettlementAction.ApplyByDefault(newOwnerHero, targetSettlement);
                    }
                }
                else
                {
                    try
                    {
                        // normal transfer — use ApplyByDefault
                        ChangeOwnerOfSettlementAction.ApplyByDefault(newOwnerHero, targetSettlement);
                    }
                    catch
                    {
                        // fallback: try ApplyByKingDecision if default fails for some reason
                        try
                        {
                            ChangeOwnerOfSettlementAction.ApplyByKingDecision(newOwnerHero, targetSettlement);
                        }
                        catch (Exception ex)
                        {
                            onFailure($"Transfer failed (apply error): {ex.Message}");
                            return;
                        }
                    }
                }

                // Success message
                onSuccess($"{adoptedHero.Name} transferred {targetSettlement.Name} to clan {targetClan.Name} (leader: {newOwnerHero.Name}).");
                Log.ShowInformation($"{adoptedHero.Name} transferred {targetSettlement.Name} to clan {targetClan.Name}.", adoptedHero.CharacterObject, Log.Sound.Notification1);
            }
            catch (Exception ex)
            {
                onFailure($"Transfer failed: {ex.Message}");
            }
        }

        private TransferTarget ResolveTransferTarget(string[] tokens)
        {
            TransferTarget best = null;
            int bestScore = 0;

            for (int split = 1; split < tokens.Length; split++)
            {
                string settlementInput = string.Join(" ", tokens.Take(split)).Trim();
                string targetInput = string.Join(" ", tokens.Skip(split)).Trim();

                var settlement = FindSettlementMatch(settlementInput);
                var target = FindTargetMatch(targetInput);
                if (settlement?.Settlement == null || target?.Clan == null) continue;

                int score = settlement.Score + target.Score;
                if (settlement.Settlement.IsFortification) score += 25;
                if (target.MatchedHero != null) score += 10;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = new TransferTarget
                    {
                        Settlement = settlement.Settlement,
                        TargetClan = target.Clan,
                        MatchedHero = target.MatchedHero,
                        SettlementInput = settlementInput,
                        TargetInput = targetInput
                    };
                }
            }

            return best;
        }

        private SettlementMatch FindSettlementMatch(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            var fortification = Settlement.All
                .Where(s => s?.IsFortification == true && s.Name != null)
                .Select(s => new SettlementMatch { Settlement = s, Score = ScoreNameMatch(name, s.Name.ToString()) })
                .Where(m => m.Score > 0)
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.Settlement.Name.ToString().Length)
                .ThenBy(m => m.Settlement.Name.ToString())
                .FirstOrDefault();

            if (fortification != null) return fortification;

            var village = Settlement.All
                .Where(s => s?.IsVillage == true && s.Name != null)
                .Select(s => new SettlementMatch { Settlement = s, Score = ScoreNameMatch(name, s.Name.ToString()) })
                .Where(m => m.Score > 0)
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.Settlement.Name.ToString().Length)
                .ThenBy(m => m.Settlement.Name.ToString())
                .FirstOrDefault();

            if (village == null) return null;

            string castleName = village.Settlement.Name.ToString().Add(" Castle", false);
            var castle = Settlement.All.FirstOrDefault(s =>
                s?.IsFortification == true
                && s.Name?.ToString().Equals(castleName, StringComparison.OrdinalIgnoreCase) == true);

            return castle != null
                ? new SettlementMatch { Settlement = castle, Score = village.Score - 50 }
                : village;
        }

        private TargetMatch FindTargetMatch(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            var clanMatch = GetClanCandidates()
                .Select(c => new TargetMatch { Clan = c, Score = ScoreNameMatch(name, c.Name.ToString()) })
                .Where(m => m.Score > 0)
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.Clan.Name.ToString().Length)
                .ThenBy(m => m.Clan.Name.ToString())
                .FirstOrDefault();

            var heroMatch = GetHeroCandidates()
                .Select(h => new TargetMatch
                {
                    Clan = h.Clan,
                    MatchedHero = h,
                    Score = ScoreNameMatch(name, h.Name.ToString())
                })
                .Where(m => m.Clan != null && m.Score > 0)
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.MatchedHero.Name.ToString().Length)
                .ThenBy(m => m.MatchedHero.Name.ToString())
                .FirstOrDefault();

            if (clanMatch == null) return heroMatch;
            if (heroMatch == null) return clanMatch;

            return heroMatch.Score + 10 > clanMatch.Score ? heroMatch : clanMatch;
        }

        private static IEnumerable<Clan> GetClanCandidates()
        {
            try
            {
                return Clan.All?.Where(c => c != null && !c.IsEliminated && c.Name != null).ToArray()
                       ?? Enumerable.Empty<Clan>();
            }
            catch
            {
                return Campaign.Current?.Clans?.Where(c => c != null && !c.IsEliminated && c.Name != null).ToArray()
                       ?? Enumerable.Empty<Clan>();
            }
        }

        private static IEnumerable<Hero> GetHeroCandidates()
        {
            try
            {
                return Hero.AllAliveHeroes?
                           .Where(h => h?.Clan != null && h.Name != null)
                           .ToArray()
                       ?? Enumerable.Empty<Hero>();
            }
            catch
            {
                return Enumerable.Empty<Hero>();
            }
        }

        private static int ScoreNameMatch(string query, string candidate)
        {
            var queryTokens = TokenizeName(query);
            var candidateTokens = TokenizeName(candidate);
            if (queryTokens.Count == 0 || candidateTokens.Count == 0) return 0;

            string normalizedQuery = string.Join(" ", queryTokens);
            string normalizedCandidate = string.Join(" ", candidateTokens);

            if (normalizedCandidate.Equals(normalizedQuery, StringComparison.OrdinalIgnoreCase)) return 1000;
            if (normalizedCandidate.IndexOf(normalizedQuery, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 850 + Math.Min(100, normalizedQuery.Length * 2);
            }

            int score = 0;
            foreach (string queryToken in queryTokens)
            {
                int tokenScore = candidateTokens
                    .Select(candidateToken => ScoreTokenMatch(queryToken, candidateToken))
                    .DefaultIfEmpty(0)
                    .Max();

                if (tokenScore <= 0) return 0;
                score += tokenScore;
            }

            return 500 + score + Math.Min(75, queryTokens.Count * 10);
        }

        private static int ScoreTokenMatch(string queryToken, string candidateToken)
        {
            if (candidateToken.Equals(queryToken, StringComparison.OrdinalIgnoreCase)) return 100;
            if (candidateToken.StartsWith(queryToken, StringComparison.OrdinalIgnoreCase)) return 85;
            if (candidateToken.IndexOf(queryToken, StringComparison.OrdinalIgnoreCase) >= 0) return 75;

            int maxDistance = queryToken.Length <= 4 ? 1 : 2;
            int distance = LevenshteinDistance(queryToken, candidateToken, maxDistance);
            if (distance <= maxDistance) return 65 - (distance * 10);

            return 0;
        }

        private static List<string> TokenizeName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return new List<string>();

            var builder = new StringBuilder(value.Length);
            foreach (char c in value.ToLowerInvariant())
            {
                builder.Append(char.IsLetterOrDigit(c) ? c : ' ');
            }

            return builder.ToString()
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t != "blt" && t != "clan" && t != "vassal" && t != "dev")
                .ToList();
        }

        private static int LevenshteinDistance(string left, string right, int maxDistance)
        {
            if (Math.Abs(left.Length - right.Length) > maxDistance) return maxDistance + 1;

            int[] previous = new int[right.Length + 1];
            int[] current = new int[right.Length + 1];

            for (int j = 0; j <= right.Length; j++) previous[j] = j;

            for (int i = 1; i <= left.Length; i++)
            {
                current[0] = i;
                int rowBest = current[0];

                for (int j = 1; j <= right.Length; j++)
                {
                    int cost = left[i - 1] == right[j - 1] ? 0 : 1;
                    current[j] = Math.Min(
                        Math.Min(current[j - 1] + 1, previous[j] + 1),
                        previous[j - 1] + cost);
                    rowBest = Math.Min(rowBest, current[j]);
                }

                if (rowBest > maxDistance) return maxDistance + 1;

                var swap = previous;
                previous = current;
                current = swap;
            }

            return previous[right.Length];
        }

        private class TransferTarget
        {
            public Settlement Settlement { get; set; }
            public Clan TargetClan { get; set; }
            public Hero MatchedHero { get; set; }
            public string SettlementInput { get; set; }
            public string TargetInput { get; set; }
        }

        private class SettlementMatch
        {
            public Settlement Settlement { get; set; }
            public int Score { get; set; }
        }

        private class TargetMatch
        {
            public Clan Clan { get; set; }
            public Hero MatchedHero { get; set; }
            public int Score { get; set; }
        }
    }
}
