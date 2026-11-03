using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace HireSkilledHelpers.Workers;

/// <summary>A draft editor: only Save commits the timetable. Native frames and icons match the business menu.</summary>
internal sealed class WorkerScheduleMenu : IClickableMenu
{
    private readonly WorkerControlMenu parent;
    private readonly WorkerShellManager shell;
    private readonly WorkerBehaviorManager behavior;
    private readonly WorkerSummarySnapshot worker;
    private readonly WorkerDaySchedule draft;
    private readonly Dictionary<int, ClickableComponent> controls = new();
    private readonly List<(Rectangle Bounds, WorkerScheduledJob Job)> cards = new();
    private List<WorkerScheduleBlock> blocks = new();
    // Transient editor selection only; never persist this boundary in a worker's plan.
    private readonly HashSet<string> editingPartIds = new(StringComparer.Ordinal);
    private readonly Rectangle[] columns = new Rectangle[2];
    private string? selectedId;
    private WorkerScheduledJob? dragging;
    private Point dragOrigin;
    private int dragOffset;
    private bool moved;
    private float scale;
    private string feedback = string.Empty, hover = string.Empty;
    private bool error;
    private static readonly Color Ink = new(91, 48, 30), Green = new(85, 128, 61), MutedInk = new(139, 105, 66), Paper = new(255, 242, 207);
    private bool Editable => Context.IsMainPlayer && this.shell.IsFeatureUnlocked;
    private WorkerScheduleBlock? SelectedBlock => this.blocks.FirstOrDefault(b => b.Job.Id == this.selectedId);
    private WorkerScheduledJob? Selected => this.SelectedBlock?.Job;

    public WorkerScheduleMenu(WorkerControlMenu parent, WorkerShellManager shell, WorkerBehaviorManager behavior,
        WorkerSummarySnapshot worker, WorkerTaskKind? task)
    {
        this.parent = parent; this.shell = shell; this.behavior = behavior; this.worker = worker;
        this.draft = shell.GetSchedule(worker.WorkerId);
        this.selectedId = this.draft.Jobs.FirstOrDefault()?.Id;
        if (task is WorkerTaskKind kind && this.Editable) this.AddJob(kind);
        this.Layout();
        this.shell.TraceScheduleEditor(worker.WorkerId, "opened", $"editable={this.Editable}; requestedTask={task?.ToString() ?? "view"}; draftJobs={this.draft.Jobs.Count}; live plan unchanged");
    }

    private Rectangle R(int x, int y, int width, int height) => new(this.xPositionOnScreen + (int)(x * this.scale),
        this.yPositionOnScreen + (int)(y * this.scale), Math.Max(1, (int)(width * this.scale)), Math.Max(1, (int)(height * this.scale)));

    private void Layout()
    {
        this.scale = Math.Min(1f, Math.Min((Game1.uiViewport.Width - 32) / 1080f, (Game1.uiViewport.Height - 32) / 720f));
        this.scale = Math.Max(0.25f, this.scale);
        this.width = (int)(1080 * this.scale); this.height = (int)(720 * this.scale);
        this.xPositionOnScreen = (Game1.uiViewport.Width - this.width) / 2;
        this.yPositionOnScreen = (Game1.uiViewport.Height - this.height) / 2;
        this.columns[0] = this.R(88, 180, 258, 416);
        this.columns[1] = this.R(436, 180, 258, 416);
        this.controls.Clear();
        this.AddControl(1, this.R(750, 30, 290, 36)); // enabled
        this.AddControl(2, this.R(750, 76, 290, 36)); // repeat
        this.AddControl(3, this.R(750, 232, 290, 48)); // task
        this.AddControl(4, this.R(750, 292, 290, 44)); // location
        this.AddControl(5, this.R(750, 384, 36, 36));
        this.AddControl(6, this.R(1004, 384, 36, 36));
        this.AddControl(7, this.R(750, 472, 36, 36));
        this.AddControl(8, this.R(1004, 472, 36, 36));
        this.AddControl(9, this.R(750, 548, 138, 44));
        this.AddControl(10, this.R(902, 548, 138, 44));
        this.AddControl(11, this.R(32, 662, 180, 40)); // now
        this.AddControl(12, this.R(750, 662, 138, 40)); // cancel
        this.AddControl(13, this.R(902, 662, 138, 40)); // save
        this.AddControl(14, this.R(662, 72, 36, 36)); // help
        for (int c = 0; c < 2; c++)
            for (int n = 0; n < 16; n++)
            {
                Rectangle col = this.columns[c];
                int y = col.Y + n * col.Height / 16;
                this.AddControl(200 + c * 16 + n, new(col.X, y, col.Width, col.Y + (n + 1) * col.Height / 16 - y));
            }
        this.RebuildCards();
        this.allClickableComponents = this.controls.Values.ToList();
        foreach (var control in this.allClickableComponents)
        {
            control.leftNeighborID = this.Neighbor(control, -1, 0);
            control.rightNeighborID = this.Neighbor(control, 1, 0);
            control.upNeighborID = this.Neighbor(control, 0, -1);
            control.downNeighborID = this.Neighbor(control, 0, 1);
        }
        this.currentlySnappedComponent = this.controls[13];
    }

