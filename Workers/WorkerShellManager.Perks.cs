using StardewModdingAPI;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerShellManager
{
    public bool TrySelectPerk(string workerId, WorkerSkill skill, int choice, out string message)
    {
        if (!this.CanManageWorkers(out message)) return false;
        if (this.GetWorkerEntry(workerId) is not { } entry)
        { message = WorkerText.Get("message.that-worker-is-no-longer-employed", "That worker is no longer employed."); return false; }
        int before = entry.DailyWage;
        if (!WorkerPerkPolicy.TrySelect(entry, skill, choice, Context.IsMainPlayer, Context.IsWorldReady))
        { message = WorkerText.Get("message.reach-level-10-in-this-skill-to", "Reach level 10 in this skill to choose a perk."); return false; }
        this.ApplyWorkerPerks(entry);
        this.PersistRoster();
        message = WorkerText.Get("wage.perk-selected", "{{name}}: {{perk}} selected. Wage: {{wage}}g/day (+{{increase}}g/day).",
            ("name", entry.DisplayName), ("perk", WorkerPerkPolicy.Name(skill, choice)), ("wage", entry.DailyWage), ("increase", Math.Max(0, entry.DailyWage - Math.Max(WorkerEmploymentTerms.DailyWage, before))));
        return true;
    }

    private bool ApplyWorkerPerks(WorkerRosterEntry entry)
    {
        bool changed = WorkerStaminaPolicy.SynchronizeMaximum(entry.Stamina, WorkerPerkPolicy.MaximumStamina(entry.Experience));
        changed |= WorkerPerkPolicy.SynchronizeHealth(entry);
        changed |= this.SynchronizeWorkerWage(entry);
        return changed;
    }
}
