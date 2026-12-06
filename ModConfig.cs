using StardewModdingAPI;
using HireSkilledHelpers.Workers;

namespace HireSkilledHelpers;

internal sealed class ModConfig
{
    public ModConfig() { }

    public SButton OpenBusinessMenuKey { get; set; } = SButton.B;

    public bool BypassWorkerUnlockEvent { get; set; }
    public int WorkerStartingStamina { get; set; } = WorkerStaminaPolicy.DefaultStartingStamina;
    public int WorkerBaseDailyWage { get; set; } = WorkerEmploymentTerms.DefaultDailyWage;
    public int WorkerLevelFiveDailyRaise { get; set; } = WorkerWagePolicy.DefaultLevelFiveIncrease;
    public int WorkerLevelSevenDailyRaise { get; set; } = WorkerWagePolicy.DefaultLevelSevenIncrease;
    public int WorkerLevelTenDailyRaise { get; set; } = WorkerWagePolicy.DefaultLevelTenIncrease;

    public void ApplyWorkerSettings()
    {
        WorkerStaminaPolicy.Configure(this.WorkerStartingStamina);
        WorkerEmploymentTerms.ConfigureDailyWage(this.WorkerBaseDailyWage);
        WorkerWagePolicy.Configure(this.WorkerLevelFiveDailyRaise, this.WorkerLevelSevenDailyRaise, this.WorkerLevelTenDailyRaise);
    }
}
