using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using HireSkilledHelpers.Workers;

static void Check(bool value, string message) { if (!value) throw new Exception(message); }
string gamePath = args.Length > 0 ? args[0] : throw new ArgumentException("Provide Stardew Valley game path");
using var content = new ContentManager(new GameServiceContainer(), Path.Combine(gamePath, "Content"));
foreach (var (name, entry, upgraded) in new[] {
    ("FarmHouse", new Point(3,11), false), ("FarmHouse1", new Point(9,11), false),
    ("FarmHouse1_marriage", new Point(9,11), false), ("FarmHouse2", new Point(27,30), true),
    ("FarmHouse2_marriage", new Point(27,30), true) })
{
    var map = content.Load<xTile.Map>("Maps/" + name);
    var back = map.GetLayer("Back"); var buildings = map.GetLayer("Buildings");
    bool Clear(Point p) {
        if (back.Tiles[p.X,p.Y] is not {} floor || floor.TileIndexProperties.ContainsKey("Passable")) return false;
        var block = buildings.Tiles[p.X,p.Y];
        return block is null || block.TileIndexProperties.ContainsKey("Shadow") || block.TileIndexProperties.ContainsKey("Passable");
    }
    var reachable = WorkerHomePlacementPolicy.Reachable(back.LayerWidth, back.LayerHeight, entry, Clear);
    Check(reachable.Count > 4, name + " has no entrance-connected home positions");
    Check(reachable.All(p => back.Tiles[p.X,p.Y] is not null), name + " accepted void");
    if (upgraded) Check(!reachable.Contains(new(5,7)), name + " accepted legacy void spawn");
    var slots = reachable.Where(p => Math.Abs(p.X-entry.X)+Math.Abs(p.Y-entry.Y)>1)
        .OrderBy(p => Math.Abs(p.X-entry.X)+Math.Abs(p.Y-entry.Y)).Take(5).ToList();
    Check(slots.Count == 5 && slots.Distinct().Count() == 5, name + " cannot reserve separate homes");
    Console.WriteLine($"{name}: {reachable.Count} reachable floor tiles; 5 distinct home slots; legacy void rejected where applicable.");
}
HashSet<Point> floorTiles = new() {new(1,1),new(2,1),new(3,1),new(4,1),new(8,8)};
var connected = WorkerHomePlacementPolicy.Reachable(10,10,new(1,1),floorTiles.Contains);
Check(!connected.Contains(new(8,8)) && connected.Count==4, "Disconnected real floor must not be a home");
var blocked = WorkerHomePlacementPolicy.Reachable(10,10,new(1,1),p => floorTiles.Contains(p) && p!=new Point(2,1));
Check(!blocked.Contains(new(3,1)), "Furniture-blocked connection accepted");
Check(WorkerHomePlacementPolicy.Reachable(10,10,new(5,5),floorTiles.Contains).Count==0, "Missing entry floor must fail safely");
Check(WorkerHomePlacementPolicy.Reachable(10,10,new(-1,0),_=>true).Count==0, "Off-map entry must fail safely");
Check(WorkerHomePlacementPolicy.Reachable(10,10,new(1,1),_=>true).Count==100, "Flood fill must stay within bounds");
Check(WorkerHomePlacementPolicy.Reachable(10,10,new(8,8),floorTiles.Contains).SetEquals(new[]{new Point(8,8)}), "Custom entry was ignored");
Console.WriteLine("Home topology: missing floor, blocked/disconnected rooms, custom entry and bounds pass.");
