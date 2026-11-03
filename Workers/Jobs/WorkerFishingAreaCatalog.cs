using Microsoft.Xna.Framework;
using StardewValley;

namespace HireSkilledHelpers.Workers;

internal static class WorkerFishingAreaCatalog
{
    public const string Farm = "Farm", Forest = "Forest", Mountain = "Mountain", Town = "Town", Beach = "Beach", Island = "IslandSouth";
    private static readonly string[] VanillaAreas = { Forest, Mountain, Town, Beach, Island, Farm };
    public static IReadOnlyList<string> Areas => VanillaAreas.Concat(WorkerSveIntegration.AvailableAreas.Select(area => area.LocationName)).ToArray();
    public static bool IsKnown(string area) => VanillaAreas.Contains(area) || WorkerSveIntegration.IsKnownArea(area);
    public static bool IsValid(string area) => Areas.Contains(area);
    public static string Label(string area) => area switch
    {
        Farm => WorkerText.Get("area.your-farm", "Your farm"), Forest => WorkerText.Get("area.cindersap-forest", "Cindersap Forest"), Mountain => WorkerText.Get("area.mountain", "Mountain"), Town => WorkerText.Get("area.town", "Town"), Beach => WorkerText.Get("area.beach", "Beach"),
        Island => WorkerText.Get("area.ginger-island-beach", "Ginger Island beach"),
        WorkerSveIntegration.ForestWest => WorkerText.Get("area.forest-west", "Forest West"), WorkerSveIntegration.ShearwaterBridge => WorkerText.Get("area.shearwater-bridge", "Shearwater Bridge"),
        _ => WorkerText.Get("area.unknown-area", "Unknown area"),
    };
    public static Point Anchor(string area) => area switch
    {
        Forest => new(66, 50), Mountain => new(49, 20), Town => new(69, 81), Beach => new(35, 36),
        Island => new(19, 35), _ => Point.Zero,
    };
    public static string? AccessReason(string area) => WorkerSveIntegration.IsKnownArea(area) && !WorkerSveIntegration.IsAvailable(area)
        ? WorkerText.Get("area.this-area-requires-sve-and-its-map", "This area requires SVE and its map to be available")
        : !IsValid(area) ? WorkerText.Get("area.unknown-fishing-area", "Unknown fishing area")
        : area == Island && !Game1.MasterPlayer.hasOrWillReceiveMail("willyBoatFixed")
            ? WorkerText.Get("area.repair-willy-s-boat-before-fishing-on", "Repair Willy's boat before fishing on Ginger Island") : null;
}
