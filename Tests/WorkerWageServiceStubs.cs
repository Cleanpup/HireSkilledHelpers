using System.Text.Json;
using StardewModdingAPI;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerShellManager
{
    internal readonly List<WorkerRosterEntry> savedWorkers = new();
    private readonly IMonitor monitor = new AccessTestHelper();
    public bool Unlocked = true;
    public int Writes;
    public string LastSavedJson = "";
    private WorkerRosterEntry? GetWorkerEntry(string id) => this.savedWorkers.FirstOrDefault(w => w.WorkerId == id);
    private bool CanManageWorkers(out string message)
    {
        message = "Host and unlocked world required";
        return Context.IsMainPlayer && Context.IsWorldReady && this.Unlocked;
    }
    private void PersistRoster()
    {
        if (!Context.IsMainPlayer || !Context.IsWorldReady) throw new Exception("Unauthorized roster write");
        this.LastSavedJson = JsonSerializer.Serialize(this.savedWorkers.Select(w=>w.Clone()).ToArray());
        this.Writes++;
    }
    // Exercise the same synchronization used after all actual worker XP award paths.
    public void RefreshPerks(WorkerRosterEntry entry)
    {
        if (this.ApplyWorkerPerks(entry)) this.PersistRoster();
    }
}
