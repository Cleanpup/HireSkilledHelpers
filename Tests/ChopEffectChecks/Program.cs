using HireSkilledHelpers.Workers;
using Microsoft.Xna.Framework;

int assertions = 0;
void Check(bool condition, string message)
{
    assertions++;
    if (!condition) throw new Exception(message);
}
(Vector2 Origin, Vector2 Source) Effect(int type = 12, int ground = 0)
{
    Vector2 origin = new(9000, 8000), source = new(8990, 8010);
    WorkerChopEffectScope.Retarget(type, ground, ref origin, ref source);
    return (origin, source);
}
var vanilla = Effect();
Check(vanilla == (new Vector2(9000, 8000), new Vector2(8990, 8010)), "Normal player chips unchanged");
var worker = new Vector2(1120, 1408);
using (WorkerChopEffectScope.Begin(new(17, 20), worker))
{
    var hit = Effect();
    Check(hit == (new Vector2(1120, 1312), worker), "Worker chips use target tree and worker coordinates");
    Check(Effect(32) == vanilla && Effect(34) == vanilla && Effect(390) == vanilla, "Non-wood cosmetic effects unchanged");
    Check(Effect(12, 1312) == vanilla, "Target-relative radial destruction spread unchanged");
    using (WorkerChopEffectScope.Begin(new(2, 3), new Vector2(160, 320)))
        Check(Effect() == (new Vector2(160, 224), new Vector2(160, 320)), "Nested worker impact gets its own coordinates");
    Check(Effect() == hit, "Nested scope restores previous worker");
    var otherThread = Task.Run(() => Effect()).GetAwaiter().GetResult();
    Check(otherThread == vanilla, "Scope cannot leak to another thread");
}
Check(Effect() == vanilla, "Normal player effects restored after impact");
try
{
    using var scope = WorkerChopEffectScope.Begin(new(5, 6), worker);
    throw new InvalidOperationException("simulated native tool failure");
}
catch (InvalidOperationException) { }
Check(Effect() == vanilla, "Tool exception restores normal effects");
var twice = WorkerChopEffectScope.Begin(new(5, 6), worker);
twice.Dispose(); twice.Dispose();
Check(Effect() == vanilla, "Repeated disposal is safe");
Console.WriteLine($"Chop effect checks passed: {assertions} assertions; target/worker coordinates, normal player isolation, radial effects, nested impacts, exceptions and thread isolation.");

// Run the actual transpiler and factory, not just the coordinate-selection policy.
var cosmetic = typeof(StardewValley.Debris).GetConstructor(new[] {typeof(int),typeof(int),typeof(Vector2),typeof(Vector2),typeof(int),typeof(Color?)})!;
var itemCtor = typeof(StardewValley.Debris).GetConstructor(new[] {typeof(string),typeof(Vector2),typeof(Vector2)})!;
var resourceCtor = typeof(StardewValley.Debris).GetConstructor(new[] {typeof(int),typeof(int),typeof(Vector2),typeof(Vector2),typeof(float)})!;
var labelMethod = new System.Reflection.Emit.DynamicMethod("labels", typeof(void), Type.EmptyTypes);
var label = labelMethod.GetILGenerator().DefineLabel();
var allocation = new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Newobj, cosmetic);
allocation.labels.Add(label);
allocation.blocks.Add(new HarmonyLib.ExceptionBlock(HarmonyLib.ExceptionBlockType.BeginExceptionBlock));
var originals = new[] {allocation, new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Newobj, itemCtor),
    new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Newobj, cosmetic),
    new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Newobj, resourceCtor)};
var rewritten = WorkerChopEffectPatch.RewriteTreeHitEffects(originals).ToArray();
Check(rewritten.Count(i=>i.opcode==System.Reflection.Emit.OpCodes.Call)==2,"Both mature and young tree chip call sites must be corrected");
Check(ReferenceEquals(rewritten[1], originals[1]) && ReferenceEquals(rewritten[3], originals[3]),"Collectible item/resource constructors must remain untouched");
Check(rewritten[0].labels.Contains(label) && rewritten[0].blocks.Count==1,"Branches and exception metadata must be preserved");
Check(originals[0].opcode==System.Reflection.Emit.OpCodes.Newobj,"Do not mutate another transpiler's input");
bool missingSite=false;
try { _=WorkerChopEffectPatch.RewriteTreeHitEffects(new[]{originals[1]}).ToArray(); }
catch(InvalidOperationException) {missingSite=true;}
Check(missingSite,"Missing native calls must fail visibly rather than silently leave the bug");

