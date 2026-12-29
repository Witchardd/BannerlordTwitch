using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Util;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using SandBox.Conversation.MissionLogics;
using SandBox.Missions.MissionLogics.Hideout;

namespace BLTAdoptAHero
{
    internal class BLTSummonBehavior : AutoMissionBehavior<BLTSummonBehavior>
    {
        public class RetinueState
        {
            public CharacterObject Troop;
            public Agent Agent;
            // We must record this separately, as the Agent.State is undefined once the Agent is deleted (the internal handle gets reused by the engine)
            public AgentState State;
            public bool Died;
        }

        private readonly Dictionary<Agent, bool> _retinueResolution = new();

        public class HeroSummonState
        {
            public Hero Hero;
            public bool WasPlayerSide;
            public bool SpawnWithRetinue;
            public PartyBase Party;
            public AgentState State;
            public Agent CurrentAgent;
            public float SummonTime;
            public int TimesSummoned = 0;
            public List<RetinueState> Retinue { get; set; } = new();
            public List<RetinueState> Retinue2 { get; set; } = new();

            public int ActiveRetinue => Retinue.Count(r => r.State == AgentState.Active);
            public int DeadRetinue => Retinue.Count(r => r.Died);

            public int ActiveRetinue2 => Retinue2.Count(r => r.State == AgentState.Active);
            public int DeadRetinue2 => Retinue2.Count(r => r.Died);

            private float CooldownTime => BLTAdoptAHeroModule.CommonConfig.CooldownEnabled
                ? BLTAdoptAHeroModule.CommonConfig.GetCooldownTime(TimesSummoned) : 0;

            public bool InCooldown => BLTAdoptAHeroModule.CommonConfig.CooldownEnabled && SummonTime + CooldownTime > CampaignHelpers.GetTotalMissionTime();
            public float CooldownRemaining => !BLTAdoptAHeroModule.CommonConfig.CooldownEnabled ? 0 : Math.Max(0, SummonTime + CooldownTime - CampaignHelpers.GetTotalMissionTime());
            public float CoolDownFraction => !BLTAdoptAHeroModule.CommonConfig.CooldownEnabled ? 1 : 1f - CooldownRemaining / CooldownTime;
        }

        private readonly List<HeroSummonState> heroSummonStates = new();
        private readonly List<Action> onTickActions = new();

        public HeroSummonState GetHeroSummonState(Hero hero)
            => heroSummonStates.FirstOrDefault(h => h.Hero == hero);

        public HeroSummonState GetHeroSummonStateForRetinue(Agent retinueAgent)
            => heroSummonStates.FirstOrDefault(h => h.Retinue.Any(r => r.Agent == retinueAgent));
        public HeroSummonState GetHeroSummonStateForRetinue2(Agent retinue2Agent)
            => heroSummonStates.FirstOrDefault(h => h.Retinue2.Any(r => r.Agent == retinue2Agent));
        public readonly Dictionary<Hero, (Agent killer, KillingBlow blow)> HeroDeathSpecifics = new();

