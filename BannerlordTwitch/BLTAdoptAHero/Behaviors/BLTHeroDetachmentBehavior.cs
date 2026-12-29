using System;
using System.Linq;
using System.Collections.Generic;
using TaleWorlds.MountAndBlade;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using BannerlordTwitch.Helpers;
using BannerlordTwitch.Util;

namespace BLTAdoptAHero
{
    internal class BLTHeroDetachmentBehavior : AutoMissionBehavior<BLTHeroDetachmentBehavior>
    {
        private enum DetachmentOrder { None, Hold, Follow, Navigate, Charge, Engage }

        private class DetachmentState
        {
            public HeroDetachment Detachment;
            public DetachmentOrder Order = DetachmentOrder.None;
            public WorldPosition HoldPosition;
            public WorldPosition NavigationTarget;
            public float LastNavigationReissueTime;
            public FiringOrder.RangedWeaponUsageOrderEnum? PreviousFiringOrder;
        }

        private readonly Dictionary<Agent, DetachmentState> _detachments = new();
        private readonly List<HeroDetachment> _retiredDetachments = new();
        // Reused buffer to avoid allocation on every tick
        private readonly List<KeyValuePair<Agent, DetachmentState>> _tickBuffer = new();

        public bool IsDetached(Agent agent) => agent != null && _detachments.TryGetValue(agent, out var state)
            && state.Detachment != null && ReferenceEquals(agent.Detachment, state.Detachment)
            && agent.Formation == state.Detachment.ParentFormation && agent.Formation.DetachedUnits.Contains(agent);

        public bool TryGetDetachment(Agent agent, out HeroDetachment detachment)
        {
            if (IsDetached(agent) && _detachments.TryGetValue(agent, out var state))
            {
                detachment = state.Detachment;
                return true;
            }
            detachment = null;
            return false;
        }

        public string Detach(Agent agent)
        {
            if (agent == null || !agent.IsActive()) return "Invalid agent";
            if (_detachments.TryGetValue(agent, out var existing))
                return IsDetached(agent) ? "Already detached" : EnsureCurrentDetachment(agent, existing);

            var formation = agent.Formation;
            if (formation == null) return "No formation";

            try
            {
                var state = new DetachmentState();
                string error = EnsureCurrentDetachment(agent, state);
                if (error != null) return error;
                _detachments[agent] = state;
            }
            catch (Exception e)
            {
                Log.Exception($"Detach failed for agent {agent?.Name ?? "unknown"}", e, noRethrow: true);
#if DEBUG
                Log.Trace(e.StackTrace);
#endif              
                return "Could not detach. The formation may still be reorganizing; try again in a moment.";
            }
            return null;
        }

        public string Attach(Agent agent)
        {
            if (agent == null) return "Invalid agent";
            _detachments.TryGetValue(agent, out var state);
            if (state != null) CleanupDetachment(agent, state);
            else if (agent.IsDetachedFromFormation) agent.TryAttachToFormation();
            else return "Not detached";
            return null;
        }

        public string Charge(Agent agent)
        {
            if (agent == null || !agent.IsActive()) return "Invalid agent";
            if (!_detachments.TryGetValue(agent, out var state)) return "Not detached";
            string error = EnsureCurrentDetachment(agent, state);
            if (error != null) return error;
            try
            {
                RestoreEngageSettings(agent, state);
                agent.DisableScriptedMovement();
                agent.DisableScriptedCombatMovement();
                agent.SetScriptedCombatFlags(Agent.AISpecialCombatModeFlags.None);
                agent.SetScriptedFlags(Agent.AIScriptedFrameFlags.None);
                agent.SetAutomaticTargetSelection(true);
                agent.HumanAIComponent?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.DefaultDetached);
                state.Order = DetachmentOrder.Charge;
                if (!ApplyCharge(agent, state, force: true)) return "No active enemies to charge";
            }
            catch (Exception ex)
            {
                Log.Exception("Detachment charge", ex, noRethrow: true);
                return "Could not issue charge; try again in a moment.";
            }

            return null;
        }