// Execute the rewritten allocation IL to observe the actual particle-construction arguments.
var parameters=new[]{typeof(int),typeof(int),typeof(Vector2),typeof(Vector2),typeof(int),typeof(Color?)};
var dynamicHit=new System.Reflection.Emit.DynamicMethod("worker_tree_chip_hit",typeof(StardewValley.Debris),parameters,typeof(WorkerChopEffectPatch).Module,true);
var emitter=dynamicHit.GetILGenerator();
for(short i=0;i<parameters.Length;i++)emitter.Emit(System.Reflection.Emit.OpCodes.Ldarg,i);
emitter.Emit(rewritten[0].opcode,(System.Reflection.MethodInfo)rewritten[0].operand);
emitter.Emit(System.Reflection.Emit.OpCodes.Ret);
var create=(Func<int,int,Vector2,Vector2,int,Color?,StardewValley.Debris>)dynamicHit.CreateDelegate(typeof(Func<int,int,Vector2,Vector2,int,Color?,StardewValley.Debris>));
Vector2 playerOrigin=new(9000,8000),playerSource=new(8990,8010);
var ordinary=create(12,3,playerOrigin,playerSource,0,Color.Brown);
Check(ordinary.Origin==playerOrigin&&ordinary.Source==playerSource,"Normal player hit remains unchanged through the rewritten call site");
using(WorkerChopEffectScope.Begin(new(17,20),worker))
{
 var chips=create(12,3,playerOrigin,playerSource,0,Color.Brown);
 Check(chips.Positions.All(p=>p==new Vector2(1088,1280)),"Created chips must appear at the worker's tree, not at the farmer");
 Check(chips.Source==worker&&chips.Count==3&&chips.Color==Color.Brown,"Preserve chunk count/color and use worker trajectory source");
 var radial=create(12,4,playerOrigin,playerSource,100,Color.Green);
 Check(radial.Origin==playerOrigin&&radial.Ground==100,"Do not retarget target-relative radial effects");
}
Check(create(12,1,playerOrigin,playerSource,0,null).Origin==playerOrigin,"Next player swing must not inherit a worker origin");

// Inspect the installed game's real Tree method and validate every matching native call signature.
if(args.Length>0)
{
 using var game=Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(args[0],"Stardew Valley.dll"));
 var tree=game.MainModule.Types.Single(t=>t.FullName=="StardewValley.TerrainFeatures.Tree");
 var hit=tree.Methods.Single(m=>m.Name=="performToolAction");
 var calls=hit.Body.Instructions.Where(i=>i.OpCode==Mono.Cecil.Cil.OpCodes.Newobj&&i.Operand is Mono.Cecil.MethodReference m&&m.DeclaringType.FullName=="StardewValley.Debris").ToArray();
 string[] expected={"System.Int32","System.Int32","Microsoft.Xna.Framework.Vector2","Microsoft.Xna.Framework.Vector2","System.Int32","System.Nullable`1<Microsoft.Xna.Framework.Color>"};
 int matched=calls.Count(i=>((Mono.Cecil.MethodReference)i.Operand).Parameters.Select(p=>p.ParameterType.FullName).SequenceEqual(expected));
 Check(matched==2,"Installed game must have both expected mature/young-tree cosmetic allocation sites");
 Check(calls.Length>matched,"Installed game fixture must also include collectible allocations excluded by the patch");
 Console.WriteLine($"Installed game IL verified: {matched} tree-hit cosmetic sites; {calls.Length-matched} collectible sites excluded.");
}
Console.WriteLine($"Tree call-site regression checks passed: {assertions} total assertions.");
