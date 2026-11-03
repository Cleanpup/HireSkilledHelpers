namespace HireSkilledHelpers.Workers;

internal static class WorkerScheduleAreas
{
    public static IReadOnlyList<string> Options(WorkerProfession profession, WorkerTaskKind task)
        => task == WorkerTaskKind.Idle ? new[] { "Farm" }
        : task == WorkerTaskKind.Fish ? WorkerFishingAreaCatalog.Areas
        : WorkerExplorationPolicy.IsExpedition(task) ? WorkerExplorationAreaCatalog.GetAreas()
        : WorkerMiningPolicy.IsMiningTask(task) ? WorkerMiningPolicy.Areas
        : task == WorkerTaskKind.SlayMonsters ? WorkerCombatAreaCatalog.GetAreas()
        : profession == WorkerProfession.Forager ? WorkerForageAreaCatalog.GetAvailableAreas().Select(a => a.LocationName).ToArray()
        : new[] { "Farm" };

    public static string Label(WorkerProfession profession, WorkerScheduledJob job)
        => job.Task == WorkerTaskKind.Fish ? WorkerFishingAreaCatalog.Label(job.Area)
        : WorkerExplorationPolicy.IsExpedition(job.Task) ? WorkerExplorationAreaCatalog.GetLabel(job.Area)
        : WorkerMiningPolicy.IsMiningTask(job.Task) ? WorkerMiningPolicy.GetLabel(job.Area)
        : job.Task == WorkerTaskKind.SlayMonsters ? WorkerCombatAreaCatalog.GetLabel(job.Area)
        : WorkerForageAreaCatalog.GetDisplayName(job.Area);

    public static string? AccessReason(WorkerProfession profession, WorkerScheduledJob job)
        => job.Task == WorkerTaskKind.Idle ? null
        : job.Task == WorkerTaskKind.Fish ? WorkerFishingAreaCatalog.AccessReason(job.Area)
        : WorkerExplorationPolicy.IsExpedition(job.Task) ? WorkerExplorationManager.AccessReason(job.Area)
        : WorkerMiningPolicy.IsMiningTask(job.Task) ? WorkerMiningAreaCatalog.AccessReason(job.Area)
        : !Options(profession, job.Task).Contains(job.Area) ? WorkerText.Get("schedule.unavailable", "This scheduled location is unavailable.")
        : null;
}
