using StardewValley;
namespace HireSkilledHelpers.Workers;
// Only unrelated combat/navigation services are replaced. Health reads, initialization,
// persistence and the rest controller compile directly from the production partials.
internal sealed partial class WorkerCombatManager
{
    private const string HealthDataKey = "Cleanpup.FarmingCapitalist/CombatHealth";
    private const string MaxHealthDataKey = "Cleanpup.FarmingCapitalist/CombatMaxHealth";
    private sealed class CombatState
    {
        public int Health, MaxHealth;
        public int HealthDay = -1;
        public bool DefeatedToday;
    }
    private readonly Dictionary<string, CombatState> states = new(StringComparer.OrdinalIgnoreCase);
    private readonly WorkerShellManager shell;
    public WorkerCombatManager(WorkerShellManager shell) => this.shell = shell;
    public void ResetHealthCache() => this.states.Clear();
    public void Damage(string id, int health)
    {
        CombatState state = this.states[id];
        state.Health = health;
        this.shell.RecordCombatHealth(id, health, state.MaxHealth);
        if (health == 0)
        {
            state.DefeatedToday = true;
            this.shell.Entry(id).LastDefeatedDay = Game1.Date.TotalDays;
        }
    }
}
internal static class WorkerCombatAreaCatalog
{
    public const string Mines = "Mines", SkullCavern = "SkullCavern";
}
