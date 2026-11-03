using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HireSkilledHelpers.Workers;

/// <summary>Display text only. English fallbacks keep pure policies usable without SMAPI.</summary>
internal static class WorkerText
{
    private static Func<string, string?>? translate;
    private static readonly Regex Tokens = new(@"\{\{([A-Za-z]+)\}\}", RegexOptions.Compiled);
    public static void Initialize(Func<string, string?> lookup) => translate = lookup;
    public static string Get(string key, string english, params (string Name, object? Value)[] tokens)
    {
        string template = translate?.Invoke(key) ?? english;
        if (tokens.Length == 0) return template;
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens) values[token.Name] = Convert.ToString(token.Value, CultureInfo.CurrentCulture) ?? string.Empty;
        // Replace in one pass: a worker name containing {{token}} is literal data.
        return Tokens.Replace(template, match => values.TryGetValue(match.Groups[1].Value, out string? value) ? value : match.Value);
    }
    public static string State(string invariantState) => Get("state." + invariantState.Replace(' ', '-').ToLowerInvariant(), invariantState);
    public static string Skill(string invariantSkill) => Get("skill." + invariantSkill.ToLowerInvariant(), invariantSkill);
    public static string Location(string invariantLocation) => Get("area.profile." + invariantLocation, invariantLocation);
    // Translated dialogue cannot inject event commands or unbalance quoted speech.
    public static string EventDialogue(string key, string english) => Get(key, english)
        .Replace('"', '”').Replace('/', '／').Replace('\r', ' ').Replace('\n', ' ');
}
