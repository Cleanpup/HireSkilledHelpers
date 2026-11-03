namespace HireSkilledHelpers.Workers;

/// <summary>Pure shared rules: resting suspends work, never replaces its saved daily order.</summary>
internal static class WorkerRestPolicy
{
    public const int ReturnAt = 2200;
    public const int SleepBy = 2400;
    public static bool IsLowHealth(int health, int maximum) => maximum > 0 && (long)health * 4 <= maximum;
    public static bool NeedsRest(int time, bool exhausted, bool injured, bool defeated, bool paid)
        => time >= ReturnAt || exhausted || injured || defeated || !paid;
    public static bool IsAvailableCabin(bool hasOwner, bool unclaimedOwner) => !hasOwner || unclaimedOwner;
}
