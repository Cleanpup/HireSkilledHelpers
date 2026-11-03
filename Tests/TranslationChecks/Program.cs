using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using HireSkilledHelpers.Workers;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

string root = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
int assertions = 0;
void Check(bool condition, string message)
{
    assertions++;
    if (!condition) throw new Exception(message);
}
Dictionary<string, string> Load(string path)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, path)));
    var pairs = doc.RootElement.EnumerateObject().ToArray();
    Check(pairs.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == pairs.Length, "Duplicate translation keys: " + path);
    return pairs.ToDictionary(p => p.Name, p => p.Value.GetString()!);
}
HashSet<string> Tokens(string text) => Regex.Matches(text, @"\{\{([A-Za-z]+)\}\}").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
var en = Load("i18n/default.json");
var fr = Load("i18n/fr.json");
Check(en.Keys.ToHashSet().SetEquals(fr.Keys), "French must cover the complete default catalog");
foreach (var pair in en)
{
    Check(!string.IsNullOrWhiteSpace(fr[pair.Key]), "Empty French entry " + pair.Key);
    Check(Tokens(pair.Value).SetEquals(Tokens(fr[pair.Key])), "French token mismatch: " + pair.Key);
}
// Standard languages offered in the native language-selection menu (English uses default.json).
var supportedLocales = new HashSet<string> { "fr", "de", "es", "pt", "it", "hu", "tr", "ru", "zh", "ja", "ko" };
var languages = new Dictionary<string, Dictionary<string, string>>();
foreach (string path in Directory.GetFiles(Path.Combine(root, "i18n"), "*.json"))
{
    string locale = Path.GetFileNameWithoutExtension(path);
    if (locale == "default") continue;
    Check(supportedLocales.Contains(locale), "Unexpected standard language file: " + locale);
    var entries = Load("i18n/" + locale + ".json");
    languages[locale] = entries;
    Check(entries.Keys.ToHashSet().SetEquals(en.Keys), "Incomplete translation catalog: " + locale);
    foreach (var pair in en)
    {
        string translated = entries[pair.Key];
        Check(!string.IsNullOrWhiteSpace(translated), "Empty entry: " + locale + ":" + pair.Key);
        string prose = Regex.Replace(pair.Value, @"\{\{[A-Za-z]+\}\}|#\$b#|\$[A-Za-z]+", string.Empty);
        if (Regex.Matches(prose, "[A-Za-z]").Count >= 35)
            Check(translated != pair.Value, "Untranslated English prose: " + locale + ":" + pair.Key);
        Check(Tokens(pair.Value).SetEquals(Tokens(translated)), "Token mismatch: " + locale + ":" + pair.Key);
        Check(!Regex.IsMatch(translated, "[⟪⟫⟦⟧]"), "Unresolved translation marker: " + locale + ":" + pair.Key);
        // CJK suffixes do not create Unicode word boundaries around ASCII commands.
        string[] Protected(string text) => Regex.Matches(Regex.Replace(text, @"[\u3040-\u30FF\u3400-\u9FFF\uAC00-\uD7AF]", " "), @"#\$b#|\$[A-Za-z]+|@|\b(?:workerpermit|SMAPI|SVE|B)\b")
            .Select(m => m.Value).OrderBy(value => value, StringComparer.Ordinal).ToArray();
        Check(Protected(pair.Value).SequenceEqual(Protected(translated)), "Markup/command mismatch: " + locale + ":" + pair.Key);
        Dictionary<string, int> Numbers(string text) => Regex.Matches(Regex.Replace(text, @"(\d+):00\b", "$1"), @"\d+(?:[.,]\d+)*")
            .Select(m => m.Value.Replace(',', '.')).GroupBy(value => value).ToDictionary(g => g.Key, g => g.Count());
        var actualNumbers = Numbers(translated);
        foreach (var number in Numbers(pair.Value))
            Check(actualNumbers.GetValueOrDefault(number.Key) >= number.Value, "Numeric value lost: " + locale + ":" + pair.Key);
        // Extra digits may legitimately translate spelled-out numbers (e.g. level-ten -> niveau 10).
    }
}
if (args.Contains("--require-all"))
    Check(languages.Keys.ToHashSet().SetEquals(supportedLocales), "All eleven non-English standard catalogs are required");
