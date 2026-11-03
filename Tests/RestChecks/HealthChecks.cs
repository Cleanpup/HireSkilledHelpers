using HireSkilledHelpers.Workers;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

internal static class HealthChecks
{
    public static void Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        { checks++; if (!value) throw new Exception("Health regression: " + message); }

        foreach (int maximum in new[] { 100, 200, 800 })
        foreach (int damaged in new[] { 0, maximum / 5, maximum / 4 })
        foreach (int resetOrder in new[] { 0, 1, 2 })
        {
            Game1.Date.TotalDays = 10; Game1.timeOfDay = 900;
            Context.IsMainPlayer = Context.IsWorldReady = true;
            Game1.House = new FarmHouse(); Game1.Farm = new Farm { NameOrUniqueName = "Farm" };
            for (int x = 0; x < 10; x++) for (int y = 0; y < 10; y++) Game1.House.Floor.Add(new(x, y));
            var shell = new WorkerShellManager(); var entry = shell.Add("worker");
            entry.Maximum = maximum; entry.Assignment = WorkerTaskKind.ExploreArea;
            var worker = new NPC { currentLocation = Game1.Farm }; shell.LiveWorker = worker;
            var health = new WorkerCombatManager(shell);
            var behavior = new WorkerBehaviorManager(shell) { HealthController = health };
            health.EnsureHealth(worker, worker.Id);
            health.Damage(worker.Id, damaged);
            Check(behavior.Step(worker), "damaged worker must rest");
            behavior.navigationManager.Arrive(worker); behavior.Step(worker);
            Check(behavior.Sleeping(worker), "injured worker sleeps at bunk");
            foreach (var task in new[] { WorkerTaskKind.SlayMonsters, WorkerTaskKind.ExploreArea, WorkerTaskKind.Idle })
            {
                entry.Assignment = task;
                health.ResetHealthCache(); health.EnsureHealth(worker, worker.Id);
                Check(entry.CombatHealth == damaged && behavior.Step(worker), "same-day rebuild/reassignment cannot heal or bypass rest");
            }
            entry.Assignment = WorkerTaskKind.ExploreArea;
            for (int day = 11; day <= 13; day++)
            {
                Game1.Date.TotalDays = day; Game1.timeOfDay = 600;
                health.TryGetHealth(worker.Id, out int display, out int cap);
                if (resetOrder != 0) health.EnsureHealth(worker, worker.Id);
                if (resetOrder != 2) health.ResetHealthCache();
                health.EnsureHealth(worker, worker.Id);
                Check(entry.CombatHealth == maximum && entry.LastCombatHealthDay == day,
                    $"{damaged}/{maximum} must heal on day {day}; reset order={resetOrder}");
                Check(display == maximum && cap == maximum, "morning display ignores stale cache/mirror before initialization");
                Check(!shell.IsInjuredToday(worker.Id) && !health.IsDefeatedToday(worker.Id), "yesterday's injury/defeat expires");
                Check(!behavior.Step(worker) && !behavior.Sleeping(worker), "recovered worker leaves rest");
                Check(entry.Assignment == WorkerTaskKind.ExploreArea, "recovery retains exploration order");
                health.Damage(worker.Id, damaged);
                Check(behavior.Step(worker), "new damage starts a fresh injury rest");
                health.EnsureHealth(worker, worker.Id);
                Check(entry.CombatHealth == damaged, "repeat same-day updates cannot refill health");
            }
        }
        // Recreate the roster/controller from serialized saved vitals, including an injury lock.
        Game1.Date.TotalDays = 30; Context.IsMainPlayer = Context.IsWorldReady = true;
        var savedShell = new WorkerShellManager(); var saved = savedShell.Add("worker");
        saved.Maximum = 200; saved.CombatMaxHealth = 200; saved.CombatHealth = 40;
        saved.LastCombatHealthDay = saved.LastInjuredDay = 30;
        saved.Assignment = WorkerTaskKind.ExploreArea;
        var options = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
        string json = System.Text.Json.JsonSerializer.Serialize(saved, options);
        foreach (int day in new[] { 30, 31 })
        {
            Game1.Date.TotalDays = day;
            var loaded = System.Text.Json.JsonSerializer.Deserialize<WorkerRosterEntry>(json, options)!;
            var shell = new WorkerShellManager(); var entry = shell.Add("worker");
            entry.Maximum = loaded.Maximum; entry.CombatHealth = loaded.CombatHealth;
            entry.CombatMaxHealth = loaded.CombatMaxHealth; entry.LastCombatHealthDay = loaded.LastCombatHealthDay;
            entry.LastInjuredDay = loaded.LastInjuredDay; entry.Assignment = loaded.Assignment;
            var health = new WorkerCombatManager(shell); var worker = new NPC(); shell.LiveWorker = worker;
            health.EnsureHealth(worker, worker.Id);
            Check(entry.CombatHealth == (day == 30 ? 40 : 200), "load preserves today's injury and heals yesterday's injury");
            Check(shell.IsInjuredToday(worker.Id) == (day == 30), "saved injury expires only the next day");
            Check(entry.Assignment == WorkerTaskKind.ExploreArea, "reload/recovery preserves order");
        }

