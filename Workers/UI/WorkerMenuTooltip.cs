using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace HireSkilledHelpers.Workers;

/// <summary>Vanilla tooltip frame with readable wrapping and strict viewport bounds.</summary>
internal static class WorkerMenuTooltip
{
    private static string? lastText;
    private static SpriteFont? lastFont;
    private static int lastWidth, lastHeight;
    private static WorkerTooltipLayout.Content? content;

    internal static void Draw(SpriteBatch batch, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        SpriteFont font = Game1.smallFont;
        int width = Game1.uiViewport.Width;
        int height = Game1.uiViewport.Height;
        if (content is null || text != lastText || font != lastFont || width != lastWidth || height != lastHeight)
        {
            lastText = text;
            lastFont = font;
            lastWidth = width;
            lastHeight = height;
            int lineHeight = Math.Max(font.LineSpacing, (int)Math.Ceiling(font.MeasureString("Tg").Y)) + 2;
            content = WorkerTooltipLayout.Wrap(text, width, height, lineHeight, value => font.MeasureString(value).X);
        }
        if (content.Lines.Length == 0) return;
        WorkerTooltipLayout.Placement box = WorkerTooltipLayout.Place(content, width, height, Game1.getMouseX(), Game1.getMouseY());
        // Suppress the native outside shadow so the complete frame stays on screen.
        IClickableMenu.drawTextureBox(batch, Game1.menuTexture, new Rectangle(0, 256, 60, 60),
            box.X, box.Y, box.Width, box.Height, Color.White, drawShadow: false);
        for (int i = 0; i < content.Lines.Length; i++)
            batch.DrawString(font, content.Lines[i], new Vector2(box.X + WorkerTooltipLayout.Padding,
                box.Y + WorkerTooltipLayout.Padding + i * content.LineHeight), Game1.textColor);
    }
}
