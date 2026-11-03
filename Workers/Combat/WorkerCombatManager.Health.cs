using StardewModdingAPI;
using StardewValley;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerCombatManager
{
    public bool TryGetHealth(string workerId, out int health, out int maxHealth)
    {
        health = maxHealth = 0;
        if (!Context.IsWorldReady) return false;
        // Host reads use the dated roster even before the first morning update.
        // NPC modData and runtime combat state can still contain yesterday's HP.
        if (Context.IsMainPlayer)
        {
            maxHealth = this.shell.GetWorkerMaxHealth(workerId);
            health = this.shell.TryGetCombatHealthToday(workerId, out int savedHealth, out int savedMaximum)
                ? WorkerCombatPolicy.NormalizeHealth(savedHealth, savedMaximum, maxHealth)
                : maxHealth;
            return true;
        }
        if (this.states.TryGetValue(workerId, out CombatState? state) && state.MaxHealth > 0
            && state.HealthDay == Game1.Date.TotalDays)
        {
            maxHealth = this.shell.GetWorkerMaxHealth(workerId);
            health = state.MaxHealth != maxHealth && this.shell.TryGetCombatHealthToday(workerId, out int saved, out int savedMax)
                ? WorkerCombatPolicy.NormalizeHealth(saved, savedMax, maxHealth)
                : WorkerCombatPolicy.NormalizeHealth(state.Health, state.MaxHealth, maxHealth);
            return true;
        }
        if (this.shell.TryGetWorker(workerId, out NPC? worker) && worker is not null
            && worker.modData.TryGetValue(HealthDataKey, out string? storedHealth)
            && worker.modData.TryGetValue(MaxHealthDataKey, out string? storedMaxHealth)
            && int.TryParse(storedHealth, out health) && int.TryParse(storedMaxHealth, out maxHealth)
            && maxHealth > 0)
        {
            int previousMaximum = maxHealth;
            maxHealth = this.shell.GetWorkerMaxHealth(workerId);
            health = WorkerCombatPolicy.NormalizeHealth(health, previousMaximum, maxHealth);
            return true;
        }
        health = 0;
        maxHealth = 0;
        return false;
    }

    public void EnsureHealth(NPC worker, string workerId)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        CombatState state = this.states.TryGetValue(workerId, out CombatState? existing)
            ? existing : this.states[workerId] = new CombatState();
        int newMaximum = this.shell.GetWorkerMaxHealth(workerId);
        // DayStarted may run after an update observes the new date. Never publish
        // yesterday's cached damage with today's date, even before Reset runs.
        if (state.MaxHealth == 0 || state.HealthDay != Game1.Date.TotalDays)
        {
            if (this.shell.TryGetCombatHealthToday(workerId, out int savedHealth, out int savedMaximum))
            {
                state.Health = WorkerCombatPolicy.NormalizeHealth(savedHealth, savedMaximum, newMaximum);
                state.MaxHealth = newMaximum;
            }
            else
                state.Health = state.MaxHealth = newMaximum;
            state.HealthDay = Game1.Date.TotalDays;
            state.DefeatedToday = this.shell.WasDefeatedToday(workerId);
        }
        else if (newMaximum != state.MaxHealth)
        {
            state.Health = this.shell.TryGetCombatHealthToday(workerId, out int saved, out int savedMax)
                ? WorkerCombatPolicy.NormalizeHealth(saved, savedMax, newMaximum)
                : WorkerCombatPolicy.NormalizeHealth(state.Health, state.MaxHealth, newMaximum);
            state.MaxHealth = newMaximum;
        }
        else
            state.Health = WorkerCombatPolicy.ClampHealth(state.Health, newMaximum);
        string healthText = state.Health.ToString();
        string maxHealthText = state.MaxHealth.ToString();
        if (!worker.modData.TryGetValue(HealthDataKey, out string? publishedHealth) || publishedHealth != healthText)
            worker.modData[HealthDataKey] = healthText;
        if (!worker.modData.TryGetValue(MaxHealthDataKey, out string? publishedMax) || publishedMax != maxHealthText)
            worker.modData[MaxHealthDataKey] = maxHealthText;
        this.shell.RecordCombatHealth(workerId, state.Health, state.MaxHealth);
    }

    public bool IsDefeatedToday(string workerId)
        => this.shell.WasDefeatedToday(workerId)
            || this.states.TryGetValue(workerId, out CombatState? state)
                && state.HealthDay == Game1.Date.TotalDays && state.DefeatedToday;
}
