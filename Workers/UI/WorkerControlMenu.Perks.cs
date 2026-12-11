using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace HireSkilledHelpers.Workers;

internal sealed partial class WorkerControlMenu
{
    private const int PerksTabId = 94000, PerkPreviousId = 94001, PerkNextId = 94002, PerkChoiceId = 94010;
    private ClickableComponent perksTabButton = null!, perkPreviousButton = null!, perkNextButton = null!;
    private readonly List<ClickableComponent> perkChoiceButtons = new();
    private readonly List<(Rectangle Bounds, string Text)> perkHoverCards = new();
    private Rectangle perkContent, perkTitle;
    // Applied overview followed by one page per skill. This keeps choices readable in compact windows.
    private int perkPage;

    private void BuildPerkLayout()
    {
        int top = this.ordersBounds.Y + 12;
        this.perkPreviousButton = Button(PerkPreviousId, new(this.ordersBounds.X + 16, top, 42, 36));
        this.perkNextButton = Button(PerkNextId, new(this.ordersBounds.Right - 58, top, 42, 36));
        this.perkTitle = new(this.ordersBounds.X + 64, top, this.ordersBounds.Width - 128, 36);
        this.perkContent = new(this.ordersBounds.X + 16, top + 46, this.ordersBounds.Width - 32,
            Math.Max(1, this.ordersBounds.Bottom - top - 58));
        this.perkChoiceButtons.Clear();
        bool columns = this.perkContent.Height < 240;
        int w = columns ? (this.perkContent.Width - 10) / 2 : this.perkContent.Width;
        int h = columns ? this.perkContent.Height : (this.perkContent.Height - 10) / 2;
        for (int i = 0; i < 2; i++) this.perkChoiceButtons.Add(Button(PerkChoiceId + i,
            new(this.perkContent.X + (columns ? i * (w + 10) : 0), this.perkContent.Y + (columns ? 0 : i * (h + 10)), w, h)));
    }

    private bool HandlePerkClick(int x, int y)
    {
        if (this.perkPreviousButton.containsPoint(x, y) || this.perkNextButton.containsPoint(x, y))
        {
            bool next = this.perkNextButton.containsPoint(x, y);
            this.perkPage = (this.perkPage + (next ? 1 : 5)) % 6;
            this.RebuildLayout(next ? PerkNextId : PerkPreviousId);
            Game1.playSound("smallSelect");
            return true;
        }
        if (this.perkPage == 0)
        {
            for (int i = 3; i < this.perkHoverCards.Count; i++)
                if (this.perkHoverCards[i].Bounds.Contains(x, y))
                {
                    this.perkPage = i - 2;
                    this.RebuildLayout(PerkNextId);
                    Game1.playSound("smallSelect");
                    return true;
                }
            return false;
        }
        for (int i = 0; i < this.perkChoiceButtons.Count; i++)
        {
            if (!this.perkChoiceButtons[i].containsPoint(x, y)) continue;
            if (this.EnsureSelectedHostWorker())
            {
                bool success = this.workerShellManager.TrySelectPerk(this.selectedWorkerId!, (WorkerSkill)(this.perkPage - 1), i + 1, out string message);
                this.SetFeedback(message, !success);
                this.RefreshSnapshots();
            }
            return true;
        }
        return false;
    }

