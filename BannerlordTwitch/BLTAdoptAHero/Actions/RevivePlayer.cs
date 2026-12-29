using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using BannerlordTwitch;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Localization;
using BannerlordTwitch.Rewards;
using BannerlordTwitch.Util;
using JetBrains.Annotations;
using SandBox.Conversation.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

namespace BLTAdoptAHero
{
    [LocDisplayName("Revive Player"),
     LocDescription("Revive the main campaign player after a battlefield knockout, once per battle."), UsedImplicitly]
    public sealed class RevivePlayer : ActionHandlerBase
    {
        public sealed class Settings : IDocumentable
        {
            [LocDisplayName("Health Percent"), LocDescription("Percentage of maximum health restored when the player returns."),
             Range(1, 100), PropertyOrder(1), UsedImplicitly]
            public int HealthPercent { get; set; } = 50;

            [LocDisplayName("BLT Gold Cost"), LocDescription("Gold paid by the redeeming viewer's adopted hero after a successful revive."),
             Range(0, int.MaxValue), PropertyOrder(2), UsedImplicitly]
            public int GoldCost { get; set; } = 50000;

            public void GenerateDocumentation(IDocumentationGenerator generator)
                => generator.P($"Revive the main player on foot at the knockout position with {HealthPercent}% health, once per ongoing land battle. Costs the redeeming viewer {GoldCost} BLT gold on success. Invalid redemptions are cancelled/refunded.");
        }

        protected override Type ConfigType => typeof(Settings);

        protected override void ExecuteInternal(ReplyContext context, object config, Action<string> onSuccess, Action<string> onFailure)
        {
            var behavior = Mission.Current?.GetMissionBehavior<RevivePlayerMissionBehavior>();
            if (behavior == null) { onFailure("Revive Player requires an active campaign battle."); return; }
            var settings = config as Settings ?? new Settings();
            if (settings.GoldCost < 0) { onFailure("Revive Player BLT Gold Cost cannot be negative."); return; }
            RevivePlayerMissionBehavior.Payment payment = null;
            if (settings.GoldCost > 0)
            {
                var campaign = BLTAdoptAHeroCampaignBehavior.Current;
                var payer = campaign?.GetAdoptedHero(context.UserName);
                if (payer == null) { onFailure(AdoptAHero.NoHeroMessage); return; }
                payment = new RevivePlayerMissionBehavior.Payment(settings.GoldCost,
                    () => campaign.GetHeroGold(payer),
                    cost => campaign.ChangeHeroGold(payer, -cost, isSpending: true));
            }
            string error = behavior.TryQueue(settings.HealthPercent, onSuccess, onFailure, payment);
            if (error != null) onFailure(error);
        }

        [UsedImplicitly, CommandLineFunctionality.CommandLineArgumentFunction("testreviveplayer", "blt")]
        public static string TestRevivePlayer(List<string> arguments)
        {
            var behavior = Mission.Current?.GetMissionBehavior<RevivePlayerMissionBehavior>();
            if (behavior == null) return "Load an ongoing campaign battle first.";
            string error = behavior.TryQueue(50, Log.Info, message => Log.Error("Revive Player: " + message));
            return error ?? "Player revive queued for the next mission tick (50% health).";
        }
    }

    internal sealed class RevivePlayerMissionBehavior : AutoMissionBehavior<RevivePlayerMissionBehavior>
    {
        internal sealed class Payment
        {
            internal readonly int GoldCost;
            private readonly Func<int> balance;
            private readonly Action<int> spend;
            private bool paid;

            internal Payment(int goldCost, Func<int> balance, Action<int> spend)
            {
                if (goldCost < 0) throw new ArgumentOutOfRangeException(nameof(goldCost));
                GoldCost = goldCost;
                this.balance = balance ?? throw new ArgumentNullException(nameof(balance));
                this.spend = spend ?? throw new ArgumentNullException(nameof(spend));
            }

            internal string Check() => GoldCost > balance()
                ? $"Revive Player requires {GoldCost:N0} BLT gold from your adopted hero." : null;

