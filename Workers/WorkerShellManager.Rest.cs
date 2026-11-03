using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerShellManager
{
    private sealed record RestGeometry(object Map, int Day, int Until, Point Entry, HashSet<Point> Floor, HashSet<Point> Protected);
    private readonly Dictionary<GameLocation, RestGeometry> restGeometry = new();

    public bool IsInjuredToday(string workerId)
        => Context.IsWorldReady && this.GetWorkerEntry(workerId)?.LastInjuredDay == Game1.Date.TotalDays;

    public void MarkInjuredToday(string workerId)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || this.GetWorkerEntry(workerId) is not { } entry
            || entry.LastInjuredDay == Game1.Date.TotalDays) return;
        entry.LastInjuredDay = Game1.Date.TotalDays;
        this.PersistRoster();
    }

    /// <summary>Transit through the main door to escape an isolated porch; this is not a bunk assignment.</summary>
    public WorkerNavigationTarget? GetFarmhouseTransitTarget(NPC worker)
    {
        if (!Context.IsWorldReady || Game1.getLocationFromName(TestWorkerDefinition.LocationName) is not FarmHouse house)
            return null;
        Point entry = house.getEntryLocation();
        foreach (Point tile in this.GetReachableHomeTiles(house)
            .OrderBy(p => Math.Abs(p.X - entry.X) + Math.Abs(p.Y - entry.Y)))
            if (this.IsSpawnTileAvailable(house, tile.ToVector2(), worker))
                return new WorkerNavigationTarget(house.NameOrUniqueName, tile, 2);
        return null;
    }

    private List<FarmHouse> GetRestHouses()
    {
        List<FarmHouse> houses = new();
        if (Game1.getFarm() is { } farm)
        foreach (var building in farm.buildings)
            if (building.daysOfConstructionLeft.Value <= 0 && building.GetIndoors() is Cabin cabin
                && WorkerRestPolicy.IsAvailableCabin(cabin.HasOwner, cabin.owner?.isUnclaimedFarmhand == true))
                houses.Add(cabin);
        if (Game1.getLocationFromName(TestWorkerDefinition.LocationName) is FarmHouse main) houses.Add(main);
        foreach (GameLocation stale in this.restGeometry.Keys.Where(h => !houses.Contains(h)).ToArray())
            this.restGeometry.Remove(stale);
        return houses;
    }

    private RestGeometry? GetRestGeometry(FarmHouse house)
    {
        if (house.map is null) return null;
        Point entry = house.getEntryLocation();
        if (this.restGeometry.TryGetValue(house, out RestGeometry? cached) && cached.Map == house.map
            && cached.Day == Game1.Date.TotalDays && cached.Entry == entry && Game1.ticks < cached.Until)
            return cached;
        HashSet<Point> floor = this.GetReachableHomeTiles(house);
        HashSet<Point> protect = new();
        void Buffer(Point tile, int radius)
        {
            for (int x = -radius; x <= radius; x++)
            for (int y = -radius; y <= radius; y++) protect.Add(tile + new Point(x, y));
        }
        Buffer(entry, 2);
        foreach (Warp warp in house.warps) Buffer(new Point(warp.X, warp.Y), 1);
        foreach (Point tile in floor)
            if (house.doesTileHaveProperty(tile.X, tile.Y, "TouchAction", "Back") is not null
                || house.doesTileHaveProperty(tile.X, tile.Y, "Action", "Buildings") is not null
                || house.doesTileHaveProperty(tile.X, tile.Y, "Bed", "Back") is not null)
                Buffer(tile, 1);
        foreach (Point tile in floor)
            foreach (Point offset in new[] { new Point(1, 0), new(-1, 0), new(0, 1), new(0, -1) })
            {
                Point fixture = tile + offset;
                if (house.doesTileHaveProperty(fixture.X, fixture.Y, "Action", "Buildings") is not null)
                    Buffer(fixture, 1);
            }
        foreach (var bed in house.furniture.OfType<BedFurniture>())
        {
            Rectangle bounds = bed.boundingBox.Value;
            for (int x = bounds.Left / 64 - 1; x <= (bounds.Right - 1) / 64 + 1; x++)
            for (int y = bounds.Top / 64 - 1; y <= (bounds.Bottom - 1) / 64 + 1; y++) protect.Add(new Point(x, y));
        }
        var result = new RestGeometry(house.map, Game1.Date.TotalDays, Game1.ticks + 120, entry, floor, protect);
        this.restGeometry[house] = result;
        return result;
    }

    private IReadOnlyList<WorkerNavigationTarget> GetRestTargets(NPC worker, IEnumerable<WorkerNavigationTarget>? reservations)
    {
        if (!Context.IsWorldReady || !this.TryGetWorkerId(worker, out string id) || this.GetWorkerEntry(id) is not { } entry)
            return Array.Empty<WorkerNavigationTarget>();
        List<FarmHouse> houses = this.GetRestHouses();
        // Prefer the previously selected cabin among cabins, but a newly available cabin beats the main house.
        houses = houses.OrderBy(h => h is Cabin ? 0 : 1)
            .ThenBy(h => h.NameOrUniqueName == entry.RestLocationName ? 0 : 1)
            .ThenBy(h => this.savedWorkers.Count(e => e.RestLocationName == h.NameOrUniqueName))
            .ThenBy(h => h.NameOrUniqueName, StringComparer.Ordinal).ToList();
        foreach (FarmHouse house in houses)
        {
            RestGeometry? geometry = this.GetRestGeometry(house);
            if (geometry is null || geometry.Floor.Count == 0) continue;
            HashSet<Point> reserved = new();
            foreach (var other in this.savedWorkers)
                if (other.WorkerId != id && other.RestLocationName == house.NameOrUniqueName)
                {
                    var footprint = WorkerRestPlacementPolicy.Footprint(new Point(other.RestTileX, other.RestTileY)).ToArray();
                    if (footprint.All(p => geometry.Floor.Contains(p) && !geometry.Protected.Contains(p)))
                        reserved.UnionWith(footprint);
                }
            if (reservations is not null)
                foreach (var target in reservations.Where(t => t.LocationName == house.NameOrUniqueName))
                    reserved.UnionWith(WorkerRestPlacementPolicy.Footprint(target.Tile));
            bool Fits(Point tile) => WorkerRestPlacementPolicy.Fits(tile, geometry.Entry, geometry.Floor, geometry.Protected,
                reserved, point => this.IsSpawnTileAvailable(house, point.ToVector2(), worker));
            Point previous = new(entry.RestTileX, entry.RestTileY);
            IEnumerable<Point> candidates = WorkerRestPlacementPolicy.Ordered(geometry.Floor, geometry.Entry);
            if (entry.RestLocationName == house.NameOrUniqueName) candidates = new[] { previous }.Concat(candidates.Where(p => p != previous));
            foreach (Point tile in candidates)
            {
                if (!Fits(tile)) continue;
                if (Context.IsMainPlayer && (entry.RestLocationName != house.NameOrUniqueName || previous != tile))
                {
                    entry.RestLocationName = house.NameOrUniqueName;
                    entry.RestTileX = tile.X; entry.RestTileY = tile.Y;
                    this.PersistRoster();
                }
                return new[] { new WorkerNavigationTarget(house.NameOrUniqueName, tile, 2) };
            }
        }
        return Array.Empty<WorkerNavigationTarget>();
    }
}
