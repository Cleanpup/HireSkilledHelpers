using StardewValley;
using StardewModdingAPI;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerShellManager
{
    private void TraceScheduleChange(WorkerRosterEntry entry, string action, string details)
        => this.monitor.Log($"[Schedule] worker={entry.DisplayName} [{entry.WorkerId}]; day={Game1.Date.TotalDays}; "
            + $"time={WorkerSchedulePolicy.Time(WorkerSchedulePolicy.Minute(Game1.timeOfDay))}; event={action}; {details}", LogLevel.Trace);

    public void TraceScheduleEditor(string workerId, string action, string details)
    {
        if (!Context.IsWorldReady || this.GetWorkerEntry(workerId) is not { } entry) return;
        this.TraceScheduleChange(entry, "editor-" + action, details);
    }

    public WorkerDaySchedule GetSchedule(string workerId) => this.GetWorkerEntry(workerId)?.Schedule.Clone() ?? new();

    public bool TrySaveSchedule(string workerId, WorkerDaySchedule draft, out string message)
    {
        if (!this.CanManageWorkers(out message)) return false;
        var entry = this.GetWorkerEntry(workerId);
        if (entry is null || !WorkerSchedulePolicy.IsValid(draft, entry.Profession))
        {
            message = WorkerText.Get("schedule.invalid", "Jobs must fit between 06:00 and 22:00 without overlapping.");
            this.monitor.Log($"[Schedule] edit rejected; worker={workerId}; reason=missing worker or invalid/overlapping/role-incompatible windows; live plan unchanged.", LogLevel.Trace);
            return false;
        }
        var saved = draft.Clone();
        saved.Jobs.Sort((a, b) => a.Start.CompareTo(b.Start));
        // Keep runtime state from the host, never accept it from a stale editor.
        saved.AppliedDay = entry.Schedule.AppliedDay;
        saved.AppliedWindow = entry.Schedule.AppliedWindow;
        bool changed = saved.Enabled != entry.Schedule.Enabled || saved.RepeatDaily != entry.Schedule.RepeatDaily
            || !saved.Jobs.Select(j => j.WindowKey).SequenceEqual(entry.Schedule.Jobs.Select(j => j.WindowKey));
        if (changed) saved.StartDay = Game1.Date.TotalDays;
        if (!saved.Enabled && entry.Schedule.Enabled && saved.AppliedWindow.Length == 0)
            saved.AppliedWindow = "pending-pause";
        entry.Schedule = saved;
        if (saved.Enabled) { entry.NextDayTask = null; entry.CompletedTaskDay = -1; }
        this.PersistRoster();
        this.TraceScheduleChange(entry, changed ? "saved" : "saved-unchanged", WorkerScheduleTrace.Plan(saved));
        message = WorkerText.Get("schedule.saved", "Schedule saved. Jobs begin at their assigned times.");
        return true;
    }

    public void PauseScheduleForManualOrder(string workerId)
    {
        if (!this.CanManageWorkers(out _) || this.GetWorkerEntry(workerId) is not { } entry) return;
        if (!entry.Schedule.Enabled && entry.Schedule.AppliedWindow.Length == 0) return;
        this.TraceScheduleChange(entry, "manual-override", "Pausing retained timetable; " + WorkerScheduleTrace.Plan(entry.Schedule));
        entry.Schedule.Enabled = false;
        entry.Schedule.AppliedWindow = string.Empty;
        this.PersistRoster();
    }

    public bool IsScheduleWindowEnding(string workerId)
    {
        if (this.GetWorkerEntry(workerId) is not { } entry) return false;
        return entry.Schedule.Enabled && entry.Schedule.AppliedDay == Game1.Date.TotalDays
            && entry.Schedule.Jobs.Any(j => j.End == WorkerSchedulePolicy.Minute(Game1.timeOfDay)
                && j.WindowKey == entry.Schedule.AppliedWindow);
    }

    public bool TryGetScheduleTransition(string workerId, out WorkerScheduledJob? job)
    {
        job = null;
        if (this.GetWorkerEntry(workerId) is not { } entry) return false;
        int minute = WorkerSchedulePolicy.Minute(Game1.timeOfDay);
        if (!WorkerSchedulePolicy.NeedsTransition(entry.Schedule, Game1.Date.TotalDays, minute)) return false;
        job = WorkerSchedulePolicy.Current(entry.Schedule, Game1.Date.TotalDays, minute)?.Clone();
        return true;
    }

    public void MarkScheduleApplied(string workerId)
    {
        if (!this.CanManageWorkers(out _) || this.GetWorkerEntry(workerId) is not { } entry) return;
        WorkerSchedulePolicy.MarkApplied(entry.Schedule, Game1.Date.TotalDays, WorkerSchedulePolicy.Minute(Game1.timeOfDay));
        this.PersistRoster();
    }

    public bool TrySetScheduledArea(string workerId, WorkerScheduledJob job)
    {
        if (!this.CanManageWorkers(out _) || this.GetWorkerEntry(workerId) is not { } entry) return false;
        if (job.Task == WorkerTaskKind.Idle) return true;
        if (job.Task == WorkerTaskKind.Fish) entry.FishingArea = job.Area;
        else if (WorkerExplorationPolicy.IsExpedition(job.Task)) entry.ExplorationArea = job.Area;
        else if (WorkerMiningPolicy.IsMiningTask(job.Task)) entry.MiningArea = job.Area;
        else if (job.Task == WorkerTaskKind.SlayMonsters) entry.CombatArea = job.Area;
        else if (entry.Profession == WorkerProfession.Forager) entry.ForageLocationName = job.Area;
        this.PersistRoster();
        return true;
    }
}
