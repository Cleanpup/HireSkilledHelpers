namespace HireSkilledHelpers.Workers;

/// <summary>Saved timetable. Minutes are absolute minutes after midnight, never HHMM.</summary>
internal sealed class WorkerDaySchedule
{
    public bool Enabled { get; set; }
    public bool RepeatDaily { get; set; } = true;
    public int StartDay { get; set; } = -1;
    public List<WorkerScheduledJob> Jobs { get; set; } = new();
    // Persist the last applied window so completed work cannot restart on reload.
    public int AppliedDay { get; set; } = -1;
    public string AppliedWindow { get; set; } = string.Empty;

    public WorkerDaySchedule Clone() => new()
    {
        Enabled = this.Enabled, RepeatDaily = this.RepeatDaily, StartDay = this.StartDay,
        Jobs = (this.Jobs ?? new()).Where(j => j is not null).Select(j => j.Clone()).ToList(),
        AppliedDay = this.AppliedDay, AppliedWindow = this.AppliedWindow ?? string.Empty,
    };
}

internal sealed class WorkerScheduledJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public WorkerTaskKind Task { get; set; }
    public string Area { get; set; } = "Farm";
    public int Start { get; set; } = 360;
    public int End { get; set; } = 480;
    public WorkerScheduledJob Clone() => (WorkerScheduledJob)this.MemberwiseClone();
    public string WindowKey => $"{this.Id}|{(int)this.Task}|{this.Area}|{this.Start}|{this.End}";
}