        /// <summary>
        /// 
        /// </summary>
        /// <param name="hero"></param>
        /// <param name="playerSide"></param>
        /// <param name="party"></param>
        /// <param name="forced">Whether the player chose to summon, or was part of the battle without choosing it. This affects what statistics will be updated, so streaks etc. aren't broken</param>
        /// <returns></returns>
        public HeroSummonState AddHeroSummonState(Hero hero, bool playerSide, PartyBase party, bool forced, bool withRetinue)
        {
            var heroSummonState = new HeroSummonState
            {
                Hero = hero,
                WasPlayerSide = playerSide,
                Party = party,
                SummonTime = CampaignHelpers.GetTotalMissionTime(),
                SpawnWithRetinue = withRetinue,
            };
            heroSummonStates.Add(heroSummonState);

            BLTAdoptAHeroCampaignBehavior.Current.IncreaseParticipationCount(hero, playerSide, forced);

            return heroSummonState;
        }

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            SafeCall(() =>
            {
                // A map/messenger conversation can have no settlement Location and still spawn BLT heroes.
                // Formation assignment and retinue/participation setup only belong to combat missions.
                if (!IsBattleHeroMission(Mission) || CampaignMission.Current?.Location != null ||
                    agent?.Team?.IsValid != true)
                    return;

                var adoptedHero = agent.GetAdoptedHero();
                if (adoptedHero == null)
                    return;

                if (Enum.TryParse(BLTAdoptAHeroCampaignBehavior.Current.GetClass(adoptedHero)?.Formation,
                    out FormationClass heroRole))
                {
                    var target = ResolveSpawnFormation(agent.Team, heroRole);
                    if (target != null && target != agent.Formation)
                        agent.Formation = target;
                }

                var heroSummonState = GetHeroSummonState(adoptedHero)
                                   ?? AddHeroSummonState(adoptedHero,
                                       Mission != null
                                       && agent.Team != null
                                       && Mission.PlayerTeam?.IsValid == true
                                       && agent.Team.IsFriendOf(Mission.PlayerTeam),
                                       adoptedHero.GetMapEventParty(),
                                       forced: true,
                                       withRetinue: true);

                // First spawn, so spawn retinue also
                if (heroSummonState.TimesSummoned == 0 && heroSummonState.SpawnWithRetinue && RetinueAllowed())
                {
                    SpawnRetinue(adoptedHero, agent.MountAgent != null, agent.Formation,
                        heroSummonState, heroSummonState.WasPlayerSide);
                }

                heroSummonState.CurrentAgent = agent;
                heroSummonState.State = AgentState.Active;
                heroSummonState.TimesSummoned++;
                heroSummonState.SummonTime = CampaignHelpers.GetTotalMissionTime();
                // If hero isn't registered yet then this must be a hero that is part of one of the involved parties
                // already
                HeroDeathSpecifics.Remove(adoptedHero);

            });
        }

        internal static bool IsBattleHeroMission(Mission mission)
        {
            if (mission == null || mission.Mode is MissionMode.Conversation or MissionMode.Barter or
                MissionMode.Duel or MissionMode.Replay or MissionMode.CutScene ||
                mission.GetMissionBehavior<ConversationMissionLogic>() != null)
                return false;

            // Keep deployment, field/siege/sally-out combat, naval combat, and hideout stealth supported.
            // An otherwise unclassified mission must not initialize battle formations just because it
            // has not switched from the default mission mode into conversation mode yet.
            return mission.IsFieldBattle || mission.IsSiegeBattle || mission.IsSallyOutBattle ||
                   mission.IsNavalBattle || mission.IsNavalRaidBattle ||
                   HasNavalRaidBehavior(mission) ||
                   mission.GetMissionBehavior<HideoutMissionController>() != null;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            SafeCall(() =>
            {
                var heroSummonState = heroSummonStates.FirstOrDefault(h => h.CurrentAgent == affectedAgent);
                if (heroSummonState != null)
                {
                    heroSummonState.State = agentState;
                }
                var adoptedHero = affectedAgent.GetAdoptedHero();
                if (adoptedHero != null && (affectedAgent.State == AgentState.Unconscious || affectedAgent.State == AgentState.Killed))
                {
                    HeroDeathSpecifics[adoptedHero] = (affectorAgent, blow);
                }

                // Set the final retinue states
                var (retinueOwner, retinueState) = heroSummonStates
                    .Select(h
                        => (state: h, retinue: h.Retinue.FirstOrDefault(r => r.Agent == affectedAgent)))
                    .FirstOrDefault(h => h.retinue != null);
                var (retinue2Owner, retinue2State) = heroSummonStates
                    .Select(h
                        => (state: h, retinue2: h.Retinue2.FirstOrDefault(r => r.Agent == affectedAgent)))
                    .FirstOrDefault(h => h.retinue2 != null);

                bool inRetinue1 = retinueOwner != null;
                bool inRetinue2 = retinue2Owner != null;

                bool runRetinue1 = false;
                bool runRetinue2 = false;

                if (inRetinue1 && inRetinue2)
                {
                    if (!_retinueResolution.TryGetValue(affectedAgent, out var useRetinue1))
                    {
                        useRetinue1 = MBRandom.RandomInt(0, 2) == 0;
                        _retinueResolution[affectedAgent] = useRetinue1;
                    }

                    runRetinue1 = useRetinue1;
                    runRetinue2 = !useRetinue1;
                }
                else
                {
                    runRetinue1 = inRetinue1;
                    runRetinue2 = inRetinue2;
                }


                if (runRetinue1 && retinueState != null && BLTAdoptAHeroModule.CommonConfig.RetinueDeathChance != 0)
                {
                    if (retinueState.Died)
                        return;

                    if (BLTAdoptAHeroModule.CommonConfig.RetinueDeathChance != 0f &&
                        agentState == AgentState.Killed &&
                        MBRandom.RandomFloat < BLTAdoptAHeroModule.CommonConfig.RetinueDeathChance)
                    {
                        retinueState.Died = true;
                        BLTAdoptAHeroCampaignBehavior.Current.KillRetinue(
                            retinueOwner.Hero,
                            affectedAgent.Character);
                        if (retinueOwner.Hero.FirstName != null)
                        {
                            Log.LogFeedResponse(
                                retinueOwner.Hero.FirstName.ToString(),
                                $"Your {affectedAgent.Character} was killed in battle!");
                        }
                    }
                    retinueState.State = agentState;  // Always update state
                }

                if (runRetinue2 && retinue2State != null && BLTAdoptAHeroModule.CommonConfig.Retinue2DeathChance != 0)
                {
                    if (retinue2State.Died)
                        return;

                    if (BLTAdoptAHeroModule.CommonConfig.Retinue2DeathChance != 0f &&
                        agentState == AgentState.Killed &&
                        MBRandom.RandomFloat < BLTAdoptAHeroModule.CommonConfig.Retinue2DeathChance)
                    {
                        retinue2State.Died = true;
                        BLTAdoptAHeroCampaignBehavior.Current.KillRetinue2(
                            retinue2Owner.Hero,
                            affectedAgent.Character);
                        if (retinue2Owner.Hero.FirstName != null)
                        {
                            Log.LogFeedResponse(
                                retinue2Owner.Hero.FirstName.ToString(),
                                $"Your {affectedAgent.Character} was killed in battle!");
                        }
                    }
                    retinue2State.State = agentState;  // Always update state
                }

                if ((retinue2State != null && retinue2State.Died) || (retinueState != null && retinueState.Died))
                {
                    _retinueResolution.Remove(affectedAgent);
                }

            });
        }

