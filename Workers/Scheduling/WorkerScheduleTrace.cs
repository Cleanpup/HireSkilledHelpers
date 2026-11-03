namespace HireSkilledHelpers.Workers;

/// <summary>Transient, bounded-by-crew diagnostic state; never serialized or used for scheduling decisions.</summary>
internal sealed class WorkerScheduleTrace
{
    private readonly Dictionary<(string Worker, string Event), (int Day, string Window, string State)> last = new();

    public bool Changed(string workerId, string category, int day, string window, string state)
    {
        var key = (workerId, category);
        var value = (day, window, state);
        if (this.last.TryGetValue(key, out var old) && old == value) return false;
        this.last[key] = value;
        return true;
    }

    public void Forget(string workerId, string category) => this.last.Remove((workerId, category));
    public void Remove(string workerId)
    {
        foreach (var key in this.last.Keys.Where(k => k.Worker == workerId).ToArray()) this.last.Remove(key);
    }
    public void Clear() => this.last.Clear();

    public static string Job(WorkerScheduledJob job)
        => $"entry={job.Id}; task={job.Task}; area={job.Area}; window={WorkerSchedulePolicy.Time(job.Start)}-{WorkerSchedulePolicy.Time(job.End)}";

    public static string Current(WorkerDaySchedule schedule, int today, int minute)
    {
        if (!schedule.Enabled) return "schedule-paused; using Idle";
        if (!schedule.RepeatDaily && schedule.StartDay != today)
            return $"one-day-expired; scheduledDay={schedule.StartDay}; using Idle";
        if (WorkerSchedulePolicy.Current(schedule, today, minute) is { } job) return Job(job);
        var next = schedule.Jobs.Where(j => j.Start > minute).OrderBy(j => j.Start).FirstOrDefault();
        return next is null ? "free-time; no more jobs today; using Idle"
            : $"free-time; next={Job(next)}; using Idle until next start";
    }

    public static string Plan(WorkerDaySchedule schedule)
        => $"enabled={schedule.Enabled}; repeatDaily={schedule.RepeatDaily}; startDay={schedule.StartDay}; jobs={schedule.Jobs.Count}; "
            + $"appliedDay={schedule.AppliedDay}; appliedWindow={schedule.AppliedWindow}; "
            + string.Join(" / ", schedule.Jobs.Select(Job));
}
