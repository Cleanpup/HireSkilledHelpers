using System.Collections.Generic;

namespace HireSkilledHelpers.Workers;

internal sealed class WorkerRosterSaveData
{
    public WorkerRosterSaveData()
    {
    }

    public int SchemaVersion { get; set; }

    public int NextWorkerNumber { get; set; } = 1;

    public WorkerHarvestDestination? HarvestDestination { get; set; }

    public List<WorkerRosterEntry> Workers { get; set; } = new();

    public WorkerPerkDisplaySettings? PerkDisplaySettings { get; set; }
}

internal sealed record WorkerPerkDisplaySettings(int EnduranceStamina, int LevelFiveIncrease, int LevelSevenIncrease, int LevelTenIncrease);