        public void DoNextTick(Action action)
        {
            onTickActions.Add(action);
        }

        public override void OnMissionTick(float dt)
        {
            SafeCall(() =>
            {
                var actionsToDo = onTickActions.ToList();
                onTickActions.Clear();
                foreach (var action in actionsToDo)
                {
                    action();
                }
            });
        }

        protected override void OnEndMission()
        {
            try
            {
                // Remove still living retinue troops from their parties
                foreach (var h in heroSummonStates)
                {
                    RemoveTemporaryRetinueTroops(h.Party, h.Retinue);
                    RemoveTemporaryRetinueTroops(h.Party, h.Retinue2);
                }
            }
            catch (Exception ex)
            {
                Log.Trace($"BLTSummonBehavior.OnEndMission cleanup skipped: {ex.GetBaseException().Message}");
            }
        }

        private static void RemoveTemporaryRetinueTroops(PartyBase party, IEnumerable<RetinueState> retinueStates)
        {
            if (party?.MemberRoster == null || retinueStates == null)
                return;

            foreach (var retinueState in retinueStates.Where(r => r?.Troop != null && r.State != AgentState.Killed))
            {
                try
                {
                    var rosterElement = party.MemberRoster.GetTroopRoster()
                        .FirstOrDefault(t => t.Character == retinueState.Troop);

                    if (rosterElement.Character == null || rosterElement.Number <= 0)
                        continue;

                    int healthyCount = rosterElement.Number - rosterElement.WoundedNumber;
                    bool removeAsWounded = rosterElement.WoundedNumber > 0 &&
                                           (retinueState.State == AgentState.Unconscious || healthyCount <= 0);

                    if (removeAsWounded)
                    {
                        party.MemberRoster.AddToCounts(
                            retinueState.Troop,
                            -1,
                            insertAtFront: false,
                            woundedCount: -1,
                            xpChange: 0,
                            removeDepleted: true);
                    }
                    else if (healthyCount > 0)
                    {
                        party.MemberRoster.AddToCounts(retinueState.Troop, -1);
                    }
                }
                catch (Exception ex)
                {
                    Log.Trace($"BLTSummonBehavior retinue cleanup skipped {retinueState.Troop?.StringId}: {ex.GetBaseException().Message}");
                }
            }
        }

