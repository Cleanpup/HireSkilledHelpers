using StardewModdingAPI;
using StardewValley;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerShellManager
{
    private readonly Dictionary<string, (int Before, int Current)> pendingWageNotices = new(StringComparer.OrdinalIgnoreCase);

    private bool SynchronizeWorkerWage(WorkerRosterEntry entry)
    {
        int before = Math.Max(WorkerEmploymentTerms.DailyWage, entry.DailyWage);
        if (!WorkerWagePolicy.Synchronize(entry, Context.IsMainPlayer, Context.IsWorldReady)) return false;
        if (this.pendingWageNotices.TryGetValue(entry.WorkerId, out var pending)) before = pending.Before;
        if (entry.DailyWage > before) this.pendingWageNotices[entry.WorkerId] = (before, entry.DailyWage);
        else this.pendingWageNotices.Remove(entry.WorkerId);
        this.monitor.Log($"Worker wage updated: {entry.DisplayName} [{entry.WorkerId}], {before}g -> {entry.DailyWage}g/day; applies to next payment.", LogLevel.Info);
        return true;
    }

    /// <summary>Wait until the menu/event closes so a wage notice cannot expire behind the UI.</summary>
    public void ShowPendingWageNotices()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.activeClickableMenu is not null || Game1.eventUp) return;
        foreach (var pair in this.pendingWageNotices)
        {
            if (this.GetWorkerEntry(pair.Key) is not { } entry) continue;
            string text = WorkerText.Get("wage.increased", "{{name}}'s wage increased by {{increase}}g to {{wage}}g/day, starting with the next payment.",
                ("name", entry.DisplayName), ("increase", pair.Value.Current - pair.Value.Before), ("wage", pair.Value.Current));
            Game1.addHUDMessage(new HUDMessage(text, 7000f) { noIcon = true });
        }
        this.pendingWageNotices.Clear();
    }

    /// <summary>Charge each employee at most once per day, including repeated DayStarted callbacks.</summary>
    public void ProcessDailyWages(bool retryUnpaid = false)
    {
        if (!this.CanManageWorkers(out _))
        {
            return;
        }

        int today = Game1.Date.TotalDays;
        int unpaidCount = 0;
        int totalPaid = 0;
        bool changed = false;
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            if (!entry.Schedule.Enabled) changed |= WorkerTaskPolicy.RestoreDailyOrder(entry, today);
            changed |= this.ApplyWorkerPerks(entry);
            changed |= WorkerStaminaPolicy.Observe(entry.Stamina, today, Game1.timeOfDay, recovering: false);
            if (!WorkerWagePolicy.ShouldAttemptPayment(entry.LastPaidDay, entry.LastWageAttemptDay, today, retryUnpaid))
            {
                continue;
            }

            changed = true;
            entry.LastWageAttemptDay = today;
            if (Game1.player.Money < entry.DailyWage)
            {
                unpaidCount++;
                continue;
            }

            Game1.player.Money -= entry.DailyWage;
            entry.LastPaidDay = today;
            totalPaid += entry.DailyWage;
        }

        if (changed)
        {
            this.PersistRoster();
        }

        if (totalPaid > 0)
        {
            this.monitor.Log($"Paid {totalPaid}g in daily worker wages.", LogLevel.Info);
        }

        if (unpaidCount > 0)
        {
            string message = WorkerText.Get("message.worker-s-are-unpaid-open-workers-to", "{{unpaidCount}} worker(s) are unpaid. Open Workers to pay today's wages and resume work.", ("unpaidCount", unpaidCount));
            this.monitor.Log(message, LogLevel.Info);
            Game1.addHUDMessage(new HUDMessage(message, HUDMessage.error_type));
        }
    }

    public bool TryPayWorkerForToday(string workerId, out string message)
    {
        if (!this.CanManageWorkers(out message))
        {
            return false;
        }

        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null)
        {
            message = WorkerText.Get("message.that-worker-is-no-longer-employed", "That worker is no longer employed.");
            return false;
        }

        if (this.SynchronizeWorkerWage(entry)) this.PersistRoster();
        if (entry.LastPaidDay == Game1.Date.TotalDays)
        {
            message = WorkerText.Get("message.is-already-paid-for-today", "{{displayName}} is already paid for today.", ("displayName", entry.DisplayName));
            return true;
        }

        if (Game1.player.Money < entry.DailyWage)
        {
            message = WorkerText.Get("message.you-need-g-to-pay-for-today", "You need {{dailyWage}}g to pay {{displayName}} for today.", ("dailyWage", entry.DailyWage), ("displayName", entry.DisplayName));
            return false;
        }

        Game1.player.Money -= entry.DailyWage;
        entry.LastPaidDay = Game1.Date.TotalDays;
        entry.LastWageAttemptDay = Game1.Date.TotalDays;
        this.PersistRoster();
        message = WorkerText.Get("message.paid-g-for-today", "Paid {{displayName}} {{dailyWage}}g for today.", ("displayName", entry.DisplayName), ("dailyWage", entry.DailyWage));
        return true;
    }
}