        public string Engage(Agent agent)
        {
            if (agent == null || !agent.IsActive()) return "Invalid agent";
            if (agent.Controller != AgentControllerType.AI)
                return "This hero is currently under player control. Try again after control returns to AI.";
            if (FindClosestEnemy(agent) == null) return "No active enemies to engage";
            if (!IsDetached(agent))
            {
                string error = Detach(agent);
                if (error != null) return error;
            }
            var state = _detachments[agent];
            try
            {
                state.Order = DetachmentOrder.Engage;
                ApplyEngage(agent, state, force: true);
            }
            catch (Exception ex)
            {
                RestoreEngageSettings(agent, state);
                state.Order = DetachmentOrder.None;
                agent.DisableScriptedMovement();
                Log.Exception("Detachment engage", ex, noRethrow: true);
                return "Could not issue engage; try again in a moment.";
            }
            return null;
        }

        public string Hold(Agent agent)
        {
            if (agent == null || !agent.IsActive()) return "Invalid agent";
            if (!_detachments.TryGetValue(agent, out var state)) return "Not detached";
            string error = EnsureCurrentDetachment(agent, state);
            if (error != null) return error;

            RestoreEngageSettings(agent, state);
            state.HoldPosition = agent.GetWorldPosition();
            state.Order = DetachmentOrder.Hold;
            ApplyHold(agent, state);
            return null;
        }

        public string Follow(Agent agent)
        {
            if (agent == null || !agent.IsActive()) return "Invalid agent";
            if (!_detachments.TryGetValue(agent, out var state)) return "Not detached";
            string error = EnsureCurrentDetachment(agent, state);
            if (error != null) return error;

            try
            {
                var parent = state.Detachment?.ParentFormation;
                if (parent == null) return "No parent formation";

                RestoreEngageSettings(agent, state);
                agent.DisableScriptedMovement();
                agent.DisableScriptedCombatMovement();
                state.Order = DetachmentOrder.Follow;
            }
            catch { }

            return null;
        }

        public string TargetDoor(Agent agent)
        {
            if (!Mission.Current.IsSiegeBattle) return "Not a siege";
            if (agent == null || !agent.IsActive()) return "Invalid agent";
            if (!_detachments.TryGetValue(agent, out var state)) return "Not detached";
            string error = EnsureCurrentDetachment(agent, state);
            if (error != null) return error;

            try
            {
                RestoreEngageSettings(agent, state);
                CastleGate nearestGate = null;
                float nearestDist = float.MaxValue;

                foreach (var obj in Mission.Current.ActiveMissionObjects)
                {
                    if (obj is not CastleGate gate) continue;
                    if (gate.IsGateOpen && agent.Team.IsAttacker) continue;

                    float dist = gate.GameEntity.GlobalPosition.DistanceSquared(agent.Position);
                    if (dist < nearestDist)
                    {
                        nearestDist = dist;
                        nearestGate = gate;
                    }
                }

                if (nearestGate == null) return "No gate found";

                agent.DisableScriptedMovement();

                if (agent.Team.IsAttacker)
                {
                    state.Order = DetachmentOrder.None;
                    agent.SetScriptedTargetEntity(
                        nearestGate.GameEntity,
                        Agent.AISpecialCombatModeFlags.AttackEntity,
                        true);
                }
                else
                {
                    WorldPosition pos = nearestGate.MiddlePosition != null
                        ? nearestGate.MiddlePosition.Position
                        : nearestGate.WaitPosition.Position;

                    if (!pos.IsValid) return "Gate has no valid position";

                    state.NavigationTarget = pos;
                    state.Order = DetachmentOrder.Navigate;
                    state.LastNavigationReissueTime = Mission.Current.CurrentTime;
                    SetAgentNavigatingAggressively(agent);
                    agent.SetScriptedPosition(ref pos, false, Agent.AIScriptedFrameFlags.NeverSlowDown);
                }
            }
            catch { }

            return null;
        }

