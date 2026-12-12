# Hire Skilled Helpers — repository context

## Goal and scope
- Stardew Valley 1.6 / SMAPI mod in C#, targeting .NET 6; entry DLL is `HireSkilledHelpers.dll`.
- Build hirable NPC workers who visibly travel to assigned jobs and perform real farm work.
- Read `Plan.txt` for milestone status and `TESTING.md` for the current manual checks.
- Keep this file concise. Update facts when architecture or commands change; avoid task transcripts.

## Read only what the task needs
- `ModEntry.cs`: event wiring, console commands, lifecycle.
- `Workers/WorkerShellManager.cs`: roster, spawning, identity, persistence and hiring.
- `Workers/WorkerBehaviorManager.cs`: task selection and execution; `WorkerNavigationManager.cs`: routes/recovery.
- `Workers/Jobs/WorkerMiningPolicy.cs` and `WorkerMiningAreaCatalog.cs`: Miner areas/jobs, mineral node selection, quarry bounds, access gates and vanilla ladder/shaft detection. Physical mining shares the object-work/drop pipeline. `Workers/Navigation/WorkerDungeonTravelManager.cs`: shared Combat/Miner entrance staging, active-floor following and safe landing geometry (including Volcano lava).
- Independent mining uses the shared expedition manager with task MiningExpedition (14), saved ExplorationArea/progress and IsMining-tagged pending rewards. WorkerMiningLootCatalog owns mining-only hourly rates by host deepestMineLevel and shared daily luck; Fighter loot keeps its own allowlist. Never strip mining provenance on clone/save or mix reward types.
- `Workers/Combat/WorkerCombatManager.cs`: physical Slay monsters; `WorkerExplorationManager.cs` and `WorkerExplorationPolicy.cs`: entrance-only Explore Area simulation/timing; `WorkerExplorationLootCatalog.cs`: source-backed hourly loot tiers and gates. `WorkerExplorationProgress` persists progress and pending loot; delivery uses each worker's saved chest or shipping fallback (schema 4).
- `Workers/Compatibility/WorkerSveIntegration.cs` detects the optional SVE content pack and exposes Forest West/Shearwater Bridge only when available. `Workers/Fishing/WorkerLocationFishing.cs` reads live location/fish assets for farms and SVE, using worker skill and host story progress; it never invokes player fishing callbacks. `WorkerFishDataRequirements` owns rod-fish parsing/gates/chance. Preserve saved optional destinations and undeliverable SVE catches when content is absent. `Tests/SveChecks` covers the adapter and farm pools with game-service fixtures. Farm uses reachable-shore BFS (`WorkerFishingShoreSearch`), favors configured fish pools over trash ponds, excludes building Fish Ponds, and reports no accessible spot in the menu. LOCATION_FISH inheritance and FarmFishLocationOverride are bounded and callback-free; validated custom catches retain a saved IsLiveDataCatch marker.
- `Workers/Fishing/WorkerFishingManager.cs`, `WorkerFishingPolicy.cs`, and `WorkerFishingCatchCatalog.cs`: midnight shore simulation, callback-free cast visuals, source-backed species gates/probabilities and saved pending catches; `WorkerFishingAreaCatalog.cs` validates destination areas.
- `Workers/UI/WorkerControlMenu*.cs`: management UI and input; `WorkerCustomizationManager.cs`: appearance workflow.
- `Workers/Appearance/WorkerWorkAnimationManager.cs` and `WorkerWorkAnimationPolicy.cs`: transient Farmer/Forager tool and gathering poses, host impact callbacks, and client visuals. Work motions retain a captured target-relative facing and never execute actions in draw hooks. WorkerChopEffectScope/WorkerChopEffectPatch replace only the two cosmetic Debris allocations in Tree.performToolAction with a scoped coordinate-correcting factory (do not rely on constructor hooks/inlining); preserve tool.lastUser/drop ownership, collectible debris and real farmer state.
- `Workers/WorkerAppearance*.cs`, `WorkerSpriteSheetBuilder.cs`: farmer appearance and NPC sprite generation.
- Search `Workers/` first. `SMAPI/` and `StardewValleyDecompiled/` are ignored local reference sources, not mod code.
- Inspect only the specific reference API needed; do not recursively dump decompiled source or generated output.

