using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace HireSkilledHelpers.Workers;

/// <summary>Correct cosmetic origins at the tree call sites, before the chunks are constructed.</summary>
internal static class WorkerChopEffectPatch
{
    private static readonly ConstructorInfo CosmeticChunks = AccessTools.Constructor(typeof(Debris), new[]
        { typeof(int), typeof(int), typeof(Vector2), typeof(Vector2), typeof(int), typeof(Color?) });
    private static readonly MethodInfo CreateChunks = AccessTools.Method(typeof(WorkerChopEffectPatch), nameof(CreateTreeHitChunks));

    public static void Register(Harmony harmony)
        => harmony.Patch(AccessTools.Method(typeof(Tree), nameof(Tree.performToolAction),
                new[] { typeof(Tool), typeof(int), typeof(Vector2) }),
            transpiler: new HarmonyMethod(typeof(WorkerChopEffectPatch), nameof(RewriteTreeHitEffects)));

    internal static IEnumerable<CodeInstruction> RewriteTreeHitEffects(IEnumerable<CodeInstruction> instructions)
    {
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, CosmeticChunks))
            {
                // Preserve branches and exception-region metadata attached to this allocation.
                CodeInstruction corrected = new(instruction) { opcode = OpCodes.Call, operand = CreateChunks };
                replaced++;
                yield return corrected;
            }
            else yield return instruction;
        }
        if (replaced == 0)
            throw new InvalidOperationException("Could not find the native tree-hit cosmetic debris calls; worker chip correction was not installed.");
    }

    // Directly called from the patched Tree method: constructor inlining cannot bypass the correction.
    internal static Debris CreateTreeHitChunks(int debrisType, int count, Vector2 origin, Vector2 source,
        int groundLevel, Color? color)
    {
        WorkerChopEffectScope.Retarget(debrisType, groundLevel, ref origin, ref source);
        return new Debris(debrisType, count, origin, source, groundLevel, color);
    }
}