        public string Walls(Agent agent)
        {
            if (!Mission.Current.IsSiegeBattle) return "Not a siege";
            if (agent == null || !agent.IsActive()) return "Invalid agent";
            if (!_detachments.TryGetValue(agent, out var state)) return "Not detached";
            string error = EnsureCurrentDetachment(agent, state);
            if (error != null) return error;

            try
            {
                RestoreEngageSettings(agent, state);
                state.Order = DetachmentOrder.None;
                agent.DisableScriptedMovement();
                agent.DisableScriptedCombatMovement();

                float nearestDist = float.MaxValue;
                WorldPosition targetPos = default;
                bool found = false;

                // 1. Wall segments
                WallSegment bestWall = null;
                float bestWallDist = float.MaxValue;

                foreach (var obj in Mission.ActiveMissionObjects)
                {
                    if (obj is not WallSegment wall) continue;

                    if (!wall.IsBreachedWall && agent.Team.IsAttacker)
                        continue;

                    float dist = wall.GameEntity.GlobalPosition.DistanceSquared(agent.Position);

                    if (dist < bestWallDist)
                    {
                        bestWallDist = dist;
                        bestWall = wall;
                    }
                }

                if (bestWall != null)
                {

                    if (agent.Team.IsAttacker)
                    {
                        var tac = bestWall.MiddlePosition ?? bestWall.AttackerWaitPosition ?? bestWall.WaitPosition;

                        if (tac == null) return "No attacker pos";

                        targetPos = tac.Position;
                        found = true;
                    }
                    else
                    {
                        //if (bestWall.DefencePoints != null && bestWall.DefencePoints.Any())
                        //{
                        //    var point = bestWall.DefencePoints
                        //        .Select(dp =>
                        //        {
                        //            dp.PurgeInactiveDefenders();

                        //            var pos = dp.GameEntity.GlobalPosition;

                        //            float dist = pos.DistanceSquared(agent.Position);
                        //            int occupied = dp.CountOccupiedDefenderPositions();

                        //            float score = dist + occupied * 5f;

                        //            return new { dp, pos, score };
                        //        })
                        //        .OrderBy(x => x.score)
                        //        .FirstOrDefault();

                        //    if (point != null)
                        //    {
                        //        // small offset so multiple agents don't stack on exact same spot
                        //        Vec3 pos = point.pos;
                        //        Vec3 dir = (pos - agent.Position);
                        //        dir.z = 0;
                        //        dir.Normalize();

                        //        pos += dir * 1.5f;

                        //        var worldPos = new WorldPosition(Mission.Scene, pos);

                        //        if (worldPos.IsValid)
                        //        {
                        //            targetPos = worldPos;
                        //            found = true;
                        //        }
                        //    }
                        //}
                        //else
                        //{

                        targetPos = bestWall.MiddlePosition.Position;
                        found = true;

                        //Log.Trace("[Walls] No DefencePoint, fallback");
                        //}
                    }
                }

                // 2. Siege towers (attackers only)
                if (!found && agent.Team.IsAttacker)
                {
                    foreach (var obj in Mission.ActiveMissionObjects)
                    {
                        if (obj is not SiegeTower tower) continue;
                        if (tower.IsDeactivated /*|| !tower.HasArrivedAtTarget*/) continue;

                        float dist = tower.GameEntity.GlobalPosition.DistanceSquared(agent.Position);
                        if (dist < nearestDist)
                        {
                            nearestDist = dist;
                            targetPos = new WorldPosition(Mission.Scene, tower.GameEntity.GlobalPosition);
                            found = true;
                        }
                    }
                }

                // 3. Ladders (attackers only)
                if (!found && agent.Team.IsAttacker)
                {
                    foreach (var obj in Mission.ActiveMissionObjects)
                    {
                        if (obj is not SiegeLadder ladder) continue;
                        foreach (var sp in ladder.StandingPoints)
                        {
                            if (sp == null || sp.IsDeactivated || sp.HasUser) continue;
                            float dist = sp.GameEntity.GlobalPosition.DistanceSquared(agent.Position);
                            if (dist < nearestDist)
                            {
                                nearestDist = dist;
                                targetPos = new WorldPosition(sp.GameEntity.Scene, sp.GameEntity.GlobalPosition);
                                found = true;
                            }
                        }
                    }
                }

                if (!found) return "No valid target (wall/tower/ladder)";

                state.NavigationTarget = targetPos;
                state.Order = DetachmentOrder.Navigate;
                state.LastNavigationReissueTime = Mission.Current.CurrentTime;
                SetAgentNavigatingAggressively(agent);
                agent.SetScriptedPosition(ref targetPos, false, Agent.AIScriptedFrameFlags.NeverSlowDown);
            }
            catch { }
            return null;
        }

        // --- Mission callbacks ---

