using HireSkilledHelpers.Workers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley.Menus;
namespace StardewModdingAPI
{
    internal enum LogLevel { Trace }
    internal sealed class TraceMonitor
    {
        public List<string> Lines = new();
        public void Log(string line, LogLevel level) => Lines.Add(line);
    }
}
namespace StardewModdingAPI { internal static class Context { public static bool IsMainPlayer = true, IsWorldReady = true; } }
namespace StardewValley
{
    internal sealed class NPC { public string displayName = "Test worker"; public GameLocation? currentLocation = null; public Point TilePoint = Point.Zero; }
    internal sealed class GameLocation { public string NameOrUniqueName = "Farm"; }
    internal sealed class TestDate { public int TotalDays = 10; }
    internal sealed class Options
    {
        public bool gamepadControls = false; public object menuButton = new();
        public bool doesInputListContain(object buttons, Keys key) => key == Keys.E;
    }
    internal static class Game1
    {
        public static int timeOfDay = 600, ticks;
        public static TestDate Date = new();
        public static Rectangle uiViewport = new(0, 0, 1280, 800);
        public static Options options = new();
        public static IClickableMenu? activeClickableMenu;
        public static Texture2D fadeToBlackRect = null!, staminaRect = null!, mouseCursors = null!, menuTexture = null!;
        public static SpriteFont smallFont = null!;
        public static int getMouseX() => 0; public static int getMouseY() => 0;
        public static void playSound(string sound) { }
    }
}
namespace StardewValley.Menus
{
    internal static class OptionsCheckbox
    {
        public static Rectangle sourceRectChecked = new(236,425,9,9), sourceRectUnchecked = new(227,425,9,9);
    }
    internal class ClickableComponent
    {
        public int myID, leftNeighborID, rightNeighborID, upNeighborID, downNeighborID;
        public Rectangle bounds;
        public ClickableComponent(Rectangle bounds, string name) => this.bounds = bounds;
        public bool containsPoint(int x, int y) => this.bounds.Contains(x, y);
    }
    internal class IClickableMenu
    {
        public int xPositionOnScreen, yPositionOnScreen, width, height;
        public List<ClickableComponent> allClickableComponents = new();
        public ClickableComponent? currentlySnappedComponent;
        public virtual void snapToDefaultClickableComponent() { }
        public void snapCursorToCurrentSnappedComponent() { }
        public virtual void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) { }
        public virtual void receiveKeyPress(Keys key) { }
        public virtual void receiveGamePadButton(Buttons b) { }
        public virtual void receiveLeftClick(int x, int y, bool playSound = true) { }
        public virtual void leftClickHeld(int x, int y) { }
        public virtual void releaseLeftClick(int x, int y) { }
        public virtual void performHoverAction(int x, int y) { }
        public virtual void draw(SpriteBatch b) { }
        public void drawMouse(SpriteBatch b) { }
        public static void drawHoverText(SpriteBatch b, string text, SpriteFont font) { }
        public static void drawTextureBox(SpriteBatch b, int x, int y, int w, int h, Color c) { }
        public static void drawTextureBox(SpriteBatch b, Texture2D t, Rectangle r, int x, int y, int w, int h, Color c, float s, bool d) { }
    }
}
namespace HireSkilledHelpers.Workers
{
    internal static class WorkerMenuTooltip { public static void Draw(SpriteBatch b, string text) { } }
    internal sealed class WorkerControlMenu : IClickableMenu {}
    internal static class WorkerMenuArt
    {
        public enum Icon { Ledger, Water, Harvest, Tend, Foraging, Axe, Hardwood, Combat, Explore, Pickaxe, Fishing, Home }
        public static void Draw(SpriteBatch b, Icon i, Rectangle r, float opacity = 1) { }
        public static void DrawSprite(SpriteBatch b, Texture2D t, Rectangle s, Rectangle r, float opacity = 1) { }
    }
    internal sealed class WorkerRosterEntry
    {
        public string DisplayName = "Test worker", WorkerId = "a";
        public WorkerDaySchedule Schedule { get; set; } = new();
        public WorkerTaskKind AssignedTask { get; set; }
        public WorkerTaskKind? NextDayTask { get; set; }
        public int CompletedTaskDay { get; set; } = -1;
        public WorkerProfession Profession { get; set; } = WorkerProfession.Forager;
        public string ForageLocationName = "Farm", CombatArea = "Farm", FishingArea = "Forest", MiningArea = "Mines", ExplorationArea = "Mines";
    }
    internal sealed record WorkerRuntimeSnapshot(WorkerTaskKind Task, string State, string Status, int Count, object? Target);
    internal sealed class WorkerStaminaState { public bool Resting; }
    internal static class WorkerMiningPolicy { public static bool IsMiningTask(WorkerTaskKind task) => task is WorkerTaskKind.MineRocks or WorkerTaskKind.MineOreGems or WorkerTaskKind.FindLadder; }
    internal static class WorkerExplorationPolicy { public static bool IsExpedition(WorkerTaskKind task) => task is WorkerTaskKind.ExploreArea or WorkerTaskKind.MiningExpedition; }
    internal static class WorkerScheduleAreas
    {
        public static bool Unavailable;
        public static IReadOnlyList<string> Options(WorkerProfession profession, WorkerTaskKind task) => new[] { "Farm", "Forest", "Town" };
        public static string Label(WorkerProfession profession, WorkerScheduledJob job) => job.Area;
        public static string? AccessReason(WorkerProfession profession, WorkerScheduledJob job) => Unavailable ? "Missing area" : null;
    }
    internal sealed partial class WorkerShellManager
    {
        public StardewModdingAPI.TraceMonitor monitor = new();
        public WorkerRosterEntry Entry = new();
        public WorkerStaminaState Stamina = new();
        public bool IsFeatureUnlocked = true, Paid = true, Injured = false, Defeated = false;
        public int Writes;
        private WorkerRosterEntry? GetWorkerEntry(string id) => id == "a" ? Entry : null;
        private bool CanManageWorkers(out string message) { message = "Host only"; return StardewModdingAPI.Context.IsMainPlayer && StardewModdingAPI.Context.IsWorldReady && IsFeatureUnlocked; }
        private void PersistRoster() => Writes++;
        public WorkerProfession GetWorkerProfession(string id) => Entry.Profession;
        public bool CanWorkerWorkToday(string id) => Paid;
        public WorkerTaskKind GetAssignedTask(string id) => Entry.AssignedTask;
        public bool IsInjuredToday(string id) => Injured;
        public bool WasDefeatedToday(string id) => Defeated;
        public WorkerStaminaState GetWorkerStamina(string id) => Stamina;
        public bool TryGetWorkerMenuFace(string id, out Texture2D? texture, out Rectangle source) { texture = null; source = Rectangle.Empty; return false; }
        public FishProgress GetFishingProgress(string id) => new();
        public ExploreProgress GetExplorationProgress(string id) => new();
    }
    internal sealed class FishProgress { public int CompletedAttempts = 0, Minutes = 0; public List<int> PendingCatches = new(); }
    internal sealed class ExploreProgress { public int CompletedRuns = 0, Minutes = 0; public List<int> PendingLoot = new(); }
    internal static class WorkerRestPolicy { public const int ReturnAt = 2200; }
    internal sealed class Navigation { public bool Foreign; public bool HasForeignController(StardewValley.NPC n) => Foreign; }
    internal sealed class Animation { public bool Active; public bool IsActive(StardewValley.NPC n) => Active; }
    internal sealed class Simulation
    {
        public int Finishes;
        public bool Update(StardewValley.NPC n, string id, out WorkerRuntimeSnapshot? snapshot, bool finishingSchedule = false)
        { snapshot = null; if (finishingSchedule) Finishes++; return true; }
    }
    internal sealed partial class WorkerBehaviorManager
    {
        public StardewModdingAPI.TraceMonitor monitor = new();
        private readonly WorkerShellManager workerShellManager;
        public Navigation navigationManager = new(); public Animation workAnimations = new();
        public Simulation fishingManager = new(), explorationManager = new();
        private readonly Dictionary<string, WorkerRuntimeSnapshot> snapshots = new();
        public List<(WorkerTaskKind Task, string Area)> Assignments = new();
        public WorkerBehaviorManager(WorkerShellManager shell) => workerShellManager = shell;
        public void Rest(bool resting) => TraceScheduleRest(new(), "a", resting);
        public void Complete() => TraceScheduleCompleted(new(), "a");
        public void Step() => UpdateSchedule(new(), "a");
        public void Finish() => FinishScheduledWindow(new(), "a");
        private bool TryAssignTask(string id, WorkerTaskKind task, out string message, bool preserveDailyOrder = false, bool fromSchedule = false)
        {
            message = "assigned";
            if (!StardewModdingAPI.Context.IsMainPlayer || !StardewModdingAPI.Context.IsWorldReady || !workerShellManager.IsFeatureUnlocked) return false;
            Assignments.Add((task, workerShellManager.Entry.ForageLocationName));
            workerShellManager.Entry.AssignedTask = task;
            if (!fromSchedule) workerShellManager.PauseScheduleForManualOrder(id);
            return true;
        }
    }
}
