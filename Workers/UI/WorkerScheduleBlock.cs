namespace HireSkilledHelpers.Workers;

/// <summary>A joined editor card. Original windows remain intact until the player edits them.</summary>
internal sealed class WorkerScheduleBlock
{
    public WorkerScheduledJob Job { get; }
    public List<WorkerScheduledJob> Parts { get; } = new();

    private WorkerScheduleBlock(WorkerScheduledJob first)
    {
        this.Job = first.Clone();
        this.Parts.Add(first);
    }

    public static List<WorkerScheduleBlock> Join(IEnumerable<WorkerScheduledJob> jobs, IReadOnlySet<string>? editingPartIds = null)
    {
        List<WorkerScheduleBlock> blocks = new();
        foreach (var job in jobs.OrderBy(j => j.Start))
        {
            var previous = blocks.LastOrDefault();
            if (previous is not null && previous.Job.End == job.Start && previous.Job.Task == job.Task
                && string.Equals(previous.Job.Area, job.Area, StringComparison.Ordinal)
                // Keep the block being configured separate from its neighbors. Its own
                // original segments still join, so an established combined card edits as one.
                && (editingPartIds is null || editingPartIds.Contains(previous.Job.Id) == editingPartIds.Contains(job.Id)))
            {
                previous.Job.End = job.End;
                previous.Parts.Add(job);
            }
            else blocks.Add(new(job));
        }
        return blocks;
    }

    /// <summary>Move all windows together, or trim/extend the outside edges of a joined block.</summary>
    public List<WorkerScheduledJob> EditTimes(WorkerScheduledJob edit)
    {
        if (edit.End - edit.Start == this.Job.End - this.Job.Start)
        {
            int offset = edit.Start - this.Job.Start;
            return this.Parts.Select(part =>
            {
                var moved = part.Clone(); moved.Start += offset; moved.End += offset; return moved;
            }).ToList();
        }
        var trimmed = this.Parts.Where(part => part.End > edit.Start && part.Start < edit.End).Select(part =>
        {
            var changed = part.Clone();
            changed.Start = Math.Max(changed.Start, edit.Start);
            changed.End = Math.Min(changed.End, edit.End);
            return changed;
        }).ToList();
        if (trimmed.Count > 0)
        {
            trimmed[0].Start = edit.Start;
            trimmed[^1].End = edit.End;
        }
        return trimmed;
    }
}