    private void AddControl(int id, Rectangle bounds) => this.controls[id] = new(bounds, id.ToString()) { myID = id };
    private int Neighbor(ClickableComponent from, int dx, int dy)
    {
        var p = from.bounds.Center;
        return this.controls.Values.Where(c => c != from)
            .Select(c => new { C = c, X = c.bounds.Center.X - p.X, Y = c.bounds.Center.Y - p.Y })
            .Where(v => dx == 0 ? v.Y * dy > 0 : v.X * dx > 0)
            .OrderBy(v => dx == 0 ? Math.Abs(v.Y) + Math.Abs(v.X) * 3 : Math.Abs(v.X) + Math.Abs(v.Y) * 3)
            .Select(v => v.C.myID).FirstOrDefault(-1);
    }
    public override void snapToDefaultClickableComponent() { this.currentlySnappedComponent = this.controls[13]; this.snapCursorToCurrentSnappedComponent(); }
    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) { this.dragging = null; this.Layout(); }
    public override void receiveKeyPress(Keys key)
    {
        if (key == Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key)) this.RequestClose();
        else base.receiveKeyPress(key);
    }
    public override void receiveGamePadButton(Buttons button)
    {
        if (button == Buttons.B) this.RequestClose(); else base.receiveGamePadButton(button);
    }
    public void RequestClose() => this.ReturnToParent("cancelled", "Unsaved draft edits discarded; live plan unchanged");
    private void ReturnToParent(string result, string details)
    {
        this.shell.TraceScheduleEditor(this.worker.WorkerId, result, details);
        Game1.activeClickableMenu = this.parent; Game1.playSound("bigDeSelect");
    }

    private string DefaultArea(WorkerTaskKind task) => task == WorkerTaskKind.Idle ? "Farm"
        : task == WorkerTaskKind.Fish ? this.worker.FishingArea
        : WorkerExplorationPolicy.IsExpedition(task) ? this.worker.ExplorationArea
        : WorkerMiningPolicy.IsMiningTask(task) ? this.worker.MiningArea
        : task == WorkerTaskKind.SlayMonsters ? this.worker.CombatArea
        : this.worker.Profession == WorkerProfession.Forager ? this.worker.ForageLocationName : "Farm";

    private void AddJob(WorkerTaskKind task)
    {
        var job = new WorkerScheduledJob { Task = task, Area = this.DefaultArea(task) };
        int now = Math.Clamp((WorkerSchedulePolicy.Minute(Game1.timeOfDay) + 29) / 30 * 30, 360, 1290);
        // Prefer a two-hour block at/after now, then the first free half-hour anywhere in the day.
        foreach (int duration in new[] { 120, 30 })
            foreach (int minute in Enumerable.Range(0, 32).Select(n => 360 + ((now - 360 + n * 30) % 960)))
            {
                job.Start = minute; job.End = minute + duration;
                if (!WorkerSchedulePolicy.Fits(this.draft.Jobs, job)) continue;
                this.draft.Jobs.Add(job); this.selectedId = job.Id; this.draft.Enabled = true;
                this.KeepBlockEditable(new[] { job });
                this.shell.TraceScheduleEditor(this.worker.WorkerId, "draft-add", WorkerScheduleTrace.Job(job));
                this.feedback = WorkerText.Get("schedule.drag", "Drag jobs to move them. Use the arrows to adjust times."); this.error = false;
                return;
            }
        this.feedback = WorkerText.Get("schedule.full", "The day is full. Shorten or remove a job first."); this.error = true;
    }

    private void KeepBlockEditable(IEnumerable<WorkerScheduledJob> parts)
    {
        this.editingPartIds.Clear();
        this.editingPartIds.UnionWith(parts.Select(p => p.Id));
    }
    private void SelectCard(string id)
    {
        // Finish the prior edit before selecting another card. Rebuild first because
        // the completed block may now join the card being selected.
        if (!this.editingPartIds.Contains(id)) this.editingPartIds.Clear();
        this.selectedId = id;
        this.RebuildCards();
    }
    private void RebuildCards()
    {
        this.editingPartIds.IntersectWith(this.draft.Jobs.Select(j => j.Id));
        this.blocks = WorkerScheduleBlock.Join(this.draft.Jobs, this.editingPartIds);
        // Preserve selection when a completed edit joins an earlier card.
        this.selectedId = this.blocks.FirstOrDefault(b => b.Parts.Any(p => p.Id == this.selectedId))?.Job.Id;
        this.cards.Clear();
        foreach (var block in this.blocks)
            for (int c = 0; c < 2; c++)
            {
                Rectangle bounds = this.JobBounds(block.Job, c);
                if (!bounds.IsEmpty) this.cards.Add((bounds, block.Job));
            }
    }
    private Rectangle JobBounds(WorkerScheduledJob job, int column)
    {
        int start = 360 + column * 480, from = Math.Max(start, job.Start), until = Math.Min(start + 480, job.End);
        if (until <= from) return Rectangle.Empty;
        Rectangle col = this.columns[column];
        int y = col.Y + (from - start) * col.Height / 480;
        int end = col.Y + (until - start) * col.Height / 480;
        return new(col.X + 3, y + 1, col.Width - 6, Math.Max(1, end - y - 2));
    }
    private int? MinuteAt(int x, int y)
    {
        for (int c = 0; c < 2; c++)
            if (this.columns[c].Contains(x, y))
                return 360 + c * 480 + Math.Clamp((y - this.columns[c].Y) * 16 / this.columns[c].Height, 0, 15) * 30;
        return null;
    }
    private void EditTime(int startDelta, int endDelta)
    {
        if (this.Selected is not { } selected) return;
        var edit = selected.Clone(); edit.Start += startDelta; edit.End += endDelta;
        this.ApplyEdit(edit);
    }
    private bool FitsBlock(WorkerScheduledJob edit)
    {
        var block = this.blocks.FirstOrDefault(b => b.Job.Id == edit.Id);
        return WorkerSchedulePolicy.Fits(this.draft.Jobs.Where(j => block is null || !block.Parts.Any(p => p.Id == j.Id)), edit);
    }
    private void ApplyEdit(WorkerScheduledJob edit)
    {
        var block = this.blocks.FirstOrDefault(b => b.Job.Id == edit.Id);
        if (block is null) return;
        var partIds = block.Parts.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        if (!this.FitsBlock(edit))
        {
            this.shell.TraceScheduleEditor(this.worker.WorkerId, "edit-rejected", "Overlap or out-of-day drop/time edit; original retained; " + WorkerScheduleTrace.Job(edit));
            this.feedback = WorkerText.Get("schedule.invalid", "Jobs must fit between 06:00 and 22:00 without overlapping."); this.error = true; return;
        }
        var edited = block.EditTimes(edit);
        if (edited.Count == 0) return;
        this.shell.TraceScheduleEditor(this.worker.WorkerId, "draft-move-or-resize", $"before={WorkerScheduleTrace.Job(block.Job)}; after={WorkerScheduleTrace.Job(edit)}; joinedWindows={block.Parts.Count}");
        this.draft.Jobs.RemoveAll(j => partIds.Contains(j.Id));
        this.draft.Jobs.AddRange(edited);
        this.KeepBlockEditable(edited);
        this.selectedId = edited[0].Id;
        this.feedback = string.Empty; this.error = false; this.RebuildCards();
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        int control = this.controls.Values.FirstOrDefault(c => c.myID < 200 && c.containsPoint(x, y))?.myID ?? -1;
        if (control == 12) { this.RequestClose(); return; }
        if (control == 14) return;
        if (!this.Editable)
        {
            if (this.cards.LastOrDefault(card => card.Bounds.Contains(x, y)).Job is { } viewed)
                this.SelectCard(viewed.Id);
            return;
        }
        var selected = this.Selected;
        switch (control)
        {
            case 1: this.draft.Enabled = !this.draft.Enabled; this.shell.TraceScheduleEditor(this.worker.WorkerId, "draft-toggle", $"enabled={this.draft.Enabled}"); break;
            case 2: this.draft.RepeatDaily = !this.draft.RepeatDaily; this.shell.TraceScheduleEditor(this.worker.WorkerId, "draft-repeat", $"repeatDaily={this.draft.RepeatDaily}"); break;
            case 3:
                if (selected is null) { this.AddJob(WorkerTaskPolicy.GetTasks(this.worker.Profession)[0]); break; }
                var tasks = WorkerTaskPolicy.GetTasks(this.worker.Profession).ToList();
                WorkerTaskKind nextTask = tasks[(tasks.IndexOf(selected.Task) + 1) % tasks.Count];
                this.KeepBlockEditable(this.SelectedBlock!.Parts);
                foreach (var part in this.SelectedBlock!.Parts) { part.Task = nextTask; part.Area = this.DefaultArea(nextTask); }
                break;
            case 4:
                if (selected is null) break;
                var areas = WorkerScheduleAreas.Options(this.worker.Profession, selected.Task).ToList();
                if (areas.Count > 0)
                {
                    string nextArea = areas[(areas.IndexOf(selected.Area) + 1) % areas.Count];
                    this.KeepBlockEditable(this.SelectedBlock!.Parts);
                    foreach (var part in this.SelectedBlock!.Parts) part.Area = nextArea;
                }
                break;
            case 5: this.EditTime(-30, 0); break;
            case 6: this.EditTime(30, 0); break;
            case 7: this.EditTime(0, -30); break;
            case 8: this.EditTime(0, 30); break;
            case 9: this.AddJob(selected?.Task ?? WorkerTaskPolicy.GetTasks(this.worker.Profession)[0]); break;
            case 10:
                if (this.SelectedBlock is { } removed)
                {
                    this.shell.TraceScheduleEditor(this.worker.WorkerId, "draft-remove", $"{WorkerScheduleTrace.Job(removed.Job)}; joinedWindows={removed.Parts.Count}");
                    foreach (var part in removed.Parts) this.draft.Jobs.Remove(part);
                }
                this.selectedId = this.draft.Jobs.FirstOrDefault()?.Id; break;
            case 11:
                if (selected is null) break;
                if (this.behavior.TryStartScheduleJobNow(this.worker.WorkerId, selected, out this.feedback)) this.ReturnToParent("start-now", "Immediate job requested; other draft edits discarded");
                else this.error = true;
                break;
            case 13:
                if (this.shell.TrySaveSchedule(this.worker.WorkerId, this.draft, out this.feedback)) this.ReturnToParent("saved", "Draft committed to worker timetable");
                else this.error = true;
                break;
            default:
                if (this.cards.LastOrDefault(card => card.Bounds.Contains(x, y)).Job is { } hit)
                {
                    this.SelectCard(hit.Id);
                    if (this.Selected is not { } chosen) return;
                    this.dragging = chosen.Clone();
                    this.dragOffset = (this.MinuteAt(x, y) ?? chosen.Start) - chosen.Start;
                    this.dragOrigin = new(x, y); this.moved = false; return;
                }
                // Click-to-place is also available with controller A; dragging is never required.
                if (selected is not null && this.MinuteAt(x, y) is int minute)
                {
                    var edit = selected.Clone(); edit.End = minute + (edit.End - edit.Start); edit.Start = minute;
                    this.ApplyEdit(edit);
                }
                return;
        }
        this.RebuildCards();
        Game1.playSound("smallSelect");
    }
    public override void leftClickHeld(int x, int y)
    {
        if (this.dragging is null) return;
        if (Math.Abs(x - this.dragOrigin.X) + Math.Abs(y - this.dragOrigin.Y) > 6) this.moved = true;
        if (this.MinuteAt(x, y) is int minute)
        {
            int duration = this.dragging.End - this.dragging.Start;
            this.dragging.Start = minute - this.dragOffset;
            this.dragging.End = this.dragging.Start + duration;
        }
    }
    public override void releaseLeftClick(int x, int y)
    {
        if (this.dragging is not null && this.moved && this.MinuteAt(x, y) is not null)
            this.ApplyEdit(this.dragging);
        this.dragging = null; this.moved = false;
    }
    public override void performHoverAction(int x, int y)
    {
        this.hover = this.HelpAt(x, y);
        base.performHoverAction(x, y);
    }

    private string HelpAt(int x, int y)
    {
        foreach (var card in this.cards)
            if (card.Bounds.Contains(x, y)) return this.Describe(card.Job);
        if (this.R(32, 620, 1008, 28).Contains(x, y))
            return this.feedback.Length > 0 ? this.feedback : WorkerText.Get("schedule.drag", "Drag jobs to move them. Use the arrows to adjust times.");
        if (this.R(32, 30, 600, 76).Contains(x, y))
            return this.worker.DisplayName + " — " + WorkerTaskPolicy.GetProfessionLabel(this.worker.Profession);
        int control = this.controls.Values.FirstOrDefault(c => c.myID < 200 && c.containsPoint(x, y))?.myID ?? -1;
        var job = this.Selected;
        return control switch
        {
            1 => this.draft.Enabled ? WorkerText.Get("schedule.enabled", "Schedule active") : WorkerText.Get("schedule.paused", "Schedule paused"),
            2 => this.draft.RepeatDaily ? WorkerText.Get("schedule.repeat", "Repeat every day") : WorkerText.Get("schedule.once", "One day only"),
            3 => WorkerText.Get("schedule.choose-job", "Choose a job") + (job is null ? "" : "\n" + this.Describe(job)),
            4 => WorkerText.Get("schedule.choose-area", "Choose a place") + (job is null ? "" : "\n" + this.Describe(job)),
            5 or 6 => WorkerText.Get("schedule.start", "Start time") + (job is null ? "" : "\n" + WorkerSchedulePolicy.Time(job.Start)),
            7 or 8 => WorkerText.Get("schedule.end", "End time") + (job is null ? "" : "\n" + WorkerSchedulePolicy.Time(job.End)),
            9 => WorkerText.Get("schedule.add", "Add job"),
            10 => WorkerText.Get("schedule.remove", "Remove"),
            11 => WorkerText.Get("schedule.now-help", "Start the selected job immediately and pause the saved timetable. Other draft edits are discarded."),
            12 => WorkerText.Get("schedule.cancel", "Cancel"),
            13 => WorkerText.Get("schedule.save", "Save schedule"),
            14 => WorkerText.Get("schedule.help", "About this day") + "\n\n"
                + WorkerText.Get("schedule.wait-note", "Finished jobs wait for the next time slot. Empty slots are free time.") + "\n\n"
                + WorkerText.Get("schedule.rest-note", "Rest and injuries take priority."),
            _ => this.MinuteAt(x, y) is not null
                ? WorkerText.Get("schedule.free-time", "Free time") + "\n" + WorkerText.Get("schedule.wait-note", "Finished jobs wait for the next time slot. Empty slots are free time.")
                : string.Empty,
        };
    }
    private string Describe(WorkerScheduledJob job) => $"{WorkerTaskPolicy.GetTaskLabel(job.Task)}\n{WorkerScheduleAreas.Label(this.worker.Profession, job)}\n{WorkerSchedulePolicy.Time(job.Start)} - {WorkerSchedulePolicy.Time(job.End)}";

    private void Text(SpriteBatch b, string text, Rectangle bounds, Color? color = null, bool center = false)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        float size = this.scale * 0.85f;
        Vector2 measured = Game1.smallFont.MeasureString(text);
        size = Math.Min(size, bounds.Height / Math.Max(1f, measured.Y));
        // Keep a readable font size; long translated labels use an ellipsis and full hover text.
        if (measured.X * size > bounds.Width)
        {
            var characters = System.Globalization.StringInfo.ParseCombiningCharacters(text);
            int count = characters.Length;
            while (count > 0 && Game1.smallFont.MeasureString(text[..characters[--count]] + "…").X * size > bounds.Width) { }
            text = count == 0 ? "…" : text[..characters[count]] + "…";
            measured = Game1.smallFont.MeasureString(text);
        }
        var position = new Vector2(bounds.X + (center ? (bounds.Width - measured.X * size) / 2 : 0), bounds.Y + (bounds.Height - measured.Y * size) / 2);
        b.DrawString(Game1.smallFont, text, position, color ?? Ink, 0, Vector2.Zero, size, SpriteEffects.None, 1);
    }
    /// <summary>Use the vanilla menu frame with a light paper centre, rather than stretching shop buttons over the day.</summary>
    private void Card(SpriteBatch b, Rectangle bounds, Color paper, float border = .25f)
    {
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), bounds.X, bounds.Y, bounds.Width, bounds.Height,
            Color.White, border * this.scale, false);
        int inset = Math.Max(1, (int)Math.Ceiling(20 * border * this.scale));
        Rectangle inside = new(bounds.X + inset, bounds.Y + inset, bounds.Width - 2 * inset, bounds.Height - 2 * inset);
        if (inside.Width > 0 && inside.Height > 0) b.Draw(Game1.staminaRect, inside, paper);
    }
    private bool Highlighted(int id) => this.controls[id].containsPoint(Game1.getMouseX(), Game1.getMouseY())
        || this.currentlySnappedComponent == this.controls[id] && Game1.options.gamepadControls;
    private void Button(SpriteBatch b, int id, string text, bool enabled = true, bool primary = false, bool selector = false)
    {
        Rectangle box = this.controls[id].bounds;
        this.Card(b, box, !enabled ? new Color(216, 208, 181) : this.Highlighted(id) ? new Color(255, 252, 227)
            : primary ? new Color(220, 235, 175) : Paper);
        Rectangle inner = new(box.X + (int)(10 * this.scale), box.Y + 3, Math.Max(1, box.Width - (int)(20 * this.scale)), box.Height - 6);
        if (text is "<" or ">") WorkerMenuArt.DrawSprite(b, Game1.mouseCursors, new Rectangle(text == "<" ? 352 : 365, 495, 12, 11), inner, enabled ? 1 : .4f);
        else
        {
            if (selector)
            {
                int iconWidth = (int)(20 * this.scale);
                WorkerMenuArt.DrawSprite(b, Game1.mouseCursors, new Rectangle(365, 495, 12, 11),
                    new Rectangle(inner.Right - iconWidth, inner.Y, iconWidth, inner.Height), enabled ? 1 : .4f);
                inner.Width = Math.Max(1, inner.Width - iconWidth - (int)(6 * this.scale));
            }
            this.Text(b, text, inner, enabled ? Ink : Color.Gray, center: true);
        }
    }
    private void Toggle(SpriteBatch b, int id, string label, bool value)
    {
        Rectangle bounds = this.controls[id].bounds;
        if (this.Highlighted(id)) this.Card(b, bounds, new Color(255, 245, 212), .15f);
        int icon = (int)(27 * this.scale);
        WorkerMenuArt.DrawSprite(b, Game1.mouseCursors, value ? OptionsCheckbox.sourceRectChecked : OptionsCheckbox.sourceRectUnchecked,
            new(bounds.X + (int)(6 * this.scale), bounds.Y + (bounds.Height - icon) / 2, icon, icon), this.Editable ? 1f : .4f);
        this.Text(b, label, new(bounds.X + (int)(44 * this.scale), bounds.Y, bounds.Width - (int)(50 * this.scale), bounds.Height), this.Editable ? Ink : MutedInk);
    }
    private static WorkerMenuArt.Icon TaskIcon(WorkerTaskKind task) => task switch
    {
        WorkerTaskKind.WaterCrops => WorkerMenuArt.Icon.Water,
        WorkerTaskKind.HarvestCrops => WorkerMenuArt.Icon.Harvest,
        WorkerTaskKind.TendCrops => WorkerMenuArt.Icon.Tend,
        WorkerTaskKind.CollectForage => WorkerMenuArt.Icon.Foraging,
        WorkerTaskKind.ChopTrees => WorkerMenuArt.Icon.Axe,
        WorkerTaskKind.ChopHardwood => WorkerMenuArt.Icon.Hardwood,
        WorkerTaskKind.ClearDebris => WorkerMenuArt.Icon.Axe,
        WorkerTaskKind.SlayMonsters => WorkerMenuArt.Icon.Combat,
        WorkerTaskKind.ExploreArea => WorkerMenuArt.Icon.Explore,
        WorkerTaskKind.MineRocks or WorkerTaskKind.MineOreGems or WorkerTaskKind.MiningExpedition => WorkerMenuArt.Icon.Pickaxe,
        WorkerTaskKind.FindLadder => WorkerMenuArt.Icon.Explore,
        WorkerTaskKind.Fish => WorkerMenuArt.Icon.Fishing,
        _ => WorkerMenuArt.Icon.Home,
    };
    private static Color TaskAccent(WorkerTaskKind task) => task switch
    {
        WorkerTaskKind.Fish or WorkerTaskKind.WaterCrops => new(104, 158, 174),
        WorkerTaskKind.MineRocks or WorkerTaskKind.MineOreGems or WorkerTaskKind.MiningExpedition => new(149, 128, 166),
        WorkerTaskKind.SlayMonsters or WorkerTaskKind.ExploreArea => new(183, 120, 93),
        WorkerTaskKind.Idle => new(184, 156, 107),
        _ => new(135, 163, 94),
    };
    private void DrawJobCard(SpriteBatch b, Rectangle bounds, WorkerScheduledJob job, bool ghost = false)
    {
        bool selected = job.Id == this.selectedId;
        Color paper = ghost ? this.FitsBlock(job) ? new(221, 239, 193) : new(250, 211, 193)
            : selected ? new(235, 242, 201) : Paper;
        bool shortCard = bounds.Height < 40 * this.scale;
        this.Card(b, bounds, paper, shortCard ? .1f : .2f);
        int verticalPad = Math.Max(1, (int)((shortCard ? 2 : 6) * this.scale));
        int pad = Math.Max(2, (int)(6 * this.scale));
        b.Draw(Game1.staminaRect, new Rectangle(bounds.X + pad, bounds.Y + verticalPad, Math.Max(1, (int)(3 * this.scale)), Math.Max(1, bounds.Height - verticalPad * 2)), TaskAccent(job.Task));
        int iconSize = Math.Min((int)(32 * this.scale), bounds.Height - verticalPad * 2);
        Rectangle icon = new(bounds.X + pad * 2, bounds.Y + verticalPad, Math.Max(1, iconSize), Math.Max(1, iconSize));
        WorkerMenuArt.Draw(b, TaskIcon(job.Task), icon);
        int textX = icon.Right + pad;
        Rectangle label = new(textX, bounds.Y + verticalPad, Math.Max(1, bounds.Right - textX - pad), Math.Min(bounds.Height - 2 * verticalPad, (int)(26 * this.scale)));
        this.Text(b, WorkerTaskPolicy.GetTaskLabel(job.Task), label);
        if (bounds.Height >= 62 * this.scale)
            this.Text(b, WorkerScheduleAreas.Label(this.worker.Profession, job), new(textX, label.Bottom, label.Width, (int)(22 * this.scale)), MutedInk);
    }
    private void DrawFreeTime(SpriteBatch b, int column)
    {
        // A single quiet label per roomy gap; short gaps stay uncluttered.
        int first = 360 + column * 480;
        for (int n = 0; n < 16;)
        {
            if (this.draft.Jobs.Any(j => j.Start < first + (n + 1) * 30 && j.End > first + n * 30)) { n++; continue; }
            int start = n++;
            while (n < 16 && !this.draft.Jobs.Any(j => j.Start < first + (n + 1) * 30 && j.End > first + n * 30)) n++;
            if (n - start < 4) continue;
            Rectangle col = this.columns[column];
            int y = col.Y + (start + n) * col.Height / 32;
            WorkerMenuArt.Draw(b, WorkerMenuArt.Icon.Home, new(col.Center.X - (int)(16 * this.scale), y - (int)(32 * this.scale), (int)(32 * this.scale), (int)(26 * this.scale)), .5f);
            this.Text(b, WorkerText.Get("schedule.free-time", "Free time"), new(col.X + 8, y, col.Width - 16, (int)(28 * this.scale)), MutedInk, center: true);
        }
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * .65f);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), this.xPositionOnScreen, this.yPositionOnScreen,
            this.width, this.height, Color.White, .65f * this.scale, false);
        this.Card(b, this.R(30, 28, 78, 78), Paper, .35f);
        if (this.shell.TryGetWorkerMenuFace(this.worker.WorkerId, out Texture2D? face, out Rectangle source) && face is not null)
            WorkerMenuArt.DrawSprite(b, face, source, this.R(38, 36, 62, 62));
        this.Text(b, WorkerText.Get("schedule.day-title", "{{name}}'s day", ("name", this.worker.DisplayName)), this.R(126, 30, 562, 38));
        this.Text(b, WorkerTaskPolicy.GetProfessionLabel(this.worker.Profession), this.R(126, 70, 510, 30), MutedInk);
        this.Toggle(b, 1, this.draft.Enabled ? WorkerText.Get("schedule.active-short", "Active") : WorkerText.Get("schedule.paused-short", "Paused"), this.draft.Enabled);
        this.Toggle(b, 2, this.draft.RepeatDaily ? WorkerText.Get("schedule.daily-short", "Repeat daily") : WorkerText.Get("schedule.once-short", "Today only"), this.draft.RepeatDaily);
        if (this.Highlighted(14)) this.Card(b, this.controls[14].bounds, Paper, .2f);
        WorkerMenuArt.Draw(b, WorkerMenuArt.Icon.Ledger, this.controls[14].bounds);

        this.Card(b, this.R(24, 128, 694, 484), new Color(249, 231, 190), .35f);
        this.Card(b, this.R(734, 128, 322, 484), Paper, .35f);
        this.Text(b, WorkerText.Get("schedule.morning", "Morning"), this.R(88, 138, 258, 32), center: true);
        this.Text(b, WorkerText.Get("schedule.afternoon", "Afternoon & evening"), this.R(436, 138, 258, 32), center: true);
        for (int c = 0; c < 2; c++)
        {
            var col = this.columns[c];
            for (int n = 0; n < 16; n++)
            {
                Rectangle slot = this.controls[200 + c * 16 + n].bounds;
                b.Draw(Game1.staminaRect, slot, n / 2 % 2 == 0 ? new Color(255, 246, 217) : new Color(252, 240, 208));
                if (n % 2 == 0)
                {
                    b.Draw(Game1.staminaRect, new Rectangle(slot.X, slot.Y, slot.Width, 1), new Color(230, 209, 170));
                    this.Text(b, WorkerSchedulePolicy.Time(360 + c * 480 + n * 30), new(col.X - (int)(56 * this.scale), slot.Y, (int)(50 * this.scale), slot.Height), MutedInk);
                }
            }
            this.DrawFreeTime(b, c);
        }
        foreach (var card in this.cards) this.DrawJobCard(b, card.Bounds, card.Job);
        // Draw focus after cards so a controller user can see the half-hour destination.
        if (Game1.options.gamepadControls && this.currentlySnappedComponent is { myID: >= 200 } focus)
            b.Draw(Game1.staminaRect, new Rectangle(focus.bounds.X, focus.bounds.Y, focus.bounds.Width, Math.Max(1, (int)(3 * this.scale))), Green);
        int minute = WorkerSchedulePolicy.Minute(Game1.timeOfDay);
        if (minute >= 360 && minute < 1320)
        {
            int c = (minute - 360) / 480; Rectangle col = this.columns[c];
            int y = col.Y + (minute - 360 - c * 480) * col.Height / 480;
            b.Draw(Game1.staminaRect, new Rectangle(col.X, y, col.Width, Math.Max(1, (int)(2 * this.scale))), new Color(195, 82, 46));
        }
        if (this.dragging is not null && this.moved)
            for (int c = 0; c < 2; c++)
            {
                Rectangle ghost = this.JobBounds(this.dragging, c);
                if (!ghost.IsEmpty) this.DrawJobCard(b, ghost, this.dragging, ghost: true);
            }
        var job = this.Selected;
        WorkerMenuArt.Draw(b, job is null ? WorkerMenuArt.Icon.Ledger : TaskIcon(job.Task), this.R(862, 150, 66, 66));
        this.Button(b, 3, job is null ? WorkerText.Get("schedule.choose-job", "Choose a job") : WorkerTaskPolicy.GetTaskLabel(job.Task), this.Editable, selector: true);
        this.Button(b, 4, job is null ? WorkerText.Get("schedule.choose-area", "Choose a place") : WorkerScheduleAreas.Label(this.worker.Profession, job), this.Editable && job is not null, selector: true);
        this.Text(b, WorkerText.Get("schedule.start", "Start time"), this.R(750, 348, 290, 28), MutedInk);
        this.Text(b, job is null ? "--:--" : WorkerSchedulePolicy.Time(job.Start), this.R(794, 384, 202, 36), center: true);
        this.Text(b, WorkerText.Get("schedule.end", "End time"), this.R(750, 436, 290, 28), MutedInk);
        this.Text(b, job is null ? "--:--" : WorkerSchedulePolicy.Time(job.End), this.R(794, 472, 202, 36), center: true);
        foreach (int id in new[] { 5, 6, 7, 8 }) this.Button(b, id, id % 2 == 1 ? "<" : ">", this.Editable && job is not null);
        this.Button(b, 9, WorkerText.Get("schedule.add", "Add job"), this.Editable);
        this.Button(b, 10, WorkerText.Get("schedule.remove", "Remove"), this.Editable && job is not null);
        this.Text(b, this.error ? this.feedback : WorkerText.Get("schedule.plan-hint", "Drag a job, or choose a time."), this.R(32, 620, 1008, 28), this.error ? Color.DarkRed : MutedInk);
        this.Button(b, 11, WorkerText.Get("schedule.now", "Start now"), this.Editable && job is not null);
        this.Button(b, 12, WorkerText.Get("schedule.cancel", "Cancel"));
        this.Button(b, 13, WorkerText.Get("schedule.save-short", "Save"), this.Editable, primary: true);
        string tip = this.hover;
        if (Game1.options.gamepadControls && this.currentlySnappedComponent is { } focused)
            tip = this.HelpAt(focused.bounds.Center.X, focused.bounds.Center.Y);
        if (tip.Length > 0 && this.dragging is null) WorkerMenuTooltip.Draw(b, tip);
        this.drawMouse(b);
    }
}
