using System.Text.Json;
using HireSkilledHelpers.Workers;
using StardewModdingAPI;
using StardewValley;

internal static class WageChecks
{
    private static int assertions;
    private static void Check(bool condition, string message)
    {
        assertions++; if (!condition) throw new Exception(message);
    }
    public static void Run()
    {
        int five=WorkerExperiencePolicy.GetThreshold(5), seven=WorkerExperiencePolicy.GetThreshold(7), ten=WorkerExperiencePolicy.GetThreshold(10);
        Check(WorkerWagePolicy.DailyRate(null,null)==100,"Legacy workers without perks keep 100g base pay");
        foreach (WorkerSkill skill in Enum.GetValues<WorkerSkill>())
        {
            var e=new WorkerRosterEntry();
            Set(e.Experience,skill,five-1);
            Check(WorkerWagePolicy.DailyRate(e.Experience,e.Perks)==100,"No raise before the exact level-five threshold");
            Set(e.Experience,skill,five);
            Check(WorkerWagePolicy.DailyRate(e.Experience,e.Perks)==500,"Either actual level-five perk adds 400g");
            Set(e.Experience,skill,seven);
            Check(WorkerWagePolicy.DailyRate(e.Experience,e.Perks)==1000,"Movement adds 500g to the existing level-five wage");
            Set(e.Experience,skill,ten);
            Check(WorkerWagePolicy.DailyRate(e.Experience,e.Perks)==1000,"Reaching ten without selecting a perk adds no capstone wage");
            Check(WorkerPerkPolicy.TrySelect(e,skill,1,true,true),"First unlocked capstone selectable");
            Check(WorkerWagePolicy.DailyRate(e.Experience,e.Perks)==2000,"Each capstone adds 1000g");
            Check(WorkerPerkPolicy.TrySelect(e,skill,2,true,true) && WorkerWagePolicy.DailyRate(e.Experience,e.Perks)==2000,"Switching a capstone cannot stack a second raise");
        }
        var all=new WorkerRosterEntry();
        WorkerExperiencePolicy.TrySetTestLevel(all,5,true,true);
        Check(WorkerWagePolicy.DailyRate(all.Experience,all.Perks)==900,"Endurance and Vitality stack, extra level-five work skills do not duplicate Endurance");
        WorkerExperiencePolicy.TrySetTestLevel(all,7,true,true);
        Check(WorkerWagePolicy.DailyRate(all.Experience,all.Perks)==1400,"Movement raise counts once across all five skills");
        WorkerExperiencePolicy.TrySetTestLevel(all,10,true,true);
        foreach(var skill in Enum.GetValues<WorkerSkill>()) WorkerPerkPolicy.TrySelect(all,skill,1,true,true);
        Check(WorkerWagePolicy.DailyRate(all.Experience,all.Perks)==6400,"All eight distinct perks stack to 6400g/day");
        Check(WorkerWagePolicy.Synchronize(all,true,true) && all.DailyWage==6400,"Host synchronizes the saved daily wage");
        for(int n=0;n<100;n++) Check(!WorkerWagePolicy.Synchronize(all,true,true) && all.DailyWage==6400,"Repeated observations cannot accumulate raises");
        var saved=JsonSerializer.Deserialize<WorkerRosterEntry>(JsonSerializer.Serialize(all))!.Clone();
        Check(saved.DailyWage==6400 && !WorkerWagePolicy.Synchronize(saved,true,true),"Clone and reload preserve the wage without another raise");
        saved.Profession=WorkerProfession.Fisher;
        Check(WorkerWagePolicy.DailyRate(saved.Experience,saved.Perks)==6400,"Changing profession preserves pay for retained perks");
        saved.Perks.Farming=999;
        Check(WorkerWagePolicy.DailyRate(saved.Experience,saved.Perks)==5400,"Invalid saved capstones cannot create raises");
        saved.Experience=new();
        Check(WorkerWagePolicy.DailyRate(saved.Experience,saved.Perks)==100,"Inactive or forged locked choices add no pay");
        Check(!WorkerWagePolicy.Synchronize(saved,false,true) && saved.DailyWage==6400,"A client must retain the mirrored host rate");
        Check(!WorkerWagePolicy.Synchronize(saved,true,false) && saved.DailyWage==6400,"No wage mutation without a world");
        saved.DailyWage=int.MinValue;
        Check(WorkerWagePolicy.Synchronize(saved,true,true) && saved.DailyWage==100,"Corrupt wages normalize without arithmetic overflow");
        ServiceChecks(five,seven,ten);
        Console.WriteLine($"Perk wage checks passed: {assertions} assertions (stacking, payment, prompts, authority and save/reload).");
    }
    private static void ServiceChecks(int five,int seven,int ten)
    {
        Context.IsWorldReady=true;Context.IsMainPlayer=true;
        Game1.Date.TotalDays=100;Game1.timeOfDay=600;Game1.eventUp=false;Game1.activeClickableMenu=null;
        Game1.hudMessages.Clear();Game1.player.Money=10000;
        var shell=new WorkerShellManager();
        var worker=new WorkerRosterEntry { WorkerId="wage-one", DisplayName="Robin", LastPaidDay=100, LastWageAttemptDay=100 };
        shell.savedWorkers.Add(worker);
        worker.Experience.Foraging=five;shell.RefreshPerks(worker);
        Check(worker.DailyWage==500 && Game1.player.Money==10000,"A midday raise updates pay without an immediate deduction");
        Game1.activeClickableMenu=new object();shell.ShowPendingWageNotices();
        Check(Game1.hudMessages.Count==0,"Prompt waits for menus to close instead of expiring behind the UI");
        Game1.activeClickableMenu=null;Game1.eventUp=true;shell.ShowPendingWageNotices();
        Check(Game1.hudMessages.Count==0,"Prompt waits for cutscenes");
        Game1.eventUp=false;shell.ShowPendingWageNotices();
        Check(Game1.hudMessages.Count==1 && Game1.hudMessages[0].message.Contains("Robin") && Game1.hudMessages[0].message.Contains("400g") && Game1.hudMessages[0].message.Contains("500g/day"),"Visible prompt identifies the worker, raise and new rate");
        shell.RefreshPerks(worker);shell.ShowPendingWageNotices();
        Check(Game1.hudMessages.Count==1,"Unchanged perks cannot repeat a wage prompt");
        shell.ProcessDailyWages();Check(Game1.player.Money==10000,"Today's already-paid wage is not charged again");
        Game1.Date.TotalDays=101;shell.ProcessDailyWages();
        Check(Game1.player.Money==9500 && worker.LastPaidDay==101,"Next morning charges the increased rate");
        for(int n=0;n<10;n++)shell.ProcessDailyWages();
        Check(Game1.player.Money==9500,"Repeated morning callbacks cannot double-charge");
        worker.Experience.Farming=five;shell.RefreshPerks(worker);shell.ShowPendingWageNotices();
        Check(worker.DailyWage==500 && Game1.hudMessages.Count==1,"Another level-five work skill creates no extra raise or prompt");
        worker.Experience.Combat=five;shell.RefreshPerks(worker);
        worker.Experience.Farming=seven;shell.RefreshPerks(worker);
        shell.ShowPendingWageNotices();
        Check(worker.DailyWage==1400 && Game1.hudMessages.Count==2 && Game1.hudMessages[1].message.Contains("900g"),"Pending distinct raises coalesce into one correct notice per worker");
        worker.Experience.Farming=ten;Game1.activeClickableMenu=new object();
        Check(shell.TrySelectPerk(worker.WorkerId,WorkerSkill.Farming,1,out string message) && worker.DailyWage==2400 && message.Contains("+1000g/day") && message.Contains("2400g/day"),"Choosing a first capstone reports its wage increase and total in the menu");
        shell.ShowPendingWageNotices();Check(Game1.hudMessages.Count==2,"Selected perk prompt remains pending while menu is open");
        Check(shell.TrySelectPerk(worker.WorkerId,WorkerSkill.Farming,2,out message) && worker.DailyWage==2400 && message.Contains("+0g/day"),"Switching capstone reports no additional increase");
        Game1.activeClickableMenu=null;shell.ShowPendingWageNotices();
        Check(Game1.hudMessages.Count==3 && Game1.hudMessages[2].message.Contains("1000g"),"Menu selection still produces one visible wage-increase prompt after closing");
        shell.TrySelectPerk(worker.WorkerId,WorkerSkill.Farming,2,out _);shell.ShowPendingWageNotices();
        Check(Game1.hudMessages.Count==3,"Repeated selection is silent");
        var reloaded=JsonSerializer.Deserialize<WorkerRosterEntry[]>(shell.LastSavedJson)!;
        var newShell=new WorkerShellManager();newShell.savedWorkers.AddRange(reloaded);
        newShell.RefreshPerks(reloaded[0]);newShell.ShowPendingWageNotices();
        Check(Game1.hudMessages.Count==3 && reloaded[0].DailyWage==2400,"Same-day reload does not repeat the raise or its prompt");
        Check(shell.TryPayWorkerForToday(worker.WorkerId,out _) && Game1.player.Money==9500,"Manual pay also respects today's prior payment after a raise");
        Game1.Date.TotalDays=102;Game1.player.Money=2399;shell.ProcessDailyWages();
        Check(worker.LastPaidDay==101 && worker.LastWageAttemptDay==102 && Game1.player.Money==2399,"Insufficient funds leave the worker unpaid without taking partial pay");
        Game1.player.Money=2400;shell.ProcessDailyWages();
        Check(Game1.player.Money==2400 && worker.LastPaidDay==101,"Morning retry stays suppressed until explicitly requested");
        Check(shell.TryPayWorkerForToday(worker.WorkerId,out _) && Game1.player.Money==0 && worker.LastPaidDay==102,"Manual retry charges the full new wage once");
        Check(shell.TryPayWorkerForToday(worker.WorkerId,out _) && Game1.player.Money==0,"Repeated manual payment cannot double-charge");
        var legacy=new WorkerRosterEntry { WorkerId="older-worker", DisplayName="Morgan", Experience=new(){Mining=seven} };
        var legacyShell=new WorkerShellManager();legacyShell.savedWorkers.Add(legacy);
        legacyShell.RefreshPerks(legacy);legacyShell.ShowPendingWageNotices();
        Check(legacy.DailyWage==1000,"Previously earned perks get the correct rate when first synchronized");
        int notices=Game1.hudMessages.Count;
        legacy.Experience.Mining=ten;
        Context.IsMainPlayer=false;int writes=legacyShell.Writes;int money=Game1.player.Money;
        Check(!legacyShell.TrySelectPerk(legacy.WorkerId,WorkerSkill.Mining,1,out _) && !legacyShell.TryPayWorkerForToday(legacy.WorkerId,out _),"Farmhands cannot select perks or pay wages");
        legacyShell.ProcessDailyWages();legacyShell.ShowPendingWageNotices();
        Check(legacyShell.Writes==writes && Game1.player.Money==money && Game1.hudMessages.Count==notices,"Client cannot charge money, persist wages or show host raise notices");
        Context.IsMainPlayer=true;legacyShell.Unlocked=false;
        Check(!legacyShell.TrySelectPerk(legacy.WorkerId,WorkerSkill.Mining,1,out _),"Locked mod cannot select capstones");
        legacyShell.ProcessDailyWages();Check(Game1.player.Money==money,"Locked mod cannot charge wages");
        Context.IsWorldReady=false;
        Check(!legacyShell.TrySelectPerk(legacy.WorkerId,WorkerSkill.Mining,1,out _) && !legacyShell.TryPayWorkerForToday(legacy.WorkerId,out _),"Title screen cannot mutate employment");
        Context.IsWorldReady=true;Game1.hudMessages.Clear();
    }
    private static void Set(WorkerSkillExperience experience,WorkerSkill skill,int value)
    {
        switch(skill)
        {
            case WorkerSkill.Farming:experience.Farming=value;break;
            case WorkerSkill.Mining:experience.Mining=value;break;
            case WorkerSkill.Fishing:experience.Fishing=value;break;
            case WorkerSkill.Foraging:experience.Foraging=value;break;
            case WorkerSkill.Combat:experience.Combat=value;break;
        }
    }
}
