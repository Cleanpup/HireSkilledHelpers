using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;

namespace HireSkilledHelpers.Workers;

/// <summary>One shared main-thread budget, including failed searches, for the whole crew.</summary>
internal sealed class WorkerCropSearchBudget
{
    private readonly int limit;
    private readonly double milliseconds;
    private readonly Stopwatch clock = new();
    public int Used { get; private set; }
    public WorkerCropSearchBudget(int limit = 128, double milliseconds = 2)
    {
        this.limit = limit;
        this.milliseconds = milliseconds;
    }
    public void Reset() { this.Used = 0; this.clock.Reset(); }
    public bool TrySpend()
    {
        if (this.Used >= this.limit || this.clock.Elapsed.TotalMilliseconds >= this.milliseconds) return false;
        if (!this.clock.IsRunning) this.clock.Start();
        this.Used++;
        return true;
    }
}

internal enum WorkerCropSearchResult { Searching, Found, Unreachable }

/// <summary>Resumable breadth-first search. Each visited tile is tested once, not once per crop.</summary>
internal sealed class WorkerCropRouteSearch
{
    private static readonly Point[] Directions = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
    private readonly Queue<Point> frontier = new();
    private readonly HashSet<Point> seen = new();
    private readonly Dictionary<Point, Point> parents = new();
    private readonly Func<Point, bool> canWalk;
    private readonly Func<Point, bool> isGoal;
    public Point Start { get; }
    public Point Goal { get; private set; }
    public Stack<Point>? Route { get; private set; }
    public int Expanded { get; private set; }

    public WorkerCropRouteSearch(Point start, Func<Point, bool> canWalk, Func<Point, bool> isGoal)
    {
        this.Start = start;
        this.canWalk = canWalk;
        this.isGoal = isGoal;
        this.frontier.Enqueue(start);
        this.seen.Add(start);
    }

    public WorkerCropSearchResult Advance(WorkerCropSearchBudget budget, int perWorkerLimit = 32)
    {
        if (this.Route is not null) return WorkerCropSearchResult.Found;
        int expanded = 0;
        while (this.frontier.Count > 0)
        {
            if (expanded >= perWorkerLimit || !budget.TrySpend()) return WorkerCropSearchResult.Searching;
            Point point = this.frontier.Dequeue();
            expanded++;
            this.Expanded++;
            // Recheck queued tiles: fences/actors may have changed between updates.
            if (point != this.Start && !this.canWalk(point)) continue;
            if (this.isGoal(point))
            {
                this.Goal = point;
                this.Route = new Stack<Point>();
                Point step = point;
                this.Route.Push(step);
                while (this.parents.TryGetValue(step, out Point previous))
                {
                    this.Route.Push(previous);
                    step = previous;
                }
                return WorkerCropSearchResult.Found;
            }
            foreach (Point direction in Directions)
            {
                Point next = new(point.X + direction.X, point.Y + direction.Y);
                if (!this.seen.Add(next) || !this.canWalk(next)) continue;
                this.parents[next] = point;
                this.frontier.Enqueue(next);
            }
        }
        return WorkerCropSearchResult.Unreachable;
    }
}
