using System.Text.Json;
using HireSkilledHelpers.Workers;
using StardewModdingAPI;
using StardewValley;

internal static class ConfigurableWorkerChecks
{
    private static void Check(bool condition, string scenario)
    {
        if (!condition) throw new Exception(scenario);
    }

    public static void Run()
    {
        try
        {
            WorkerStaminaPolicy.Configure(540);
            WorkerEmploymentTerms.ConfigureDailyWage(100);
            WorkerWagePolicy.Configure(0, 0, 0);
            Context.IsMainPlayer = true;
            Context.IsWorldReady = true;
            Game1.Date.TotalDays = 201;
            Game1.timeOfDay = 600;
            Game1.player.Money = 350;
            Game1.hudMessages.Clear();
            var shell = new WorkerShellManager();
            var worker = new WorkerRosterEntry { WorkerId = "configured" };
            shell.savedWorkers.Add(worker);
            Check(worker.Stamina.Maximum == 540 && worker.Stamina.Current == 540, "New workers start with the configured pool");
            worker.Stamina.Current = 270;
            WorkerExperiencePolicy.TrySetTestLevel(worker, 5, true, true);
            shell.RefreshPerks(worker);
            Check(worker.Stamina.Maximum == 1080 && worker.Stamina.Current == 540, "Endurance doubles the configured base without refilling");
            WorkerExperiencePolicy.TrySetTestLevel(worker, 10, true, true);
            foreach (var skill in Enum.GetValues<WorkerSkill>())
                Check(shell.TrySelectPerk(worker.WorkerId, skill, 1, out _), "Configuration must not block perk selection");
            shell.ShowPendingWageNotices();
            Check(worker.DailyWage == 100 && Game1.hudMessages.Count == 0, "All perks remain at base pay without a raise notice");
            var reloaded = JsonSerializer.Deserialize<WorkerRosterEntry>(JsonSerializer.Serialize(worker))!.Clone();
            Check(reloaded.Stamina.Maximum == 1080 && reloaded.Stamina.Current == 540, "Configured maximum survives serialization and clone");
            shell.ProcessDailyWages();
            shell.ProcessDailyWages();
            Check(worker.LastPaidDay == 201 && Game1.player.Money == 250, "Configured daily wage charges once");
            WorkerEmploymentTerms.ConfigureDailyWage(0);
            Game1.Date.TotalDays++;
            shell.ProcessDailyWages();
            Check(worker.LastPaidDay == 202 && Game1.player.Money == 250, "Zero wage marks attendance without deducting gold");
            WorkerStaminaPolicy.Configure(int.MaxValue);
            WorkerEmploymentTerms.ConfigureDailyWage(int.MaxValue);
            WorkerWagePolicy.Configure(int.MinValue, int.MaxValue, int.MaxValue);
            Check(WorkerPerkPolicy.EnduranceStamina == 20000 && WorkerWagePolicy.DailyRate(worker.Experience, worker.Perks) == 700000,
                "Out-of-range settings clamp before derived arithmetic");
        }
        finally
        {
            WorkerStaminaPolicy.Configure(WorkerStaminaPolicy.DefaultStartingStamina);
            WorkerEmploymentTerms.ConfigureDailyWage(WorkerEmploymentTerms.DefaultDailyWage);
            WorkerWagePolicy.Configure(WorkerWagePolicy.DefaultLevelFiveIncrease,
                WorkerWagePolicy.DefaultLevelSevenIncrease, WorkerWagePolicy.DefaultLevelTenIncrease);
        }
        Console.WriteLine("Configurable worker checks passed (starting stamina, endurance, save/reload, wages and bounds).");
    }
}