            internal void Commit()
            {
                if (paid) return;
                string error = Check();
                if (error != null) throw new InvalidOperationException(error);
                if (GoldCost > 0) spend(GoldCost);
                paid = true;
            }
        }

        internal sealed class Eligibility
        {
            public bool CampaignActive, SupportedBattle, Ready, Ending, HeroDead, PlayerActive, KnockoutRecorded;
            public bool Pending, Used, HasAgentSlot;
        }

        private sealed class Request
        {
            public int HealthPercent;
            public Action<string> Succeeded;
            public Action<string> Failed;
            public Payment Payment;
            private bool notified;

            public void NotifySuccess(string message) => Notify(Succeeded, message);
            public void NotifyFailure(string message) => Notify(Failed, message);

            private void Notify(Action<string> callback, string message)
            {
                if (notified) return;
                notified = true;
                try { callback?.Invoke(message); }
                catch (Exception ex) { Log.Exception("Revive Player redemption notification", ex, noRethrow: true); }
            }
        }

        private Hero knockedOutHero;
        private WorldPosition knockoutPosition;
        private Vec2 knockoutDirection;
        private Request pending;
        private bool reviving;
        private bool used;

        internal static string GetIneligibilityReason(Eligibility state)
        {
            if (!state.CampaignActive) return "Revive Player requires a campaign.";
            if (!state.SupportedBattle) return "Revive Player is available in land field battles, sieges, and sally-outs.";
            if (!state.Ready) return "Wait until deployment has finished and the battle is underway.";
            if (state.Ending) return "The battle is ending. The player cannot be revived now.";
            if (state.HeroDead) return "Revive Player cannot undo a permanent campaign death.";
            if (state.Pending) return "A player revive is already pending.";
            if (state.Used) return "The player revive has already been used in this battle.";
            if (state.PlayerActive) return "The player character is already alive and active in this battle.";
            if (!state.KnockoutRecorded) return "The main player must be knocked out in this battle before being revived.";
            if (!state.HasAgentSlot) return "The battlefield is at its agent limit. Try again after a slot becomes free.";
            return null;
        }

        internal static float RestoredHealth(float maximum, int percent)
        {
            if (float.IsNaN(maximum) || float.IsInfinity(maximum) || maximum <= 0 || percent < 1 || percent > 100)
                throw new ArgumentOutOfRangeException(nameof(percent), "Health percent must be 1 to 100 and maximum health must be positive.");
            return Math.Min(maximum, Math.Max(1f, maximum * percent / 100f));
        }

        private Eligibility ReadEligibility(bool executing)
        {
            var mission = Mission;
            var hero = Hero.MainHero;
            bool supported = mission != null && !mission.IsNavalBattle && !mission.IsNavalRaidBattle &&
                (mission.IsFieldBattle || mission.IsSiegeBattle || mission.IsSallyOutBattle) &&
                mission.Mode is not (MissionMode.Conversation or MissionMode.Barter or MissionMode.Duel or MissionMode.Replay or MissionMode.CutScene) &&
                mission.GetMissionBehavior<ConversationMissionLogic>() == null && CampaignMission.Current?.Location == null;
            return new Eligibility
            {
                CampaignActive = Campaign.Current != null && hero != null && PartyBase.MainParty != null,
                SupportedBattle = supported,
                Ready = mission != null && mission.IsLoadingFinished && mission.IsDeploymentFinished &&
                        mission.Mode == MissionMode.Battle && mission.CurrentState == Mission.State.Continuing,
                Ending = mission == null || mission.IsMissionEnding || mission.MissionResult?.BattleResolved == true,
                HeroDead = hero == null || hero.IsDead,
                Pending = !executing && (pending != null || reviving),
                Used = used,
                PlayerActive = hero != null && mission?.Agents.Any(a => a.Character == hero.CharacterObject && a.IsActive()) == true,
                KnockoutRecorded = hero != null && knockedOutHero == hero && knockoutPosition.IsValid && mission?.PlayerTeam?.IsValid == true,
                HasAgentSlot = supported && mission.AllAgents.Count < DefaultBattleMissionAgentSpawnLogic.MaxNumberOfAgentsForMission - 1
            };
        }

