using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using HireSkilledHelpers.Workers;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
HealthChecks.Run();
int checks=0;
void Check(bool value,string message) {checks++;if(!value)throw new Exception(message);}
FarmHouse House(string name="FarmHouse")
{
    FarmHouse house=name=="FarmHouse"?new FarmHouse():new Cabin();house.NameOrUniqueName=name;
    for(int x=0;x<10;x++)for(int y=0;y<10;y++)house.Floor.Add(new(x,y));return house;
}
(NPC,WorkerShellManager,WorkerBehaviorManager) World()
{
    Game1.ticks=0;Game1.timeOfDay=900;Game1.Date.TotalDays=1;Game1.Passing=true;
    Game1.activeClickableMenu=Game1.CurrentEvent=null;Context.IsMainPlayer=Context.IsWorldReady=true;
    Game1.House=House();Game1.Farm=new Farm {NameOrUniqueName="Farm"};
    var shell=new WorkerShellManager();shell.Add("worker");var worker=new NPC {currentLocation=Game1.Farm};
    return(worker,shell,new WorkerBehaviorManager(shell));
}
void Cabin(string id,bool claimed=false)
{
    var house=(Cabin)House(id);house.owner=new Farmer {isUnclaimedFarmhand=!claimed};
    Game1.Farm.buildings.Add(new Building {Interior=house});
}
// Bunk resolution, ownership, stable unique names, live occupancy, capacity and fallback.
var(w,s,b)=World();Cabin("Cabin_A");Cabin("Cabin_B",true);
var first=s.GetWorkerReturnTargets(w).Single();Check(first.LocationName=="Cabin_A","Prefer unclaimed cabin");
Check(first==s.GetWorkerReturnTargets(w).Single(),"Stable saved bunk");
Check(s.GetFarmhouseTransitTarget(w)?.LocationName=="FarmHouse" && s.Entry(w.Id).RestLocationName=="Cabin_A",
    "Idle porch transit must stay in the main house without changing the cabin bunk");