        internal void ResumeAfterPlayerControl(Agent agent)
        {
            if (agent == null || !agent.IsActive() || agent.Controller != AgentControllerType.AI ||
                !_detachments.TryGetValue(agent, out var state)) return;
            string error = EnsureCurrentDetachment(agent, state);
            if (error != null) throw new InvalidOperationException(error);
            state.LastNavigationReissueTime = float.MinValue;
            switch (state.Order)
            {
                case DetachmentOrder.Hold: ApplyHold(agent, state); break;
                case DetachmentOrder.Follow: ApplyFollow(agent, state); break;
                case DetachmentOrder.Navigate: ApplyNavigate(agent, state); break;
                case DetachmentOrder.Charge: ApplyCharge(agent, state, force: true); break;
                case DetachmentOrder.Engage: ApplyEngage(agent, state, force: true); break;
            }
        }

        public override void OnMissionTick(float dt)
        {
            // Mission calls OnAgentRemoved before Agent.OnRemove removes native formation membership.
            // Only unregister the empty custom detachment after that native removal has completed.
            foreach (var detachment in _retiredDetachments)
                detachment.ParentFormation?.LeaveDetachment(detachment);
            _retiredDetachments.Clear();

            // Copy to buffer to avoid crash if _detachments is modified during iteration
            // (e.g. agent dies mid-tick triggering OnAgentRemoved)
            _tickBuffer.Clear();
            _tickBuffer.AddRange(_detachments);

            foreach (var kvp in _tickBuffer)
            {
                var agent = kvp.Key;
                var state = kvp.Value;

                // Re-check still in dict — could have been removed by OnAgentRemoved during tick
                if (!_detachments.ContainsKey(agent)) continue;
                if (!agent.IsActive()) continue;
                if (agent.Controller != AgentControllerType.AI) continue;
                if (EnsureCurrentDetachment(agent, state) != null) continue;

                switch (state.Order)
                {
                    case DetachmentOrder.Hold:
                        ApplyHold(agent, state);
                        break;
                    case DetachmentOrder.Follow:
                        ApplyFollow(agent, state);
                        break;
                    case DetachmentOrder.Navigate:
                        ApplyNavigate(agent, state);
                        break;
                    case DetachmentOrder.Charge:
                        ApplyCharge(agent, state);
                        break;
                    case DetachmentOrder.Engage:
                        ApplyEngage(agent, state);
                        break;
                }
            }
        }

        public override void OnAgentRemoved(Agent killedAgent, Agent killerAgent,
            AgentState agentState, KillingBlow blow)
        {
            if (killedAgent != null && _detachments.TryGetValue(killedAgent, out var state))
                CleanupDetachmentOnDeath(killedAgent, state);
        }

        public override void OnAgentDeleted(Agent affectedAgent)
        {
            if (affectedAgent != null)
                _detachments.Remove(affectedAgent);
        }

        protected override void OnEndMission()
        {
            _detachments.Clear();
            _retiredDetachments.Clear();
            _tickBuffer.Clear();
        }

        // --- Helpers ---

        private static string EnsureCurrentDetachment(Agent agent, DetachmentState state)
        {
            if (agent.Controller != AgentControllerType.AI)
                return "This hero is currently under player control. Try again after control returns to AI.";
            var formation = agent.Formation;
            if (formation == null) return "No formation";
            if (state.Detachment != null && state.Detachment.ParentFormation == formation &&
                ReferenceEquals(agent.Detachment, state.Detachment) && formation.DetachedUnits.Contains(agent))
                return null;

            HeroDetachment replacement = null;
            try
            {
                // RTS/native transfers may clear the agent's detachment while BLT still tracks the old parent.
                var old = state.Detachment;
                old?.RemoveAgent(agent);
                old?.ParentFormation?.LeaveDetachment(old);
                state.Detachment = null;
                if (agent.IsDetachedFromFormation && !agent.TryAttachToFormation())
                    return "Could not leave the previous detachment";

                replacement = new HeroDetachment(formation);
                formation.JoinDetachment(replacement);
                replacement.AddAgentAtSlotIndex(agent, 0);
                state.Detachment = replacement;
                return null;
            }
            catch (Exception ex)
            {
                try { replacement?.RemoveAgent(agent); } catch { }
                if (replacement != null)
                {
                    try { formation.LeaveDetachment(replacement); } catch { }
                    try { if (formation.DetachedUnits.Contains(agent)) formation.AttachUnit(agent); } catch { }
                }
                Log.Exception("Repair BLT hero detachment", ex, noRethrow: true);
                return "Formation is reorganizing; try the command again in a moment.";
            }
        }