        private static void SpawnRetinue(Hero adoptedHero, bool ownerIsMounted, Formation ownerFormation,
            HeroSummonState existingHero, bool onPlayerSide)
        {
            var retinueTroops = BLTAdoptAHeroCampaignBehavior.Current.GetRetinue(adoptedHero).ToList();
            var retinue2Troops = BLTAdoptAHeroCampaignBehavior.Current.GetRetinue2(adoptedHero).ToList();

            bool retinueMounted = Mission.Current.Mode != MissionMode.Stealth
                                  && !MissionHelpers.InSiegeMission()
                                  && (ownerIsMounted || !BLTAdoptAHeroModule.CommonConfig.RetinueUseHeroesFormation);
            var agent_name = AccessTools.Field(typeof(Agent), "_name");
            foreach (var retinueTroop in retinueTroops)
            {
                if (!TaomCompatibility.SupportedTroop(retinueTroop))
                {
                    Log.Info($"Skipped unsupported TAOM retinue troop {retinueTroop?.StringId}; the owned retinue slot is preserved.");
                    continue;
                }
                existingHero.Party.MemberRoster.AddToCounts(retinueTroop, 1);

                bool DeploymentFlag = Mission.Current.Mode is MissionMode.Deployment;
                var retinueAgent = SpawnAgent(onPlayerSide, retinueTroop, existingHero.Party,
                    retinueTroop.IsMounted && retinueMounted, false, !DeploymentFlag,
                    targetFormation: BLTAdoptAHeroModule.CommonConfig.RetinueUseHeroesFormation ? ownerFormation : null);

                existingHero.Retinue.Add(new()
                {
                    Troop = retinueTroop,
                    Agent = retinueAgent,
                    State = AgentState.Active,
                });

                agent_name.SetValue(retinueAgent, new TextObject($"{retinueAgent.Name} ({adoptedHero.FirstName})"));

                retinueAgent.BaseHealthLimit *= Math.Max(1, BLTAdoptAHeroModule.CommonConfig.StartRetinueHealthMultiplier);
                retinueAgent.HealthLimit *= Math.Max(1, BLTAdoptAHeroModule.CommonConfig.StartRetinueHealthMultiplier);
                retinueAgent.Health *= Math.Max(1, BLTAdoptAHeroModule.CommonConfig.StartRetinueHealthMultiplier);

                BLTAdoptAHeroCustomMissionBehavior.Current.AddListeners(retinueAgent,
                    onGotAKill: (killer, killed, state) =>
                    {
                        Log.Trace($"[{nameof(SummonHero)}] {retinueAgent.Name} killed {killed?.Name ?? "unknown"}");
                        BLTAdoptAHeroCommonMissionBehavior.Current.ApplyKillEffects(
                            adoptedHero, killer, killed, state,
                            BLTAdoptAHeroModule.CommonConfig.RetinueGoldPerKill,
                            BLTAdoptAHeroModule.CommonConfig.RetinueHealPerKill,
                            0, 1,
                            BLTAdoptAHeroModule.CommonConfig.RelativeLevelScaling,
                            BLTAdoptAHeroModule.CommonConfig.LevelScalingCap,
                            BLTAdoptAHeroModule.CommonConfig.MinimumGoldPerKill
                        );
                    }
                );

            }
            foreach (var retinue2Troop in retinue2Troops)
            {
                if (!TaomCompatibility.SupportedTroop(retinue2Troop))
                {
                    Log.Info($"Skipped unsupported TAOM retinue troop {retinue2Troop?.StringId}; the owned retinue slot is preserved.");
                    continue;
                }
                existingHero.Party.MemberRoster.AddToCounts(retinue2Troop, 1);

                bool DeploymentFlag = Mission.Current.Mode is MissionMode.Deployment;
                var retinue2Agent = SpawnAgent(onPlayerSide, retinue2Troop, existingHero.Party,
                    retinue2Troop.IsMounted && retinueMounted, false, !DeploymentFlag,
                    targetFormation: BLTAdoptAHeroModule.CommonConfig.RetinueUseHeroesFormation ? ownerFormation : null);

                existingHero.Retinue2.Add(new()
                {
                    Troop = retinue2Troop,
                    Agent = retinue2Agent,
                    State = AgentState.Active,
                });

                agent_name.SetValue(retinue2Agent, new TextObject($"{retinue2Agent.Name} ({adoptedHero.FirstName})"));

                retinue2Agent.BaseHealthLimit *= Math.Max(1, BLTAdoptAHeroModule.CommonConfig.StartRetinueHealthMultiplier);
                retinue2Agent.HealthLimit *= Math.Max(1, BLTAdoptAHeroModule.CommonConfig.StartRetinueHealthMultiplier);
                retinue2Agent.Health *= Math.Max(1, BLTAdoptAHeroModule.CommonConfig.StartRetinueHealthMultiplier);

                BLTAdoptAHeroCustomMissionBehavior.Current.AddListeners(retinue2Agent,
                    onGotAKill: (killer, killed, state) =>
                    {
                        Log.Trace($"[{nameof(SummonHero)}] {retinue2Agent.Name} killed {killed?.Name ?? "unknown"}");
                        BLTAdoptAHeroCommonMissionBehavior.Current.ApplyKillEffects(
                            adoptedHero, killer, killed, state,
                            BLTAdoptAHeroModule.CommonConfig.RetinueGoldPerKill,
                            BLTAdoptAHeroModule.CommonConfig.RetinueHealPerKill,
                            0, 1,
                            BLTAdoptAHeroModule.CommonConfig.RelativeLevelScaling,
                            BLTAdoptAHeroModule.CommonConfig.LevelScalingCap,
                            BLTAdoptAHeroModule.CommonConfig.MinimumGoldPerKill
                        );
                    }
                );

            }
        }

