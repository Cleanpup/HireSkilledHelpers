using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerBehaviorManager
{
    /// <summary>Own the entire trip and rest interval without changing the current or remembered order.</summary>
    private bool UpdateRestingWorker(NPC worker, string workerId)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer) return false;
        WorkerTaskKind assignment = this.workerShellManager.GetAssignedTask(workerId);
        this.GetWorkerHealth(workerId, out int health, out int maximum);
        if (WorkerRestPolicy.IsLowHealth(health, maximum)) this.workerShellManager.MarkInjuredToday(workerId);
        bool injured = this.workerShellManager.IsInjuredToday(workerId);
        bool defeated = this.workerShellManager.WasDefeatedToday(workerId);
        bool paid = this.workerShellManager.CanWorkerWorkToday(workerId);
        bool session = this.restingWorkers.Contains(workerId);
        bool sleeping = WorkerSleepAnimationManager.IsSleeping(worker);
        bool stationary = worker.controller is null && !this.navigationManager.HasForeignController(worker)
            && !this.navigationManager.HasActiveRoute(workerId)
            && !this.workAnimations.IsActive(worker);
        // Exhausted workers recover at their bunk, never en route. Healthy idle workers retain idle recovery.
        bool ordinaryIdle = !session && !this.workerShellManager.GetWorkerStamina(workerId).Resting
            && assignment == WorkerTaskKind.Idle;
        bool sleepingAtBunk = sleeping && this.returnTargets.TryGetValue(workerId, out var recoveryHome)
            && worker.currentLocation?.NameOrUniqueName == recoveryHome.LocationName && worker.TilePoint == recoveryHome.Tile;
        this.workerShellManager.ObserveWorkerStamina(workerId, recovering: stationary && (sleepingAtBunk || ordinaryIdle));
        bool exhausted = this.workerShellManager.GetWorkerStamina(workerId).Resting;
        bool needsRest = WorkerRestPolicy.NeedsRest(Game1.timeOfDay, exhausted, injured, defeated, paid);
        if (!needsRest)
        {
            if (session)
            {
                this.restingWorkers.Remove(workerId);
                this.restValidationTicks.Remove(workerId);
                this.restDestinations.Remove(workerId);
                this.sleepAnimations.SetSleeping(worker, false);
                this.navigationManager.StopTravel(worker);
                this.activePhases.Remove(workerId);
                this.returnTargets.Remove(workerId);
                this.returnReasons.Remove(workerId);
                this.retryAfterTicks.Remove(workerId);
                this.homeRoutePlanners.Remove(workerId);
            }
            else if (sleeping) this.sleepAnimations.SetSleeping(worker, false);
            return false;
        }

        if (this.restingWorkers.Add(workerId))
        {
            this.PreserveCancelledDrops(worker, workerId, assignment);
            this.ClearActiveJobState(workerId);
            this.navigationManager.StopTravel(worker);
            this.idleMovement.Stop(workerId);
            this.combatManager.Stop(workerId);
            this.sleepAnimations.SetSleeping(worker, false);
            // Freeze simulation clocks, preserving charged casts and completed loot.
            this.fishingManager.Suspend(workerId);
            this.explorationManager.Suspend(workerId);
            if (WorkerMiningPolicy.IsMiningTask(assignment))
                this.dungeonTravel.ExitGeneratedFloorForReturn(worker, this.workerShellManager.GetMiningArea(workerId),
                    () => this.ClearMiningFloorState(workerId));
            else if (assignment == WorkerTaskKind.SlayMonsters)
                this.combatManager.ExitGeneratedFloorForReturn(worker, this.workerShellManager.GetCombatArea(workerId));
            this.activePhases.Remove(workerId);
            this.returnTargets.Remove(workerId);
            this.retryAfterTicks.Remove(workerId);
            this.restValidationTicks.Remove(workerId);
            this.restDestinations.Remove(workerId);
        }
        if (assignment == WorkerTaskKind.Fish) this.fishingManager.Suspend(workerId);
        if (WorkerExplorationPolicy.IsExpedition(assignment)) this.explorationManager.Suspend(workerId);

        // Check rebuilt, moved, furnished, demolished or newly claimed cabins at a bounded interval.
        if (!this.restValidationTicks.TryGetValue(workerId, out int validateAt) || Game1.ticks >= validateAt)
        {
            this.restValidationTicks[workerId] = Game1.ticks + 120;
            var reserved = this.returnTargets.Where(p => p.Key != workerId).Select(p => p.Value).ToArray();
            WorkerNavigationTarget? desired = this.workerShellManager.GetWorkerReturnTargets(worker, reserved).FirstOrDefault();
            if (desired is null)
            {
                this.PreserveCancelledDrops(worker, workerId, assignment);
                this.ClearActiveJobState(workerId);
                this.sleepAnimations.SetSleeping(worker, false);
                this.navigationManager.StopTravel(worker);
                this.returnTargets.Remove(workerId);
                this.restDestinations.Remove(workerId);
                this.activePhases[workerId] = WorkerTravelPhase.BlockedAtLocation;
                this.retryAfterTicks[workerId] = Game1.ticks + 120;
                this.snapshots[workerId] = new(assignment, "Blocked",
                    WorkerText.Get("message.no-clear-bunk", "No clear sleeping spot; retrying"), 0, null);
                return true;
            }
            if (!this.restDestinations.TryGetValue(workerId, out WorkerNavigationTarget? old)
                || desired.LocationName != old.LocationName || desired.Tile != old.Tile)
            {
                if (old is not null)
                {
                    this.PreserveCancelledDrops(worker, workerId, assignment);
                    this.ClearActiveJobState(workerId);
                }
                this.restDestinations[workerId] = desired;
                this.sleepAnimations.SetSleeping(worker, false);
                this.navigationManager.StopTravel(worker);
                this.activePhases.Remove(workerId);
                this.returnTargets.Remove(workerId);
                this.retryAfterTicks.Remove(workerId);
            }
        }

        if (!this.returnTargets.TryGetValue(workerId, out WorkerNavigationTarget? home))
        {
            bool planningExit = this.activePhases.GetValueOrDefault(workerId) == WorkerTravelPhase.CheckingHomeRoute
                || this.activeObstacleClears.ContainsKey(workerId);
            if (!planningExit && this.CanRetryTravel(workerId)) this.BeginReturnHome(worker, workerId, ReturnHomeReason.Rest);
            this.returnTargets.TryGetValue(workerId, out home);
        }
        if (home is null && Game1.timeOfDay >= WorkerRestPolicy.SleepBy)
        {
            home = this.workerShellManager.GetWorkerReturnTargets(worker,
                this.returnTargets.Where(p => p.Key != workerId).Select(p => p.Value)).FirstOrDefault();
            if (home is not null) this.returnTargets[workerId] = home;
        }
        bool atBunk = home is not null && worker.currentLocation?.NameOrUniqueName == home.LocationName
            && worker.TilePoint == home.Tile && worker.controller is null && !this.navigationManager.HasForeignController(worker);
        // Midnight is a safety deadline, not the normal travel method.
        if (!atBunk && home is not null && Game1.timeOfDay >= WorkerRestPolicy.SleepBy
            && !this.navigationManager.HasForeignController(worker))
        {
            WorkerNavigationTarget? safe = this.workerShellManager.GetWorkerReturnTargets(worker,
                this.returnTargets.Where(p => p.Key != workerId).Select(p => p.Value)).FirstOrDefault();
            if (safe is null) return true;
            home = safe;
            this.returnTargets[workerId] = home;
            this.PreserveCancelledDrops(worker, workerId, assignment);
            this.ClearActiveJobState(workerId);
            this.navigationManager.StopWorker(worker);
            try
            {
                Game1.warpCharacter(worker, home.LocationName, home.Tile);
                this.activePhases[workerId] = WorkerTravelPhase.RestingAtHome;
                atBunk = true;
            }
            catch (Exception ex)
            {
                this.monitor.Log($"Could not settle {worker.displayName} at their bunk: {ex.Message}", LogLevel.Trace);
            }
        }
        if (atBunk)
        {
            if (this.activeObstacleClears.ContainsKey(workerId) || this.workAnimations.IsActive(worker))
            {
                this.PreserveCancelledDrops(worker, workerId, assignment);
                this.ClearActiveJobState(workerId);
            }
            this.activePhases[workerId] = WorkerTravelPhase.RestingAtHome;
            this.sleepAnimations.SetSleeping(worker, true);
            this.workerShellManager.ObserveWorkerStamina(workerId, recovering: true);
            string status = injured || defeated
                ? WorkerText.Get("message.sleeping-until-tomorrow", "Sleeping; recovering until tomorrow")
                : exhausted ? WorkerText.Get("message.recovering-stamina-resumes-at", "Recovering stamina; resumes at {{threshold}}",
                    ("threshold", $"{WorkerStaminaPolicy.ResumeThreshold(this.workerShellManager.GetWorkerStamina(workerId)):0}"))
                : WorkerText.Get("message.sleeping-at-bunk", "Sleeping at bunk");
            this.snapshots[workerId] = new(assignment, "Resting", status, 0, null);
            this.workerShellManager.ObserveRuntimeIdle(workerId, true);
        }
        else
        {
            this.sleepAnimations.SetSleeping(worker, false);
            WorkerTravelPhase phase = this.activePhases.GetValueOrDefault(workerId);
            if (this.workAnimations.IsActive(worker)) return true;
            if (this.activeObstacleClears.TryGetValue(workerId, out ActiveObstacleClear? clear))
                this.UpdateObstacleClear(worker, workerId, assignment, clear);
            else if (phase == WorkerTravelPhase.CheckingHomeRoute) this.UpdateHomeRouteCheck(worker, workerId);
            else if (phase != WorkerTravelPhase.BlockedAtLocation) this.UpdateReturnHome(worker, workerId, phase);
        }
        return true;
    }
}
