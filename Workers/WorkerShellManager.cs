using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerShellManager
{
    private readonly IModHelper helper;
    private readonly Func<bool> featuresAvailable;
    private readonly IMonitor monitor;
    private readonly string legacyAppearanceSaveDataKey;
    private readonly string rosterSaveDataKey;
    private readonly string workerIdDataKey;
    private readonly string rosterMirrorDataKey;
    private readonly WorkerSpriteSheetBuilder spriteSheetBuilder;
    private readonly List<WorkerRosterEntry> savedWorkers = new();
    private readonly Dictionary<string, Texture2D> generatedSpriteSheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D> generatedPortraits = new(StringComparer.OrdinalIgnoreCase);
    private readonly WorkerReferenceCache<NPC> runtimeWorkers = new();
    private readonly Dictionary<string, int> nextStaleRecoveryTicks = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<(NPC Worker, GameLocation Location)> detachedWorkers = new();
    private readonly Dictionary<string, NPC> clientAppearanceWorkers = new(StringComparer.OrdinalIgnoreCase);
    private string? lastMirrorPayload;
    private WorkerPerkDisplaySettings? hostPerkDisplaySettings;
    private int nextWorkerNumber = 1;
    private readonly WorkerNoticePolicy notices = new();

    public WorkerShellManager(IModHelper helper, IManifest manifest, IMonitor monitor, Func<bool> featuresAvailable)
    {
        this.helper = helper;
        this.featuresAvailable = featuresAvailable;
        this.monitor = monitor;
        this.legacyAppearanceSaveDataKey = $"Cleanpup.FarmingCapitalist.TestWorkerAppearance";
        this.rosterSaveDataKey = $"Cleanpup.FarmingCapitalist.WorkerRoster";
        this.workerIdDataKey = $"Cleanpup.FarmingCapitalist/WorkerId";
        this.rosterMirrorDataKey = $"Cleanpup.FarmingCapitalist/WorkerRoster";
        this.spriteSheetBuilder = new WorkerSpriteSheetBuilder(monitor);
    }

    public bool IsFeatureUnlocked => Context.IsWorldReady && this.featuresAvailable();

    public Vector2 GetExpectedSpawnTile()
    {
        return new Vector2(TestWorkerDefinition.SpawnTile.X, TestWorkerDefinition.SpawnTile.Y);
    }

    public WorkerAppearanceData? GetSavedWorkerAppearance()
    {
        return this.savedWorkers.Count > 0
            ? this.savedWorkers[this.savedWorkers.Count - 1].Appearance.Clone()
            : null;
    }

    public bool HasSavedWorkerAppearance()
    {
        return this.savedWorkers.Count > 0;
    }

    public int GetConfiguredWorkerCount()
    {
        return this.savedWorkers.Count;
    }

    public WorkerHarvestDestination? GetHarvestDestination(string workerId)
        => this.GetWorkerEntry(workerId)?.HarvestDestination?.Clone();

    public bool TrySetHarvestDestination(string workerId, WorkerHarvestDestination? destination, out string message)
    {
        if (!this.CanManageWorkers(out message))
            return false;

        WorkerRosterEntry? worker = this.GetWorkerEntry(workerId);
        if (worker is null)
        {
            message = WorkerText.Get("message.that-worker-is-no-longer-employed", "That worker is no longer employed.");
            return false;
        }

        if (destination is not null && !WorkerChestCatalog.TryGetChest(destination, out _))
        {
            message = WorkerText.Get("message.that-chest-is-no-longer-available-choose", "That chest is no longer available. Choose another chest or the shipping bin.");
            return false;
        }

        worker.HarvestDestination = destination?.Clone();
        this.PersistRoster();
        WorkerChestOption? selected = destination is null
            ? null
            : WorkerChestCatalog.GetAvailableChests().FirstOrDefault(option => option.LocationName == destination.LocationName && option.Tile == destination.Tile);
        message = selected is null ? WorkerText.Get("message.will-place-gathered-items-in-the-shipping", "{{displayName}} will place gathered items in the shipping bin.", ("displayName", worker.DisplayName))
            : WorkerText.Get("message.will-place-gathered-items-in-the-chest", "{{displayName}} will place gathered items in the chest at {{label}}.", ("displayName", worker.DisplayName), ("label", selected.Label));
        return true;
    }

    public void ReloadWorkerAppearance()
    {
        if (!Context.IsWorldReady)
        {
            return;
        }

        if (!Context.IsMainPlayer)
        {
            this.RefreshClientRoster();
            return;
        }

        this.pendingWageNotices.Clear();
        this.savedWorkers.Clear();
        this.savedWorkers.AddRange(this.LoadRosterEntries());
        this.restGeometry.Clear();
        this.notices.Clear();
        this.RemoveOrphanedWorkerShells();
        this.RebuildAllGeneratedSpriteSheets();
        this.PersistRoster();
    }

    /// <summary>Compatibility alias for the old spawn command; all hires use the same paid contract.</summary>
    public NPC? SpawnConfiguredWorker(WorkerAppearanceData appearance)
    {
        this.TryHireWorker(appearance, out NPC? worker, out string message);
        this.monitor.Log(message, worker is null ? LogLevel.Warn : LogLevel.Info);
        return worker;
    }

    public bool TryHireWorker(WorkerAppearanceData appearance, out NPC? worker, out string message)
        => this.TryHireWorker(appearance, WorkerProfession.Farmer, out worker, out message);

    public string GetSuggestedWorkerName()
        => WorkerNamePolicy.ChooseDefault(this.savedWorkers.Select(entry => entry.DisplayName), Random.Shared);

    public bool TryHireWorker(WorkerAppearanceData appearance, WorkerProfession profession, out NPC? worker, out string message)
        => this.TryHireWorker(appearance, profession, this.GetSuggestedWorkerName(), out worker, out message);

    public bool TryHireWorker(WorkerAppearanceData appearance, WorkerProfession profession, string displayName, out NPC? worker, out string message)
    {
        worker = null;
        if (!this.CanManageWorkers(out message))
        {
            return false;
        }

        if (!WorkerNamePolicy.TryNormalize(displayName, out string name))
        {
            message = WorkerText.Get("message.enter-a-worker-name-of-1-characters", "Enter a worker name of 1–{{maximumLength}} characters.", ("maximumLength", WorkerNamePolicy.MaximumLength));
            return false;
        }

        if (this.savedWorkers.Count >= WorkerEmploymentTerms.MaximumWorkers)
        {
            message = WorkerText.Get("message.you-can-hire-up-to-workers", "You can hire up to {{maximumWorkers}} workers.", ("maximumWorkers", WorkerEmploymentTerms.MaximumWorkers));
            return false;
        }

        if (Game1.player.Money < WorkerEmploymentTerms.HiringCost)
        {
            message = WorkerText.Get("message.hiring-costs-g-including-today-s-wages", "Hiring costs {{hiringCost}}g, including today's wages.", ("hiringCost", WorkerEmploymentTerms.HiringCost));
            return false;
        }

        GameLocation? targetLocation = Game1.getLocationFromName(TestWorkerDefinition.LocationName);
        if (targetLocation is null || !this.TryFindNextAvailableSpawnTile(targetLocation, null, out Point spawnTile))
        {
            message = WorkerText.Get("message.there-is-no-clear-space-for-a", "There is no clear space for a worker in the farmhouse. Clear some floor space and try again.");
            return false;
        }

        int workerNumber = this.nextWorkerNumber++;
        WorkerRosterEntry entry = new()
        {
            WorkerId = workerNumber == 1 ? TestWorkerDefinition.WorkerId : $"worker-{workerNumber}",
            DisplayName = name,
            SpawnTileX = spawnTile.X,
            SpawnTileY = spawnTile.Y,
            Appearance = appearance.Clone(),
            Profession = Enum.IsDefined(typeof(WorkerProfession), profession) ? profession : WorkerProfession.Farmer,
            ForageLocationName = WorkerForageAreaCatalog.DefaultLocationName,
            CombatArea = WorkerCombatAreaCatalog.Farm,
            LastPaidDay = Game1.Date.TotalDays,
            LastWageAttemptDay = Game1.Date.TotalDays,
        };

        this.savedWorkers.Add(entry);
        try
        {
            worker = this.EnsureWorkerPresent(entry, respawnAtSpawn: true);
        }
        catch (Exception ex)
        {
            this.monitor.Log($"Could not create {entry.DisplayName}: {ex}", LogLevel.Error);
        }

        if (worker is null)
        {
            this.savedWorkers.Remove(entry);
            this.RemoveWorkerShells(entry.WorkerId);
            this.DisposeGeneratedSpriteSheet(entry.WorkerId);
            message = WorkerText.Get("message.the-worker-could-not-arrive-no-gold", "The worker could not arrive. No gold was charged; see the SMAPI log for details.");
            return false;
        }

        Game1.player.Money -= WorkerEmploymentTerms.HiringCost;
        this.PersistRoster();
        message = WorkerText.Get("message.hired-for-g-today-s-wages-are", "Hired {{displayName}} for {{hiringCost}}g. Today's wages are included; assign a task in Workers.", ("displayName", entry.DisplayName), ("hiringCost", WorkerEmploymentTerms.HiringCost));
        return true;
    }

    public bool TryDismissWorker(string workerId, out string message)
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
        if (!this.TryStorePendingExploration(entry, out message))
            return false;

        this.RemoveWorkerShells(workerId);
        this.detachedWorkers.RemoveAll(saved => this.IsManagedWorker(saved.Worker, workerId));
        this.savedWorkers.Remove(entry);
        this.DisposeGeneratedSpriteSheet(workerId);
        this.PersistRoster();
        message = WorkerText.Get("message.dismissed-paid-hiring-fees-and-wages-are", "Dismissed {{displayName}}. Paid hiring fees and wages are not refunded.", ("displayName", entry.DisplayName));
        return true;
    }

    public bool DeleteConfiguredWorker()
    {
        if (!this.CanManageWorkers(out _))
        {
            return false;
        }

        foreach (WorkerRosterEntry entry in this.savedWorkers)
            if (!this.TryStorePendingExploration(entry, out string message))
            {
                this.monitor.Log(message, LogLevel.Warn);
                return false;
            }
        bool removedWorkers = this.RemoveAllWorkerShells();
        bool hadRosterEntries = this.savedWorkers.Count > 0;
        this.savedWorkers.Clear();
        this.detachedWorkers.Clear();
        this.runtimeWorkers.Clear();
        this.nextStaleRecoveryTicks.Clear();
        this.PersistRoster();
        this.helper.Data.WriteSaveData<WorkerAppearanceData>(this.legacyAppearanceSaveDataKey, null);
        this.DisposeAllGeneratedSpriteSheets();
        return removedWorkers || hadRosterEntries;
    }

    private bool TryStorePendingExploration(WorkerRosterEntry entry, out string message)
    {
        message = string.Empty;
        bool delivered = WorkerExplorationLootStorage.TryDeliver(entry.Exploration, this.GetHarvestDestination(entry.WorkerId),
            this.monitor, this.PersistRoster, out string error);
        if (!delivered)
            message = WorkerText.Get("message.still-has-saved-exploration-loot-dismissal-deferred", "{{displayName}} still has saved exploration loot; dismissal deferred: {{error}}", ("displayName", entry.DisplayName), ("error", error));
        if (delivered && !WorkerFishingStorage.TryDeliver(entry.Fishing, this.GetHarvestDestination(entry.WorkerId),
            this.monitor, this.PersistRoster, out error))
        {
            message = WorkerText.Get("message.still-has-saved-fishing-catches-dismissal-deferred", "{{displayName}} still has saved fishing catches; dismissal deferred: {{error}}", ("displayName", entry.DisplayName), ("error", error));
            return false;
        }
        return delivered;
    }

    public string GetFishingArea(string workerId) => this.GetWorkerEntry(workerId)?.FishingArea ?? WorkerFishingAreaCatalog.Forest;
    public WorkerFishingProgress GetFishingProgress(string workerId) => this.GetWorkerEntry(workerId)?.Fishing?.Clone() ?? new();

    public void RecordFishingProgress(string workerId, WorkerFishingProgress progress)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry) return;
        entry.Fishing = progress.Clone();
        this.PersistRoster();
    }

    public bool TryCompleteFishing(string workerId, WorkerFishingProgress progress, WorkerFishingCatch? catchItem)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry
            || !WorkerFishingPolicy.TryQueueCatch(entry, progress, catchItem, Game1.Date.TotalDays,
                Context.IsMainPlayer, Context.IsWorldReady, this.CanWorkerWorkToday(workerId))) return false;
        this.ApplyWorkerPerks(entry);
        this.PersistRoster();
        return true;
    }

    public bool TryBeginFishingCast(string workerId)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry) return false;
        bool started = entry.Fishing.CastStarted;
        bool resting = entry.Stamina.Resting;
        bool result = WorkerFishingPolicy.TryBeginCast(entry, Game1.Date.TotalDays,
            Context.IsMainPlayer, Context.IsWorldReady, this.CanWorkerWorkToday(workerId));
        if (entry.Fishing.CastStarted != started || entry.Stamina.Resting != resting) this.PersistRoster();
        return result;
    }

    public void CancelFishing(string workerId)
    {
        WorkerFishingProgress progress = this.GetFishingProgress(workerId);
        if (progress.Minutes == 0 && progress.LastObservedMinute == -1 && !progress.CastStarted) return;
        progress.Minutes = 0;
        progress.CastStarted = false;
        progress.LastObservedMinute = -1;
        this.RecordFishingProgress(workerId, progress);
    }

    public bool TrySetFishingArea(string workerId, string area, out string message)
    {
        if (!this.CanManageWorkers(out message)) return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || entry.Profession != WorkerProfession.Fisher || !WorkerFishingAreaCatalog.IsValid(area))
        { message = WorkerText.Get("message.that-fishing-area-is-not-available-for", "That fishing area is not available for this worker."); return false; }
        // Valid destinations remain browseable; the Fish assignment checks access before starting work.
        this.CancelFishing(workerId);
        entry.FishingArea = area;
        WorkerTaskPolicy.AssignTask(entry, WorkerTaskKind.Idle, Game1.Date.TotalDays);
        this.PersistRoster();
        message = WorkerText.Get("message.will-fish-at-choose-fish-to-begin", "{{displayName}} will fish at {{area}}. Choose Fish to begin.", ("displayName", entry.DisplayName), ("area", WorkerFishingAreaCatalog.Label(area)));
        return true;
    }

    public IReadOnlyList<WorkerRosterEntry> GetRosterEntries()
    {
        return this.savedWorkers.Select(entry => entry.Clone()).ToArray();
    }

    public WorkerSkillExperience GetWorkerExperience(string workerId)
        => this.GetWorkerEntry(workerId)?.Experience?.Clone() ?? new WorkerSkillExperience();

    public bool TrySetAllWorkerTestLevels(int level, out string message)
    {
        if (!this.CanManageWorkers(out message)) return false;
        if (level is not (5 or 7 or 10)) { message = WorkerText.Get("message.choose-level-5-7-or-10", "Choose level 5, 7 or 10."); return false; }
        if (this.savedWorkers.Count == 0) { message = WorkerText.Get("message.no-hired-workers-to-update", "No hired workers to update."); return false; }
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            WorkerExperiencePolicy.TrySetTestLevel(entry, level, Context.IsMainPlayer, Context.IsWorldReady);
            this.ApplyWorkerPerks(entry);
            if (this.TryGetWorker(entry.WorkerId, out NPC? worker) && worker is not null)
                worker.addedSpeed = WorkerPerkPolicy.HasMovementPerk(entry.Experience) ? worker.speed * .75f : 0;
        }
        this.PersistRoster();
        message = WorkerText.Get("message.set-all-five-skills-to-level-for", "Set all five skills to level {{level}} for {{count}} hired workers. Saved perk choices are retained; level-ten effects only apply at level ten.", ("level", level), ("count", this.savedWorkers.Count));
        return true;
    }

    public int GetActivePerk(string workerId, WorkerSkill skill)
        => this.GetWorkerEntry(workerId) is { } entry ? WorkerPerkPolicy.Active(entry, skill) : 0;

    public int GetFishingMinutes(string workerId)
        => this.GetWorkerEntry(workerId) is { } entry ? WorkerPerkPolicy.FishingMinutes(entry) : 30;

    public bool HasMovementPerk(string workerId)
        => WorkerPerkPolicy.HasMovementPerk(this.GetWorkerEntry(workerId)?.Experience);

    public WorkerStaminaState GetWorkerStamina(string workerId)
    {
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        WorkerStaminaState state = entry?.Stamina?.Clone() ?? new();
        if (Context.IsMainPlayer)
            WorkerStaminaPolicy.SynchronizeMaximum(state, WorkerPerkPolicy.MaximumStamina(entry?.Experience));
        return state;
    }

    public int GetWorkerMaxHealth(string workerId)
        => WorkerPerkPolicy.MaximumHealth(this.GetWorkerEntry(workerId)?.Experience, this.GetWorkerEntry(workerId)?.Perks);

    public void ObserveWorkerStamina(string workerId, bool recovering)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry) return;
        bool perksChanged = this.ApplyWorkerPerks(entry);
        if (WorkerStaminaPolicy.Observe(entry.Stamina, Game1.Date.TotalDays, Game1.timeOfDay, recovering && this.IsFeatureUnlocked) || perksChanged)
            this.PersistRoster();
    }

    public bool TryUseWorkerStamina(string workerId, WorkerStaminaAction action, bool spend = true)
    {
        if (!this.IsFeatureUnlocked) return false;
        if (this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry) return false;
        float before = entry.Stamina.Current;
        float maximumBefore = entry.Stamina.Maximum;
        bool resting = entry.Stamina.Resting;
        bool allowed = WorkerStaminaPolicy.TryUse(entry, action, Context.IsMainPlayer, Context.IsWorldReady, spend);
        if (entry.Stamina.Current != before || entry.Stamina.Maximum != maximumBefore || entry.Stamina.Resting != resting) this.PersistRoster();
        return allowed;
    }

    /// <summary>Only the host can change persistent skill progress.</summary>
    public bool TryAwardFarmingHarvestExperience(string workerId, bool confirmedCropChange, int itemsCollected)
    {
        if (!this.IsFeatureUnlocked) return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || !WorkerExperiencePolicy.TryAwardFarmingHarvest(entry, Context.IsMainPlayer,
                Context.IsWorldReady, confirmedCropChange, itemsCollected))
            return false;

        this.ApplyWorkerPerks(entry);
        this.PersistRoster();
        return true;
    }

    public bool TryAwardCompletedActionExperience(string workerId, WorkerExperienceAction action)
    {
        if (!this.IsFeatureUnlocked) return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || !WorkerExperiencePolicy.TryAwardCompletedAction(entry, Context.IsMainPlayer,
                Context.IsWorldReady, action))
            return false;

        this.ApplyWorkerPerks(entry);
        this.PersistRoster();
        return true;
    }

    public bool TryAwardCombatKillExperience(string workerId, int monsterExperience)
    {
        if (!this.IsFeatureUnlocked) return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || !WorkerExperiencePolicy.TryAwardCombatKill(entry, Context.IsMainPlayer,
                Context.IsWorldReady, confirmedWorkerKill: true, monsterExperience))
            return false;
        this.ApplyWorkerPerks(entry);
        this.PersistRoster();
        return true;
    }

    public WorkerTaskKind GetAssignedTask(string workerId)
    {
        return this.GetWorkerEntry(workerId)?.AssignedTask ?? WorkerTaskKind.Idle;
    }

    public int GetWorkerDailyWage(string workerId)
        => this.GetWorkerEntry(workerId)?.DailyWage ?? WorkerEmploymentTerms.DailyWage;

    public WorkerProfession GetWorkerProfession(string workerId)
    {
        return this.GetWorkerEntry(workerId)?.Profession ?? WorkerProfession.Farmer;
    }

    public string GetForageLocationName(string workerId)
    {
        return this.GetWorkerEntry(workerId)?.ForageLocationName ?? WorkerForageAreaCatalog.DefaultLocationName;
    }

    public string GetCombatArea(string workerId)
        => this.GetWorkerEntry(workerId)?.CombatArea ?? WorkerCombatAreaCatalog.Farm;

    public string GetMiningArea(string workerId)
        => this.GetWorkerEntry(workerId)?.MiningArea ?? WorkerMiningPolicy.DefaultArea;

    public bool TrySetMiningArea(string workerId, string area, out string message)
    {
        if (!this.CanManageWorkers(out message)) return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || entry.Profession != WorkerProfession.Miner || !WorkerMiningPolicy.IsValid(area))
        {
            message = WorkerText.Get("message.that-mining-area-is-not-available-for", "That mining area is not available for this worker.");
            return false;
        }
        // Selection sets Idle only. Mining assignments retain the unlock/location checks.
        entry.MiningArea = area;
        WorkerTaskPolicy.AssignTask(entry, WorkerTaskKind.Idle, Game1.Date.TotalDays);
        this.PersistRoster();
        message = WorkerText.Get("message.will-mine-in-choose-a-mining-job", "{{displayName}} will mine in {{area}}. Choose a mining job to begin.", ("displayName", entry.DisplayName), ("area", WorkerMiningPolicy.GetLabel(area)));
        return true;
    }

    public string GetExplorationArea(string workerId)
        => this.GetWorkerEntry(workerId)?.ExplorationArea ?? WorkerExplorationAreaCatalog.Mines;

    public WorkerExplorationProgress GetExplorationProgress(string workerId)
        => this.GetWorkerEntry(workerId)?.Exploration?.Clone() ?? new();

    public void RecordExplorationProgress(string workerId, WorkerExplorationProgress progress)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry)
            return;
        entry.Exploration = progress.Clone();
        this.PersistRoster();
    }

    public bool TryCompleteExploration(string workerId, WorkerExplorationProgress progress, List<WorkerExplorationLoot> loot)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry
            || !WorkerExplorationPolicy.TryQueueRun(entry, progress, loot, Game1.Date.TotalDays,
                Context.IsMainPlayer, Context.IsWorldReady, this.CanWorkerWorkToday(workerId), this.WasDefeatedToday(workerId)))
            return false;
        // Persist completion and its undelivered items together before delivery;
        // saving/reloading can't re-roll or credit the same simulated run twice.
        this.ApplyWorkerPerks(entry);
        this.PersistRoster();
        return true;
    }

    public void CancelExploration(string workerId)
    {
        WorkerExplorationProgress progress = this.GetExplorationProgress(workerId);
        if (progress.Minutes == 0 && progress.LastObservedMinute == -1)
            return;
        progress.Minutes = 0;
        progress.LastObservedMinute = -1;
        this.RecordExplorationProgress(workerId, progress);
    }

    public bool TrySetExplorationArea(string workerId, string area, out string message)
    {
        if (!this.CanManageWorkers(out message))
            return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || entry.Profession is not (WorkerProfession.CombatWorker or WorkerProfession.Miner) || !WorkerExplorationAreaCatalog.IsValid(area))
        {
            message = WorkerText.Get("message.that-exploration-area-is-not-available-for", "That exploration area is not available for this worker.");
            return false;
        }
        this.CancelExploration(workerId);
        entry.ExplorationArea = area;
        WorkerTaskPolicy.AssignTask(entry, WorkerTaskKind.Idle, Game1.Date.TotalDays);
        this.PersistRoster();
        message = WorkerText.Get("message.choose-to-begin", "{{displayName}}: {{area}}. Choose {{order}} to begin.", ("displayName", entry.DisplayName), ("area", WorkerExplorationAreaCatalog.GetLabel(area)), ("order", (entry.Profession == WorkerProfession.Miner ? WorkerText.Get("message.independent-mining", "Independent mining") : WorkerText.Get("message.explore-area", "Explore Area"))));
        return true;
    }

    public bool WasDefeatedToday(string workerId)
        => Context.IsWorldReady && this.GetWorkerEntry(workerId)?.LastDefeatedDay == Game1.Date.TotalDays;

    public void MarkDefeatedToday(string workerId)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry)
            return;
        entry.LastDefeatedDay = Game1.Date.TotalDays;
        this.PersistRoster();
    }

    public bool TrySetCombatArea(string workerId, string area, out string message)
    {
        if (!this.CanManageWorkers(out message))
            return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || entry.Profession != WorkerProfession.CombatWorker || !WorkerCombatAreaCatalog.IsValid(area))
        {
            message = WorkerText.Get("message.that-combat-area-is-not-available-for", "That combat area is not available for this worker.");
            return false;
        }
        entry.CombatArea = area;
        WorkerTaskPolicy.AssignTask(entry, WorkerTaskKind.Idle, Game1.Date.TotalDays);
        this.PersistRoster();
        message = WorkerText.Get("message.will-work-in-choose-a-new-order", "{{displayName}} will work in {{area}}. Choose a new order to begin.", ("displayName", entry.DisplayName), ("area", WorkerCombatAreaCatalog.GetLabel(area)));
        return true;
    }

    public WorkerObstacleReport? GetPendingObstacleReport(string workerId)
        => this.GetWorkerEntry(workerId)?.PendingObstacleReport?.Clone();

    public void ReportLargeObstacle(string workerId, WorkerTaskKind task, string locationName)
        => this.ReportBlockedRoute(workerId, task, locationName,
            $"I couldn't finish {WorkerTaskPolicy.GetTaskLabel(task).ToLowerInvariant()} in "
            + $"{WorkerForageAreaCatalog.GetDisplayName(locationName)}. Big trees, logs, or boulders blocked my way. Please clear a path.", "dialogue.obstacle.large");

    public void ReportBlockedRoute(string workerId, WorkerTaskKind task, string locationName)
        => this.ReportBlockedRoute(workerId, task, locationName,
            $"I couldn't finish {(task == WorkerTaskKind.Idle ? "returning home" : WorkerTaskPolicy.GetTaskLabel(task).ToLowerInvariant())} in "
            + $"{WorkerForageAreaCatalog.GetDisplayName(locationName)}. I couldn't find a clear way home. Please clear a path.", "dialogue.obstacle.home");

    private void ReportBlockedRoute(string workerId, WorkerTaskKind task, string locationName, string message, string translationKey)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry)
            return;

        if (entry.PendingObstacleReport is { } previous
            && previous.Task == task
            && string.Equals(previous.LocationName, locationName, StringComparison.OrdinalIgnoreCase))
            return;

        entry.PendingObstacleReport = new WorkerObstacleReport
        {
            Id = Guid.NewGuid().ToString("N"),
            Task = task,
            LocationName = locationName,
            Message = message,
            TranslationKey = translationKey,
        };
        this.PersistRoster();
    }

    public bool TryAcknowledgeObstacleReport(string workerId, string reportId)
    {
        if (!this.IsFeatureUnlocked || !Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not WorkerRosterEntry entry
            || !WorkerObstacleReportPolicy.MatchesAcknowledgment(entry.PendingObstacleReport, reportId))
            return false;

        entry.PendingObstacleReport = null;
        this.PersistRoster();
        return true;
    }

    public bool TrySetForageLocation(string workerId, string locationName, out string message)
    {
        if (!this.CanManageWorkers(out message))
            return false;

        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null)
        {
            message = WorkerText.Get("message.that-worker-is-no-longer-employed", "That worker is no longer employed.");
            return false;
        }

        if (entry.Profession != WorkerProfession.Forager)
        {
            message = WorkerText.Get("message.only-foragers-have-a-forage-area", "Only foragers have a forage area.");
            return false;
        }

        if (!WorkerForageAreaCatalog.IsValidLocation(locationName))
        {
            message = WorkerText.Get("message.that-area-isn-t-available-for-foraging", "That area isn't available for foraging.");
            return false;
        }

        entry.ForageLocationName = locationName;
        WorkerTaskPolicy.AssignTask(entry, WorkerTaskKind.Idle, Game1.Date.TotalDays);
        this.PersistRoster();
        message = WorkerText.Get("message.will-now-work-in-choose-a-new", "{{displayName}} will now work in {{locationName}}. Choose a new order to begin.", ("displayName", entry.DisplayName), ("locationName", WorkerForageAreaCatalog.GetDisplayName(locationName)));
        return true;
    }

    public bool TrySetAssignedTask(string workerId, WorkerTaskKind task, bool completedDailyOrder = false)
    {
        if (!this.CanManageWorkers(out _) || !Enum.IsDefined(typeof(WorkerTaskKind), task))
        {
            return false;
        }

        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null)
        {
            return false;
        }

        if (!WorkerTaskPolicy.IsTaskAllowed(entry.Profession, task))
            return false;

        WorkerTaskPolicy.AssignTask(entry, task, Game1.Date.TotalDays, completedDailyOrder && !entry.Schedule.Enabled);
        this.PersistRoster();
        return true;
    }

    public bool TrySetProfession(string workerId, WorkerProfession profession)
    {
        if (!this.CanManageWorkers(out _)) return false;
        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is null || !Enum.IsDefined(typeof(WorkerProfession), profession)) return false;
        if (entry.Profession == profession) return true;
        if (!WorkerTaskPolicy.TryChangeProfession(entry, profession, Game1.Date.TotalDays,
            Context.IsMainPlayer, Context.IsWorldReady)) return false;
        this.TraceScheduleChange(entry, "profession-change", "Clearing timetable for new profession; " + WorkerScheduleTrace.Plan(entry.Schedule));
        entry.Schedule = new();
        this.RebuildGeneratedSpriteSheet(entry);
        this.PersistRoster();
        return true;
    }

    public bool CanWorkerWorkToday(string workerId)
    {
        return this.IsFeatureUnlocked && this.GetWorkerEntry(workerId)?.LastPaidDay == Game1.Date.TotalDays;
    }

    public void SaveRoster()
    {
        this.PersistRoster();
    }

    /// <summary>Transient generated sprites must never be written into vanilla NPC save data.</summary>
    public void RemoveWorkersForSaving()
    {
        if (!Context.IsMainPlayer || this.detachedWorkers.Count > 0)
        {
            return;
        }

        foreach (WorkerRosterEntry entry in this.savedWorkers)
            this.FindWorkerById(entry.WorkerId, recoverStale: this.IsFeatureUnlocked);

        Utility.ForEachLocation(location =>
        {
            for (int i = location.characters.Count - 1; i >= 0; i--)
            {
                NPC worker = location.characters[i];
                if (this.IsManagedWorker(worker))
                {
                    this.detachedWorkers.Add((worker, location));
                    location.characters.RemoveAt(i);
                }
            }

            return true;
        }, includeGenerated: true);
    }

    public void RestoreWorkersAfterSaving()
    {
        if (!Context.IsMainPlayer || !this.IsFeatureUnlocked)
        {
            return;
        }

        foreach ((NPC worker, GameLocation location) in this.detachedWorkers)
        {
            if (this.TryGetWorkerId(worker, out string workerId) && this.GetWorkerEntry(workerId) is not null
                && this.FindWorkerById(workerId, forceDiscovery: true) is null)
            {
                if (WorkerDungeonTravelManager.IsGeneratedFloor(location) && !WorkerDungeonTravelManager.IsActiveFloor(location))
                    this.TryRecoverInactiveMineWorker(worker);
                else
                {
                    worker.currentLocation = location;
                    location.addCharacter(worker);
                }
            }
        }

        this.detachedWorkers.Clear();
    }

    public WorkerPerkDisplaySettings GetPerkDisplaySettings()
        => Context.IsMainPlayer ? GetLocalPerkDisplaySettings() : this.hostPerkDisplaySettings ?? DefaultPerkDisplaySettings;

    private static readonly WorkerPerkDisplaySettings DefaultPerkDisplaySettings = new(
        WorkerStaminaPolicy.DefaultStartingStamina * 2, WorkerWagePolicy.DefaultLevelFiveIncrease,
        WorkerWagePolicy.DefaultLevelSevenIncrease, WorkerWagePolicy.DefaultLevelTenIncrease);

    private static WorkerPerkDisplaySettings GetLocalPerkDisplaySettings()
        => new(WorkerPerkPolicy.EnduranceStamina, WorkerWagePolicy.LevelFiveIncrease,
            WorkerWagePolicy.LevelSevenIncrease, WorkerWagePolicy.LevelTenIncrease);

    public WorkerRosterSaveData GetRosterSnapshot()
    {
        return new WorkerRosterSaveData
        {
            SchemaVersion = WorkerEmploymentTerms.RosterSchemaVersion,
            NextWorkerNumber = this.nextWorkerNumber,
            HarvestDestination = null,
            Workers = this.savedWorkers.Select(entry => entry.Clone()).ToList(),
        };
    }

    public void ApplyRosterSnapshot(WorkerRosterSaveData snapshot)
    {
        if (!Context.IsWorldReady || Context.IsMainPlayer)
        {
            return;
        }

        this.hostPerkDisplaySettings = snapshot.PerkDisplaySettings;
        this.savedWorkers.Clear();
        this.savedWorkers.AddRange(this.NormalizeRosterEntries(snapshot.Workers ?? new List<WorkerRosterEntry>(), migrateEmployment: false));
        WorkerRosterMigration.ApplySharedHarvestDestination(new WorkerRosterSaveData
        {
            SchemaVersion = snapshot.SchemaVersion,
            HarvestDestination = snapshot.HarvestDestination?.Clone(),
            Workers = this.savedWorkers,
        });
        this.clientAppearanceWorkers.Clear();
        this.RebuildAllGeneratedSpriteSheets();
        this.RefreshClientAppearances();
        this.NotifyIdleTransitions();
    }

    /// <summary>Farm modData is replicated by vanilla; farmhands only rebuild local display textures.</summary>
    public void RefreshClientRoster()
    {
        if (!Context.IsWorldReady || Context.IsMainPlayer)
        {
            return;
        }

        Game1.getFarm().modData.TryGetValue(this.rosterMirrorDataKey, out string? payload);
        if (payload != this.lastMirrorPayload)
        {
            this.lastMirrorPayload = payload;
            try
            {
                WorkerRosterSaveData? snapshot = string.IsNullOrWhiteSpace(payload)
                    ? new WorkerRosterSaveData()
                    : JsonSerializer.Deserialize<WorkerRosterSaveData>(payload);
                if (snapshot is not null)
                {
                    this.ApplyRosterSnapshot(snapshot);
                }
            }
            catch (JsonException ex)
            {
                this.monitor.Log($"Could not read the host's worker roster: {ex.Message}", LogLevel.Warn);
            }
        }

        this.RefreshClientAppearances();
    }

    public NPC? EnsureConfiguredWorkerPresent(bool respawnAtSpawn = true)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.savedWorkers.Count == 0)
        {
            return null;
        }

        NPC? primaryWorker = null;
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            NPC? worker = this.EnsureWorkerPresent(entry, respawnAtSpawn);
            if (primaryWorker is null && worker is not null)
            {
                primaryWorker = worker;
            }
        }

        return primaryWorker;
    }

    public bool TryGetTestWorker(out NPC? worker)
    {
        worker = null;

        if (!Context.IsWorldReady)
        {
            return false;
        }

        string primaryWorkerId = this.savedWorkers.Count > 0
            ? this.savedWorkers[0].WorkerId
            : TestWorkerDefinition.WorkerId;
        worker = this.FindWorkerById(primaryWorkerId);
        return worker is not null;
    }

    public bool TryGetWorker(string workerId, out NPC? worker)
    {
        worker = null;

        if (!Context.IsWorldReady)
        {
            return false;
        }

        worker = this.FindWorkerById(workerId);
        if (worker is null && Context.IsMainPlayer && this.GetWorkerEntry(workerId) is WorkerRosterEntry entry)
            worker = this.EnsureWorkerPresent(entry, respawnAtSpawn: false);
        return worker is not null;
    }

    public IReadOnlyList<NPC> GetSpawnedWorkers(bool recoverStale = true, bool includeLocked = false)
    {
        if (!Context.IsWorldReady || (!includeLocked && !this.IsFeatureUnlocked) || this.savedWorkers.Count == 0)
        {
            return Array.Empty<NPC>();
        }

        List<NPC> workers = new(this.savedWorkers.Count);
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            NPC? worker = this.FindWorkerById(entry.WorkerId, recoverStale);
            if (worker is not null)
            {
                workers.Add(worker);
            }
        }

        return workers;
    }

    public bool TryGetWorkerId(NPC worker, out string workerId)
    {
        workerId = string.Empty;

        if (worker.modData.TryGetValue(this.workerIdDataKey, out string? storedWorkerId)
            && !string.IsNullOrWhiteSpace(storedWorkerId))
        {
            workerId = storedWorkerId;
            return true;
        }

        if (worker.Name == TestWorkerDefinition.InternalName)
        {
            workerId = TestWorkerDefinition.WorkerId;
            return true;
        }

        return false;
    }

    public bool TryGetWorkerReturnTarget(NPC worker, out WorkerNavigationTarget target)
    {
        WorkerNavigationTarget? firstTarget = this.GetWorkerReturnTargets(worker).FirstOrDefault();
        if (firstTarget is null)
        {
            target = new WorkerNavigationTarget(TestWorkerDefinition.LocationName, TestWorkerDefinition.SpawnTile, TestWorkerDefinition.FacingDirection);
            return false;
        }

        target = firstTarget;
        return true;
    }

    /// <summary>All return paths share the same cabin-first, reserved sleeping destination.</summary>
    public IReadOnlyList<WorkerNavigationTarget> GetWorkerReturnTargets(NPC worker, IEnumerable<WorkerNavigationTarget>? reservedIdleTargets = null)
        => this.GetRestTargets(worker, reservedIdleTargets);

    public IReadOnlyList<WorkerSummarySnapshot> GetWorkerSummaries()
    {
        if (!Context.IsWorldReady || this.savedWorkers.Count == 0)
        {
            return Array.Empty<WorkerSummarySnapshot>();
        }

        List<WorkerSummarySnapshot> summaries = new(this.savedWorkers.Count);
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            NPC? worker = this.FindWorkerById(entry.WorkerId);
            summaries.Add(new WorkerSummarySnapshot(
                entry.WorkerId,
                entry.DisplayName,
                entry.Profession,
                entry.ForageLocationName,
                entry.CombatArea,
                entry.ExplorationArea,
                entry.MiningArea,
                entry.FishingArea,
                IsConfigured: true,
                IsSpawned: worker is not null,
                CurrentLocationName: worker?.currentLocation?.NameOrUniqueName,
                CurrentTile: worker?.TilePoint));
        }

        return summaries;
    }

    public bool TryGetWorkerMenuFace(string workerId, out Texture2D? texture, out Rectangle sourceRect)
    {
        texture = null;
        sourceRect = Rectangle.Empty;

        NPC? worker = this.FindWorkerById(workerId);
        if (worker?.Sprite?.spriteTexture is not null)
        {
            texture = worker.Sprite.spriteTexture;
            sourceRect = new Rectangle(0, 0, 16, 16);
            return true;
        }

        WorkerRosterEntry? entry = this.GetWorkerEntry(workerId);
        if (entry is not null)
        {
            this.EnsureGeneratedSpriteSheet(entry);
            if (this.generatedSpriteSheets.TryGetValue(workerId, out Texture2D? spriteSheet))
            {
                texture = spriteSheet;
                sourceRect = new Rectangle(0, 0, 16, 16);
                return true;
            }
        }

        texture = Game1.content.Load<Texture2D>(TestWorkerDefinition.ShellSpriteAssetName);
        sourceRect = new Rectangle(0, 0, 16, 16);
        return true;
    }

    public void Reset()
    {
        this.pendingWageNotices.Clear();
        this.restGeometry.Clear();
        this.notices.Clear();
        this.savedWorkers.Clear();
        this.detachedWorkers.Clear();
        this.clientAppearanceWorkers.Clear();
        this.runtimeWorkers.Clear();
        this.nextStaleRecoveryTicks.Clear();
        this.lastMirrorPayload = null;
        this.hostPerkDisplaySettings = null;
        this.nextWorkerNumber = 1;
        this.DisposeAllGeneratedSpriteSheets();
    }

    private List<WorkerRosterEntry> LoadRosterEntries()
    {
        WorkerRosterSaveData? rosterData = this.helper.Data.ReadSaveData<WorkerRosterSaveData>(this.rosterSaveDataKey);
        // An explicitly empty roster wins over any stale legacy appearance so dismissed workers stay dismissed.
        if (rosterData is not null)
        {
            List<WorkerRosterEntry> entries = this.NormalizeRosterEntries(rosterData.Workers ?? new List<WorkerRosterEntry>(),
                migrateEmployment: rosterData.SchemaVersion <= 0);
            WorkerRosterMigration.ApplySharedHarvestDestination(new WorkerRosterSaveData
            {
                SchemaVersion = rosterData.SchemaVersion,
                HarvestDestination = rosterData.HarvestDestination?.Clone(),
                Workers = entries,
            });
            if (Context.IsMainPlayer)
                foreach (var entry in entries.Where(e => e.Schedule.Enabled || e.Schedule.Jobs.Count > 0))
                    this.TraceScheduleChange(entry, "loaded", WorkerScheduleTrace.Plan(entry.Schedule));
            this.nextWorkerNumber = Math.Max(Math.Max(1, rosterData.NextWorkerNumber), this.GetNextWorkerNumber(entries));
            this.helper.Data.WriteSaveData<WorkerAppearanceData>(this.legacyAppearanceSaveDataKey, null);
            return entries;
        }

        WorkerAppearanceData? legacyAppearance = this.helper.Data.ReadSaveData<WorkerAppearanceData>(this.legacyAppearanceSaveDataKey);
        if (legacyAppearance is null)
        {
            return new List<WorkerRosterEntry>();
        }

        List<WorkerRosterEntry> migratedEntries = new()
        {
            new WorkerRosterEntry
            {
                WorkerId = TestWorkerDefinition.WorkerId,
                DisplayName = TestWorkerDefinition.DisplayName,
                SpawnTileX = TestWorkerDefinition.SpawnTile.X,
                SpawnTileY = TestWorkerDefinition.SpawnTile.Y,
                Appearance = legacyAppearance.Clone(),
                LastPaidDay = Game1.Date.TotalDays,
                LastWageAttemptDay = Game1.Date.TotalDays,
            },
        };

        this.nextWorkerNumber = 2;
        this.helper.Data.WriteSaveData<WorkerAppearanceData>(this.legacyAppearanceSaveDataKey, null);
        this.monitor.Log("Migrated the legacy worker appearance into the roster; today's wages are included.", LogLevel.Info);
        return migratedEntries;
    }

    private List<WorkerRosterEntry> NormalizeRosterEntries(IEnumerable<WorkerRosterEntry> entries, bool migrateEmployment)
    {
        List<WorkerRosterEntry> normalizedEntries = new();
        HashSet<string> seenWorkerIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (WorkerRosterEntry entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            string workerId = string.IsNullOrWhiteSpace(entry.WorkerId)
                ? $"worker-recovered-{normalizedEntries.Count + 1}"
                : entry.WorkerId.Trim();
            if (!seenWorkerIds.Add(workerId))
            {
                this.monitor.Log($"Ignored duplicate worker roster ID '{workerId}'.", LogLevel.Warn);
                continue;
            }

            WorkerRosterEntry normalized = entry.Clone();
            normalized.Experience = entry.Experience?.Clone() ?? new WorkerSkillExperience();
            normalized.Stamina = entry.Stamina?.Clone() ?? new();
            normalized.WorkerId = workerId;
            normalized.DisplayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                ? $"Worker {normalizedEntries.Count + 1}"
                : entry.DisplayName.Trim();
            if (Context.IsMainPlayer)
            {
                this.ApplyWorkerPerks(normalized);
                WorkerStaminaPolicy.Observe(normalized.Stamina, Game1.Date.TotalDays, Game1.timeOfDay, recovering: false);
                // Loading establishes a fresh clock baseline; offline/menu time earns no recovery.
                normalized.Stamina.LastObservedMinute = WorkerStaminaPolicy.Minute(Game1.timeOfDay);
            }
            if (!Enum.IsDefined(typeof(WorkerTaskKind), normalized.AssignedTask))
            {
                normalized.AssignedTask = WorkerTaskKind.Idle;
            }
            if (!Enum.IsDefined(typeof(WorkerProfession), normalized.Profession))
            {
                normalized.Profession = WorkerProfession.Farmer;
            }
            if (!WorkerTaskPolicy.IsTaskAllowed(normalized.Profession, normalized.AssignedTask))
            {
                normalized.AssignedTask = WorkerTaskKind.Idle;
            }
            int savedScheduleJobs = entry.Schedule?.Jobs?.Count ?? 0;
            normalized.Schedule = WorkerSchedulePolicy.Normalize(normalized.Schedule, normalized.Profession, Game1.Date.TotalDays);
            if (Context.IsMainPlayer && savedScheduleJobs != normalized.Schedule.Jobs.Count)
                this.TraceScheduleChange(normalized, "normalized", $"savedJobs={savedScheduleJobs}; retainedJobs={normalized.Schedule.Jobs.Count}; invalid/overlapping/role-incompatible entries removed");
            WorkerTaskPolicy.NormalizeCompletedOrder(normalized, Game1.Date.TotalDays);
            if (Context.IsMainPlayer && !normalized.Schedule.Enabled)
                WorkerTaskPolicy.RestoreDailyOrder(normalized, Game1.Date.TotalDays);
            if (!WorkerForageAreaCatalog.IsValidLocation(normalized.ForageLocationName)
                && !WorkerSveIntegration.IsKnownArea(normalized.ForageLocationName))
            {
                normalized.ForageLocationName = WorkerForageAreaCatalog.DefaultLocationName;
            }
            if (!WorkerCombatAreaCatalog.IsValid(normalized.CombatArea))
                normalized.CombatArea = WorkerCombatAreaCatalog.Farm;
            if (!WorkerMiningPolicy.IsValid(normalized.MiningArea))
                normalized.MiningArea = WorkerMiningPolicy.DefaultArea;
            if (!WorkerExplorationAreaCatalog.IsValid(normalized.ExplorationArea))
                normalized.ExplorationArea = WorkerExplorationAreaCatalog.Mines;
            normalized.Exploration ??= new();
            if (!WorkerFishingAreaCatalog.IsKnown(normalized.FishingArea)) normalized.FishingArea = WorkerFishingAreaCatalog.Forest;
            normalized.Fishing ??= new();
            WorkerFishingPolicy.Normalize(normalized.Fishing, Game1.Date.TotalDays);
            WorkerExplorationPolicy.TagLegacyPendingLoot(normalized.Exploration, normalized.ExplorationArea);
            normalized.Exploration.Day = Math.Clamp(normalized.Exploration.Day, -1, Game1.Date.TotalDays);
            normalized.Exploration.Minutes = Math.Clamp(normalized.Exploration.Minutes, 0, 960);
            normalized.Exploration.LastObservedMinute = normalized.Exploration.LastObservedMinute is >= 360 and <= 1320
                ? normalized.Exploration.LastObservedMinute : -1;
            normalized.Exploration.CompletedRuns = Math.Clamp(normalized.Exploration.CompletedRuns, 0, WorkerExplorationPolicy.MaximumRunsPerDay);
            normalized.LastDefeatedDay = Math.Clamp(normalized.LastDefeatedDay, -1, Game1.Date.TotalDays);
            normalized.LastInjuredDay = Math.Clamp(normalized.LastInjuredDay, -1, Game1.Date.TotalDays);

            // Host perk synchronization derives the rate; clients retain the mirrored host contract.
            normalized.DailyWage = Math.Max(0, normalized.DailyWage);
            if (migrateEmployment)
            {
                normalized.LastPaidDay = Game1.Date.TotalDays;
                normalized.LastWageAttemptDay = Game1.Date.TotalDays;
            }
            else
            {
                normalized.LastPaidDay = Math.Clamp(normalized.LastPaidDay, -1, Game1.Date.TotalDays);
                normalized.LastWageAttemptDay = Math.Clamp(normalized.LastWageAttemptDay, -1, Game1.Date.TotalDays);
            }

            normalizedEntries.Add(normalized);
        }

        return normalizedEntries;
    }

    public void ObserveRuntimeIdle(string workerId, bool idle)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not { } entry) return;
        if (this.notices.ObserveRuntime(workerId, idle))
            Game1.addHUDMessage(new HUDMessage(WorkerText.Get("message.has-gone-idle", "{{displayName}} has gone idle.", ("displayName", entry.DisplayName)), 3500f) { noIcon = true });
    }

    private void NotifyIdleTransitions()
    {
        this.notices.Retain(this.savedWorkers.Select(entry => entry.WorkerId));
        foreach (var entry in this.savedWorkers)
            if (this.notices.Observe(entry.WorkerId, entry.AssignedTask))
                Game1.addHUDMessage(new HUDMessage(WorkerText.Get("message.has-gone-idle", "{{displayName}} has gone idle.", ("displayName", entry.DisplayName)), 3500f) { noIcon = true });
    }

    private void PersistRoster()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
        {
            return;
        }

        this.NotifyIdleTransitions();
        WorkerRosterSaveData saveData = this.GetRosterSnapshot();
        this.helper.Data.WriteSaveData(this.rosterSaveDataKey, saveData);
        saveData.PerkDisplaySettings = GetLocalPerkDisplaySettings();
        string payload = JsonSerializer.Serialize(saveData);
        Game1.getFarm().modData[this.rosterMirrorDataKey] = payload;
    }

    private bool CanManageWorkers(out string message)
    {
        if (!Context.IsWorldReady)
        {
            message = WorkerText.Get("message.load-a-save-before-managing-workers", "Load a save before managing workers.");
            return false;
        }

        if (!Context.IsMainPlayer)
        {
            message = WorkerText.Get("message.only-the-farm-host-can-hire-pay", "Only the farm host can hire, pay, dismiss, assign, or choose worker storage.");
            return false;
        }

        if (!this.IsFeatureUnlocked)
        {
            message = WorkerUnlockPolicy.LockedMessage;
            return false;
        }
        message = string.Empty;
        return true;
    }

    private void RefreshClientAppearances()
    {
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            NPC? worker = this.FindWorkerById(entry.WorkerId);
            if (worker is null || (this.clientAppearanceWorkers.TryGetValue(entry.WorkerId, out NPC? previous) && previous == worker
                && this.generatedSpriteSheets.TryGetValue(entry.WorkerId, out Texture2D? expected) && worker.Sprite?.spriteTexture == expected
                && this.generatedPortraits.TryGetValue(entry.WorkerId, out Texture2D? portrait) && worker.Portrait == portrait))
            {
                continue;
            }

            this.EnsureGeneratedSpriteSheet(entry);
            this.ApplyLocalWorkerTexture(worker, entry.WorkerId);
            this.clientAppearanceWorkers[entry.WorkerId] = worker;
        }
    }

    private NPC? EnsureWorkerPresent(WorkerRosterEntry entry, bool respawnAtSpawn)
    {
        if (!this.IsFeatureUnlocked || this.detachedWorkers.Any(item => this.IsManagedWorker(item.Worker, entry.WorkerId))) return null;
        GameLocation? targetLocation = Game1.getLocationFromName(TestWorkerDefinition.LocationName);
        if (targetLocation is null)
        {
            this.monitor.Log($"Could not find worker location '{TestWorkerDefinition.LocationName}'.", LogLevel.Warn);
            return null;
        }

        this.EnsureGeneratedSpriteSheet(entry);

        Point spawnTile = new(entry.SpawnTileX, entry.SpawnTileY);
        NPC? worker = this.FindWorkerById(entry.WorkerId, forceDiscovery: true);
        HashSet<Point> reachable = this.GetReachableHomeTiles(targetLocation);
        if (!reachable.Contains(spawnTile) || !this.IsSpawnTileAvailable(targetLocation, spawnTile.ToVector2(), worker))
        {
            if (!this.TryFindNextAvailableSpawnTile(targetLocation, entry.WorkerId, out Point replacement, worker))
            {
                this.monitor.Log($"No exit-connected farmhouse floor is available for {entry.DisplayName}; clear space near the entrance.", LogLevel.Trace);
                return worker;
            }
            spawnTile = replacement;
            entry.SpawnTileX = replacement.X;
            entry.SpawnTileY = replacement.Y;
            this.PersistRoster();
        }
        if (worker is null)
        {
            worker = this.CreateWorkerShell(entry, targetLocation, spawnTile.ToVector2());
            targetLocation.addCharacter(worker);
            this.runtimeWorkers[entry.WorkerId] = worker;
            return worker;
        }

        bool strandedAtHome = worker.currentLocation == targetLocation && !reachable.Contains(worker.TilePoint);
        if (!respawnAtSpawn && !strandedAtHome)
            return worker;
        if (strandedAtHome)
            this.monitor.Log($"Recovered {entry.DisplayName} from invalid farmhouse tile {worker.TilePoint} to {spawnTile}.", LogLevel.Info);

        if (worker.currentLocation != targetLocation)
        {
            worker.currentLocation?.characters.Remove(worker);
            if (!targetLocation.characters.Contains(worker))
            {
                targetLocation.addCharacter(worker);
            }
        }

        this.ApplyWorkerShellState(worker, entry, targetLocation, spawnTile.ToVector2());
        return worker;
    }

    private NPC CreateWorkerShell(WorkerRosterEntry entry, GameLocation location, Vector2 spawnTile)
    {
        Texture2D portrait = this.GetWorkerPortrait(entry.WorkerId);
        NPC worker = new(
            this.CreateWorkerSprite(entry.WorkerId),
            spawnTile * Game1.tileSize,
            location.NameOrUniqueName,
            TestWorkerDefinition.FacingDirection,
            this.GetInternalName(entry.WorkerId),
            portrait,
            eventActor: false);

        this.ApplyWorkerShellState(worker, entry, location, spawnTile);
        return worker;
    }

    private void ApplyWorkerShellState(NPC worker, WorkerRosterEntry entry, GameLocation location, Vector2 spawnTile)
    {
        this.ApplyWorkerIdentity(worker, entry);

        worker.currentLocation = location;
        worker.DefaultMap = location.NameOrUniqueName;
        worker.DefaultPosition = spawnTile * Game1.tileSize;
        worker.DefaultFacingDirection = TestWorkerDefinition.FacingDirection;
        worker.followSchedule = false;
        worker.ignoreScheduleToday = true;
        worker.willDestroyObjectsUnderfoot = false;
        worker.IsInvisible = false;
        worker.EventActor = false;
        worker.controller = null;
        worker.temporaryController = null;
        worker.Halt();

        worker.Position = spawnTile * Game1.tileSize;

        worker.FacingDirection = TestWorkerDefinition.FacingDirection;
        worker.Sprite?.faceDirection(TestWorkerDefinition.FacingDirection);
    }

    private void ApplyWorkerIdentity(NPC worker, WorkerRosterEntry entry)
    {
        worker.Name = this.GetInternalName(entry.WorkerId);
        worker.displayName = entry.DisplayName;
        worker.SimpleNonVillagerNPC = true;
        worker.Sprite = this.CreateWorkerSprite(entry.WorkerId);
        worker.Portrait = this.GetWorkerPortrait(entry.WorkerId);
        worker.modData[this.workerIdDataKey] = entry.WorkerId;

        if (worker.Sprite is not null)
        {
            worker.Sprite.SpriteHeight = 32;
            worker.Sprite.UpdateSourceRect();
        }
    }

    private NPC? FindWorkerById(string workerId, bool recoverStale = true, bool forceDiscovery = false)
    {
        NPC? found = this.runtimeWorkers.Find(workerId, Game1.ticks,
            npc => this.IsManagedWorker(npc, workerId)
                && !this.detachedWorkers.Any(item => item.Worker == npc)
                && npc.currentLocation?.characters.Contains(npc) == true
                && (!WorkerDungeonTravelManager.IsGeneratedFloor(npc.currentLocation)
                    || WorkerDungeonTravelManager.IsActiveFloor(npc.currentLocation)),
            this.DiscoverWorkerShells, forceDiscovery);
        if (found is not null) return found;

        if (!Context.IsMainPlayer || !this.runtimeWorkers.TryGetValue(workerId, out NPC? cached)
            || cached is null || !this.IsManagedWorker(cached, workerId)
            || this.detachedWorkers.Any(item => item.Worker == cached))
            return null;

        // Generated floors are discarded after the farmer leaves. Keep the same
        // NPC shell and move it back into the live world before it can disappear
        // from menu commands or cause a duplicate shell to be created.
        bool onGeneratedFloor = WorkerDungeonTravelManager.IsGeneratedFloor(cached.currentLocation);
        bool floorIsActive = WorkerDungeonTravelManager.IsActiveFloor(cached.currentLocation);
        bool attachedToLocation = cached.currentLocation?.characters.Contains(cached) == true;
        if (recoverStale && WorkerShellLifecyclePolicy.ShouldRecoverCachedWorker(onGeneratedFloor, floorIsActive, attachedToLocation)
            && (!this.nextStaleRecoveryTicks.TryGetValue(workerId, out int nextRecovery) || Game1.ticks >= nextRecovery))
        {
            this.nextStaleRecoveryTicks[workerId] = Game1.ticks + 60;
            // A replacement shell may have arrived during the discovery cooldown.
            // Look for it before reviving an old reference, preventing duplicate workers.
            NPC? replacement = this.runtimeWorkers.Find(workerId, Game1.ticks,
                npc => this.IsManagedWorker(npc, workerId)
                    && !this.detachedWorkers.Any(item => item.Worker == npc)
                    && npc.currentLocation?.characters.Contains(npc) == true
                    && (!WorkerDungeonTravelManager.IsGeneratedFloor(npc.currentLocation)
                        || WorkerDungeonTravelManager.IsActiveFloor(npc.currentLocation)),
                this.DiscoverWorkerShells, forceDiscovery: true);
            if (replacement is not null) return replacement;
            this.TryRecoverInactiveMineWorker(cached);
        }
        return cached;
    }

    private IEnumerable<KeyValuePair<string, NPC>> DiscoverWorkerShells()
    {
        List<KeyValuePair<string, NPC>> found = new();
        Utility.ForEachLocation(location =>
        {
            foreach (NPC npc in location.characters)
                if (this.TryGetWorkerId(npc, out string id)) found.Add(new(id, npc));
            return true;
        }, includeGenerated: true);
        return found;
    }

    private bool TryRecoverInactiveMineWorker(NPC worker)
    {
        WorkerNavigationTarget? home = this.GetWorkerReturnTargets(worker).FirstOrDefault();
        if (home is null)
            return false;
        worker.controller = null;
        worker.temporaryController = null;
        worker.Halt();
        try
        {
            Game1.warpCharacter(worker, home.LocationName, home.Tile);
            this.monitor.Log($"Recovered {worker.displayName} from an unloaded mine floor at home.", LogLevel.Info);
            return true;
        }
        catch (Exception ex)
        {
            this.monitor.Log($"Could not recover {worker.displayName} from an unloaded mine floor: {ex.Message}", LogLevel.Warn);
            return false;
        }
    }

    private bool IsManagedWorker(NPC npc, string? workerId = null)
    {
        if (npc.modData.TryGetValue(this.workerIdDataKey, out string? storedWorkerId) && !string.IsNullOrWhiteSpace(storedWorkerId))
        {
            return workerId is null || string.Equals(storedWorkerId, workerId, StringComparison.OrdinalIgnoreCase);
        }

        return npc.Name == TestWorkerDefinition.InternalName
            && (workerId is null || string.Equals(workerId, TestWorkerDefinition.WorkerId, StringComparison.OrdinalIgnoreCase));
    }

    private bool RemoveAllWorkerShells()
    {
        return this.RemoveWorkerShells(workerId: null);
    }

    private bool RemoveWorkerShells(string? workerId)
    {
        bool removedAny = false;
        Utility.ForEachLocation(location =>
        {
            for (int i = location.characters.Count - 1; i >= 0; i--)
            {
                NPC worker = location.characters[i];
                if (!this.IsManagedWorker(worker, workerId))
                {
                    continue;
                }

                worker.controller = null;
                worker.temporaryController = null;
                worker.Halt();
                location.characters.RemoveAt(i);
                removedAny = true;
            }

            return true;
        }, includeGenerated: true);
        if (workerId is null)
        {
            this.runtimeWorkers.Clear();
            this.nextStaleRecoveryTicks.Clear();
        }
        else
        {
            this.runtimeWorkers.Remove(workerId);
            this.nextStaleRecoveryTicks.Remove(workerId);
        }
        return removedAny;
    }

    private void RemoveOrphanedWorkerShells()
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        Utility.ForEachLocation(location =>
        {
            for (int i = location.characters.Count - 1; i >= 0; i--)
            {
                NPC worker = location.characters[i];
                if (!this.TryGetWorkerId(worker, out string id))
                {
                    continue;
                }

                if (this.GetWorkerEntry(id) is null || !seen.Add(id))
                {
                    worker.controller = null;
                    worker.temporaryController = null;
                    worker.Halt();
                    location.characters.RemoveAt(i);
                }
            }

            return true;
        }, includeGenerated: true);
    }

    private AnimatedSprite CreateWorkerSprite(string workerId)
    {
        if (!this.generatedSpriteSheets.TryGetValue(workerId, out Texture2D? spriteSheet))
        {
            return new AnimatedSprite(TestWorkerDefinition.ShellSpriteAssetName, 0, 16, 32);
        }

        // Replicate a real asset name; generated texture data is rebuilt locally on each peer.
        AnimatedSprite sprite = new(TestWorkerDefinition.ShellSpriteAssetName, 0, 16, 32)
        {
            SpriteWidth = 16,
            SpriteHeight = 32,
            framesPerAnimation = 4,
            spriteTexture = spriteSheet,
            overrideTextureName = $"{TestWorkerDefinition.InternalName}.{workerId}.GeneratedSheet",
            loadedTexture = $"{TestWorkerDefinition.InternalName}.{workerId}.GeneratedSheet",
            textureUsesFlippedRightForLeft = false,
        };

        sprite.CurrentFrame = 0;
        return sprite;
    }

    private Texture2D GetWorkerPortrait(string workerId)
        => this.generatedPortraits.TryGetValue(workerId, out Texture2D? portrait)
            ? portrait
            : Game1.content.Load<Texture2D>(TestWorkerDefinition.ShellPortraitAssetName);

    private void EnsureGeneratedSpriteSheet(WorkerRosterEntry entry)
    {
        if (!this.generatedSpriteSheets.ContainsKey(entry.WorkerId))
        {
            this.RebuildGeneratedSpriteSheet(entry);
        }
    }

    private void RebuildAllGeneratedSpriteSheets()
    {
        if (!Context.IsWorldReady)
        {
            return;
        }

        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            this.RebuildGeneratedSpriteSheet(entry);
        }

        foreach (string obsoleteId in this.generatedSpriteSheets.Keys.Where(id => this.GetWorkerEntry(id) is null).ToArray())
        {
            this.DisposeGeneratedSpriteSheet(obsoleteId);
        }
    }

    private void RebuildGeneratedSpriteSheet(WorkerRosterEntry entry)
    {
        if (!Context.IsWorldReady)
        {
            this.DisposeGeneratedSpriteSheet(entry.WorkerId);
            return;
        }

        Texture2D? newSheet = null;
        Texture2D newPortrait;
        try
        {
            newSheet = this.spriteSheetBuilder.BuildSheet(entry.Appearance);
            newPortrait = this.spriteSheetBuilder.BuildPortrait(newSheet, entry.Profession);
        }
        catch (Exception ex)
        {
            newSheet?.Dispose();
            this.monitor.Log($"Failed to rebuild the generated sprite sheet for {entry.DisplayName}: {ex.Message}", LogLevel.Warn);
            return;
        }

        Texture2D? previousSheet = null;
        if (this.generatedSpriteSheets.TryGetValue(entry.WorkerId, out Texture2D? existingSheet))
        {
            previousSheet = existingSheet;
        }

        this.generatedPortraits.TryGetValue(entry.WorkerId, out Texture2D? previousPortrait);

        this.generatedSpriteSheets[entry.WorkerId] = newSheet;
        this.generatedPortraits[entry.WorkerId] = newPortrait;

        NPC? existingWorker = this.FindWorkerById(entry.WorkerId);
        if (existingWorker is not null)
        {
            if (Context.IsMainPlayer)
            {
                int currentFrame = existingWorker.Sprite?.CurrentFrame ?? 0;
                existingWorker.Sprite = this.CreateWorkerSprite(entry.WorkerId);
                existingWorker.Sprite.CurrentFrame = currentFrame;
                existingWorker.Portrait = newPortrait;
            }
            else
            {
                this.ApplyLocalWorkerTexture(existingWorker, entry.WorkerId);
            }
        }

        previousSheet?.Dispose();
        previousPortrait?.Dispose();
    }

    private void DisposeAllGeneratedSpriteSheets()
    {
        foreach (Texture2D texture in this.generatedSpriteSheets.Values)
        {
            texture.Dispose();
        }

        this.generatedSpriteSheets.Clear();
        foreach (Texture2D portrait in this.generatedPortraits.Values)
        {
            portrait.Dispose();
        }

        this.generatedPortraits.Clear();
    }

    private void DisposeGeneratedSpriteSheet(string workerId)
    {
        if (this.generatedPortraits.Remove(workerId, out Texture2D? portrait))
        {
            NPC? portraitWorker = Context.IsWorldReady ? this.FindWorkerById(workerId) : null;
            if (portraitWorker?.Portrait == portrait)
                portraitWorker.Portrait = Game1.content.Load<Texture2D>(TestWorkerDefinition.ShellPortraitAssetName);
            portrait.Dispose();
        }

        if (!this.generatedSpriteSheets.Remove(workerId, out Texture2D? texture))
        {
            return;
        }

        // A farmhand may receive the roster removal before the corresponding character removal.
        // Keep that briefly visible NPC on a valid local fallback until vanilla replication removes it.
        NPC? worker = Context.IsWorldReady ? this.FindWorkerById(workerId) : null;
        if (worker?.Sprite is not null && worker.Sprite.spriteTexture == texture)
        {
            worker.Sprite.overrideTextureName = TestWorkerDefinition.ShellSpriteAssetName;
            worker.Sprite.loadedTexture = TestWorkerDefinition.ShellSpriteAssetName;
            worker.Sprite.spriteTexture = Game1.content.Load<Texture2D>(TestWorkerDefinition.ShellSpriteAssetName);
            worker.Sprite.UpdateSourceRect();
        }

        texture.Dispose();
    }

    private WorkerRosterEntry? GetWorkerEntry(string workerId)
    {
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            if (string.Equals(entry.WorkerId, workerId, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    private void ApplyLocalWorkerTexture(NPC worker, string workerId)
    {
        if (worker.Sprite is null || !this.generatedSpriteSheets.TryGetValue(workerId, out Texture2D? sheet))
        {
            return;
        }

        // These fields are local-only. Never replace the host-owned NetRef Sprite on a farmhand.
        worker.Sprite.overrideTextureName = $"{TestWorkerDefinition.InternalName}.{workerId}.GeneratedSheet";
        worker.Sprite.loadedTexture = worker.Sprite.overrideTextureName;
        worker.Sprite.spriteTexture = sheet;
        worker.Sprite.textureUsesFlippedRightForLeft = false;
        worker.Sprite.UpdateSourceRect();
        worker.Portrait = this.GetWorkerPortrait(workerId);
    }

    private int GetNextWorkerNumber(IEnumerable<WorkerRosterEntry> entries)
    {
        int next = 1;
        foreach (WorkerRosterEntry entry in entries)
        {
            if (entry.WorkerId == TestWorkerDefinition.WorkerId)
            {
                next = Math.Max(next, 2);
            }
            else if (entry.WorkerId.StartsWith("worker-", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(entry.WorkerId.AsSpan("worker-".Length), out int number)
                && number > 0 && number < int.MaxValue)
            {
                next = Math.Max(next, number + 1);
            }
        }

        return Math.Max(next, entries.Count() + 1);
    }

    private string GetInternalName(string workerId)
    {
        return workerId == TestWorkerDefinition.WorkerId
            ? TestWorkerDefinition.InternalName
            : $"{TestWorkerDefinition.InternalName}.{workerId}";
    }

    private bool TryFindNextAvailableSpawnTile(GameLocation location, string? reservedWorkerId, out Point spawnTile, NPC? workerToIgnore = null)
    {
        HashSet<Point> reservedTiles = new();
        foreach (WorkerRosterEntry entry in this.savedWorkers)
        {
            if (reservedWorkerId is not null && string.Equals(entry.WorkerId, reservedWorkerId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            reservedTiles.Add(new Point(entry.SpawnTileX, entry.SpawnTileY));
        }

        Point origin = location is FarmHouse house ? house.getEntryLocation() : Point.Zero;
        foreach (Point candidate in this.GetReachableHomeTiles(location)
            .OrderBy(tile => Math.Abs(tile.X - origin.X) + Math.Abs(tile.Y - origin.Y))
            .ThenBy(tile => tile.Y).ThenBy(tile => tile.X))
        {
            if (reservedTiles.Contains(candidate))
            {
                continue;
            }

            if (this.IsSpawnTileAvailable(location, candidate.ToVector2(), workerToIgnore))
            {
                spawnTile = candidate;
                return true;
            }
        }

        spawnTile = Point.Zero;
        return false;
    }

    private HashSet<Point> GetFarmhouseEntranceTiles(GameLocation farmhouse, NPC worker)
    {
        HashSet<Point> entranceTiles = new();

        foreach (Warp warp in farmhouse.warps)
        {
            this.AddEntranceArea(entranceTiles, new Point(warp.X, warp.Y));
        }

        try
        {
            Point farmExit = farmhouse.getWarpPointTo("Farm", worker);
            if (farmExit != Point.Zero)
            {
                this.AddEntranceArea(entranceTiles, farmExit);
            }

            if (farmhouse.map is not null && farmhouse.map.Layers.Count > 0)
            {
                xTile.Layers.Layer mapLayer = farmhouse.map.Layers[0];
                for (int x = 0; x < mapLayer.LayerWidth; x++)
                {
                    for (int y = 0; y < mapLayer.LayerHeight; y++)
                    {
                        if (farmhouse.getWarpFromDoor(new Point(x, y), worker) is not null)
                        {
                            this.AddEntranceArea(entranceTiles, new Point(x, y));
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            this.monitor.Log($"Could not inspect the farmhouse exit while selecting a worker idle tile: {ex.Message}", LogLevel.Trace);
        }

        return entranceTiles;
    }

    private void AddEntranceArea(HashSet<Point> entranceTiles, Point entrance)
    {
        entranceTiles.Add(entrance);
        foreach (Point offset in new[]
        {
            new Point(0, -1),
            new Point(0, 1),
            new Point(-1, 0),
            new Point(1, 0),
        })
        {
            entranceTiles.Add(new Point(entrance.X + offset.X, entrance.Y + offset.Y));
        }
    }

    /// <summary>Use the active layout's entrance, including upgrade and custom EntryLocation changes.</summary>
    private HashSet<Point> GetReachableHomeTiles(GameLocation location)
    {
        if (location is not FarmHouse house || location.map?.GetLayer("Back") is not { } back)
            return new();
        return WorkerHomePlacementPolicy.Reachable(back.LayerWidth, back.LayerHeight, house.getEntryLocation(),
            tile => this.IsHomeFloorClear(location, tile));
    }

    private bool IsHomeFloorClear(GameLocation location, Point tile)
    {
        var back = location.map?.GetLayer("Back");
        // Native passability accepts empty Back tiles: bounds/collision alone allow the void.
        return back is not null && tile.X >= 0 && tile.Y >= 0 && tile.X < back.LayerWidth && tile.Y < back.LayerHeight
            && back.Tiles[tile.X, tile.Y] is not null
            && !location.IsTileBlockedBy(tile.ToVector2(), CollisionMask.All & ~(CollisionMask.Characters | CollisionMask.Farmers),
                CollisionMask.All & ~CollisionMask.Farmers, useFarmerTile: true);
    }

    private bool IsSpawnTileAvailable(GameLocation location, Vector2 spawnTile, NPC? workerToIgnore)
    {
        if (!this.IsHomeFloorClear(location, spawnTile.ToPoint()))
            return false;
        Point tile = spawnTile.ToPoint();
        if (location is FarmHouse house
            && (Math.Abs(tile.X - house.getEntryLocation().X) + Math.Abs(tile.Y - house.getEntryLocation().Y) <= 1
                || location.warps.Any(warp => Math.Abs(warp.X - tile.X) + Math.Abs(warp.Y - tile.Y) <= 1)
                || location.doesTileHaveProperty(tile.X, tile.Y, "TouchAction", "Back") is not null))
        {
            return false;
        }

        Rectangle tileBounds = new((int)spawnTile.X * Game1.tileSize, (int)spawnTile.Y * Game1.tileSize, Game1.tileSize, Game1.tileSize);
        if (location.farmers.Any(farmer => farmer.GetBoundingBox().Intersects(tileBounds)))
            return false;
        foreach (NPC occupant in location.characters)
        {
            if (occupant != workerToIgnore && !occupant.IsInvisible && occupant.GetBoundingBox().Intersects(tileBounds))
            {
                return false;
            }
        }

        return true;
    }
}