        public static Agent SpawnAgent(bool onPlayerSide, CharacterObject troop, PartyBase party, bool spawnWithHorse,
            bool isReinforcement = false, bool isAlarmed = true, FormationClass? desiredRole = null,
            Formation targetFormation = null)
        {
            string compatibilityError = TaomCompatibility.SpawnError(troop);
            if (compatibilityError != null) throw new InvalidOperationException(compatibilityError);
            var team = onPlayerSide ? Mission.Current.PlayerTeam : Mission.Current.PlayerEnemyTeam;
            var role = desiredRole ?? troop.DefaultFormationClass;
            targetFormation ??= ResolveSpawnFormation(team, role);
            Vec3? initialPosition = null;
            Vec2? initialDirection = null;
            if (TryGetExplicitSpawnFrame(onPlayerSide, out Vec3 position, out Vec2 direction))
            {
                initialPosition = position;
                initialDirection = direction;
            }

            var agent = Mission.Current.SpawnTroop(
                new PartyAgentOrigin(party, troop)
                , isPlayerSide: onPlayerSide
                , hasFormation: true
                , spawnWithHorse: spawnWithHorse && !IsNavalMissionLike() && TaomCompatibility.CanSpawnMounted(troop)
                , isReinforcement: isReinforcement
                , formationTroopCount: 1
                , formationTroopIndex: 0
                , isAlarmed: isAlarmed
                , wieldInitialWeapons: true
                , initialPosition: initialPosition
                , initialDirection: initialDirection
                , formationIndex: targetFormation?.FormationIndex ?? FormationClass.Unset
            );
            if (targetFormation != null && agent.Formation != targetFormation)
                agent.Formation = targetFormation;
            agent.MountAgent?.FadeIn();
            agent.FadeIn();
            return agent;
        }

