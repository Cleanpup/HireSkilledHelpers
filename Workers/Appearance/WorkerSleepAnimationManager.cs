using StardewModdingAPI;
using StardewValley;

namespace HireSkilledHelpers.Workers;

/// <summary>Callback-free native farmer sleeping pose, mirrored to observing farmhands.</summary>
internal sealed class WorkerSleepAnimationManager
{
    public const string DataKey = "Cleanpup.HireSkilledHelpers/Sleeping";
    public const int NativeSleepFrame = 5; // FarmerSprite animation 293's resting/pass-out pose.
    public static int SheetFrame => (WorkerFishingAnimationPolicy.FirstSheetFrame
        + WorkerFishingAnimationPolicy.FramesPerDirection * 4 + 3) / 4 * 4;
    private readonly Dictionary<NPC, int> nextEmote = new();

    public static bool IsSleeping(NPC worker) => worker.modData.ContainsKey(DataKey);
    public void SetSleeping(NPC worker, bool sleeping)
    {
        if (!Context.IsMainPlayer) return;
        if (sleeping)
        {
            if (!worker.modData.ContainsKey(DataKey)) worker.modData[DataKey] = "1";
            this.Apply(worker);
        }
        else
        {
            worker.modData.Remove(DataKey);
            this.Wake(worker);
        }
    }
    private void Apply(NPC worker)
    {
        if (worker.Sprite is null) return;
        if (!this.nextEmote.ContainsKey(worker)) this.nextEmote[worker] = Game1.ticks + 120;
        worker.Sprite.StopAnimation();
        worker.Sprite.CurrentFrame = SheetFrame;
        if (Context.IsMainPlayer && Game1.shouldTimePass() && Game1.activeClickableMenu is null && Game1.CurrentEvent is null
            && Game1.ticks >= this.nextEmote[worker])
        {
            worker.doEmote(24);
            this.nextEmote[worker] = Game1.ticks + 600;
        }
    }
    private void Wake(NPC worker)
    {
        if (this.nextEmote.Remove(worker) && worker.Sprite is not null)
        {
            worker.Sprite.StopAnimation();
            worker.Sprite.CurrentFrame = WorkerCombatSwingPolicy.DirectionRow(worker.FacingDirection) * 4;
        }
    }
    public void Update(IReadOnlySet<NPC> workers)
    {
        foreach (NPC stale in this.nextEmote.Keys.Where(w => !workers.Contains(w)).ToArray()) this.Wake(stale);
        foreach (NPC worker in workers)
            if (IsSleeping(worker)) this.Apply(worker); else this.Wake(worker);
    }
    public void Reset()
    {
        foreach (NPC worker in this.nextEmote.Keys.ToArray())
        {
            if (Context.IsMainPlayer) worker.modData.Remove(DataKey);
            this.Wake(worker);
        }
        this.nextEmote.Clear();
    }
}