for(int i=0;i<8;i++)
{
    string id="other"+i;s.Add(id);var other=new NPC{Id=id};var spot=s.GetWorkerReturnTargets(other).Single();
    Check(spot.LocationName!="Cabin_B","Never select a claimed cabin");
    Check(spot!=first,"Distinct bunks");
}
Game1.Farm.buildings[0].Interior.owner!.isUnclaimedFarmhand=false;Game1.ticks+=121;
Check(s.GetWorkerReturnTargets(w).Single().LocationName=="FarmHouse","Claiming cabin evicts bunk to fallback");
Game1.Farm.buildings[0].Interior.owner!.isUnclaimedFarmhand=true;
Check(s.GetWorkerReturnTargets(w).Single().LocationName=="Cabin_A","Newly available cabin beats farmhouse");
Game1.Farm.buildings.RemoveAt(0);
Check(s.GetWorkerReturnTargets(w).Single().LocationName=="FarmHouse","Demolition falls back safely");
var saved=s.GetWorkerReturnTargets(w).Single();Game1.House.Blocked.Add(saved.Tile);Game1.ticks+=121;
Check(s.GetWorkerReturnTargets(w).Single().Tile!=saved.Tile,"Furniture obstruction relocates bunk");
// Exhaustion: travel does not regenerate; actual sleeping reaches 20%, then resumes the same order.
(w,s,b)=World();Cabin("Cabin_A");s.Entry(w.Id).Stamina=new(){Day=1,Current=0,Resting=true,LastObservedMinute=540};
Check(b.Step(w)&&!b.Sleeping(w),"Exhausted worker starts return");
Game1.timeOfDay=930;Game1.ticks+=30;b.Step(w);Check(s.Entry(w.Id).Stamina.Current==0,"No recovery while traveling");
b.navigationManager.Arrive(w);b.Step(w);Check(b.Sleeping(w)&&w.Sprite.CurrentFrame==WorkerSleepAnimationManager.SheetFrame,"Native farmer sleeping frame applied");
Game1.timeOfDay=1020;b.Step(w);Check(s.Entry(w.Id).Stamina.Current==50&&b.Sleeping(w),"Remain asleep below 54 stamina");
Game1.timeOfDay=1030;Check(!b.Step(w)&&!b.Sleeping(w),"Wake once 20 percent reached");
Check(s.Entry(w.Id).Assignment==WorkerTaskKind.WaterCrops,"Exhaustion retains daily assignment");
Check(b.CapturedDrops==1,"Capture in-flight drops only once");
(w,s,b)=World();s.Entry(w.Id).Stamina=new(){Day=1,Current=0,Resting=true,LastObservedMinute=540};
b.Step(w);b.SimulateExitCheck();int starts=b.Starts;Game1.ticks+=121;b.Step(w);
Check(b.Starts==starts&&b.HomeChecks==1,"Do not restart a pending exit search while resting");
b.SimulateExitClear();b.Step(w);Check(b.Starts==starts&&b.ExitClears==1,"Resting controller must advance exit obstacle clearance");
// Injured rest latches until next day, including perk maximum changes.
(w,s,b)=World();s.Entry(w.Id).Health=25;Check(b.Step(w)&&s.IsInjuredToday(w.Id),"Retreat at exactly quarter health");
b.navigationManager.Arrive(w);b.Step(w);Check(b.Sleeping(w),"Injured worker sleeps at bunk");
s.Entry(w.Id).Health=100;Game1.timeOfDay=1300;Check(b.Step(w)&&b.Sleeping(w),"Persisted injury cannot be bypassed by changing max health");
Check(s.Entry(w.Id).Assignment==WorkerTaskKind.WaterCrops,"Injury retains order");
var resumed=new WorkerBehaviorManager(s);resumed.Step(w);Check(s.IsInjuredToday(w.Id),"Injury survives manager rebuild");
Game1.Date.TotalDays++;Game1.timeOfDay=600;Check(!resumed.Step(w)&&!resumed.Sleeping(w),"Next day releases injury rest");
// Night applies to every task, including idle. Deadline recovers stalled travel.
foreach(var job in Enum.GetValues<WorkerTaskKind>())
{
    (w,s,b)=World();s.Entry(w.Id).Assignment=job;Game1.timeOfDay=2200;
    Check(b.Step(w),"Night return missing for "+job);Game1.timeOfDay=2400;b.Step(w);
    Check(b.Sleeping(w)&&w.currentLocation==Game1.House,"Midnight sleep missing for "+job);
    Check(s.Entry(w.Id).Assignment==job,"Night changed order "+job);
}
(w,s,b)=World();s.Entry(w.Id).Assignment=WorkerTaskKind.Idle;Check(!b.Step(w),"Healthy daytime idle remains free to wander");
s.Defeated=true;Check(b.Step(w),"Defeated worker rests");b.navigationManager.Arrive(w);b.Step(w);Check(b.Sleeping(w),"Defeated worker sleeps");
(w,s,b)=World();Game1.timeOfDay=2400;b.navigationManager.ForceRouteFailure=true;
Check(b.Step(w)&&b.Sleeping(w),"Midnight fallback must work when route planning failed");
// Claims and furniture changes during sleep must wake and relocate, without healing.
(w,s,b)=World();Cabin("Cabin_A");s.Entry(w.Id).Health=25;b.Step(w);b.navigationManager.Arrive(w);b.Step(w);
Game1.Farm.buildings[0].Interior.owner!.isUnclaimedFarmhand=false;Game1.ticks+=121;b.Step(w);
Check(!b.Sleeping(w)&&b.navigationManager.Destination?.LocationName=="FarmHouse","Claimed cabin triggers relocation");
Check(s.Entry(w.Id).Health==25,"Relocation must not heal injuries");
// No safe floor must wait with no sleep/recovery and retry when floor becomes available.
(w,s,b)=World();Game1.House.Floor.Clear();s.Entry(w.Id).Stamina=new(){Day=1,Current=0,Resting=true,LastObservedMinute=540};
Check(b.Step(w)&&!b.Sleeping(w),"No floor should wait safely");Game1.timeOfDay=1000;b.Step(w);Check(s.Entry(w.Id).Stamina.Current==0,"No bunk cannot recover");
Game1.House=House();Game1.ticks+=121;b.Step(w);Check(b.navigationManager.Destination!=null,"Rest retries when floor returns");
// Farmhands cannot choose cabins or change persistent state.
(w,s,b)=World();Context.IsMainPlayer=false;s.Entry(w.Id).Health=1;
Check(!b.Step(w)&&!s.IsInjuredToday(w.Id)&&s.Writes==0,"Client changed rest authority");Context.IsMainPlayer=true;
(w,s,b)=World();Game1.timeOfDay=2400;b.navigationManager.Foreign=true;
b.Step(w);Check(!b.Sleeping(w)&&w.currentLocation==Game1.Farm,"Never teleport a worker controlled by another system");
(w,s,b)=World();s.Entry(w.Id).Stamina=new(){Day=1,Current=0,Maximum=540,Resting=true,LastObservedMinute=540};
b.Step(w);b.navigationManager.Arrive(w);b.Step(w);Game1.timeOfDay=1040;b.Step(w);
Check(b.Sleeping(w)&&s.Entry(w.Id).Stamina.Current==100,"Boosted stamina needs 108, not 54, to wake");
Game1.timeOfDay=1050;Check(!b.Step(w),"Boosted stamina wakes at its own 20 percent threshold");
(w,s,b)=World();Cabin("unfinished");Game1.Farm.buildings[0].daysOfConstructionLeft.Value=1;
Check(s.GetWorkerReturnTargets(w).Single().LocationName=="FarmHouse","Do not use cabins still under construction");
// Vanilla emotes are spaced out, and clients render but do not emit them.
var anim=new WorkerSleepAnimationManager();anim.SetSleeping(w,true);Check(w.Sprite.CurrentFrame==WorkerSleepAnimationManager.SheetFrame,"Sleeping pose absent");
Game1.ticks=121;anim.Update(new HashSet<NPC>{w});Check(w.Emotes==1,"Missing vanilla sleep emote");
anim.Update(new HashSet<NPC>{w});Check(w.Emotes==1,"Repeated emote in same tick");
Context.IsMainPlayer=false;Game1.ticks=999;anim.Update(new HashSet<NPC>{w});Check(w.Emotes==1,"Client emitted sleep effects");
Context.IsMainPlayer=true;anim.SetSleeping(w,false);Check(!WorkerSleepAnimationManager.IsSleeping(w)&&w.Sprite.CurrentFrame!=WorkerSleepAnimationManager.SheetFrame,"Wake did not restore ordinary pose");
// Topology: a lying worker must not close a corridor or overlap another bunk.
HashSet<Point> floor=new();for(int x=0;x<8;x++)for(int y=0;y<6;y++)floor.Add(new(x,y));
Point entry=new(3,5);HashSet<Point> protect=new(){entry,new(3,4)};HashSet<Point> reserved=new();
for(int i=0;i<6;i++)
{
    Point spot=WorkerRestPlacementPolicy.Ordered(floor,entry).First(p=>WorkerRestPlacementPolicy.Fits(p,entry,floor,protect,reserved,_=>true));
    Check(WorkerRestPlacementPolicy.Footprint(spot).All(p=>!reserved.Contains(p)),"Bunk footprint overlap");reserved.UnionWith(WorkerRestPlacementPolicy.Footprint(spot));
}
HashSet<Point> corridor=new(){new(0,0),new(1,0),new(2,0),new(3,0),new(4,0)};
Check(!WorkerRestPlacementPolicy.Fits(new(2,0),new(0,0),corridor,new(),new(),_=>true),"Sleeper blocked a corridor");
// Real installed farmhouse layouts: repeat reservations without using void or disconnecting rooms.
if(args.Length>0)
{
 using var content=new ContentManager(new GameServiceContainer(),Path.Combine(args[0],"Content"));
 foreach(var(name,start) in new[]{("FarmHouse",new Point(3,11)),("FarmHouse1",new Point(9,11)),("FarmHouse2",new Point(27,30)),("FarmHouse2_marriage",new Point(27,30))})
 {
    var map=content.Load<xTile.Map>("Maps/"+name);var back=map.GetLayer("Back");var walls=map.GetLayer("Buildings");
    bool Open(Point p)=>back.Tiles[p.X,p.Y] is {} t&&!t.TileIndexProperties.ContainsKey("Passable")
        &&(walls.Tiles[p.X,p.Y] is not {} block||block.TileIndexProperties.ContainsKey("Shadow")||block.TileIndexProperties.ContainsKey("Passable"));
    var region=WorkerHomePlacementPolicy.Reachable(back.LayerWidth,back.LayerHeight,start,Open);var doors=new HashSet<Point>();
    foreach(Point point in region)if(Math.Abs(point.X-start.X)+Math.Abs(point.Y-start.Y)<=2)doors.Add(point);
    var taken=new HashSet<Point>();int count=0;
    foreach(Point spot in WorkerRestPlacementPolicy.Ordered(region,start))
    {
        if(!WorkerRestPlacementPolicy.Fits(spot,start,region,doors,taken,_=>true))continue;
        taken.UnionWith(WorkerRestPlacementPolicy.Footprint(spot));count++;
        Check(WorkerRestPlacementPolicy.Footprint(spot).All(p=>back.Tiles[p.X,p.Y]!=null),name+" used void");
        if(count==5)break;
    }
    Check(count==5,name+" lacks five safe floor bunks");Console.WriteLine(name+": five distinct, reachable floor bunks");
 }
}
Console.WriteLine($"Rest checks passed: {checks} assertions (live orchestration, cabin resolver, stamina, injuries, nights, authority, sleep poses and topology).");
