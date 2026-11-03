using Microsoft.Xna.Framework;
namespace StardewValley
{
    internal sealed class Tool {}
    internal sealed class Debris
    {
        public readonly int Type, Count, Ground;
        public readonly Vector2 Origin, Source;
        public readonly Color? Color;
        // Capture the arguments actually used to initialize the chunks, rather than only testing the helper.
        public readonly Vector2[] Positions;
        public Debris(int type, int count, Vector2 origin, Vector2 source, int ground, Color? color = null)
        {
            (Type, Count, Origin, Source, Ground, Color) = (type, count, origin, source, ground, color);
            Positions = Enumerable.Repeat(origin - new Vector2(32,32), count).ToArray();
        }
        public Debris(string item, Vector2 origin, Vector2 source) : this(388,1,origin,source,-1) {}
        public Debris(int type, int count, Vector2 origin, Vector2 source, float speed) : this(type,count,origin,source,-1) {}
    }
}
namespace StardewValley.TerrainFeatures
{
    internal sealed class Tree
    {
        public bool performToolAction(StardewValley.Tool tool, int explosion, Vector2 tile) => false;
    }
}