        internal static Formation ResolveSpawnFormation(Team team, FormationClass role)
        {
            if (team?.IsValid != true || role >= FormationClass.NumberOfRegularFormations)
                return null;

            var physicalClass = role switch
            {
                FormationClass.HeavyInfantry => FormationClass.Infantry,
                FormationClass.Skirmisher => FormationClass.Infantry,
                FormationClass.LightCavalry or FormationClass.HeavyCavalry => FormationClass.Cavalry,
                _ => role
            };
            // Division indices are player-defined slots. PhysicalClass describes the troops in them.
            var matching = team.FormationsIncludingSpecialAndEmpty
                .Where(f => f.Index < (int)FormationClass.NumberOfRegularFormations &&
                    f.CountOfUnits > 0 && f.PhysicalClass == physicalClass)
                .OrderByDescending(f => f.CountOfUnits)
                .ThenBy(f => f.Index)
                .FirstOrDefault();
            if (matching != null) return matching;

            // Only use the conventional slot if it is empty or still contains the requested troop type.
            var fallback = team.GetFormation(role);
            if (fallback != null && (fallback.CountOfUnits == 0 || fallback.PhysicalClass == physicalClass))
                return fallback;
            return team.FormationsIncludingSpecialAndEmpty
                .Where(f => f.Index < (int)FormationClass.NumberOfRegularFormations && f.CountOfUnits == 0)
                .OrderBy(f => f.Index)
                .FirstOrDefault();
        }

        public static bool IsNavalRaidMission()
        {
            return HasNavalRaidBehavior(Mission.Current);
        }

        private static bool HasNavalRaidBehavior(Mission mission)
            => mission?.MissionBehaviors.Any(b => b.GetType().FullName is
                "NavalDLC.Missions.MissionLogics.NavalRaidMissionAgentSpawnLogic" or
                "NavalDLC.Missions.MissionLogics.NavalRaidMissionController") == true;

        public static bool IsNavalMissionLike()
        {
            return Mission.Current?.IsNavalBattle == true || IsNavalRaidMission();
        }

        public static bool IsNavalRaidAttackerSide(bool onPlayerSide)
        {
            if (!IsNavalRaidMission())
                return false;

            var team = onPlayerSide ? Mission.Current?.PlayerTeam : Mission.Current?.PlayerEnemyTeam;
            return team?.IsValid == true && team.IsAttacker;
        }

        private static bool TryGetExplicitSpawnFrame(bool onPlayerSide, out Vec3 position, out Vec2 direction)
        {
            position = default;
            direction = default;

            if (!IsNavalRaidMission())
                return false;

            var mission = Mission.Current;
            var team = onPlayerSide ? mission?.PlayerTeam : mission?.PlayerEnemyTeam;
            var anchorAgent = team?.ActiveAgents?
                .Where(a => a?.IsActive() == true)
                .OrderBy(a => mission.MainAgent != null
                    ? a.Position.AsVec2.DistanceSquared(mission.MainAgent.Position.AsVec2)
                    : 0f)
                .FirstOrDefault();

            if (anchorAgent == null)
                anchorAgent = mission?.MainAgent?.IsActive() == true ? mission.MainAgent : null;

            if (anchorAgent == null)
                return false;

            position = anchorAgent.Position;
            direction = anchorAgent.LookDirection.AsVec2;
            if (direction.LengthSquared < 0.0001f)
            {
                direction = new Vec2(0f, 1f);
            }
            return true;
        }

        public static bool ShouldBeMounted(FormationClass formationClass)
        {
            return Mission.Current.Mode != MissionMode.Stealth
                   && !MissionHelpers.InSiegeMission()
                   && !IsNavalMissionLike()
                   && formationClass is
                       FormationClass.Cavalry or
                       FormationClass.LightCavalry or
                       FormationClass.HeavyCavalry or
                       FormationClass.HorseArcher;
        }

        public static bool RetinueAllowed() => MissionHelpers.InSiegeMission() || MissionHelpers.InFieldBattleMission();

        [HarmonyPatch]
        public static class Patch_IsAnyTeamsUnfilled
        {
            private static Type SpawnLogicType => AccessTools.TypeByName("NavalDLC.Missions.MissionLogics.DefaultNavalMissionAgentSpawnLogic");

            [HarmonyPrepare]
            static bool Prepare() => SpawnLogicType != null;

            [HarmonyTargetMethod]
            static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(SpawnLogicType, "IsAnyTeamsUnfilled");

            static bool Prefix(ref bool __result)
            {
                // Always return true, ignoring original logic
                __result = true;
                return false; // skip original method
            }
        }
    }
}