    private void DrawPerksPanel(SpriteBatch b)
    {
        this.perkHoverCards.Clear();
        this.DrawButton(b, this.perkPreviousButton, "<", true, Color.White);
        this.DrawButton(b, this.perkNextButton, ">", true, Color.White);
        var worker = this.GetSelectedWorker();
        if (worker is null)
        {
            this.DrawText(b, WorkerText.Get("menu.select-a-worker-to-view-perks", "Select a worker to view perks."), this.perkContent, MutedInk, true);
            return;
        }
        string id = worker.Value.WorkerId;
        WorkerSkillExperience xp = this.workerShellManager.GetWorkerExperience(id);
        var settings = this.workerShellManager.GetPerkDisplaySettings();
        if (this.perkPage == 0)
        {
            this.DrawSingleLineText(b, WorkerText.Get("wage.overview", "Applied perks · {{wage}}g/day · 1 / 6", ("wage", this.workerShellManager.GetWorkerDailyWage(id))), this.perkTitle, Ink, true);
            var cards = new List<(string Name, string Description, bool Active, int Cost)>
            {
                (WorkerText.Get("menu.endurance", "Endurance"), WorkerText.Get("menu.work-skill-lv-5-stamina", "Work skill Lv. 5: {{stamina}} stamina", ("stamina", settings.EnduranceStamina)), WorkerPerkPolicy.HasStaminaPerk(xp), settings.LevelFiveIncrease),
                (WorkerText.Get("menu.vitality", "Vitality"), WorkerText.Get("menu.combat-lv-5-double-health", "Combat Lv. 5: double health"), WorkerPerkPolicy.HasHealthPerk(xp), settings.LevelFiveIncrease),
                (WorkerText.Get("menu.fleet-footed", "Fleet-footed"), WorkerText.Get("menu.any-skill-lv-7-75-movement-once", "Any skill Lv. 7: +75% movement once"), WorkerPerkPolicy.HasMovementPerk(xp), settings.LevelSevenIncrease),
            };
            foreach (WorkerSkill skill in Enum.GetValues<WorkerSkill>())
            {
                int choice = this.workerShellManager.GetActivePerk(id, skill);
                bool unlocked = WorkerExperiencePolicy.GetLevel(WorkerPerkPolicy.Experience(xp, skill)) >= 10;
                cards.Add((WorkerText.Skill(skill.ToString()), choice > 0 ? WorkerPerkPolicy.Name(skill, choice)
                    : unlocked ? WorkerText.Get("menu.choose-a-lv-10-perk", "Choose a Lv. 10 perk →") : WorkerText.Get("menu.unlocks-at-lv-10", "Unlocks at Lv. 10"), choice > 0, settings.LevelTenIncrease));
            }
            int h = Math.Max(1, (this.perkContent.Height - 18) / 4), w = (this.perkContent.Width - 8) / 2;
            for (int i = 0; i < cards.Count; i++)
            {
                Rectangle bounds = new(this.perkContent.X + (i % 2) * (w + 8), this.perkContent.Y + (i / 2) * (h + 6), w, h);
                var card = cards[i];
                this.DrawCard(b, bounds, card.Active ? PaperShade : Paper, card.Active);
                int titleHeight = Math.Max(1, (h - 12) / 2);
                this.DrawSingleLineText(b, card.Name, new(bounds.X + 8, bounds.Y + 4, w - 16, titleHeight), card.Active ? Leaf : Ink, ellipsize: true);
                string cost = WorkerText.Get("wage.perk-cost", "+{{amount}}g/day", ("amount", card.Cost));
                this.DrawSingleLineText(b, cost + " · " + card.Description, new(bounds.X + 8, bounds.Y + 6 + titleHeight, w - 16, titleHeight), MutedInk, ellipsize: true);
                this.perkHoverCards.Add((bounds, card.Name + ": " + card.Description + "\n" + cost
                    + (card.Active ? WorkerText.Get("menu.active", " (active)") : WorkerText.Get("menu.inactive", " (inactive)"))));
            }
            return;
        }
        WorkerSkill selected = (WorkerSkill)(this.perkPage - 1);
        int level = WorkerExperiencePolicy.GetLevel(WorkerPerkPolicy.Experience(xp, selected));
        this.DrawSingleLineText(b, WorkerText.Get("menu.lv-6", "{{selected}} Lv. {{level}}  •  {{perkPage}} / 6", ("selected", WorkerText.Skill(selected.ToString())), ("level", level), ("perkPage", this.perkPage + 1)), this.perkTitle, Ink, true);
        int active = this.workerShellManager.GetActivePerk(id, selected);
        for (int i = 0; i < 2; i++)
        {
            int choice = i + 1;
            var button = this.perkChoiceButtons[i];
            string status = active == choice ? WorkerText.Get("menu.active-630c2f", "ACTIVE") : level < 10 ? WorkerText.Get("menu.locked-level-10", "LOCKED · LEVEL 10") : Context.IsMainPlayer ? active > 0 ? WorkerText.Get("menu.select-free-switch", "SELECT · FREE SWITCH") : WorkerText.Get("wage.select", "SELECT") : WorkerText.Get("menu.host-selects", "HOST SELECTS");
            this.DrawCard(b, button.bounds, active == choice ? PaperShade : this.IsControlHighlighted(button) ? new Color(255, 239, 198) : Paper, active == choice);
            int titleHeight = Math.Min(30, Math.Max(16, button.bounds.Height / 4));
            this.DrawSingleLineText(b, WorkerPerkPolicy.Name(selected, choice),
                new(button.bounds.X + 12, button.bounds.Y + 8, button.bounds.Width - 24, titleHeight), Ink, ellipsize: true);
            this.DrawSingleLineText(b, status, new(button.bounds.X + 12, button.bounds.Bottom - titleHeight - 8, button.bounds.Width - 24, titleHeight),
                active == choice ? Leaf : MutedInk, maximumScale: .85f);
            string description = WorkerPerkPolicy.Description(selected, choice);
            string cost = active > 0
                ? WorkerText.Get("wage.included", "{{amount}}g/day included", ("amount", settings.LevelTenIncrease))
                : WorkerText.Get("wage.perk-cost", "+{{amount}}g/day", ("amount", settings.LevelTenIncrease));
            this.DrawSingleLineText(b, cost, new(button.bounds.X + 12, button.bounds.Bottom - titleHeight * 2 - 12, button.bounds.Width - 24, titleHeight), Ink, maximumScale: .85f, ellipsize: true);
            int available = button.bounds.Height - titleHeight * 3 - 30;
            if (available >= 24) this.DrawText(b, description,
                new(button.bounds.X + 12, button.bounds.Y + titleHeight + 12, button.bounds.Width - 24, available), MutedInk);
            this.perkHoverCards.Add((button.bounds, description + "\n" + cost + "\n" + status
                + WorkerText.Get("menu.only-one-choice-per-skill-different-skills", ". Only one choice per skill; different skills stack.") + "\n"
                + WorkerText.Get("wage.capstone-help", "Each selected level-10 skill adds {{amount}}g/day. Switching that skill's perk adds no further increase.", ("amount", settings.LevelTenIncrease))));
        }
    }

    private void HoverPerks(int x, int y)
    {
        foreach (var card in this.perkHoverCards)
            if (card.Bounds.Contains(x, y)) { this.hoverText = Game1.parseText(card.Text, Game1.smallFont, Math.Max(160, Math.Min(480, Game1.uiViewport.Width - 64))); return; }
    }
}
