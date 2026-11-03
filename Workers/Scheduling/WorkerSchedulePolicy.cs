namespace HireSkilledHelpers.Workers;

/// <summary>Small sorted lists make drag edits, serialization and half-open time windows explicit.</summary>
internal static class WorkerSchedulePolicy
{
    public const int DayStart = 360, DayEnd = 1320, Step = 30, MaximumJobs = 32;
    public static int Minute(int hhmm) => hhmm / 100 * 60 + hhmm % 100;
    public static string Time(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    public static bool Fits(IEnumerable<WorkerScheduledJob> jobs, WorkerScheduledJob candidate)
        => candidate.Start >= DayStart && candidate.Start <= DayEnd - Step
            && candidate.End >= DayStart + Step && candidate.End <= DayEnd
            && candidate.Start % Step == 0 && candidate.End % Step == 0
            && candidate.End - candidate.Start >= Step
            && jobs.All(j => j.Id == candidate.Id || candidate.Start >= j.End || candidate.End <= j.Start);

    public static bool IsValid(WorkerDaySchedule schedule, WorkerProfession profession)
        => schedule.Jobs is not null && schedule.Jobs.Count <= MaximumJobs
            && schedule.Jobs.All(j => j is not null)
            && schedule.Jobs.All(j => j is not null && !string.IsNullOrWhiteSpace(j.Id) && j.Id.Length <= 64
                && j.Area is not null && j.Area.Length <= 128 && WorkerTaskPolicy.IsTaskAllowed(profession, j.Task)
                && Fits(schedule.Jobs, j))
            && schedule.Jobs.Select(j => j.Id).Distinct(StringComparer.Ordinal).Count() == schedule.Jobs.Count;

    public static WorkerDaySchedule Normalize(WorkerDaySchedule? source, WorkerProfession profession, int today)
    {
        WorkerDaySchedule result = source?.Clone() ?? new();
        var jobs = new List<WorkerScheduledJob>();
        foreach (var job in result.Jobs.OrderBy(j => j.Start).Take(MaximumJobs))
        {
            if (string.IsNullOrWhiteSpace(job.Id) || job.Id.Length > 64 || job.Area is null || job.Area.Length > 128
                || !WorkerTaskPolicy.IsTaskAllowed(profession, job.Task)
                || jobs.Any(j => j.Id == job.Id) || !Fits(jobs, job)) continue;
            jobs.Add(job);
        }
        result.Jobs = jobs;
        result.StartDay = Math.Clamp(result.StartDay, -1, today);
        result.AppliedDay = Math.Clamp(result.AppliedDay, -1, today);
        if (result.AppliedWindow.Length > 300) result.AppliedWindow = string.Empty;
        return result;
    }

    public static WorkerScheduledJob? Current(WorkerDaySchedule schedule, int today, int minute)
        => schedule.Enabled && (schedule.RepeatDaily || schedule.StartDay == today)
            ? schedule.Jobs.FirstOrDefault(j => j.Start <= minute && minute < j.End) : null;

    public static string Window(WorkerDaySchedule schedule, int today, int minute)
        => Current(schedule, today, minute)?.WindowKey ?? "idle";

    public static bool NeedsTransition(WorkerDaySchedule schedule, int today, int minute)
        => schedule.Enabled
            ? schedule.AppliedDay != today || schedule.AppliedWindow != Window(schedule, today, minute)
            : schedule.AppliedWindow.Length > 0;

    public static void MarkApplied(WorkerDaySchedule schedule, int today, int minute)
    {
        schedule.AppliedDay = today;
        schedule.AppliedWindow = schedule.Enabled ? Window(schedule, today, minute) : string.Empty;
    }
}