## Invariants
- Branding/project/assembly/install folder use Hire Skilled Helpers / HireSkilledHelpers. The standalone manifest UniqueID is `Cleanpup.HireSkilledHelpers`. WorkerSaveMigration copies legacy SMAPI save entries on host load without overwriting current entries. Keep internal saved/mod-data keys, native permit event ID and public dialogue asset path stable for existing farms and integrations.
- `WorkerAccessManager` owns the saved per-farm mayor permit and host-mirrored feature access. `WorkerUnlockPolicy` gates the whole mod until Lewis's standalone native visit from Spring 8 year 1 (catch-up supported), or the host's `BypassWorkerUnlockEvent` config/optional GMCM toggle. Date/start alone never grants permission; native completion/skip plus finished scene cleanup does. Turning bypass off cannot revoke a completed permit. Clients ignore their own bypass and use the host mirror. Locked crews retain roster/orders/XP/perks/storage/pending loot, with no spawning, jobs or wages.
- `WorkerPermitEventManager` owns the independent event/script, clear actor staging, native skip/end and queued `workerpermit` early/replay command (alias `workers permit`). Do not replace vanilla events or move real Lewis. Explicit visits still require host on Farm, safe/free player and no festival/event/menu/fade/tool/warp; leaving Farm or title cancels a pending command.
- Host owns hiring, wages, tasks, movement, crop changes and save writes. Clients only observe mirrored state.
- Guard game access with `Context.IsWorldReady`; stop work during menus, events and inactive game time.
- Save worker identity, appearance and assignments in mod data; rebuild temporary runtime state from the live world.
- Never serialize generated textures or path controllers; clean up transient workers and textures on lifecycle boundaries.
- Never overwrite player objects, destroy obstacles, or teleport to a job to hide a failed route.
- Explore Area explicitly teleports to a safe permanent dungeon entrance, simulates rewards there, and never enters generated floors. Keep its destination/timing separate from physical combat. Simulate monster loot and Combat XP only; ore/coal require monster provenance and stone is always excluded (real stone drops stay in the world). Mines target ~80% core / 20% extra item units; rare rolls remain independent and tiny. Preserve permitted pending loot on cancellation/dismissal.
- Revalidate a crop at execution, reserve jobs across workers, and recover from blocked/invalid destinations. Crop selection uses resumable WorkerCropRouteSearch: at most 32 expansions per worker and 128 across the crew/update, with a shared 2 ms scheduling cutoff. Keep pending searches distinct from completed jobs; reserve crops and standing tiles, reuse the found local route, and send blocked crop routes back through the bounded planner. WorkerReferenceCache validates identity/attachment/generated-floor activity, batches discovery and throttles misses; forced discovery precedes shell creation/recovery. Behavior and animation consumers share one worker snapshot per update.
- Preserve harvested items and vanilla crop/regrowth rules. Never silently discard produce.
- Use existing NPC/game APIs where practical and keep policy, movement, persistence and UI separate.
- Storage choices belong to each worker, including combat/exploration/dismissal delivery; schema 4 migrates shared choices from older and combat schema-3 saves.
- Host config sets starting stamina (default 270), base daily wage (100g), and perk raises (400/500/1000g). GMCM economy controls are title-screen-only; in-game Reset preserves them. Endurance doubles configured stamina. WorkerPerkDisplaySettings travels in the host roster mirror so farmhand perk descriptions and cost labels use host settings.
- `WorkerStaminaPolicy` owns the default 270-point pool, vanilla uncharged tool/cast costs using worker skill levels, and idle recovery. Charge validated tool impacts (each hit), not windups/draw hooks; swords, scythes, harvesting and picking up forage/loose gems are free. Fishing saves its charged cast flag with progress. Save/mirror stamina per worker; only the host may spend or recover it. Exhausted workers keep their assignment and resume after resting; menu/event time cannot recover energy.
- `WorkerPerkPolicy` derives automatic level-five Endurance (any noncombat work skill, 540 stamina once) and Vitality (Combat, 200 HP) from worker XP. Preserve remaining fractions on unlock/reload and use worker maxima in recovery, contact damage, saves and displays. Fighter is the display label; keep the CombatWorker saved enum stable.
- `WorkerPerkChoices` saves one optional level-ten choice per skill; `WorkerPerkPolicy` gates effects by XP, independent of profession. Any skill at seven grants one 75% movement bonus. The dedicated Perks tab owns free host-only switching; health switches preserve fractional HP (including saved rounding remainder). Apply harvest bonuses once before storage, mining bonuses only to independent production, and fishing cadence at both simulation and payout validation. Prize fishing exhaustively chooses eligible highest base-price fish, with no legendary/quest or location/time/weather bypass.
- Natural ready medium berry bushes (Salmonberry/Blackberry) join Collect forage targets. Revalidate identity/readiness at impact, use worker Foraging yield/perks and storage, and clear the net ready state once; never invoke vanilla bush reward callbacks that credit player XP or quests. Locked eastern Beach forage triggers one brief bridge warning per day and is skipped until repaired. Worker assignment/finished-return transitions trigger brief idle HUD notices without repeated-save/load spam.
- WorkerDaySchedule stores a bounded sorted list of per-worker job windows (06:00–22:00, 30-minute increments), task and destination, repeat/one-day settings, and applied day/window. WorkerSchedulePolicy uses half-open windows; completed work must not restart on same-day reload. Legacy saves default to no schedule. WorkerBehaviorManager.Schedule runs only during active host gameplay after shared rest permits work; missed slots are skipped, empty slots idle, old routes/casts are cancelled before destination changes, and finished boundary catches/expeditions settle first. Saved daily orders cannot override enabled schedules. Manual orders pause the retained schedule; profession changes clear it. WorkerScheduleMenu edits a cloned draft, rejects overlaps, supports drag and click-to-place/controller input, and commits only on Save. WorkerScheduleBlock joins touching same-task/same-destination windows for display and whole-block editing; viewing or saving without edits preserves original window IDs and runtime completion state. Keep a new/edited block separate from neighbors while configuring its task, destination or time; release that transient edit boundary when selecting another card or adding the next job, and never serialize it. Jobs-page area selection is draft-only. Clients may view schedules but never mutate them.
- WorkerMenuTooltip/WorkerTooltipLayout own bounded, measured wrapping for business-menu and scheduler hover help. Keep the entire frame inside the UI viewport and retain readable text; truncate excessive height with an ellipsis. Scheduler controls use native frames/tool sprites, and mouse/controller help must expose shortened captions.
- Scheduler diagnostics use `[Schedule]` at Trace, including saved/load plans, editor actions, due-window starts/free time, completed work, boundary rewards, overrides and rest/unavailable deferrals. WorkerScheduleTrace suppresses unchanged waits/retries and is cleared on lifecycle/dismissal; diagnostic state is never saved or used to make gameplay decisions.
- WorkerWagePolicy derives daily pay from the 100g base plus 400g for each distinct level-five perk (Endurance and Vitality), 500g once for Fleet-footed, and 1000g for each active selected level-ten skill. Multiple qualifying work skills do not duplicate Endurance, and switching a capstone cannot stack pay. WorkerShellManager.Perks/Wages synchronize the host-owned saved rate after XP/selection/load before payments; preserve paid-day guards and mirrored client rates. Wage notices wait for menus/events to close, coalesce pending raises per worker, and never charge immediately on unlock. Perks UI must show costs before selection and distinguish an already-included capstone wage.
- Completed daytime orders switch to saved Idle for Farm wandering; `NextDayTask` and `CompletedTaskDay` restore the original order the next morning, never on a same-day reload. Explicit job/area changes clear the remembered order. Stamina rests and dungeon-floor waiting do not complete an order.
- Host-owned profession changes use the normal Idle transition under the old role before switching, cancel current/remembered orders, and preserve identity, XP/perks, current vitals, wages, storage and finished loot. Choosing the same role is a no-op. Pending rewards remain deliverable regardless of the new profession.
- Worker resting is shared across all professions: unclaimed Farm cabins first, safe farmhouse floor fallback. Persist RestLocationName/RestTileX/Y independently from legacy spawn tiles and LastInjuredDay as a same-day lock. At <=25% HP, rest until tomorrow without daytime HP regeneration; WorkerCombatManager.Health dates cached health and defeat state explicitly; new-day initialization uses today's saved HP or the current perk maximum, even before DayStarted resets caches. Host health reads use the dated roster, never stale NPC mirrors. exhaustion returns to a bunk and resumes its unchanged order at 20% stamina. All jobs, including fishing, return at 22:00 and settle by 24:00. Preserve finished drops and suspend cast/expedition clocks during rest. Cabin ownership, construction, floor reachability, beds, doors and two-tile bunk reservations are revalidated; never assign a claimed farmhand cabin. WorkerSleepAnimationManager mirrors a callback-free native Farmer frame 5 with closed eyes and vanilla emote 24; never run farmer pass-out callbacks or end the player's day. Tests/RestChecks exercises the actual rest-controller/resolver partials against world fixtures and installed farmhouse maps.
- Farmhouse homes require a real Back tile in the floor region connected to FarmHouse.getEntryLocation(), including custom EntryLocation maps. WorkerHomePlacementPolicy bounds the flood fill; actor occupancy is checked only when selecting a home. Revalidate saved homes on load/day/house entry and recover stranded shells without altering jobs or stats. Never use the old (5,7) default as a real placement on upgraded maps.
- `WorkerText` routes player-facing text through SMAPI i18n with exact English code fallbacks; `i18n/default.json` plus the eleven standard locale files (fr/de/es/pt/it/hu/tr/ru/zh/ja/ko) ship together; TranslationChecks --require-all validates the full set. Translate captions only: saved enums, map/item IDs, console syntax, animation signals and runtime State values remain invariant. Localize State/skill IDs at UI draw boundaries. Keep existing public dialogue asset keys/order and event commands stable; append new pools without changing existing keys. Sleeping.* dialogue takes priority for all professions, without waking workers or acknowledging pending obstacle reports; translate only quoted Lewis speech with EventDialogue escaping. Saved obstacle reports optionally carry TranslationKey for client-local display; preserve legacy Message fallback. See TRANSLATING.txt.
- Treat legacy roster saves as supported input. Avoid duplicate workers and repeated daily charges.

