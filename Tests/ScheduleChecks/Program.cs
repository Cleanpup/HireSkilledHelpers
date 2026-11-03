using System.Text.Json;
using System.Reflection;
using HireSkilledHelpers.Workers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
int checks = 0;
void Check(bool condition, string description) { checks++; if (!condition) throw new Exception(description); }
WorkerScheduledJob Job(int start, int end, WorkerTaskKind task = WorkerTaskKind.CollectForage, string area = "Forest")
    => new() { Start = start, End = end, Task = task, Area = area };
var first = Job(360, 480); var second = Job(480, 600, area: "Town");
var plan = new WorkerDaySchedule { Enabled = true, StartDay = 10, Jobs = new() { first, second } };
Check(WorkerSchedulePolicy.IsValid(plan, WorkerProfession.Forager), "Adjacent windows valid");
Check(!WorkerSchedulePolicy.Fits(plan.Jobs, Job(450, 510)), "Reject overlaps");
Check(!WorkerSchedulePolicy.Fits(plan.Jobs, Job(350, 360)), "Reject pre-morning work");
Check(!WorkerSchedulePolicy.Fits(plan.Jobs, Job(1290, 1350)), "Reject post-curfew work");
Check(!WorkerSchedulePolicy.Fits(plan.Jobs, Job(610, 650)), "Reject unsnapped edits");
Check(!WorkerSchedulePolicy.IsValid(plan, WorkerProfession.Farmer), "Role constraints");
var nullEntry = plan.Clone(); nullEntry.Jobs.Add(null!);
Check(!WorkerSchedulePolicy.IsValid(nullEntry, WorkerProfession.Forager), "Null entries rejected without throwing");
Check(!WorkerSchedulePolicy.Fits(plan.Jobs, Job(360, int.MinValue)), "Corrupt integer bounds rejected");
for (int minute = 360; minute <= 1320; minute += 10)
{
    var expected = minute < 480 ? first : minute < 600 ? second : null;
    Check(WorkerSchedulePolicy.Current(plan, 10, minute)?.Id == expected?.Id, "Half-open window selection " + minute);
}
var shell = new WorkerShellManager(); var behavior = new WorkerBehaviorManager(shell);
Check(shell.TrySaveSchedule("a", plan, out _), "Save timetable");
behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.CollectForage, "Start morning job");
Check(shell.Entry.ForageLocationName == "Forest", "Apply entry-specific area");
Check(behavior.Assignments[0] == (WorkerTaskKind.Idle, "Farm"), "Stop job before changing area");
var futureEdit = shell.GetSchedule("a"); futureEdit.Jobs[1].End = 630;
Check(shell.TrySaveSchedule("a", futureEdit, out _), "Future slot edit saved");
int writes = shell.Writes, assignments = behavior.Assignments.Count;
for (int i = 0; i < 1000; i++) behavior.Step();
Check(shell.Writes == writes && behavior.Assignments.Count == assignments, "No repeated per-frame writes/reassignments");
shell.Entry.AssignedTask = WorkerTaskKind.Idle; // Real behavior completed the job early.
behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.Idle, "Do not restart a completed window");
shell.Entry.Schedule = JsonSerializer.Deserialize<WorkerDaySchedule>(JsonSerializer.Serialize(shell.Entry.Schedule))!;
behavior = new(shell); behavior.Step();
Check(shell.Entry.AssignedTask == WorkerTaskKind.Idle && behavior.Assignments.Count == 0, "Same-day reload preserves completed entry");
Game1.timeOfDay = 800; behavior.Step();
Check(shell.Entry.ForageLocationName == "Town" && shell.Entry.AssignedTask == WorkerTaskKind.CollectForage, "Advance to next destination");
Game1.timeOfDay = 1030; behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.Idle, "Empty time returns to idle");
Game1.Date.TotalDays++; Game1.timeOfDay = 600; behavior.Step();
Check(shell.Entry.ForageLocationName == "Forest" && shell.Entry.AssignedTask == WorkerTaskKind.CollectForage, "Repeat tomorrow");
var clone = shell.GetSchedule("a"); clone.Jobs.Clear(); Check(shell.Entry.Schedule.Jobs.Count == 2, "Editor cannot mutate live saved jobs");
clone = shell.GetSchedule("a"); clone.RepeatDaily = false; shell.TrySaveSchedule("a", clone, out _);
Game1.Date.TotalDays++; behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.Idle, "Single-day timetable expires");
clone.RepeatDaily = true; shell.TrySaveSchedule("a", clone, out _); behavior.Step();
clone = shell.GetSchedule("a"); clone.Enabled = false; shell.TrySaveSchedule("a", clone, out _); behavior.Step();
Check(shell.Entry.AssignedTask == WorkerTaskKind.Idle && shell.Entry.Schedule.Jobs.Count == 2, "Pause retains plan and stops work");
clone.Enabled = true; shell.TrySaveSchedule("a", clone, out _);
WorkerScheduleAreas.Unavailable = true; behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.Idle, "Unavailable area stops old job");
writes = shell.Writes; behavior.Step(); Check(shell.Writes == writes, "Unavailable retry throttled");
WorkerScheduleAreas.Unavailable = false; Game1.ticks += 120; behavior.Step();
Check(shell.Entry.AssignedTask == WorkerTaskKind.CollectForage, "Missing optional area recovers");
var manual = Job(360, 480, WorkerTaskKind.ChopTrees, "Farm");
Check(behavior.TryStartScheduleJobNow("a", manual, out _), "Manual override succeeds");
Check(!shell.Entry.Schedule.Enabled && shell.Entry.Schedule.Jobs.Count == 2, "Manual override pauses saved timetable");
behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.ChopTrees, "Disabled schedule leaves manual job alone");
Context.IsMainPlayer = false; writes = shell.Writes;
Check(!shell.TrySaveSchedule("a", clone, out _), "Client edits rejected"); behavior.Step();
Check(shell.Writes == writes, "Client cannot execute timetable");
Context.IsMainPlayer = true;
shell.Entry.Schedule = plan.Clone(); shell.Entry.Schedule.AppliedWindow = ""; shell.Entry.Schedule.AppliedDay = -1;
shell.Paid = false; behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.ChopTrees, "Unpaid schedules defer to rest"); shell.Paid = true;
behavior.navigationManager.Foreign = true; behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.ChopTrees, "Foreign controller preserved"); behavior.navigationManager.Foreign = false;
behavior.workAnimations.Active = true; behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.ChopTrees, "Finish in-flight tool impact before changing job"); behavior.workAnimations.Active = false;
behavior.Step(); Game1.timeOfDay = 1200; behavior.Step(); Check(shell.Entry.AssignedTask == WorkerTaskKind.Idle, "Time jump skips missed jobs");
// Exact boundary settlement, under the old task, before rest or assignment cancellation.
shell.Entry.Profession = WorkerProfession.Fisher;
var fish = Job(1200,1320,WorkerTaskKind.Fish);
shell.Entry.Schedule = new() { Enabled = true, Jobs = new() { fish }, AppliedDay = Game1.Date.TotalDays, AppliedWindow = fish.WindowKey };
shell.Entry.AssignedTask = WorkerTaskKind.Fish; Game1.timeOfDay = 2200; behavior.Finish();
Check(behavior.fishingManager.Finishes == 1, "Final cast settles at curfew");
shell.Stamina.Resting = true; behavior.Finish(); Check(behavior.fishingManager.Finishes == 1, "No cast settlement while exhausted"); shell.Stamina.Resting = false;
shell.Injured = true; behavior.Finish(); Check(behavior.fishingManager.Finishes == 1, "No settlement while injured"); shell.Injured = false;
shell.Defeated = true; behavior.Finish(); Check(behavior.fishingManager.Finishes == 1, "No settlement while defeated"); shell.Defeated = false;
Game1.timeOfDay = 2230; behavior.Finish(); Check(behavior.fishingManager.Finishes == 1, "Never replay a missed boundary");
var invalid = plan.Clone(); invalid.Jobs.Add(Job(450,510)); invalid.Jobs.Add(Job(1400,1500));
var normalized = WorkerSchedulePolicy.Normalize(invalid, WorkerProfession.Forager, Game1.Date.TotalDays);
Check(WorkerSchedulePolicy.IsValid(normalized, WorkerProfession.Forager), "Corrupt save normalization");
Check(new WorkerDaySchedule().Enabled == false, "Legacy saves keep immediate orders");
// Exercise the actual menu input, including scaled coordinates and draft cancellation.
WorkerSummarySnapshot summary = new("a", "Robin's helper", WorkerProfession.Forager, "Farm", "Farm", "Mines", "Mines", "Forest", true, true, "Farm", new Point(1,1));
T Field<T>(object obj, string name) => (T)obj.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(obj)!;
void Click(WorkerScheduleMenu menu, int id)
{
    var control = menu.allClickableComponents.Single(c => c.myID == id); var pt = control.bounds.Center;
    menu.receiveLeftClick(pt.X,pt.Y); menu.releaseLeftClick(pt.X,pt.Y);
}
foreach (var viewport in new[] { new Rectangle(0,0,1280,800), new Rectangle(0,0,800,560), new Rectangle(0,0,1920,1080) })
{
    Game1.uiViewport = viewport; Game1.timeOfDay = 600; shell.Entry = new();
    var parent = new WorkerControlMenu();
    var menu = new WorkerScheduleMenu(parent,shell,behavior,summary,WorkerTaskKind.CollectForage);
    Game1.activeClickableMenu = menu;
    foreach (var control in menu.allClickableComponents)
    {
        Check(viewport.Contains(control.bounds), "Control stays on screen at " + viewport.Width);
        Check(control.bounds.Width > 0 && control.bounds.Height > 0, "Positive control bounds");
    }
    var draft = Field<WorkerDaySchedule>(menu,"draft"); Check(draft.Jobs.Count==1 && shell.Entry.Schedule.Jobs.Count==0,"Opening job creates a draft only");
    var cols = Field<Rectangle[]>(menu,"columns");
    // First job starts 06:00; drag it to the second column at 14:00.
    int x=cols[0].Center.X,y=cols[0].Y+5;
    menu.receiveLeftClick(x,y); menu.leftClickHeld(cols[1].Center.X,cols[1].Y+5); menu.releaseLeftClick(cols[1].Center.X,cols[1].Y+5);
    Check(draft.Jobs[0].Start==840 && draft.Jobs[0].End==960,"Drag preserves duration across midday");
    Click(menu,8); Check(draft.Jobs[0].End==990,"End arrow adds 30 minutes");
    Click(menu,4); Check(draft.Jobs[0].Area=="Forest","Location stored per job");
    Click(menu,9); Check(draft.Jobs.Count==2,"Append another job");
    var newJob=draft.Jobs.Last(); int original=newJob.Start;
    var target=cols[1];
    // Click-to-place into an occupied row selects its existing job, never overwrites it.
    Click(menu,216); Check(draft.Jobs.Count==2 && WorkerSchedulePolicy.IsValid(draft,summary.Profession),"Occupied slot never destroys jobs");
    Click(menu,13); Check(shell.Entry.Schedule.Jobs.Count==2 && Game1.activeClickableMenu==parent,"Save commits and returns to parent");
    int count=shell.Entry.Schedule.Jobs.Count;
    menu=new(parent,shell,behavior,summary,WorkerTaskKind.ChopTrees);Game1.activeClickableMenu=menu;
    menu.receiveKeyPress(Keys.Escape); Check(shell.Entry.Schedule.Jobs.Count==count,"Cancel discards draft edits");
    menu=new(parent,shell,behavior,summary,null);Game1.activeClickableMenu=menu; menu.receiveGamePadButton(Buttons.B);
    Check(Game1.activeClickableMenu==parent,"Controller cancel restores business menu");
    Context.IsMainPlayer=false; menu=new(parent,shell,behavior,summary,null);count=shell.Entry.Schedule.Jobs.Count;
    Click(menu,10);Click(menu,13);Check(shell.Entry.Schedule.Jobs.Count==count,"Observer menu cannot edit");Context.IsMainPlayer=true;
}
// Adjacent matching entries are one interactive card, without rewriting runtime windows on view/save.
var joinedShell = new WorkerShellManager(); var joinedBehavior = new WorkerBehaviorManager(joinedShell);
var joinedParts = new List<WorkerScheduledJob> { Job(360,420,WorkerTaskKind.ChopHardwood,"Farm"), Job(420,480,WorkerTaskKind.ChopHardwood,"Farm"), Job(480,540,WorkerTaskKind.ChopHardwood,"Farm") };
joinedShell.Entry.Schedule = new() { Enabled = true, RepeatDaily = true, StartDay = Game1.Date.TotalDays, Jobs = joinedParts };
WorkerSchedulePolicy.MarkApplied(joinedShell.Entry.Schedule,Game1.Date.TotalDays,450);
string originalWindow = joinedShell.Entry.Schedule.AppliedWindow;
string[] originalKeys = joinedParts.Select(j=>j.WindowKey).ToArray();
Game1.uiViewport = new(0,0,800,560); Game1.timeOfDay = 730;
var joinedMenu = new WorkerScheduleMenu(new(),joinedShell,joinedBehavior,summary,null);
List<WorkerScheduleBlock> Blocks(WorkerScheduleMenu m) => Field<List<WorkerScheduleBlock>>(m,"blocks");
Check(Blocks(joinedMenu).Count==1 && Blocks(joinedMenu)[0].Job.Start==360 && Blocks(joinedMenu)[0].Job.End==540,"Three touching jobs display as one full-range block");
Check(Field<List<(Rectangle Bounds,WorkerScheduledJob Job)>>(joinedMenu,"cards").Count==1,"Only one frame/label is drawn for adjacent matching jobs");
Check(WorkerScheduleBlock.Join(new[] { joinedParts[2],joinedParts[0],joinedParts[1] }).Count==1,"Unsorted entries join chronologically");
Check(WorkerScheduleBlock.Join(new[] {Job(360,420),Job(450,480)}).Count==2,"A half-hour gap keeps matching jobs separate");
Check(WorkerScheduleBlock.Join(new[] {Job(360,420),Job(420,480,area:"Town")}).Count==2,"Different destinations remain separate");
Check(WorkerScheduleBlock.Join(new[] {Job(360,420),Job(420,480,WorkerTaskKind.ChopTrees)}).Count==2,"Different tasks remain separate");
Check(WorkerScheduleBlock.Join(new[] {Job(360,420,area:"Forest"),Job(420,480,area:"forest")}).Count==2,"Compare real location identifiers exactly");
Check(WorkerScheduleBlock.Join(new[] {Job(360,480),Job(420,540)}).Count==2,"Overlapping entries are not silently combined");
Click(joinedMenu,13);
Check(joinedShell.Entry.Schedule.Jobs.Select(j=>j.WindowKey).SequenceEqual(originalKeys) && joinedShell.Entry.Schedule.AppliedWindow==originalWindow,"Opening and saving a joined display preserves runtime identity and completion watermark");
Check(!WorkerSchedulePolicy.NeedsTransition(joinedShell.Entry.Schedule,Game1.Date.TotalDays,450),"Display grouping cannot restart a completed active window");
joinedMenu = new(new(),joinedShell,joinedBehavior,summary,null);
var joinCols=Field<Rectangle[]>(joinedMenu,"columns");
int fromX=joinCols[0].Center.X,fromY=joinCols[0].Y+5,toY=joinCols[0].Y+8*joinCols[0].Height/16+5;
joinedMenu.receiveLeftClick(fromX,fromY);joinedMenu.leftClickHeld(fromX,toY);
var ghost=Field<WorkerScheduledJob>(joinedMenu,"dragging");
Check((bool)typeof(WorkerScheduleMenu).GetMethod("FitsBlock",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(joinedMenu,new object[]{ghost})!,"Drag preview ignores all original segments of the moving block");
joinedMenu.releaseLeftClick(fromX,toY);
var joinedDraft=Field<WorkerDaySchedule>(joinedMenu,"draft");
Check(Blocks(joinedMenu).Single().Job.Start==600 && Blocks(joinedMenu).Single().Job.End==780,"Dragging moves the full joined duration");
Check(joinedDraft.Jobs.Select(j=>j.Start).SequenceEqual(new[]{600,660,720}),"Dragging preserves relative internal windows");
Click(joinedMenu,7);Click(joinedMenu,7);Click(joinedMenu,7);
Check(Blocks(joinedMenu).Single().Job.End==690 && joinedDraft.Jobs.Count==2 && joinedDraft.Jobs[1].End==690,"Shortening through an internal boundary trims the joined block safely");
Click(joinedMenu,8);Check(Blocks(joinedMenu).Single().Job.End==720,"End arrow extends the combined block");
Click(joinedMenu,3);Check(joinedDraft.Jobs.All(j=>j.Task==WorkerTaskKind.ClearDebris),"Changing task changes every joined segment");
Click(joinedMenu,4);Check(joinedDraft.Jobs.All(j=>j.Area=="Forest"),"Changing destination changes every joined segment");
Click(joinedMenu,10);Check(joinedDraft.Jobs.Count==0 && Blocks(joinedMenu).Count==0,"Remove removes the whole visible block");
joinedMenu.RequestClose();
Check(joinedShell.Entry.Schedule.Jobs.Select(j=>j.WindowKey).SequenceEqual(originalKeys),"Cancel discards joined edits and removals");
Game1.timeOfDay=600;
joinedMenu=new(new(),joinedShell,joinedBehavior,summary,WorkerTaskKind.ChopHardwood);
Check(Blocks(joinedMenu).Count==2 && Blocks(joinedMenu)[1].Job.End==660,"New matching neighbor stays separate while being configured");
Check(Field<string>(joinedMenu,"selectedId")==Blocks(joinedMenu)[1].Job.Id,"Newly added job keeps its own selection");
Click(joinedMenu,200);
Check(Blocks(joinedMenu).Count==1 && Blocks(joinedMenu)[0].Job.End==660,"Matching neighbors join after selecting another card");
Check(Field<string>(joinedMenu,"selectedId")==Blocks(joinedMenu)[0].Job.Id,"Finished edit can join the newly selected card");
var crossParts=new[]{Job(780,840),Job(840,900)};
joinedShell.Entry.Schedule.Jobs=crossParts.ToList();
Context.IsMainPlayer=false;
joinedMenu=new(new(),joinedShell,joinedBehavior,summary,null);
Check(Blocks(joinedMenu).Count==1 && Field<List<(Rectangle Bounds,WorkerScheduledJob Job)>>(joinedMenu,"cards").Count==2,"Midday-spanning job has one selection and one fragment per timetable column");
Click(joinedMenu,10);Check(joinedShell.Entry.Schedule.Jobs.Count==2,"Observer cannot remove a joined block");
Context.IsMainPlayer=true;

// Creating the same task in another area must never edit its earlier neighbor.
foreach (bool fromJobsPage in new[] { false, true })
{
    var locationShell = new WorkerShellManager(); var locationBehavior = new WorkerBehaviorManager(locationShell);
    var farmJob = Job(360,480,WorkerTaskKind.ChopTrees,"Farm");
    string farmKey = farmJob.WindowKey;
    locationShell.Entry.Schedule = new() { Enabled = true, Jobs = new() { farmJob } };
    Game1.timeOfDay=600;
    var locationMenu = new WorkerScheduleMenu(new(),locationShell,locationBehavior,summary,fromJobsPage ? WorkerTaskKind.ChopTrees : null);
    if (!fromJobsPage) Click(locationMenu,9);
    var locationDraft = Field<WorkerDaySchedule>(locationMenu,"draft");
    var newJob = locationDraft.Jobs.Single(j=>j.Id!=farmJob.Id);
    Check(newJob.Start==480 && newJob.End==600 && Blocks(locationMenu).Count==2,"New two-hour chopping job remains an independent editor card: "+fromJobsPage);
    Check(Field<string>(locationMenu,"selectedId")==newJob.Id,"New job stays selected instead of selecting the earlier Farm block");
    Click(locationMenu,4);
    Check(newJob.Area=="Forest" && locationDraft.Jobs.Single(j=>j.Id==farmJob.Id).WindowKey==farmKey,"Add Farm chopping then Forest chopping preserves the first destination");
    // Cycle past a temporary matching destination while deciding where to work.
    Click(locationMenu,4);Click(locationMenu,4);
    Check(newJob.Area=="Farm" && Blocks(locationMenu).Count==2,"Passing through Farm while editing cannot merge the selection");
    locationMenu.gameWindowSizeChanged(Game1.uiViewport,Game1.uiViewport);
    Click(locationMenu,4);
    Check(newJob.Area=="Forest" && locationDraft.Jobs.Single(j=>j.Id==farmJob.Id).Area=="Farm","Resize keeps the new job independent");
    // Cycling jobs also visits the existing neighbor's task before the final choice.
    for(int n=0;n<5;n++) Click(locationMenu,3);
    Check(newJob.Task==WorkerTaskKind.ChopTrees && newJob.Area=="Farm" && Blocks(locationMenu).Count==2,"Task cycling cannot absorb a matching neighbor");
    Click(locationMenu,3);
    Check(newJob.Task==WorkerTaskKind.CollectForage && locationDraft.Jobs.Single(j=>j.Id==farmJob.Id).WindowKey==farmKey,"Next task click affects only the edited block");
    for(int n=0;n<4;n++) Click(locationMenu,3);
    Click(locationMenu,4);Click(locationMenu,13);
    Check(locationShell.Entry.Schedule.Jobs.Count==2 && locationShell.Entry.Schedule.Jobs[0].WindowKey==farmKey
        && locationShell.Entry.Schedule.Jobs[1].Task==WorkerTaskKind.ChopTrees && locationShell.Entry.Schedule.Jobs[1].Area=="Forest", "Save retains consecutive Farm and Forest chopping orders");
    locationShell.Entry.Schedule=JsonSerializer.Deserialize<WorkerDaySchedule>(JsonSerializer.Serialize(locationShell.Entry.Schedule))!;
    locationMenu=new(new(),locationShell,locationBehavior,summary,null);
    Check(Blocks(locationMenu).Count==2,"Different destinations stay separate after save/reload");
    Click(locationMenu,204); // Select the saved 08:00 Forest card.
    Click(locationMenu,4);Click(locationMenu,4);Click(locationMenu,4);
    locationDraft=Field<WorkerDaySchedule>(locationMenu,"draft");
    Check(locationDraft.Jobs.Single(j=>j.Id==farmJob.Id).WindowKey==farmKey && locationDraft.Jobs.Single(j=>j.Id==newJob.Id).Area=="Forest",
        "Editing an existing card also survives cycling through a matching destination");
    Click(locationMenu,4);locationMenu.RequestClose();
    Check(locationShell.Entry.Schedule.Jobs[1].Area=="Forest","Cancel discards the independent location edit");
}
var pendingShell=new WorkerShellManager();var pendingBehavior=new WorkerBehaviorManager(pendingShell);
var pendingOriginal=Job(360,480,WorkerTaskKind.ChopTrees,"Farm");
pendingShell.Entry.Schedule=new(){Enabled=true,Jobs=new(){pendingOriginal}};
var pendingMenu=new WorkerScheduleMenu(new(),pendingShell,pendingBehavior,summary,WorkerTaskKind.ChopTrees);
Click(pendingMenu,10);
Check(Field<WorkerDaySchedule>(pendingMenu,"draft").Jobs.Single().WindowKey==pendingOriginal.WindowKey,"Remove an unconfigured new job without removing its matching neighbor");
pendingMenu=new(new(),pendingShell,pendingBehavior,summary,WorkerTaskKind.ChopTrees);
Click(pendingMenu,9);
Check(Blocks(pendingMenu).Count==2 && Blocks(pendingMenu)[0].Parts.Count==2 && Blocks(pendingMenu)[1].Parts.Count==1,"Adding another job finishes and joins the prior edit, while keeping the newest separate");
Click(pendingMenu,13);
pendingMenu=new(new(),pendingShell,pendingBehavior,summary,null);
Check(Blocks(pendingMenu).Count==1 && Blocks(pendingMenu)[0].Job.Start==360 && Blocks(pendingMenu)[0].Job.End==720,"Save/reopen still joins all completed matching jobs");

// Diagnostics must explain transitions while remaining independent of execution and persistence.
Game1.timeOfDay = 600;
var loggedShell = new WorkerShellManager(); var loggedBehavior = new WorkerBehaviorManager(loggedShell);
Check(loggedShell.TrySaveSchedule("a", plan, out _), "Trace fixture plan saved");
Check(loggedShell.monitor.Lines.Any(l => l.Contains("event=saved;") && l.Contains("CollectForage") && l.Contains("06:00-08:00") && l.Contains("repeatDaily=True")), "Saved trace includes complete plan");
loggedBehavior.Step();
Check(loggedBehavior.monitor.Lines.Any(l => l.Contains("event=job-start;") && l.Contains("area=Forest") && l.Contains("day=") && l.Contains("time=06:00") && l.Contains("[a]")), "Start trace includes worker, date, time, task and area");
int traceCount = loggedBehavior.monitor.Lines.Count;
for (int n=0;n<1000;n++) loggedBehavior.Step();
Check(loggedBehavior.monitor.Lines.Count==traceCount, "Steady active job emits no per-frame traces");
loggedBehavior.Complete();
Check(loggedBehavior.monitor.Lines.Last().Contains("event=job-complete;") && loggedBehavior.monitor.Lines.Last().Contains("until the next scheduled start"), "Early completion explains free time");
loggedShell.Stamina.Resting=true; loggedBehavior.Rest(true); traceCount=loggedBehavior.monitor.Lines.Count;
for(int n=0;n<1000;n++) loggedBehavior.Rest(true);
Check(loggedBehavior.monitor.Lines.Count==traceCount && loggedBehavior.monitor.Lines.Last().Contains("stamina recovery"), "Rest logs its reason once");
loggedShell.Stamina.Resting=false; loggedBehavior.Rest(false);
Check(loggedBehavior.monitor.Lines.Last().Contains("event=rest-clear;") && loggedBehavior.monitor.Lines.Last().Contains("missed windows will not replay"), "Resume explains missed-window policy");
Game1.timeOfDay=800; WorkerScheduleAreas.Unavailable=true; Game1.ticks+=120;
loggedBehavior.Step(); traceCount=loggedBehavior.monitor.Lines.Count;
for(int n=0;n<100;n++){Game1.ticks+=120;loggedBehavior.Step();}
Check(loggedBehavior.monitor.Lines.Count==traceCount && loggedBehavior.monitor.Lines.Last().Contains("event=location-or-job-unavailable;") && loggedBehavior.monitor.Lines.Last().Contains("retry=120 ticks") && loggedBehavior.monitor.Lines.Last().Contains("area=Town"), "Unavailable retries do not flood traces");
WorkerScheduleAreas.Unavailable=false;Game1.ticks+=120;loggedBehavior.Step();
Check(loggedBehavior.monitor.Lines.Last().Contains("event=job-start;") && loggedBehavior.monitor.Lines.Last().Contains("area=Town"), "Recovery is logged");
Game1.timeOfDay=1000;loggedBehavior.Step();
Check(loggedBehavior.monitor.Lines.Last().Contains("event=idle-window;") && loggedBehavior.monitor.Lines.Last().Contains("free-time"), "Empty slot explains idle");
loggedBehavior.TryStartScheduleJobNow("a",manual,out _);
Check(loggedShell.monitor.Lines.Any(l=>l.Contains("event=manual-override;")) && loggedBehavior.monitor.Lines.Any(l=>l.Contains("Start now requested")), "Immediate override logs timetable pause");
var editor=new WorkerScheduleMenu(new(),loggedShell,loggedBehavior,summary,WorkerTaskKind.ChopTrees);
Click(editor,5); // Before 06:00; the original block must remain intact.
Check(loggedShell.monitor.Lines.Any(l=>l.Contains("event=editor-edit-rejected;")), "Rejected editor edit logs why original is retained");
editor.RequestClose();
Check(loggedShell.monitor.Lines.Last().Contains("event=editor-cancelled;") && loggedShell.monitor.Lines.Last().Contains("live plan unchanged"), "Cancel distinguished from saved edits");
var diagnosticState=new WorkerScheduleTrace();
Check(diagnosticState.Changed("a","wait",1,"window","blocked"),"First diagnostic state emits");
Check(!diagnosticState.Changed("a","wait",1,"window","blocked"),"Unchanged diagnostic suppressed");
Check(diagnosticState.Changed("a","wait",1,"window","foreign controller"),"New reason emits");
diagnosticState.Remove("a");Check(diagnosticState.Changed("a","wait",1,"window","foreign controller"),"Dismissal clears diagnostic state");
diagnosticState.Clear();Check(diagnosticState.Changed("a","wait",1,"window","foreign controller"),"Lifecycle reset clears diagnostic state");
Console.WriteLine($"Schedule checks passed: {checks} assertions covering timed jobs, persistence, repeat, authority, boundaries, drag input and compact layout.");
