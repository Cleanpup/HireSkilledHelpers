using System;
using Microsoft.Xna.Framework;

namespace HireSkilledHelpers.Workers;

/// <summary>Coordinates for cosmetic tree chips during a worker's synchronous tool impact.</summary>
internal static class WorkerChopEffectScope
{
    [ThreadStatic]
    private static Scope? current;

    public static IDisposable Begin(Point treeTile, Vector2 workerStandingPosition)
    {
        Scope scope = new(current, new Vector2(treeTile.X * 64 + 32, treeTile.Y * 64 + 32), workerStandingPosition);
        current = scope;
        return scope;
    }

    public static void Retarget(int debrisType, int groundLevel, ref Vector2 debrisOrigin, ref Vector2 playerPosition)
    {
        // Tree.performToolAction uses wood cosmetic chunks (12) with literal groundLevel 0
        // for mature and young-tree hits. Radial destruction effects supply a real
        // tile ground level and must keep their existing spread around the target.
        if (current is not Scope scope || debrisType != 12 || groundLevel != 0) return;
        debrisOrigin = scope.Origin;
        playerPosition = scope.WorkerStandingPosition;
    }

    private sealed class Scope : IDisposable
    {
        private readonly Scope? previous;
        private bool disposed;
        public Vector2 Origin { get; }
        public Vector2 WorkerStandingPosition { get; }
        public Scope(Scope? previous, Vector2 origin, Vector2 workerStandingPosition)
            => (this.previous, this.Origin, this.WorkerStandingPosition) = (previous, origin, workerStandingPosition);
        public void Dispose()
        {
            if (this.disposed) return;
            this.disposed = true;
            current = this.previous;
        }
    }
}
