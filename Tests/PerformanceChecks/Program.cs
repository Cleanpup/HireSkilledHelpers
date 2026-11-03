using HireSkilledHelpers.Workers;
using Microsoft.Xna.Framework;

int assertions = 0;
void Check(bool condition, string message)
{
    assertions++;
    if (!condition) throw new Exception(message);
}
WorkerCropSearchResult Finish(WorkerCropRouteSearch search, WorkerCropSearchBudget budget)
{
    for (int frame = 0; frame < 20000; frame++)
    {
        budget.Reset();
        WorkerCropSearchResult result = search.Advance(budget);
        Check(budget.Used <= 32, "Each worker is bounded per update");
        if (result != WorkerCropSearchResult.Searching) return result;
    }
    throw new Exception("Search failed to finish");
}
bool InMap(Point p) => p.X >= 0 && p.X < 100 && p.Y >= 0 && p.Y < 100;
var unlimitedTime = new WorkerCropSearchBudget(128, double.PositiveInfinity);

// Distant targets on a large field: eight workers share 128 expansions, not 128 each.
var crew = Enumerable.Range(0, 8).Select(_ => new WorkerCropRouteSearch(new(0, 0), InMap, p => p == new Point(99, 99))).ToArray();
var done = new bool[crew.Length];
int maximum = 0;
int frames = 0;
while (done.Any(value => !value) && frames < 20000)
{
    unlimitedTime.Reset();
    for (int j = 0; j < crew.Length; j++)
    {
        int index = (frames + j) % crew.Length;
        if (done[index]) continue;
        int before = crew[index].Expanded;
        var status = crew[index].Advance(unlimitedTime);
        Check(crew[index].Expanded - before <= 32, "Per-worker quota exceeded");
        Check(status != WorkerCropSearchResult.Unreachable, "Pending search was treated as failure");
        done[index] = status == WorkerCropSearchResult.Found;
    }
    maximum = Math.Max(maximum, unlimitedTime.Used);
    Check(unlimitedTime.Used <= 128, "Whole-crew budget exceeded");
    frames++;
}
Check(done.All(value => value), "Every worker eventually gets search time");
foreach (var search in crew)
{
    Point[] path = search.Route!.ToArray();
    Check(path[0] == new Point(0, 0) && path[^1] == new Point(99, 99), "Route stack orientation matches controller");
    Check(path.Length == 199 && search.Expanded <= 10000, "Shortest path without repeated map expansion");
    Check(path.Zip(path.Skip(1)).All(pair => Math.Abs(pair.First.X - pair.Second.X) + Math.Abs(pair.First.Y - pair.Second.Y) == 1), "Only adjacent route steps");
}
Console.WriteLine($"Large-field search: {crew.Length} workers finished in {frames} simulated updates; peak {maximum} shared expansions/update.");

// Pick an accessible side of a trellis without walking through it.
Point crop = new(4, 2);
var trellis = new WorkerCropRouteSearch(new(0, 2), p => InMap(p) && p != crop,
    p => WorkerCropApproachPolicy.IsInWorkRange(p, crop));
Check(Finish(trellis, unlimitedTime) == WorkerCropSearchResult.Found, "Trellis approach reachable");
Check(trellis.Goal == new Point(3, 2) && !trellis.Route!.Contains(crop), "Nearest legal trellis approach");

