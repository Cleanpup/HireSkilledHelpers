using StardewModdingAPI;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
namespace StardewModdingAPI
{
    internal static class Context { public static bool IsWorldReady = true, IsMainPlayer = true; }
    internal enum LogLevel { Trace }
    internal sealed class TestMonitor { public void Log(string text, LogLevel level) {} }
}
namespace StardewValley
{
    internal sealed class NetValue<T> { public T Value; public NetValue(T value) => Value = value; }
    internal sealed class TestDate { public int TotalDays = 1; }
    internal sealed class TestSprite { public int CurrentFrame; public void StopAnimation() {} }
    internal sealed class NPC
    {
        public string Id = "worker", displayName = "Worker";
        public GameLocation? currentLocation;
        public Point TilePoint;
        public object? controller;
        public int FacingDirection = 2, Emotes;
        public TestSprite Sprite = new();
        public Dictionary<string,string> modData = new();
        public void doEmote(int value) { if (value != 24) throw new Exception("Not vanilla sleep emote"); Emotes++; }
    }
    internal class GameLocation
    {
        public string NameOrUniqueName = "FarmHouse";
        public object map = new();
        public HashSet<Point> Floor = new(), Blocked = new(), Protected = new();
        public List<NPC> characters = new();
        public List<Warp> warps = new();
        public List<StardewValley.Objects.BedFurniture> furniture = new();
        public string? doesTileHaveProperty(int x,int y,string property,string layer)
            => property == "TouchAction" && Protected.Contains(new(x,y)) ? "Warp" : null;
    }
    internal sealed class Warp { public int X=0, Y=0; }
    internal sealed class Farm : GameLocation { public List<Building> buildings = new(); }
    internal sealed class Farmer { public bool isUnclaimedFarmhand; }
    internal sealed class Building
    {
        public NetValue<int> daysOfConstructionLeft = new(0);
        public Cabin Interior = new();
        public GameLocation GetIndoors() => Interior;
    }
    internal static class Game1
    {
        public static int ticks, timeOfDay = 900;
        public static TestDate Date = new();
        public static object? activeClickableMenu, CurrentEvent;
        public static bool Passing = true;
        public static Farm Farm = new();
        public static FarmHouse House = new();
        public static bool shouldTimePass() => Passing;
        public static Farm getFarm() => Farm;
        public static GameLocation? getLocationFromName(string name) => House.NameOrUniqueName == name ? House
            : Farm.buildings.Select(b => b.Interior).FirstOrDefault(h => h.NameOrUniqueName == name);
        public static void warpCharacter(NPC worker,string name,Point tile)
        {
            worker.currentLocation = getLocationFromName(name) ?? throw new Exception("Warp to removed cabin");
            worker.TilePoint = tile; worker.controller = null;
        }
    }
}
namespace StardewValley.Locations
{
    internal class FarmHouse : GameLocation
    {
        public Point Entry = new(4,9);
        public Farmer? owner;
        public bool HasOwner => owner is not null;
        public Point getEntryLocation() => Entry;
    }
    internal sealed class Cabin : FarmHouse {}
}
namespace StardewValley.Objects
{
    internal sealed class BedFurniture { public NetValue<Rectangle> boundingBox = new(new Rectangle(64,64,64,128)); }
}
namespace HireSkilledHelpers.Workers
{
    internal sealed class WorkerSkillExperience { public int Farming=0, Foraging=0, Mining=0, Fishing=0; }
    internal static class WorkerExperiencePolicy { public static int GetLevel(int experience) => experience; }
    internal static class WorkerPerkPolicy { public static float MaximumStamina(WorkerSkillExperience skills) => 270; }
    internal sealed class WorkerRosterEntry
    {
        public string WorkerId = "worker", RestLocationName = "";
        public int RestTileX, RestTileY, LastInjuredDay = -1;
        public WorkerStaminaState Stamina = new();
        public WorkerSkillExperience Experience = new();
        public WorkerTaskKind Assignment = WorkerTaskKind.WaterCrops;
        public int Health = 100, Maximum = 100;
        public int CombatHealth = -1, CombatMaxHealth = 100, LastCombatHealthDay = -1, LastDefeatedDay = -1;
        public double CombatHealthRemainder;
    }
    internal sealed record WorkerNavigationTarget(string LocationName,Point Tile,int FacingDirection);
    internal sealed record WorkerRuntimeSnapshot(WorkerTaskKind AssignedTask,string State,string Status,int Completed,Point? Target);
    internal static class TestWorkerDefinition { public const string LocationName = "FarmHouse"; }
    internal static class WorkerCombatSwingPolicy { public static int DirectionRow(int facing) => facing; }
    internal static class WorkerFishingAnimationPolicy { public const int FirstSheetFrame=64, FramesPerDirection=4; }
    internal static class WorkerMiningPolicy { public static bool IsMiningTask(WorkerTaskKind task) => task == WorkerTaskKind.MineOreGems; }
    internal static class WorkerExplorationPolicy { public static bool IsExpedition(WorkerTaskKind task) => task is WorkerTaskKind.ExploreArea or WorkerTaskKind.MiningExpedition; }
    internal sealed partial class WorkerShellManager
    {
        private readonly List<WorkerRosterEntry> savedWorkers = new();
        public bool Paid = true, Defeated;
        public int Writes;
        public WorkerRosterEntry Add(string id) { var e = new WorkerRosterEntry { WorkerId = id }; savedWorkers.Add(e); return e; }
        private WorkerRosterEntry? GetWorkerEntry(string id) => savedWorkers.FirstOrDefault(e=>e.WorkerId==id);
        public WorkerRosterEntry Entry(string id) => GetWorkerEntry(id)!;
        public bool TryGetWorkerId(NPC worker,out string id) {id=worker.Id;return true;}
        private void PersistRoster() => Writes++;
        public WorkerTaskKind GetAssignedTask(string id) => Entry(id).Assignment;
        public bool WasDefeatedToday(string id) => Defeated || Entry(id).LastDefeatedDay == Game1.Date.TotalDays;
        public int GetWorkerMaxHealth(string id) => Entry(id).Maximum;
        public NPC? LiveWorker;
        public bool TryGetWorker(string id,out NPC? worker) { worker=LiveWorker;return worker?.Id==id; }
        public string GetMiningArea(string id) => "Mines";
        public string GetCombatArea(string id) => "Mines";
        public bool CanWorkerWorkToday(string id) => Paid;
        public WorkerStaminaState GetWorkerStamina(string id) => Entry(id).Stamina.Clone();
        public void ObserveWorkerStamina(string id,bool recovering)
            => WorkerStaminaPolicy.Observe(Entry(id).Stamina,Game1.Date.TotalDays,Game1.timeOfDay,recovering);
        public void ObserveRuntimeIdle(string id,bool idle) {}
        private HashSet<Point> GetReachableHomeTiles(GameLocation location)
            => WorkerHomePlacementPolicy.Reachable(50,50,((FarmHouse)location).Entry,p=>location.Floor.Contains(p)&&!location.Blocked.Contains(p));
        private bool IsSpawnTileAvailable(GameLocation location,Vector2 tile,NPC worker)
            => location.Floor.Contains(tile.ToPoint())&&!location.Blocked.Contains(tile.ToPoint())
                && !location.characters.Any(n=>n!=worker&&n.TilePoint==tile.ToPoint());
        public IReadOnlyList<WorkerNavigationTarget> GetWorkerReturnTargets(NPC worker,IEnumerable<WorkerNavigationTarget>? reservations=null)
            => GetRestTargets(worker,reservations);
    }
    internal sealed class TestNavigation
    {
        public WorkerNavigationTarget? Destination;
        public bool Foreign=false, ForceRouteFailure;
        public bool HasActiveRoute(string id) => Destination is not null;
        public bool HasForeignController(NPC worker) => Foreign;
        public void StopTravel(NPC worker) { Destination=null;worker.controller=null; }
        public void StopWorker(NPC worker) => StopTravel(worker);
        public void Arrive(NPC worker)
        { var home=Destination ?? throw new Exception("No route");Game1.warpCharacter(worker,home.LocationName,home.Tile);Destination=null; }
    }
    internal sealed class TestAnimation { public bool IsActive(NPC worker)=>false; }
    internal sealed class TestJob
    {
        public int Pauses, Stops, PendingLoot=5;
        public void Suspend(string id) => Pauses++;
        public void Stop(string id) => Stops++;
        public void ExitGeneratedFloorForReturn(NPC worker,string area,Action? done=null) => done?.Invoke();
    }
    internal sealed partial class WorkerBehaviorManager
    {
        private enum WorkerTravelPhase {None, ReturningHome,RestingAtHome,CheckingHomeRoute,BlockedAtLocation}
        private enum ReturnHomeReason { Rest }
        private readonly WorkerShellManager workerShellManager;
        internal readonly TestNavigation navigationManager = new();
        private readonly TestAnimation workAnimations = new();
        private readonly TestJob idleMovement = new(), combatManager = new(), dungeonTravel = new();
        internal readonly TestJob fishingManager = new(), explorationManager = new();
        private readonly StardewModdingAPI.TestMonitor monitor = new();
        private readonly WorkerSleepAnimationManager sleepAnimations = new();
        private readonly HashSet<string> restingWorkers = new();
        private readonly Dictionary<string, WorkerNavigationTarget> restDestinations = new();
        private readonly Dictionary<string,int> restValidationTicks = new(), retryAfterTicks = new();
        private readonly Dictionary<string,WorkerTravelPhase> activePhases = new();
        private readonly Dictionary<string,WorkerNavigationTarget> returnTargets = new();
        private readonly Dictionary<string,ReturnHomeReason> returnReasons = new();
        private sealed class ActiveObstacleClear {}
        private readonly Dictionary<string,ActiveObstacleClear> activeObstacleClears = new();
        internal int HomeChecks, ExitClears, Starts;
        internal void SimulateExitCheck() { returnTargets.Clear(); navigationManager.Destination=null; activePhases["worker"]=WorkerTravelPhase.CheckingHomeRoute; }
        internal void SimulateExitClear() { SimulateExitCheck(); activeObstacleClears["worker"]=new(); }
        private readonly Dictionary<string,int> homeRoutePlanners = new();
        private readonly Dictionary<string,WorkerRuntimeSnapshot> snapshots = new();
        internal int CapturedDrops;
        internal WorkerBehaviorManager(WorkerShellManager shell) => workerShellManager=shell;
        internal bool Step(NPC worker) => UpdateRestingWorker(worker,worker.Id);
        internal bool Sleeping(NPC worker) => WorkerSleepAnimationManager.IsSleeping(worker);
        internal WorkerCombatManager? HealthController;
        private void GetWorkerHealth(string id,out int hp,out int max)
        {
            if (HealthController is not null && HealthController.TryGetHealth(id,out hp,out max)) return;
            hp=workerShellManager.Entry(id).Health;max=workerShellManager.Entry(id).Maximum;
        }
        private void PreserveCancelledDrops(NPC worker,string id,WorkerTaskKind task) => CapturedDrops++;
        private void ClearActiveJobState(string id) { activeObstacleClears.Remove(id); homeRoutePlanners.Remove(id); }
        private void ClearMiningFloorState(string id) {}
        private bool CanRetryTravel(string id) => !retryAfterTicks.TryGetValue(id,out int at)||Game1.ticks>=at;
        private void BeginReturnHome(NPC worker,string id,ReturnHomeReason reason)
        {
            Starts++;
            if (navigationManager.ForceRouteFailure) return;
            var target=workerShellManager.GetWorkerReturnTargets(worker).FirstOrDefault();
            if(target is null)return;
            returnTargets[id]=target;activePhases[id]=WorkerTravelPhase.ReturningHome;
            navigationManager.Destination=target;
        }
        private void UpdateHomeRouteCheck(NPC worker,string id) { HomeChecks++; }
        private void UpdateObstacleClear(NPC worker,string id,WorkerTaskKind assignment,ActiveObstacleClear clear) { ExitClears++; }
        private void UpdateReturnHome(NPC worker,string id,WorkerTravelPhase phase) {}
    }
}
