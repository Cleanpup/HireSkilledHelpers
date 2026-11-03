namespace HireSkilledHelpers.Workers;

/// <summary>A shared sleeping pool for every profession, using the existing worker/day rotation.</summary>
internal static class WorkerSleepingDialogue
{
    public static (string Key, string Text) Select(IReadOnlyDictionary<string, string>? dialogue,
        string workerId, uint dailyOffset)
    {
        if (dialogue is not null)
            foreach (string prefix in new[] { $"{workerId}.Sleeping.", "Sleeping." })
            {
                var lines = dialogue.Where(p => p.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(p.Value))
                    .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToArray();
                if (lines.Length > 0)
                {
                    var selected = lines[(int)(dailyOffset % (uint)lines.Length)];
                    return (selected.Key, selected.Value);
                }
            }
        // Missing/edited assets must not make a sleeping Fisher offer to start casting.
        return ("SleepingFallback", WorkerText.Get("dialogue.Sleeping.1", "Zzz... just five more minutes..."));
    }
}
