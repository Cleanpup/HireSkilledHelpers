using Microsoft.Xna.Framework;

namespace HireSkilledHelpers.Workers;

/// <summary>Bound home placement to actual traversable floor connected to the current house entrance.</summary>
internal static class WorkerHomePlacementPolicy
{
    public static HashSet<Point> Reachable(int width, int height, Point entry, Func<Point, bool> hasClearFloor)
    {
        bool Open(Point tile) => tile.X >= 0 && tile.Y >= 0 && tile.X < width && tile.Y < height && hasClearFloor(tile);
        HashSet<Point> reached = new();
        if (!Open(entry)) return reached;
        Queue<Point> pending = new();
        reached.Add(entry);
        pending.Enqueue(entry);
        Point[] directions = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
        while (pending.TryDequeue(out Point tile))
        foreach (Point direction in directions)
        {
            Point next = tile + direction;
            if (Open(next) && reached.Add(next)) pending.Enqueue(next);
        }
        return reached;
    }
}