int sites = 0;
foreach (string file in Directory.GetFiles(Path.Combine(root, "Workers"), "*.cs", SearchOption.AllDirectories).Append(Path.Combine(root, "ModEntry.cs")))
{
    var syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
    Check(!syntax.ContainsDiagnostics, "Invalid source syntax: " + file);
    foreach (var call in syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
    {
        if (call.Expression.ToString() is not ("WorkerText.Get" or "WorkerText.EventDialogue")) continue;
        var arguments = call.ArgumentList.Arguments;
        if (arguments.Count < 2 || arguments[0].Expression is not LiteralExpressionSyntax key || arguments[1].Expression is not LiteralExpressionSyntax english) continue;
        string name = key.Token.ValueText, fallback = english.Token.ValueText;
        Check(en.TryGetValue(name, out string? expected), "Missing default key: " + name);
        Check(expected == fallback, "English fallback drift: " + name);
        var provided = arguments.Skip(2).Select(a => a.Expression).OfType<TupleExpressionSyntax>()
            .Select(t => ((LiteralExpressionSyntax)t.Arguments[0].Expression).Token.ValueText).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Check(Tokens(fallback).SetEquals(provided), "Source token mismatch: " + name);
        // Any translation must remain out of native identity/property lookup APIs.
        foreach (var parent in call.Ancestors().OfType<InvocationExpressionSyntax>())
            Check(!Regex.IsMatch(parent.Expression.ToString(), @"(hasOrWillReceiveMail|HaveMailReceived|ItemRegistry\.Create|GetLayer|doesTileHaveProperty|isAtEndPoint|IsTaskAllowed|IsValidLocation)$"), "Translation passed into a game identifier API: " + file);
        sites++;
    }
}
var dialogue = Load("assets/worker-dialogue.json");
Check(dialogue.Count(p => !p.Key.StartsWith("Sleeping.", StringComparison.Ordinal)) == 111,
    "Existing awake dialogue pool size changed");
Check(dialogue.Count(p => p.Key.StartsWith("Sleeping.", StringComparison.Ordinal)) == 6,
    "Six sleeping dialogue variants are required");
foreach (var pair in dialogue) Check(en["dialogue." + pair.Key] == pair.Value, "Default dialogue changed: " + pair.Key);
var sleepKeys = Enumerable.Range(1, 6).Select(i => $"Sleeping.{i}").ToHashSet();
foreach (var locale in languages.Append(new KeyValuePair<string, Dictionary<string, string>>("default", en)))
{
    WorkerText.Initialize(k => locale.Value.GetValueOrDefault(k));
    var translatedDialogue = dialogue.ToDictionary(p => p.Key, p => locale.Value["dialogue." + p.Key]);
    foreach (var profession in Enum.GetValues<WorkerProfession>())
    {
        var seen = new HashSet<string>();
        for (uint day = 0; day < 12; day++)
        {
            var line = WorkerSleepingDialogue.Select(translatedDialogue, "worker-" + (int)profession, day);
            Check(sleepKeys.Contains(line.Key), "Sleeping worker selected awake dialogue: " + locale.Key + ":" + profession);
            Check(line.Text == locale.Value["dialogue." + line.Key], "Wrong sleeping language: " + locale.Key);
            seen.Add(line.Key);
        }
        Check(seen.SetEquals(sleepKeys), "Sleeping daily rotation missed variants: " + locale.Key);
    }
    Check(WorkerSleepingDialogue.Select(null, "worker-1", 0).Text == locale.Value["dialogue.Sleeping.1"],
        "Missing sleeping asset must use a localized sleepy fallback: " + locale.Key);
}
WorkerText.Initialize(_ => null);
var customSleep = new Dictionary<string,string>(dialogue) { ["worker-1.Sleeping.1"] = "Personal sleepy line" };
Check(WorkerSleepingDialogue.Select(customSleep, "worker-1", 99).Text == "Personal sleepy line", "Worker-specific sleeping override lost");
customSleep["worker-1.Sleeping.1"] = " ";
Check(sleepKeys.Contains(WorkerSleepingDialogue.Select(customSleep, "worker-1", 0).Key), "Empty custom sleeping line must fall back to sleeping pool");
Check(WorkerSleepingDialogue.Select(new Dictionary<string,string> { ["Fish.1"] = "Awake" }, "worker-1", 0).Key == "SleepingFallback",
    "Missing sleeping pool must never fall back to work dialogue");
var scriptData = Load("assets/events/farmhand-permit.json");
string template = scriptData["script"];
string Script(Dictionary<string, string> language)
{
    string script = template;
    foreach (string part in new[] { "greeting", "permission", "wages", "goodbye" })
        script = script.Replace("{{permit" + char.ToUpperInvariant(part[0]) + part[1..] + "}}", language["event.permit." + part]);
    return script;
}
string englishEvent = Script(en), frenchEvent = Script(fr);
Check(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(englishEvent))).ToLowerInvariant() == "e6433c21b52dbdfa5ce8ce0f56621a76facc93f29cacd3a671075701dd5533b9", "Original English event script changed");
string Skeleton(string script) => Regex.Replace(script, "speak Lewis \"[^\"]*\"", "speak Lewis \"DIALOGUE\"");
Check(Skeleton(englishEvent) == Skeleton(frenchEvent), "French changed event commands/timing/coordinates");
Check(Regex.Matches(frenchEvent, "speak Lewis").Count == 4, "French changed dialogue count");
foreach (var language in languages)
{
    string localizedEvent = Script(language.Value);
    Check(Skeleton(englishEvent) == Skeleton(localizedEvent), "Event commands changed: " + language.Key);
    Check(Regex.Matches(localizedEvent, "speak Lewis").Count == 4, "Event speech count changed: " + language.Key);
    foreach (string key in new[] { "event.permit.greeting", "event.permit.permission", "event.permit.wages", "event.permit.goodbye" })
        Check(!language.Value[key].Contains('"') && !language.Value[key].Contains('/') && !language.Value[key].Contains('\n'), "Unsafe event speech: " + language.Key + ":" + key);
}