// Goals change while paused: another worker/player can take a crop or reserve its approach.
var available = new HashSet<Point> { new(3, 0), new(6, 0) };
var changing = new WorkerCropRouteSearch(new(0, 0), p => p.Y == 0 && p.X >= 0 && p.X < 10, available.Contains);
var one = new WorkerCropSearchBudget(1, double.PositiveInfinity);
Check(changing.Advance(one) == WorkerCropSearchResult.Searching, "Yield before finding a target");
available.Remove(new(3, 0));
Check(Finish(changing, unlimitedTime) == WorkerCropSearchResult.Found && changing.Goal == new Point(6, 0), "Revalidate goals after another worker claims them");
var reserved = new HashSet<Point>();
var goals = new HashSet<Point> { new(1, 0), new(0, 1) };
for (int i = 0; i < 2; i++)
{
    var search = new WorkerCropRouteSearch(Point.Zero, InMap, p => goals.Contains(p) && !reserved.Contains(p));
    Check(Finish(search, unlimitedTime) == WorkerCropSearchResult.Found, "Second worker finds a different approach");
    Check(reserved.Add(search.Goal), "Standing tiles cannot be reserved twice");
}
var removed = new WorkerCropRouteSearch(Point.Zero, p => p.Y == 0 && p.X >= 0 && p.X <= 3, _ => false);
Check(Finish(removed, unlimitedTime) == WorkerCropSearchResult.Unreachable, "Removed goals exhaust cleanly");
var sealedField = new WorkerCropRouteSearch(Point.Zero, _ => false, p => p == new Point(2, 2));
Check(Finish(sealedField, unlimitedTime) == WorkerCropSearchResult.Unreachable, "Sealed start terminates");
var blocked = false;
var changingFence = new WorkerCropRouteSearch(Point.Zero, p => p.Y == 0 && p.X >= 0 && p.X <= 3 && (!blocked || p.X != 1), p => p.X == 3);
one.Reset();
Check(changingFence.Advance(one) == WorkerCropSearchResult.Searching, "Fence search pauses");
blocked = true;
Check(Finish(changingFence, unlimitedTime) == WorkerCropSearchResult.Unreachable, "Queued tiles recheck newly placed blockers");
var zeroBudget = new WorkerCropSearchBudget(0, double.PositiveInfinity);
Check(new WorkerCropRouteSearch(Point.Zero, InMap, _ => true).Advance(zeroBudget) == WorkerCropSearchResult.Searching, "Spent budget never means no work");
var expiredBudget = new WorkerCropSearchBudget(128, 0);
Check(new WorkerCropRouteSearch(Point.Zero, InMap, _ => true).Advance(expiredBudget) == WorkerCropSearchResult.Searching && expiredBudget.Used == 0, "Time deadline stops search");

// A five-worker, three-consumer, 60-frame update should discover once, not 900 times.
var cache = new WorkerReferenceCache<Shell>();
var world = Enumerable.Range(0, 5).ToDictionary(i => $"worker-{i}", i => new Shell());
int scans = 0;
IEnumerable<KeyValuePair<string, Shell>> Discover() { scans++; return world.ToArray(); }
Shell? Find(string id, int tick, bool force = false) => cache.Find(id, tick, s => s.Live && !s.Detached, Discover, force);
for (int tick = 0; tick < 60; tick++)
    for (int consumer = 0; consumer < 3; consumer++)
        foreach (string id in world.Keys) Check(ReferenceEquals(Find(id, tick), world[id]), "Live reference is reused");
Check(scans == 1, "Batch discovery populates all worker references");
Console.WriteLine($"Worker discovery: {scans} world scan for 900 lookups (previous code performed 900 scans).");
for (int tick = 0; tick < 60; tick++) Check(Find("missing", tick) is null, "Missing worker stays absent");
Check(scans == 1, "Missing worker retries are throttled across consumers");
world["missing"] = new Shell();
Check(ReferenceEquals(Find("missing", 60), world["missing"]) && scans == 2, "Late multiplayer shell discovered after cooldown");
Shell previous = world["worker-0"];
previous.Live = false; // discarded floor / removed shell
world["worker-0"] = new Shell();
Check(Find("worker-0", 61) is null, "Invalid cached reference cannot pass as live");
Check(ReferenceEquals(Find("worker-0", 61, true), world["worker-0"]), "Forced discovery before creation prevents duplicate shells");
Shell saving = world["worker-1"];
saving.Detached = true;
Check(Find("worker-1", 62) is null, "Save-detached reference isn't live");
saving.Detached = false;
int beforeRestore = scans;
Check(ReferenceEquals(Find("worker-1", 63), saving) && scans == beforeRestore, "Restored shell immediately reuses its identity");
world["worker-2"].Live = false;
world.Remove("worker-2");
Check(Find("worker-2", 64, true) is null, "Inactive floor isn't returned as live");
Check(cache.TryGetValue("worker-2", out Shell? stranded) && stranded is not null, "Retain stale shell for host recovery");
Check(WorkerShellLifecyclePolicy.ShouldRecoverCachedWorker(true, false, true), "Discarded mine floor recovers even while still attached");
Check(!WorkerShellLifecyclePolicy.ShouldRecoverCachedWorker(true, true, true), "Active mine floor stays put");
cache.Remove("worker-3");
world.Remove("worker-3");
Check(Find("worker-3", 65) is null && !cache.TryGetValue("worker-3", out _), "Dismissal removes cached shell");
cache.Clear();
int beforeLoad = scans;
Check(ReferenceEquals(Find("worker-0", 0), world["worker-0"]) && scans == beforeLoad + 1, "Save/title reset permits immediate fresh discovery");
Check(Find("late", -1) is null && scans == beforeLoad + 2, "Clock rollback cannot lock discovery forever");
Console.WriteLine($"Performance regressions passed: {assertions} assertions.");

sealed class Shell { public bool Live = true; public bool Detached; }
