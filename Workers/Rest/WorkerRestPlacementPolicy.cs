using Microsoft.Xna.Framework;

namespace HireSkilledHelpers.Workers;

/// <summary>Two clear floor tiles for a lying farmer; retain access around all reserved bunks.</summary>
internal static class WorkerRestPlacementPolicy
{
    public static IEnumerable<Point> Footprint(Point tile)
    {
        yield return tile;
        yield return tile + new Point(1, 0);
    }

    public static bool Fits(Point tile, Point entry, HashSet<Point> floor, HashSet<Point> protectedTiles,
        HashSet<Point> reserved, Func<Point, bool> available)
    {
        Point[] occupied = Footprint(tile).ToArray();
        if (occupied.Any(p => !floor.Contains(p) || protectedTiles.Contains(p) || reserved.Contains(p) || !available(p))) return false;
        HashSet<Point> blocked = reserved.Concat(occupied).ToHashSet();
        HashSet<Point> accessible = new();
        Queue<Point> pending = new();
        if (!floor.Contains(entry) || blocked.Contains(entry)) return false;
        accessible.Add(entry); pending.Enqueue(entry);
        Point[] directions = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };
        while (pending.TryDequeue(out Point current))
        foreach (Point direction in directions)
        {
            Point next = current + direction;
            if (floor.Contains(next) && !blocked.Contains(next) && accessible.Add(next)) pending.Enqueue(next);
        }
        // A sleeper must not cut off another room, bed, doorway or worker's route.
        return floor.All(p => blocked.Contains(p) || accessible.Contains(p));
    }

    public static IEnumerable<Point> Ordered(HashSet<Point> floor, Point entry)
        => floor.OrderByDescending(p => new[] { new Point(-1, 0), new(0, -1), new(0, 1), new(2, 0) }
                .Count(offset => !floor.Contains(p + offset)))
            .ThenByDescending(p => Math.Abs(p.X - entry.X) + Math.Abs(p.Y - entry.Y))
            .ThenBy(p => p.Y).ThenBy(p => p.X);
}