        internal string TryQueue(int healthPercent, Action<string> succeeded, Action<string> failed, Payment payment = null)
        {
            if (healthPercent < 1 || healthPercent > 100) return "Revive Player Health Percent must be between 1 and 100.";
            string error = GetIneligibilityReason(ReadEligibility(executing: false));
            if (error != null) return error;
            error = payment?.Check();
            if (error != null) return error;
            pending = new Request { HealthPercent = healthPercent, Succeeded = succeeded, Failed = failed, Payment = payment };
            return null;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            SafeCall(() =>
            {
                var hero = Hero.MainHero;
                if (hero == null || hero.IsDead || affectedAgent?.Character != hero.CharacterObject ||
                    agentState is not (AgentState.Unconscious or AgentState.Killed)) return;
                knockedOutHero = hero;
                knockoutPosition = affectedAgent.GetWorldPosition();
                knockoutDirection = affectedAgent.LookDirection.AsVec2;
                if (knockoutDirection.LengthSquared < 0.0001f) knockoutDirection = new Vec2(0f, 1f);
                else knockoutDirection.Normalize();
            });
        }

        public override void OnMissionTick(float dt)
        {
            if (pending == null || reviving) return;
            var request = pending;
            pending = null;
            reviving = true;
            try
            {
                string error = GetIneligibilityReason(ReadEligibility(executing: true));
                error ??= request.Payment?.Check();
                if (error != null) { request.NotifyFailure(error); return; }
                PerformRevive(request);
            }
            catch (Exception ex)
            {
                if (ex is InvalidOperationException) Log.Error("Revive Player: " + ex.Message);
                else Log.Exception("Revive Player", ex, noRethrow: true);
                request.NotifyFailure("The player could not be revived: " + ex.GetBaseException().Message);
            }
            finally { reviving = false; }
        }

        private void PerformRevive(Request request)
        {
            var hero = Hero.MainHero;
            int previousHealth = hero.HitPoints;
            Agent previousControlledAgent = Mission.MainAgent;
            Agent spawned = null;
            bool releasedBorrowedAgent = previousControlledAgent?.IsActive() == true &&
                previousControlledAgent.Character != hero.CharacterObject && previousControlledAgent.Controller == AgentControllerType.Player;
            try
            {
                hero.HitPoints = (int)RestoredHealth(hero.MaxHitPoints, request.HealthPercent);
                if (releasedBorrowedAgent)
                {
                    ReturnBorrowedAgentToAI(previousControlledAgent);
                    Mission.GetMissionBehavior<BLTHeroDetachmentBehavior>()?.ResumeAfterPlayerControl(previousControlledAgent);
                }
                spawned = Mission.SpawnTroop(new PartyAgentOrigin(PartyBase.MainParty, hero.CharacterObject),
                    isPlayerSide: true, hasFormation: false, spawnWithHorse: false, isReinforcement: true,
                    formationTroopCount: 1, formationTroopIndex: 0, isAlarmed: true, wieldInitialWeapons: true,
                    initialPosition: knockoutPosition.GetGroundVec3(), initialDirection: knockoutDirection);
                if (spawned == null || !spawned.IsActive()) throw new InvalidOperationException("The game did not create an active player agent.");
                spawned.Health = RestoredHealth(spawned.HealthLimit, request.HealthPercent);
                hero.HitPoints = Math.Max(1, Math.Min(hero.MaxHitPoints, (int)Math.Ceiling(spawned.Health)));
                RestorePlayerControl(Mission, spawned);
                if (spawned.Controller != AgentControllerType.Player || Mission.MainAgent != spawned)
                    throw new InvalidOperationException($"The game could not restore player control (controller: {spawned.Controller}).");
                request.Payment?.Commit();
                used = true;
                knockedOutHero = null;
            }
            catch
            {
                if (spawned != null)
                {
                    try { spawned.Controller = AgentControllerType.AI; spawned.FadeOut(hideInstantly: true, hideMount: true); } catch { }
                }
                hero.HitPoints = previousHealth;
                if (releasedBorrowedAgent && previousControlledAgent.IsActive())
                {
                    try { previousControlledAgent.Controller = AgentControllerType.Player; } catch { }
                }
                else if (Mission.MainAgent == spawned) Mission.MainAgent = previousControlledAgent;
                throw;
            }
            // Commit before notifying Twitch, so a notification failure cannot allow a second revive.
            string paymentInfo = request.Payment?.GoldCost > 0 ? $" Paid {request.Payment.GoldCost:N0} BLT gold." : string.Empty;
            request.NotifySuccess($"{hero.Name} has been revived with {request.HealthPercent}% health!{paymentInfo} Player revive used for this battle.");
        }