        // Changing maxima retains the existing fraction; only a new date refills health.
        Game1.Date.TotalDays = 30;
        var savedWorker = new NPC(); savedShell.LiveWorker = savedWorker;
        var controller = new WorkerCombatManager(savedShell);
        controller.EnsureHealth(savedWorker, savedWorker.Id);
        saved.Maximum = 800; controller.EnsureHealth(savedWorker, savedWorker.Id);
        Check(saved.CombatHealth == 160, "same-day health perk scales 40/200 to 160/800");
        saved.Maximum = 200; controller.EnsureHealth(savedWorker, savedWorker.Id);
        Check(saved.CombatHealth == 40, "switching health perk back cannot heal");
        controller.Damage(savedWorker.Id, 0); controller.ResetHealthCache();
        controller.EnsureHealth(savedWorker, savedWorker.Id);
        Check(saved.CombatHealth == 0 && controller.IsDefeatedToday(savedWorker.Id), "same-day reload preserves defeat");
        Game1.Date.TotalDays++;
        Check(!controller.IsDefeatedToday(savedWorker.Id), "cached defeat expires before health initialization");
        saved.Maximum = 800; controller.EnsureHealth(savedWorker, savedWorker.Id);
        Check(saved.CombatHealth == 800 && saved.CombatHealthRemainder == 0, "new day heals to current perk maximum and clears rounding remainder");

        controller.Damage(savedWorker.Id, 160);
        Game1.Date.TotalDays++;
        Context.IsMainPlayer = false;
        controller.EnsureHealth(savedWorker, savedWorker.Id);
        Check(saved.CombatHealth == 160 && saved.LastCombatHealthDay == 31, "farmhands cannot heal or write the roster");
        savedWorker.modData["Cleanpup.FarmingCapitalist/CombatHealth"] = "160";
        savedWorker.modData["Cleanpup.FarmingCapitalist/CombatMaxHealth"] = "800";
        Check(controller.TryGetHealth(savedWorker.Id, out int clientHp, out _) && clientHp == 160,
            "farmhands display the host mirror rather than inventing a refill");
        Context.IsMainPlayer = true; Context.IsWorldReady = false;
        controller.EnsureHealth(savedWorker, savedWorker.Id);
        Check(saved.CombatHealth == 160 && saved.LastCombatHealthDay == 31, "no recovery outside a loaded world");
        Check(!controller.TryGetHealth(savedWorker.Id, out _, out _), "no health reads outside a loaded world");
        Context.IsWorldReady = true;
        controller.EnsureHealth(savedWorker, savedWorker.Id);
        Check(saved.CombatHealth == 800, "host recovers once the world is ready");
        Console.WriteLine($"Health lifecycle checks passed: {checks} assertions.");
    }
}
