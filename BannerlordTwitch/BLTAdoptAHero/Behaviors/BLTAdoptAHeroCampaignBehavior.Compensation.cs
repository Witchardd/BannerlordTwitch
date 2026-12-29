using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Util;
using BLTAdoptAHero.UI;
using JetBrains.Annotations;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BLTAdoptAHero
{
    public partial class BLTAdoptAHeroCampaignBehavior
    {
        private sealed class CompensationRequest
        {
            public string Target;
            public int Gold;
            public int Xp;
            public string Skill;
            public bool Apply;
        }

        private const string CompensationUsage = "Usage: blt.compensate <all|viewer> <gold> <skill-xp> [auto|skill] [apply]. " +
            "Without apply, only previews. Auto splits each hero's total XP grant across their class skills. Use 0 for gold or XP to grant only the other.";

        private static CompensationRequest ParseCompensation(List<string> arguments)
        {
            if (arguments == null || arguments.Count < 3 || arguments.Count > 5)
                throw new ArgumentException(CompensationUsage);
            if (!int.TryParse(arguments[1], out int gold) || gold < 0 ||
                !int.TryParse(arguments[2], out int xp) || xp < 0 || (gold == 0 && xp == 0))
                throw new ArgumentException("Gold and XP must be nonnegative whole numbers, with at least one greater than zero.");
            var tail = arguments.Skip(3).ToList();
            bool apply = tail.LastOrDefault()?.Equals("apply", StringComparison.OrdinalIgnoreCase) == true;
            if (apply) tail.RemoveAt(tail.Count - 1);
            if (tail.Count > 1 || tail.Any(s => s.Equals("apply", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException(CompensationUsage);
            return new CompensationRequest
            {
                Target = arguments[0].TrimStart('@'), Gold = gold, Xp = xp,
                Skill = tail.FirstOrDefault() ?? "auto", Apply = apply
            };
        }

        private static int[] SplitCompensationXp(int total, int count)
        {
            if (total < 0 || count <= 0) throw new ArgumentOutOfRangeException();
            return Enumerable.Range(0, count).Select(i => total / count + (i < total % count ? 1 : 0)).ToArray();
        }

        [UsedImplicitly, CommandLineFunctionality.CommandLineArgumentFunction("compensate", "blt")]
        public static string CompensateHeroes(List<string> arguments)
        {
            try
            {
                var request = ParseCompensation(arguments);
                var behavior = Current;
                if (Campaign.Current == null || behavior == null) return "Load a campaign first.";
                if (Mission.Current != null) return "Return to the campaign map before granting compensation.";
                var heroes = behavior.heroData.Where(e => !e.Key.IsDead && !e.Value.IsRetiredOrDead &&
                    (request.Target.Equals("all", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(e.Value.Owner ?? e.Key.FirstName?.ToString(), request.Target, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(e => e.Value.Owner).Select(e => e.Key).ToList();
                if (heroes.Count == 0) return "No matching living BLT heroes. " + CompensationUsage;
                var explicitSkill = request.Skill.Equals("auto", StringComparison.OrdinalIgnoreCase) ? null :
                    CampaignHelpers.AllSkillObjects.FirstOrDefault(s => s.StringId.Equals(request.Skill, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s.Name.ToString().Replace(" ", ""), request.Skill.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
                if (explicitSkill == null && !request.Skill.Equals("auto", StringComparison.OrdinalIgnoreCase))
                    return "Unknown skill. Use its name without spaces (e.g. TwoHanded), or auto.";
                var plans = heroes.Select(hero =>
                {
                    var skills = explicitSkill == null ? behavior.GetClass(hero)?.Skills?.Where(s => s != null).Distinct().ToList() : new() { explicitSkill };
                    if (skills == null || skills.Count == 0)
                        skills = CampaignHelpers.AllSkillObjects.OrderByDescending(hero.GetSkillValue).Take(1).ToList();
                    return (hero, skills, shares: SplitCompensationXp(request.Xp, skills.Count));
                }).ToList();
                if (heroes.Any(h => (long)behavior.GetHeroGold(h) + request.Gold > int.MaxValue ||
                    (long)h.HeroDeveloper.TotalXp + request.Xp > int.MaxValue))
                    return "Grant would overflow a hero's gold or XP balance. Use a smaller amount. Nothing was changed.";
                string summary = $"{heroes.Count} living BLT heroes; EACH receives {request.Gold:N0} gold and {request.Xp:N0} total raw skill XP ({request.Skill}).\n" +
                    string.Join("\n", plans.Select(p => behavior.GetHeroOwnerName(p.hero) + ": " +
                        string.Join(", ", p.skills.Select((s, i) => s.StringId + " +" + p.shares[i]))));
                if (!request.Apply) return "PREVIEW ONLY: " + summary + "\nAppend apply to the same command to award this grant.";

                var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "Configs", "BLT-Compensation");
                Directory.CreateDirectory(directory);
                string receipt = Path.Combine(directory, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".json");
                var records = plans.Select(p => new
                {
                    Owner = behavior.GetHeroOwnerName(p.hero), HeroId = p.hero.StringId,
                    GoldBefore = behavior.GetHeroGold(p.hero), XpBefore = p.hero.HeroDeveloper.TotalXp,
                    GoldGrant = request.Gold, XpGrant = request.Xp,
                    Skills = p.skills.Select((s, i) => new { Skill = s.StringId, Xp = p.shares[i] }).ToList()
                }).ToList();
                int completed = 0;
                void WriteReceipt(string status) => File.WriteAllText(receipt,
                    JsonConvert.SerializeObject(new { Status = status, Completed = completed, Records = records }, Formatting.Indented));
                WriteReceipt("Prepared");
                try
                {
                    foreach (var plan in plans)
                    {
                        WriteReceipt("Applying: " + behavior.GetHeroOwnerName(plan.hero));
                        behavior.ChangeHeroGold(plan.hero, request.Gold);
                        for (int i = 0; i < plan.skills.Count; i++)
                            if (plan.shares[i] > 0)
                                plan.hero.HeroDeveloper.AddSkillXp(plan.skills[i], plan.shares[i], isAffectedByFocusFactor: false);
                        if (request.Xp > 0) plan.hero.HeroDeveloper.DevelopCharacterStats();
                        completed++;
                        WriteReceipt("Applying");
                    }
                    WriteReceipt("Complete - save the campaign to persist the grant");
                    CampaignDashboardHub.NotifyUpdated();
                    Log.Info("BLT compensation: " + summary + " Receipt: " + receipt);
                    return "APPLIED: " + summary + "\nSave the campaign now to keep these grants. Receipt: " + receipt;
                }
                catch (Exception ex)
                {
                    try { WriteReceipt("FAILED; current hero may be partially awarded: " + ex.Message); } catch { }
                    return $"Compensation stopped after {completed} heroes; the next hero may have a partial grant. Do not blindly repeat the command. " +
                        "Check the receipt or reload your pre-grant save. " + receipt + "\n" + ex.Message;
                }
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
