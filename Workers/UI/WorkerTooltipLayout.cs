using System.Globalization;
using System.Text;

namespace HireSkilledHelpers.Workers;

/// <summary>Measured, bounded tooltip text, independent of the game and rendering state.</summary>
internal static class WorkerTooltipLayout
{
    internal const int Margin = 8;
    internal const int Padding = 20;
    internal const int PreferredWidth = 480;

    internal sealed record Content(string[] Lines, int Width, int Height, int LineHeight, bool Truncated);
    internal readonly record struct Placement(int X, int Y, int Width, int Height);

    internal static Content Wrap(string text, int viewportWidth, int viewportHeight, int lineHeight, Func<string, float> measure)
    {
        int width = Math.Min(PreferredWidth, viewportWidth - Margin * 2);
        int height = viewportHeight - Margin * 2;
        lineHeight = Math.Max(1, lineHeight);
        int textWidth = width - Padding * 2;
        int maxLines = (height - Padding * 2) / lineHeight;
        if (string.IsNullOrWhiteSpace(text) || textWidth <= 0 || maxLines <= 0)
            return new Content(Array.Empty<string>(), 0, 0, lineHeight, false);

        // Enumerate text elements, not UTF-16 characters: never split accents or emoji.
        // Stop once the visible lines are full; very large mod-provided strings stay bounded.
        List<string> lines = new();
        StringBuilder current = new();
        bool truncated = false;
        bool stopped = false;
        int lastSpace = -1;
        int inspected = 0;
        TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            if (++inspected > 8192) { truncated = true; break; }
            if (element == "\r") continue;
            if (element is "\n" or "\r\n")
            {
                lines.Add(current.ToString().TrimEnd());
                current.Clear();
                lastSpace = -1;
                if (lines.Count == maxLines)
                {
                    truncated = elements.MoveNext();
                    stopped = true;
                    break;
                }
                continue;
            }
            bool space = string.IsNullOrWhiteSpace(element);
            if (space) element = " ";
            if (space && current.Length == 0) continue;
            string candidate = current.ToString() + element;
            if (measure(candidate) <= textWidth)
            {
                if (space) lastSpace = current.Length;
                current.Append(element);
                continue;
            }

            // Prefer a word boundary, falling back to grapheme wrapping for CJK and
            // unbroken map names. A glyph wider than the viewport is safely omitted.
            if (current.Length == 0) { truncated = true; stopped = true; break; }
            if (!space && lastSpace >= 0)
            {
                string previous = current.ToString();
                lines.Add(previous[..lastSpace].TrimEnd());
                current.Clear().Append(previous[(lastSpace + 1)..]);
            }
            else
            {
                lines.Add(current.ToString().TrimEnd());
                current.Clear();
            }
            lastSpace = -1;
            if (lines.Count == maxLines) { truncated = true; stopped = true; break; }
            if (!space)
            {
                if (measure(current.ToString() + element) > textWidth)
                {
                    // The carried word may itself fill a line.
                    lines.Add(current.ToString());
                    current.Clear();
                    if (lines.Count == maxLines) { truncated = true; stopped = true; break; }
                }
                if (measure(element) > textWidth) { truncated = true; stopped = true; break; }
                current.Append(element);
            }
        }
        if (!stopped && current.Length > 0 && lines.Count < maxLines) lines.Add(current.ToString().TrimEnd());
        if (truncated)
        {
            if (lines.Count == 0) lines.Add("");
            lines[^1] = Ellipsize(lines[^1], textWidth, measure);
        }
        if (lines.Count == 0) return new Content(Array.Empty<string>(), 0, 0, lineHeight, false);
        int usedWidth = (int)Math.Ceiling(lines.Max(measure));
        return new Content(lines.ToArray(), Math.Min(width, Math.Max(Padding * 2, usedWidth + Padding * 2)),
            lines.Count * lineHeight + Padding * 2, lineHeight, truncated);
    }

    private static string Ellipsize(string text, int width, Func<string, float> measure)
    {
        const string ellipsis = "…";
        if (measure(ellipsis) > width) return "";
        text = text.TrimEnd();
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int count = starts.Length;
        while (measure(text + ellipsis) > width && count > 0)
            text = text[..starts[--count]];
        return text.TrimEnd() + ellipsis;
    }

    internal static Placement Place(Content content, int viewportWidth, int viewportHeight, int anchorX, int anchorY)
    {
        if (content.Lines.Length == 0) return default;
        int maxX = Math.Max(Margin, viewportWidth - Margin - content.Width);
        int maxY = Math.Max(Margin, viewportHeight - Margin - content.Height);
        long x = (long)anchorX + 24;
        long y = (long)anchorY + 24;
        if (x > maxX) x = (long)anchorX - content.Width - 16;
        if (y > maxY) y = (long)anchorY - content.Height - 16;
        return new Placement((int)Math.Clamp(x, Margin, maxX), (int)Math.Clamp(y, Margin, maxY), content.Width, content.Height);
    }
}