        private static void RestorePlayerControl(Mission mission, Agent agent)
        {
            var rts = mission.MissionBehaviors.FirstOrDefault(b => b.GetType().FullName == "RTSCamera.Logic.RTSCameraLogic");
            if (rts != null) RestoreRTSControl(rts, agent);
            else
            {
                agent.Controller = AgentControllerType.Player;
                mission.MainAgent = agent;
            }
        }

        internal static void RestoreRTSControl(object rtsLogic, Agent agent)
        {
            // A late revive may occur in RTS spectator mode. Assigning Controller directly lets
            // its OnMainAgentChanged handler immediately switch the revived agent back to AI.
            // Use RTS's normal camera/troop handoff, without requiring RTS as a BLT dependency.
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var control = rtsLogic.GetType().GetField("ControlTroopLogic", flags)?.GetValue(rtsLogic);
            var handoff = control?.GetType().GetMethod("ForceControlAgent", flags, null, new[] { typeof(Agent) }, null);
            if (handoff == null) throw new InvalidOperationException("This RTS Camera version does not expose the troop-control handoff required by Revive Player.");
            try { handoff.Invoke(control, new object[] { agent }); }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException("RTS Camera could not return control to the revived player: " + ex.GetBaseException().Message, ex);
            }
        }

        internal static void ReturnBorrowedAgentToAI(Agent agent)
        {
            if (agent == null || !agent.IsActive()) return;
            // RTS's player-control path clears AIStateFlags. Controller = AI alone does not
            // reinitialize these components, wake the agent, or restore its formation orders.
            agent.Controller = AgentControllerType.AI;
            agent.CommonAIComponent?.Initialize();
            agent.HumanAIComponent?.Initialize();
            agent.SetIsAIPaused(false);
            agent.SetWatchState(Agent.WatchState.Alarmed);
            agent.ClearTargetFrame();
            agent.DisableScriptedMovement();
            agent.DisableScriptedCombatMovement();
            agent.SetScriptedFlags(Agent.AIScriptedFrameFlags.None);
            agent.SetScriptedCombatFlags(Agent.AISpecialCombatModeFlags.None);
            agent.SetAutomaticTargetSelection(true);
            agent.SetTargetFormationIndex(-1);
            agent.InvalidateTargetAgent();
            agent.HumanAIComponent?.SetBehaviorValueSet(agent.IsDetachedFromFormation
                ? HumanAIComponent.BehaviorValueSet.DefaultDetached : HumanAIComponent.BehaviorValueSet.Default);
            var formation = agent.Formation;
            if (formation != null)
            {
                agent.SetRidingOrder(formation.RidingOrder.OrderEnum);
                var movementOrder = formation.GetReadonlyMovementOrderReference();
                movementOrder.OnUnitJoinOrLeave(formation, agent, true);
            }
            agent.ForceAiBehaviorSelection();
        }

        protected override void OnEndMission()
        {
            var request = pending;
            pending = null;
            request?.NotifyFailure("The battle ended before the player could be revived.");
        }
    }
}
