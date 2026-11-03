using StardewModdingAPI;
using StardewValley;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerBehaviorManager
{
    private readonly WorkerScheduleTrace scheduleTrace = new();

    private void TraceScheduleEvent(NPC worker, string workerId, string action, string details)
        => this.monitor.Log($"[Schedule] worker={worker.displayName} [{workerId}]; day={Game1.Date.TotalDays}; "
            + $"time={WorkerSchedulePolicy.Time(WorkerSchedulePolicy.Minute(Game1.timeOfDay))}; event={action}; "
            + $"location={worker.currentLocation?.NameOrUniqueName ?? "unknown"}; tile={worker.TilePoint}; {details}", LogLevel.Trace);

    private void TraceScheduleRest(NPC worker, string workerId, bool resting)
    {
        if (!this.scheduleTrace.Changed(workerId, "rest", Game1.Date.TotalDays, "", resting ? "resting" : "active")) return;
        var schedule = this.workerShellManager.GetSchedule(workerId);
        if (!schedule.Enabled) return;
        string reason = !this.workerShellManager.CanWorkerWorkToday(workerId) ? "unpaid wages"
            : this.workerShellManager.WasDefeatedToday(workerId) ? "defeated today"
            : this.workerShellManager.IsInjuredToday(workerId) ? "injured until tomorrow"
            : this.workerShellManager.GetWorkerStamina(workerId).Resting ? "stamina recovery"
            : Game1.timeOfDay >= WorkerRestPolicy.ReturnAt ? "nighttime return/sleep" : "rest policy";
        this.TraceScheduleEvent(worker, workerId, resting ? "rest-deferral" : "rest-clear",
            (resting ? $"reason={reason}; due work deferred; " : "Rest permits work; missed windows will not replay; ")
            + WorkerScheduleTrace.Current(schedule, Game1.Date.TotalDays, WorkerSchedulePolicy.Minute(Game1.timeOfDay)));
    }

    private void TraceScheduleCompleted(NPC worker, string workerId)
    {
        var schedule = this.workerShellManager.GetSchedule(workerId);
        if (!schedule.Enabled) return;
        this.TraceScheduleEvent(worker, workerId, "job-complete", "Finished early; using Idle until the next scheduled start; "
            + WorkerScheduleTrace.Current(schedule, Game1.Date.TotalDays, WorkerSchedulePolicy.Minute(Game1.timeOfDay)));
    }

    private readonly Dictionary<string, int> scheduleRetryAfter = new(StringComparer.Ordinal);

    private void FinishScheduledWindow(NPC worker, string workerId)
    {
        // Credit the last active interval at an exact boundary before cancelling the old job.
        // Paused clocks were already observed without accrual; missed slots are never replayed.
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.navigationManager.HasForeignController(worker)
            || !this.workerShellManager.IsScheduleWindowEnding(workerId)
            || !this.workerShellManager.CanWorkerWorkToday(workerId)
            || this.workerShellManager.IsInjuredToday(workerId) || this.workerShellManager.WasDefeatedToday(workerId)
            || this.workerShellManager.GetWorkerStamina(workerId).Resting) return;
        var task = this.workerShellManager.GetAssignedTask(workerId);
        bool traceBoundary = this.scheduleTrace.Changed(workerId, "boundary", Game1.Date.TotalDays, Game1.timeOfDay.ToString(), task.ToString());
        if (task == WorkerTaskKind.Fish)
        {
            int before = traceBoundary ? this.workerShellManager.GetFishingProgress(workerId).CompletedAttempts : 0;
            this.fishingManager.Update(worker, workerId, out _, finishingSchedule: true);
            if (traceBoundary)
            {
                var after = this.workerShellManager.GetFishingProgress(workerId);
                this.TraceScheduleEvent(worker, workerId, "boundary-settlement", $"task={task}; attempts={before}->{after.CompletedAttempts}; remainingMinutes={after.Minutes}; pendingCatches={after.PendingCatches.Count}");
            }
        }
        else if (WorkerExplorationPolicy.IsExpedition(task))
        {
            int before = traceBoundary ? this.workerShellManager.GetExplorationProgress(workerId).CompletedRuns : 0;
            this.explorationManager.Update(worker, workerId, out _, finishingSchedule: true);
            if (traceBoundary)
            {
                var after = this.workerShellManager.GetExplorationProgress(workerId);
                this.TraceScheduleEvent(worker, workerId, "boundary-settlement", $"task={task}; runs={before}->{after.CompletedRuns}; remainingMinutes={after.Minutes}; pendingLoot={after.PendingLoot.Count}");
            }
        }
    }

    private void UpdateSchedule(NPC worker, string workerId)
    {
        // Called only after the shared rest policy has allowed work to resume.
        if (!Context.IsMainPlayer || !this.workerShellManager.TryGetScheduleTransition(workerId, out var job)) return;
        string? hold = !this.workerShellManager.CanWorkerWorkToday(workerId) ? "unpaid wages"
            : this.navigationManager.HasForeignController(worker) ? "foreign controller"
            : this.workAnimations.IsActive(worker) ? "finishing current tool animation" : null;
        if (hold is not null)
        {
            if (this.scheduleTrace.Changed(workerId, "wait", Game1.Date.TotalDays, job?.WindowKey ?? "idle", hold))
                this.TraceScheduleEvent(worker, workerId, "transition-deferred", $"reason={hold}; " + (job is null ? "due=Idle" : WorkerScheduleTrace.Job(job)));
            return;
        }
        if (this.scheduleRetryAfter.GetValueOrDefault(workerId) > Game1.ticks) return;
        string? reason = job is null ? null : WorkerScheduleAreas.AccessReason(this.workerShellManager.GetWorkerProfession(workerId), job);
        // Stop old tools, routes and simulation under the OLD destination before changing it.
        if (!this.TryAssignTask(workerId, WorkerTaskKind.Idle, out string stopError, preserveDailyOrder: false, fromSchedule: true))
        {
            if (this.scheduleTrace.Changed(workerId, "wait", Game1.Date.TotalDays, job?.WindowKey ?? "idle", stopError))
                this.TraceScheduleEvent(worker, workerId, "transition-rejected", $"reason={stopError}; old job retained");
            return;
        }
        if (reason is null && (job is null || (this.workerShellManager.TrySetScheduledArea(workerId, job)
            && this.TryAssignTask(workerId, job.Task, out reason, preserveDailyOrder: false, fromSchedule: true))))
        {
            var previous = this.workerShellManager.GetSchedule(workerId);
            this.workerShellManager.MarkScheduleApplied(workerId);
            this.scheduleTrace.Forget(workerId, "wait");
            this.TraceScheduleEvent(worker, workerId, job is null ? "idle-window" : "job-start",
                $"previousAppliedDay={previous.AppliedDay}; previousAppliedWindow={previous.AppliedWindow}; "
                + WorkerScheduleTrace.Current(previous, Game1.Date.TotalDays, WorkerSchedulePolicy.Minute(Game1.timeOfDay)));
            this.scheduleRetryAfter.Remove(workerId);
        }
        else
        {
            if (this.scheduleTrace.Changed(workerId, "wait", Game1.Date.TotalDays, job?.WindowKey ?? "idle", reason ?? "assignment unavailable"))
                this.TraceScheduleEvent(worker, workerId, "location-or-job-unavailable", $"reason={reason ?? "assignment unavailable"}; retry=120 ticks; using Idle; "
                    + (job is null ? "due=Idle" : WorkerScheduleTrace.Job(job)));
            this.scheduleRetryAfter[workerId] = Game1.ticks + 120;
            this.snapshots[workerId] = new(WorkerTaskKind.Idle, "Waiting", reason ?? WorkerText.Get("schedule.unavailable", "This scheduled location is unavailable."), 0, null);
        }
    }

    public bool TryStartScheduleJobNow(string workerId, WorkerScheduledJob job, out string message)
    {
        message = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !this.workerShellManager.IsFeatureUnlocked
            || !WorkerTaskPolicy.IsTaskAllowed(this.workerShellManager.GetWorkerProfession(workerId), job.Task)) return false;
        message = WorkerScheduleAreas.AccessReason(this.workerShellManager.GetWorkerProfession(workerId), job) ?? string.Empty;
        if (message.Length > 0 || !Context.IsMainPlayer)
        {
            this.monitor.Log($"[Schedule] Start now rejected; worker={workerId}; reason={message}; {WorkerScheduleTrace.Job(job)}", LogLevel.Trace);
            return false;
        }
        this.monitor.Log($"[Schedule] Start now requested; worker={workerId}; day={Game1.Date.TotalDays}; time={Game1.timeOfDay}; {WorkerScheduleTrace.Job(job)}", LogLevel.Trace);
        if (!this.TryAssignTask(workerId, WorkerTaskKind.Idle, out message)) return false;
        if (!this.workerShellManager.TrySetScheduledArea(workerId, job)) return false;
        return this.TryAssignTask(workerId, job.Task, out message);
    }
}
