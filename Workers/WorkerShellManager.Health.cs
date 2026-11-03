using StardewModdingAPI;
using StardewValley;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerShellManager
{
    public bool TryGetCombatHealthToday(string workerId, out int health, out int maxHealth)
    {
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (Context.IsWorldReady && entry is not null && entry.LastCombatHealthDay == Game1.Date.TotalDays
            && entry.CombatMaxHealth > 0 && entry.CombatHealth >= 0)
        {
            health = entry.CombatHealth;
            maxHealth = entry.CombatMaxHealth;
            return true;
        }
        health = maxHealth = 0;
        return false;
    }

    public void RecordCombatHealth(string workerId, int health, int maximum)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry)
            return;
        if (entry.LastCombatHealthDay != Game1.Date.TotalDays || health <= 0)
            entry.CombatHealthRemainder = 0;
        entry.CombatHealth = WorkerCombatPolicy.ClampHealth(health, maximum);
        entry.CombatMaxHealth = maximum;
        entry.LastCombatHealthDay = Game1.Date.TotalDays;
    }
}
