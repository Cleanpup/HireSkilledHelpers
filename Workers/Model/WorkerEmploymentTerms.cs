namespace HireSkilledHelpers.Workers;

/// <summary>Shared, visible employment terms used by the roster, menus, and commands.</summary>
internal static class WorkerEmploymentTerms
{
    public const int HiringCost = 500;
    public const int DefaultDailyWage = 100;
    public const int MaximumDailyWageComponent = 100000;
    public static int DailyWage { get; private set; } = DefaultDailyWage;

    public static void ConfigureDailyWage(int dailyWage)
        => DailyWage = Math.Clamp(dailyWage, 0, MaximumDailyWageComponent);
    public const int MaximumWorkers = 12;
    public const int RosterSchemaVersion = 4;
}
