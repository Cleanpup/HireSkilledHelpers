using System.Globalization;
using HireSkilledHelpers.Workers;

int checks = 0;
void Check(bool condition, string message)
{
    checks++;
    if (!condition) throw new Exception(message);
}
float Measure(string text)
{
    float width = 0;
    var elements = StringInfo.GetTextElementEnumerator(text);
    while (elements.MoveNext())
    {
        string value = elements.GetTextElement();
        width += value == " " ? 5 : value == "…" ? 11 : value[0] < 128 ? 9 : 19;
    }
    return width;
}
void Validate(string text, int width, int height, int lineHeight = 26)
{
    var content = WorkerTooltipLayout.Wrap(text, width, height, lineHeight, Measure);
    if (content.Lines.Length == 0)
    {
        Check(content.Width == 0 && content.Height == 0, "Empty content cannot draw a frame.");
        return;
    }
    Check(content.Width <= width - 16 && content.Height <= height - 16, "Content exceeds the viewport.");
    Check(content.Width <= WorkerTooltipLayout.PreferredWidth, "Tooltip is unnecessarily wide.");
    Check(content.LineHeight == lineHeight, "Font must not shrink to fit.");
    foreach (string line in content.Lines)
    {
        Check(Measure(line) <= content.Width - 40, $"Text overflows: {line}");
        Check(!line.Contains('\n') && !line.Contains('\r') && !line.Contains('\t'), "Lines must be normalized.");
        Check(!line.Any(c => char.GetUnicodeCategory(c) == UnicodeCategory.Surrogate) || line.Contains("👩"), "Split surrogate.");
        Check(!line.StartsWith('\u0301'), "Split combining accent.");
    }
    foreach ((int x, int y) in new[] { (0,0), (width,0), (0,height), (width,height), (width/2,height/2), (-500,-500), (int.MaxValue,int.MaxValue) })
    {
        var box = WorkerTooltipLayout.Place(content, width, height, x, y);
        Check(box.X >= 8 && box.Y >= 8 && box.X + box.Width <= width - 8 && box.Y + box.Height <= height - 8,
            "Placement crosses screen edges.");
    }
}
string english = "Start the selected job immediately and pause the saved timetable. Other draft edits are discarded.";
string[] texts =
{
    "", " ", "short tip", english,
    string.Join(" ", Enumerable.Repeat(english, 90)),
    string.Concat(Enumerable.Repeat("如果任务提前完成，工人会休息直到下一个时间段。", 70)),
    string.Concat(Enumerable.Repeat("森の作業が終わったら次の時間までお休みします。", 70)),
    string.Concat(Enumerable.Repeat("작업이 끝나면 다음 일정까지 쉽니다.", 70)),
    string.Concat(Enumerable.Repeat("Custom_Extended_Unbroken_Location_Name_", 200)),
    "l'e\u0301te\u0301 a\u0301me 👩🏽‍🌾 " + english,
    "one\r\ntwo\n\nthree\tfour", new string('X', 100000),
    string.Join("\n", Enumerable.Repeat("line", 1000)),
    "abc    def ghi    jkl mno    pqr " + english,
};
foreach (string text in texts)
foreach (var viewport in new[] { (1920,1080), (1280,720), (800,560), (320,200), (160,120), (80,90), (30,30), (0,0) })
    Validate(text, viewport.Item1, viewport.Item2);
var normal = WorkerTooltipLayout.Wrap(english, 800, 560, 26, Measure);
Check(!normal.Truncated && normal.Lines.Length > 1, "Normal explanation should wrap without truncation.");
Check(string.Join(" ", normal.Lines) == english, "Ordinary word wrap must preserve all text.");
var overflow = WorkerTooltipLayout.Wrap(string.Join(" ", Enumerable.Repeat(english, 30)), 320, 200, 26, Measure);
Check(overflow.Truncated && overflow.Lines[^1].EndsWith("…"), "Height overflow needs a visible ellipsis.");
var unbroken = WorkerTooltipLayout.Wrap(new string('W', 100), 160, 500, 26, Measure);
Check(!unbroken.Truncated && string.Concat(unbroken.Lines) == new string('W',100), "Unbroken names should wrap without losing text.");
var blank = WorkerTooltipLayout.Wrap("\n\n\ncontent", 320, 100, 26, Measure);
Check(blank.Truncated && blank.Lines[^1].EndsWith("…"), "Blank paragraphs must respect height too.");

Random random = new(2048);
string[] parts = { "word", "  ", "longerword", "界", "é", "e\u0301", "👩🏽‍🌾", "\n", "\r\n", "\t" };
for (int i = 0; i < 500; i++)
{
    string text = string.Concat(Enumerable.Range(0, random.Next(1,150)).Select(_ => parts[random.Next(parts.Length)]));
    Validate(text, random.Next(60,1200), random.Next(90,700));
}
Console.WriteLine($"Tooltip checks passed: {checks} assertions (wrapping, graphemes, viewport edges, truncation and readable font size).");
