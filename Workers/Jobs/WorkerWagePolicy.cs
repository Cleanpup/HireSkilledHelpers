namespace HireSkilledHelpers.Workers;

/// <summary>Daily pay is derived from active distinct perks, never accumulated on selection or reload.</summary>
internal static class WorkerWagePolicy
{
    public const int DefaultLevelFiveIncrease = 400, DefaultLevelSevenIncrease = 500, DefaultLevelTenIncrease = 1000;
    public static int LevelFiveIncrease { get; private set; } = DefaultLevelFiveIncrease;
    public static int LevelSevenIncrease { get; private set; } = DefaultLevelSevenIncrease;
    public static int LevelTenIncrease { get; private set; } = DefaultLevelTenIncrease;

    public static void Configure(int levelFive, int levelSeven, int levelTen)
    {
        LevelFiveIncrease = Math.Clamp(levelFive, 0, WorkerEmploymentTerms.MaximumDailyWageComponent);
        LevelSevenIncrease = Math.Clamp(levelSeven, 0, WorkerEmploymentTerms.MaximumDailyWageComponent);
        LevelTenIncrease = Math.Clamp(levelTen, 0, WorkerEmploymentTerms.MaximumDailyWageComponent);
    }
    private static readonly WorkerSkill[] Skills = Enum.GetValues<WorkerSkill>();

    public static int PerkBonus(WorkerSkillExperience? experience, WorkerPerkChoices? perks)
        => (WorkerPerkPolicy.HasStaminaPerk(experience) ? LevelFiveIncrease : 0)
            + (WorkerPerkPolicy.HasHealthPerk(experience) ? LevelFiveIncrease : 0)
            + (WorkerPerkPolicy.HasMovementPerk(experience) ? LevelSevenIncrease : 0)
            + Skills.Count(skill => WorkerPerkPolicy.Active(experience, perks, skill) > 0) * LevelTenIncrease;

    public static int DailyRate(WorkerSkillExperience? experience, WorkerPerkChoices? perks)
        => WorkerEmploymentTerms.DailyWage + PerkBonus(experience, perks);

    public static bool Synchronize(WorkerRosterEntry entry, bool host, bool worldReady)
    {
        if (!host || !worldReady) return false;
        int rate = DailyRate(entry.Experience, entry.Perks);
        if (entry.DailyWage == rate) return false;
        entry.DailyWage = rate;
        return true;
    }

    public static bool ShouldAttemptPayment(int lastPaidDay, int lastAttemptDay, int today, bool retryUnpaid)
        => lastPaidDay != today && (retryUnpaid || lastAttemptDay != today);
}