        private static Agent FindClosestEnemy(Agent agent)
        {
            Agent closest = null;
            float closestDistance = float.MaxValue;
            foreach (var team in Mission.Current.Teams)
            {
                if (team == null || !team.IsEnemyOf(agent.Team)) continue;
                foreach (var enemy in team.ActiveAgents)
                {
                    if (enemy == null || !enemy.IsActive() || enemy.IsMount) continue;
                    float distance = enemy.Position.DistanceSquared(agent.Position);
                    if (distance >= closestDistance) continue;
                    closestDistance = distance;
                    closest = enemy;
                }
            }
            return closest;
        }

        private static bool ApplyCharge(Agent agent, DetachmentState state, bool force = false)
        {
            float now = Mission.Current.CurrentTime;
            if (!force && now - state.LastNavigationReissueTime < 1f) return true;
            state.LastNavigationReissueTime = now;
            var closest = FindClosestEnemy(agent);
            agent.DisableScriptedMovement();
            agent.DisableScriptedCombatMovement();
            agent.SetScriptedCombatFlags(Agent.AISpecialCombatModeFlags.None);
            agent.SetScriptedFlags(Agent.AIScriptedFrameFlags.None);
            agent.SetAutomaticTargetSelection(true);
            agent.HumanAIComponent?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.DefaultDetached);
            // Resolve actual current targets; formation indices and cached parent targets can change in RTS.
            agent.SetTargetFormationIndex(closest?.Formation?.Index ?? -1);
            agent.SetTargetAgent(closest);
            agent.ForceAiBehaviorSelection();
            if (closest == null) state.Order = DetachmentOrder.None;
            return closest != null;
        }

        private static EquipmentIndex FindLoadedRangedWeapon(Agent agent, out int usageIndex)
        {
            EquipmentIndex best = EquipmentIndex.None;
            usageIndex = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < (int)EquipmentIndex.NumAllWeaponSlots; i++)
            {
                var slot = (EquipmentIndex)i;
                var weapon = agent.Equipment[slot];
                if (weapon.IsEmpty || !agent.Equipment.HasAmmo(slot, out int rangedUsage, out _, out _)) continue;
                var usage = weapon.GetWeaponComponentDataForUsage(rangedUsage);
                if (usage == null || !usage.IsRangedWeapon) continue;
                float score = (usage.WeaponClass is WeaponClass.Javelin or WeaponClass.ThrowingAxe or WeaponClass.ThrowingKnife
                    ? 0f : 1000f) + usage.MissileSpeed;
                if (score <= bestScore) continue;
                bestScore = score;
                best = slot;
                usageIndex = rangedUsage;
            }
            return best;
        }

        internal static float GetEngageDistance(bool thrown, float missileRange)
        {
            if (float.IsNaN(missileRange) || float.IsInfinity(missileRange) || missileRange <= 0f)
                missileRange = thrown ? 30f : 100f;
            return Math.Max(3f, Math.Min(thrown ? 22f : 70f, missileRange * 0.6f));
        }

        internal static Vec2? GetEngageMoveTarget(Vec2 position, Vec2 enemy, float preferredDistance)
        {
            var away = position - enemy;
            float distance = away.Length;
            if (Math.Abs(distance - preferredDistance) <= Math.Max(2f, preferredDistance * 0.15f))
                return null;
            away = distance > 0.01f ? away * (1f / distance) : new Vec2(1f, 0f);
            return enemy + away * preferredDistance;
        }

        private static void ApplyEngage(Agent agent, DetachmentState state, bool force = false)
        {
            float now = Mission.Current.CurrentTime;
            if (!force && now - state.LastNavigationReissueTime < 1f) return;
            state.LastNavigationReissueTime = now;
            var enemy = FindClosestEnemy(agent);
            if (enemy == null)
            {
                RestoreEngageSettings(agent, state);
                agent.DisableScriptedMovement();
                agent.InvalidateTargetAgent();
                state.Order = DetachmentOrder.None;
                return;
            }

            var slot = FindLoadedRangedWeapon(agent, out int usageIndex);
            if (slot == EquipmentIndex.None)
            {
                // Keep the Engage order so picking up ammunition resumes ranged
                // combat. Without usable ammunition, let normal combat AI fight.
                RestoreEngageSettings(agent, state);
                ApplyCharge(agent, state, force: true);
                return;
            }

            var weapon = agent.Equipment[slot];
            var usage = weapon.GetWeaponComponentDataForUsage(usageIndex);
            bool thrown = usage.WeaponClass is WeaponClass.Javelin or WeaponClass.ThrowingAxe or WeaponClass.ThrowingKnife;
            bool wieldedRanged = agent.GetPrimaryWieldedItemIndex() == slot && agent.WieldedWeapon.CurrentUsageItem?.IsRangedWeapon == true;
            float speed = weapon.GetModifiedMissileSpeedForUsage(usageIndex);
            float range = wieldedRanged ? agent.MaximumMissileRange : speed * speed / 9.81f * 0.35f;
            float preferredDistance = GetEngageDistance(thrown, range);
            float distanceSquared = agent.Position.AsVec2.DistanceSquared(enemy.Position.AsVec2);

            state.PreviousFiringOrder ??= (FiringOrder.RangedWeaponUsageOrderEnum)agent.GetFiringOrder();
            agent.SetFiringOrder(FiringOrder.RangedWeaponUsageOrderEnum.FireAtWill);
            agent.DisableScriptedCombatMovement();
            agent.SetScriptedCombatFlags(Agent.AISpecialCombatModeFlags.None);
            agent.SetScriptedFlags(Agent.AIScriptedFrameFlags.None);
            agent.SetAutomaticTargetSelection(true);
            var ai = agent.HumanAIComponent;
            // Refresh explicitly: native detachment presets suppress ranged AI.
            ai?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.Overriden);
            ai?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.Default);
            if (distanceSquared > 36f)
            {
                ai?.OverrideBehaviorParams(HumanAIComponent.AISimpleBehaviorKind.Melee, 8f, 7f, 1f, 20f, 0f);
                ai?.OverrideBehaviorParams(HumanAIComponent.AISimpleBehaviorKind.Ranged, 8f, 7f, 10f, 20f, 10f);
                ai?.OverrideBehaviorParams(HumanAIComponent.AISimpleBehaviorKind.RangedHorseback, 8f, 15f, 10f, 30f, 10f);
                if (!wieldedRanged)
                    agent.TryToWieldWeaponInSlot(slot, Agent.WeaponWieldActionType.WithAnimation, false);
            }
            agent.SetTargetFormationIndex(enemy.Formation?.Index ?? -1);
            agent.SetTargetAgent(enemy);

            var move = GetEngageMoveTarget(agent.Position.AsVec2, enemy.Position.AsVec2, preferredDistance);
            var target = agent.GetWorldPosition();
            if (move.HasValue) target.SetVec2(move.Value);
            // Native pathfinding handles the approach/retreat. Ranged combat and
            // small moves for a clear shot remain enabled while moving.
            if (target.IsValid && target.GetNavMesh() != UIntPtr.Zero)
                agent.SetScriptedPosition(ref target, false, Agent.AIScriptedFrameFlags.RangerCanMoveForClearTarget);
            else
                agent.DisableScriptedMovement();
            agent.ForceAiBehaviorSelection();
        }

        private static void RestoreEngageSettings(Agent agent, DetachmentState state)
        {
            if (!state.PreviousFiringOrder.HasValue) return;
            agent.SetFiringOrder(state.PreviousFiringOrder.Value);
            state.PreviousFiringOrder = null;
            agent.HumanAIComponent?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.Overriden);
            agent.HumanAIComponent?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.DefaultDetached);
        }

        private static void ApplyHold(Agent agent, DetachmentState state)
        {
            if (!state.HoldPosition.IsValid) return;
            agent.DisableScriptedCombatMovement();
            var pos = state.HoldPosition;
            agent.SetScriptedPosition(ref pos, false, Agent.AIScriptedFrameFlags.NeverSlowDown);
        }

        private static void ApplyFollow(Agent agent, DetachmentState state)
        {
            var parent = state.Detachment?.ParentFormation;
            if (parent == null) return;

            var medianPos = parent.CachedMedianPosition;
            if (!medianPos.IsValid) return;

            Vec2 behindOffset = -parent.Direction * 3f;
            var targetPos = medianPos;
            targetPos.SetVec2(medianPos.AsVec2 + behindOffset);

            agent.DisableScriptedCombatMovement();
            agent.SetScriptedPosition(ref targetPos, false, Agent.AIScriptedFrameFlags.None);
        }

        private static void ApplyNavigate(Agent agent, DetachmentState state)
        {
            const float ReissueInterval = 1.5f;
            const float ArrivedDistanceSq = 9f;

            if (!state.NavigationTarget.IsValid) return;

            float now = Mission.Current.CurrentTime;
            float distSq = agent.Position.AsVec2.DistanceSquared(state.NavigationTarget.AsVec2);

            if (distSq < ArrivedDistanceSq)
            {
                state.HoldPosition = agent.GetWorldPosition();
                state.Order = DetachmentOrder.Hold;
                ClearAgentNavigatingAggressively(agent);
                ApplyHold(agent, state);
                return;
            }

            if (now - state.LastNavigationReissueTime > ReissueInterval)
            {
                state.LastNavigationReissueTime = now;
                var pos = state.NavigationTarget;
                agent.SetScriptedPosition(ref pos, false, Agent.AIScriptedFrameFlags.NeverSlowDown);
            }
        }

        private static void SetAgentNavigatingAggressively(Agent agent)
        {
            agent.SetAutomaticTargetSelection(false);
            agent.HumanAIComponent?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.DefaultDetached);
            agent.SetScriptedFlags(agent.GetScriptedFlags() | Agent.AIScriptedFrameFlags.NeverSlowDown);
        }

        private static void ClearAgentNavigatingAggressively(Agent agent)
        {
            agent.DisableScriptedMovement();
            agent.DisableScriptedCombatMovement();
            agent.SetScriptedCombatFlags(Agent.AISpecialCombatModeFlags.None);
            agent.SetAutomaticTargetSelection(true);
            agent.HumanAIComponent?.SetBehaviorValueSet(HumanAIComponent.BehaviorValueSet.Default);
            agent.SetScriptedFlags(agent.GetScriptedFlags() & ~Agent.AIScriptedFrameFlags.NeverSlowDown);
            agent.SetTargetFormationIndex(-1);
            agent.InvalidateTargetAgent();
        }

        private void CleanupDetachmentOnDeath(Agent agent, DetachmentState state)
        {
            // Keep Agent.Detachment intact: Formation.RemoveUnit must choose its detached-unit
            // branch, not attempt a second grid removal using the detached agent's -1 indices.
            // Native removal calls HeroDetachment.RemoveAgent and clears both native unit lists.
            if (state.Detachment != null && !_retiredDetachments.Contains(state.Detachment))
                _retiredDetachments.Add(state.Detachment);
            _detachments.Remove(agent);
        }

        private void CleanupDetachment(Agent agent, DetachmentState state)
        {
            RestoreEngageSettings(agent, state);
            ClearAgentNavigatingAggressively(agent);

            var detachment = state.Detachment;
            var formation = detachment?.ParentFormation;

            // 1. remove from custom detachment first
            detachment?.RemoveAgent(agent);

            // 2. force engine state reset BEFORE reattach
            if (formation != null)
            {
                formation.LeaveDetachment(detachment);


                agent.TryRemoveAllDetachmentScores();
            }

            // 3. reattach cleanly
            var currentFormation = agent.Formation;
            if (currentFormation != null && currentFormation.DetachedUnits.Contains(agent))
            {
                currentFormation.AttachUnit(agent);
            }


            _detachments.Remove(agent);
        }
    }


    internal class HeroDetachment : IDetachment
    {
        public Formation ParentFormation { get; private set; }

        private readonly MBList<Formation> _userFormations = new();
        private readonly List<Agent> _agents = new();

        public MBReadOnlyList<Formation> UserFormations => _userFormations;
        public bool IsLoose => true;

        public HeroDetachment(Formation parent)
        {
            ParentFormation = parent;
        }

        public void AddAgent(Agent agent, int slotIndex = -1,
            Agent.AIScriptedFrameFlags customFlags = Agent.AIScriptedFrameFlags.None)
        {
            if (agent == null || _agents.Contains(agent)) return;
            _agents.Add(agent);
        }

        public void AddAgentAtSlotIndex(Agent agent, int slotIndex)
        {
            if (agent == null || _agents.Contains(agent)) return;
            var formation = agent.Formation;
            if (formation == null || formation != ParentFormation)
                throw new InvalidOperationException("The hero changed formations while detaching.");
            // Native RemoveUnit handles its unpositioned-unit list as well as the formation grid.
            // Removing twice, or only setting Agent.Detachment, leaves those lists inconsistent.
            if (!formation.DetachedUnits.Contains(agent)) formation.DetachUnit(agent, IsLoose);
            agent.Detachment = this;
            agent.SetDetachmentWeight(1f);
            _agents.Add(agent);
        }

        public void RemoveAgent(Agent agent)
        {
            if (agent == null) return;
            bool owned = ReferenceEquals(agent.Detachment, this);
            if (!_agents.Remove(agent) && !owned) return;
            if (owned)
            {
                agent.Detachment = null;
                agent.SetDetachmentWeight(-1f);
            }
            // Guard: only call scripted movement disables if agent is still valid
            try { agent.DisableScriptedMovement(); } catch { }
            try { agent.DisableScriptedCombatMovement(); } catch { }
        }

        public void FormationStartUsing(Formation formation)
        {
            if (formation != null && !_userFormations.Contains(formation))
                _userFormations.Add(formation);
        }

        public void FormationStopUsing(Formation formation)
        {
            if (formation != null)
                _userFormations.Remove(formation);
        }

        public bool IsUsedByFormation(Formation formation)
            => formation != null && _userFormations.Contains(formation);

        public void OnFormationLeave(Formation formation)
        {
            if (formation == null) return;
            for (int i = _agents.Count - 1; i >= 0; i--)
            {
                var agent = _agents[i];
                if (agent == null) continue;

                RemoveAgent(agent);

                // Only reattach if agent is still alive and active
                if (agent.Formation == formation && agent.IsActive() && formation.DetachedUnits.Contains(agent))
                {
                    try { formation.AttachUnit(agent); } catch { }
                }
            }
        }

        public WorldFrame? GetAgentFrame(Agent agent) => null;

        public bool IsAgentUsingOrInterested(Agent agent)
            => agent != null && _agents.Contains(agent);

        public bool IsAgentEligible(Agent agent)
            => agent != null && _agents.Contains(agent);

        public bool IsStandingPointAvailableForAgent(Agent agent) => false;
        public int GetNumberOfUsableSlots() => int.MaxValue;

        public Agent GetMovingAgentAtSlotIndex(int slotIndex)
            => slotIndex >= 0 && slotIndex < _agents.Count ? _agents[slotIndex] : null;

        public float GetDetachmentWeight(BattleSideEnum side) => float.MinValue;
        public float ComputeAndCacheDetachmentWeight(BattleSideEnum side) => float.MinValue;
        public float GetDetachmentWeightFromCache() => float.MinValue;
        public float? GetWeightOfNextSlot(BattleSideEnum side) => null;
        public float GetWeightOfOccupiedSlot(Agent agent) => float.MinValue;
        public float? GetWeightOfAgentAtOccupiedSlot(Agent detachedAgent, List<Agent> candidates, out Agent match)
        { match = null; return float.MaxValue; }
        public float? GetWeightOfAgentAtNextSlot(List<Agent> candidates, out Agent match)
        { match = null; return null; }
        public float? GetWeightOfAgentAtNextSlot(List<ValueTuple<Agent, float>> agentTemplateScores, out Agent match)
        { match = null; return null; }
        public float GetTemplateWeightOfAgent(Agent candidate) => float.MaxValue;
        public List<float> GetTemplateCostsOfAgent(Agent candidate, List<float> oldValue) => oldValue ?? new List<float>();
        public float GetExactCostOfAgentAtSlot(Agent candidate, int slotIndex) => float.MaxValue;

        public void GetSlotIndexWeightTuples(List<ValueTuple<int, float>> slotIndexWeightTuples) { }
        public bool IsSlotAtIndexAvailableForAgent(int slotIndex, Agent agent) => false;
        public void MarkSlotAtIndex(int slotIndex) { }
        public void UnmarkDetachment() { }
        public bool IsDetachmentRecentlyEvaluated() => true;
        public void ResetEvaluation() { }
        public bool IsEvaluated() => true;
        public void SetAsEvaluated() { }
    }
}