## Work and validation
- Preserve unrelated working-tree edits. Do not modify the user's `.gitignore` changes or reference source trees.
- Build with `dotnet build -p:EnableModDeploy=false`; use `$HOME/.dotnet/dotnet` if `dotnet` is absent from PATH.
- Game path is normally detected; override with `-p:GamePath="/path/to/Stardew Valley"` when needed.
- Disable mod deployment during validation. Keep generated binaries under ignored `bin/` and `obj/`.
- Install builds only after confirming Stardew Valley/SMAPI have exited; overwriting a mapped DLL corrupted the running assembly during testing.
- Compile against installed game assemblies; verify uncertain APIs against the local game/SMAPI sources.
- Use focused tests for gameplay/data-loss/authority rules. A successful build is not an in-game playtest.
- Finish with a brief change summary, actual verification results, and a concrete list of features to test in game.


# User preferences

- If an action requires the user's sudo password, provide the exact commands for the user to run themselves. Do not switch to an alternative installation method to avoid the password requirement.

# Stardew Valley debug commands

Reference: [Stardew Valley Wiki — Debug commands](https://stardewvalleywiki.com/Modding:Console_commands#Debug_commands).

- Enter commands in the SMAPI console with the Console Commands mod installed.
- Use `debug <command> [arguments]` for game debug commands. Wiki table entries usually omit the required `debug` prefix.
- Wiki notation: `<...>` is required, `[...]` is optional; `S`, `I`, and `F` indicate string, integer, and float parameters. Replace placeholders with values; do not type brackets or type labels.
- Preserve parameter capitalization. Use partial names only when the command explicitly supports fuzzy matching. Quote multiword arguments where supported.
- Check the linked command entry for argument order, defaults, and effects before suggesting a command. Use `debug search <term>` to discover debug commands; use `help` or `help <command>` for SMAPI command documentation.
- A no-output response does not necessarily mean failure; verify the resulting game state.
- Use a test save for commands that alter state; debug commands can damage saves.

Examples:

```text
debug search backpack
debug where Robin
debug fin "galaxy sword"
```

## Hire Skilled Helpers commands

These are registered by this mod in `ModEntry.cs`, so enter them directly without `debug`:

```text
workerstatus
workers level5
workers level7
workers level10
spawn
spawn d
delete
workerpermit
workers assign <id> explore
workers explore-area <id> <mines|skull|volcano>
```

- `workerpermit` queues the standalone permission cutscene early or replays it, host only while on the Farm. Close menus and stand still on clear ground for it to begin. Actual completion/skip grants permission; the command never directly unlocks.
- `workers level5`, `workers level7`, `workers level10` are host-only test overrides setting all hired workers’ five skills to the exact level. They persist worker XP and refresh automatic perks; player XP is untouched and capstones still require selection.
- `workerstatus` reports the primary worker and configured worker count.
- `spawn` opens appearance customization; saving adds a worker. `spawn d` adds one with the default appearance.
- `delete` removes all worker shells and clears the saved roster.
- Recheck `ModEntry.cs` and the worker managers when documenting these commands; their console help text may lag behind implementation.