WorkerText.Initialize(k => fr.GetValueOrDefault(k) ?? en.GetValueOrDefault(k));
Check(WorkerText.Get("menu.jobs", "Jobs") == "Travail", "French lookup");
Check(WorkerText.Get("missing", "English fallback") == "English fallback", "Missing entry uses English fallback");
WorkerText.Initialize(k => k == "token-test" ? "{{second}} / {{first}}" : null);
Check(WorkerText.Get("token-test", "{{first}} / {{second}}", ("first", "A"), ("second", "B")) == "B / A", "Translators can reorder tokens");
Check(WorkerText.Get("token-test", "unused", ("first", "{{second}}"), ("second", "B")) == "B / {{second}}", "Worker names cannot inject nested substitutions");
WorkerText.Initialize(k => k == "event-test" ? "bonjour \" / test\nfin" : fr.GetValueOrDefault(k));
string escaped = WorkerText.EventDialogue("event-test", "fallback");
Check(!escaped.Contains('"') && !escaped.Contains('/') && !escaped.Contains('\n'), "Event speech cannot inject event commands");

string Decisions()
{
    var values = new List<string>();
    foreach (var profession in Enum.GetValues<WorkerProfession>())
        foreach (var task in Enum.GetValues<WorkerTaskKind>())
        {
            values.Add($"{(int)profession}:{(int)task}:{WorkerTaskPolicy.IsTaskAllowed(profession, task)}");
            values.Add(WorkerTaskPolicy.ShouldIdleAfterWorkComplete(task, 1200, true, false, false).ToString());
        }
    foreach (var task in Enum.GetValues<WorkerTaskKind>())
        foreach (bool resources in new[] { false, true })
            foreach (bool exits in new[] { false, true })
                values.Add(WorkerMiningPolicy.SelectMode(task, resources, true, exits, false, true).ToString());
    values.Add(WorkerMiningPolicy.GetLocationName(WorkerMiningPolicy.Mines));
    values.Add(WorkerUnlockPolicy.EventId);
    var roster = new WorkerRosterEntry { Profession = WorkerProfession.Farmer, AssignedTask = WorkerTaskKind.WaterCrops };
    WorkerTaskPolicy.AssignTask(roster, WorkerTaskKind.Idle, 12, true);
    values.Add(JsonSerializer.Serialize(roster));
    values.Add(WorkerTaskPolicy.RestoreDailyOrder(roster, 13).ToString());
    values.Add(JsonSerializer.Serialize(roster));
    return string.Join(";", values);
}
WorkerText.Initialize(_ => null);
string decisions = Decisions();
Check(WorkerTaskPolicy.GetProfessionLabel(WorkerProfession.CombatWorker) == "Fighter", "English label parity");
WorkerText.Initialize(k => fr.GetValueOrDefault(k));
Check(WorkerTaskPolicy.GetProfessionLabel(WorkerProfession.CombatWorker) == "Combattant", "French profession label");
Check(WorkerText.State("Idle") == "Au repos" && WorkerText.Skill("Farming") == "Agriculture", "Display state and skill lookup");
Check(decisions == Decisions(), "Translation changed job eligibility, mining, saved enums/orders or unlock identity");
foreach (var language in languages)
{
    WorkerText.Initialize(k => language.Value.GetValueOrDefault(k));
    Check(decisions == Decisions(), "Policy decisions changed in " + language.Key);
    Check(WorkerText.Get("missing", "English fallback") == "English fallback", "Missing-key fallback changed in " + language.Key);
}

var legacyReport = JsonSerializer.Deserialize<WorkerObstacleReport>("{\"Id\":\"old\",\"Message\":\"Legacy text\",\"Task\":0,\"LocationName\":\"Farm\"}")!;
Check(legacyReport.TranslationKey is null && legacyReport.Clone().Message == "Legacy text", "Legacy saved report remains readable");
legacyReport.TranslationKey = "dialogue.obstacle.home";
var report = JsonSerializer.Deserialize<WorkerObstacleReport>(JsonSerializer.Serialize(legacyReport.Clone()))!;
Check(report.TranslationKey == legacyReport.TranslationKey && report.LocationName == "Farm", "Report key persists without changing location identity");
WorkerText.Initialize(_ => null);
Console.WriteLine($"Translation checks passed: {en.Count} entries in {languages.Count} translated catalogs, {dialogue.Count} stable dialogue lines, {sites} source call sites, {assertions} assertions. English event, tokens, safe fallback and locale-independent policies pass.");
