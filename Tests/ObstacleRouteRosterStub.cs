namespace HireSkilledHelpers.Workers;

// This harness uses task eligibility only. Full roster/persistence behavior is
// exercised with the production WorkerRosterEntry in WorkerExperienceTests.
internal sealed class WorkerRosterEntry
{
    public WorkerProfession Profession { get; set; }
    public WorkerTaskKind AssignedTask { get; set; }
    public WorkerTaskKind? NextDayTask { get; set; }
    public int CompletedTaskDay { get; set; } = -1;
}
