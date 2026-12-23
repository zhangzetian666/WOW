using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using WoWProbe;
class QuickRandomTests
{
    static int passed,failed;
    static void Check(bool condition){if(!condition)throw new Exception("Unexpected result");}
    static void Test(string name,Action body){try{body();passed++;Console.WriteLine("PASS "+name);}catch(Exception ex){failed++;Console.WriteLine("FAIL "+name+": "+ex);}}
    static QuickRoutePlan Plan()
    {
        var r=new RouteDocument{RouteId="random-test",Name="Original",RouteType="farm",Loop=true,MapId=42,MapMode=2,Zone="TEST"};
        foreach(var a in new[]{new[]{.5,.5},new[]{.52,.5},new[]{.52,.52},new[]{.5,.5}})r.Points.Add(new Waypoint{X=a[0],Y=a[1],Tolerance=.001});
        var p=new QuickRoutePlan{Route=r,RandomRoutes=true,TimedBreaks=true,SkillRows=new[]{"23","","32","",""},Calibration=new NavigationCalibration{MapId=42,MapMode=2,Zone="TEST",AxisScale=1.5,Confirmed=true,TurnRadiansPerSecond=5.85}};
        p.Vendor=new QuickVendorSettings{Enabled=true,RouteComplete=true,X=.55,Y=.5,Points=new List<Waypoint>{new Waypoint{X=.5,Y=.5,Tolerance=.0004},new Waypoint{X=.55,Y=.5,Tolerance=.0004}}};p.Repair=p.Vendor.Clone();return p;
    }
    static FarmObservation Observation(){return new FarmObservation{Fresh=true,KnownCore=true,Health=100,MapId=42,MapMode=2,Zone="TEST",X=.5,Y=.5,Facing=0,ChatOpenKnown=true,CastingKnown=true,TargetExists=true,TargetIdentityKnown=true,TargetToken=1,TargetName="Monster",TargetNameHash=1,NameHashKnown=true,AttackabilityKnown=true,TargetCanAttack=true,TargetDeadKnown=true,TargetReaction=4,RangeKnown=true,TargetInRange=true,CastEventsKnown=true};}
    static void Files(Action<string> body){string path=Path.Combine(Path.GetTempPath(),"quick-random-"+Guid.NewGuid()+".json");try{body(path);}finally{if(File.Exists(path))File.Delete(path);}}
    static int Main()
    {
        Test("five rows select nonempty entries and reject invalid configuration",()=>{var r=new QuickSkillRows(new[]{"23","","32"," ",null});for(int i=0;i<100;i++)Check(r.Choose()==0||r.Selected==2);bool bad=false;try{new QuickSkillRows(new string[5]);}catch(FormatException){bad=true;}Check(bad);});
        Test("each fight holds its chosen skill sequence and reports its row",()=>{for(int n=0;n<20;n++){var o=Observation();var e=new QuickCombat(o,100,false,null,"9","9",80,0,false,new[]{"23","","32","",""});string row=null;var keys=new List<ushort>();for(int t=0;t<5000&&keys.Count<6;t+=100){o.Sequence++;var c=e.Step(o,t);if(c.Reason.Contains("随机技能行")){Check(c.Report&&row==null);row=c.Reason.EndsWith("=23")?"23":"32";}if(c.Action==QuickAction.Skill){keys.Add(c.Key);o.CastSuccess++;}}Check(row!=null&&keys.Count==6);for(int i=0;i<keys.Count;i++)Check(keys[i]==row[i%2]);}});
        Test("route families have exact counts, shuffled interior targets, bounded nearby offsets and deterministic output",()=>
        {
            var p=Plan();string before=p.Route.Fingerprint();
            foreach(int count in new[]{20,10,5})
            {
                var variants=QuickRouteVariants.For(p,p.Route,count);Check(variants.Count==count+1);var hashes=new HashSet<string>();
                for(int v=0;v<variants.Count;v++)
                {
                    var r=variants[v];Check(hashes.Add(r.Fingerprint()));
                    Check(r.MapId==42&&r.Loop&&r.Points[0].X==r.Points.Last().X&&r.Points[0].Y==r.Points.Last().Y);
                    Check(r.Points.Count==p.Route.Points.Count);
                    foreach(var w in r.Points.Skip(1).Take(r.Points.Count-2))Check(p.DistanceToRoute(w.X,w.Y)<=p.RouteVariation+1e-10);
                    Check(r.Fingerprint()==QuickRouteVariants.For(p,p.Route,count)[v].Fingerprint());
                }
                if(variants.Count>2)
                {
                    var a=variants[1].Points.Skip(1).Take(variants[1].Points.Count-2).Select(w=>w.X+","+w.Y);
                    var b=variants[2].Points.Skip(1).Take(variants[2].Points.Count-2).Select(w=>w.X+","+w.Y);
                    Check(!a.SequenceEqual(b));
                }
            }
            Check(p.Route.Fingerprint()==before);
        });
        Test("ranked patrol selects nearest or farthest third without revisiting",()=>{
            for(int k=0;k<100;k++){
                var bag=new QuickShuffleBag(1,10,3);bag.NoteRecent(1);
                int a=bag.Next(i=>i,false),b=bag.Next(i=>i,false),c=bag.Next(i=>i,true);
                Check(a>=2&&a<=4&&b>=2&&b<=5&&b!=a&&c>=8);
            }
        });
        Test("patrol avoids three recent stops across laps and scales down on short paths",()=>{
            for(int n=2;n<=15;n++){
                var bag=new QuickShuffleBag(1,n,3);bag.NoteRecent(1);var history=new List<int>{1};
                for(int i=0;i<300;i++){int v=bag.Next();Check(!history.Contains(v));history.Add(v);if(history.Count>Math.Min(n-1,3))history.RemoveAt(0);}
            }
        });
        Test("shuffle bag issues every waypoint once per bag with no boundary repeat",()=>{
            var bag=new QuickShuffleBag(1,4);var first=new List<int>();for(int i=0;i<4;i++)first.Add(bag.Next());
            Check(first.OrderBy(x=>x).SequenceEqual(new[]{1,2,3,4}));
            int refills=bag.Refills;var second=new List<int>();for(int i=0;i<4;i++)second.Add(bag.Next());
            Check(bag.Refills==refills+1);Check(second.OrderBy(x=>x).SequenceEqual(new[]{1,2,3,4}));
            Check(second[0]!=first[3]);
            var permutations=new HashSet<string>();for(int b=0;b<40;b++){var s="";for(int i=0;i<4;i++)s+=bag.Next();permutations.Add(s);}
            Check(permutations.Count>1);
        });
        Test("shuffle bag keeps the last two walked waypoints out of the draw even across refills",()=>{
            foreach(int size in new[]{3,4,6}){
                var bag=new QuickShuffleBag(1,size,2);int last1=-1,last2=-1;
                for(int round=0;round<80;round++){
                    var seen=new HashSet<int>();
                    for(int i=0;i<size;i++){
                        int v=bag.Next();
                        Check(v!=last1&&v!=last2);Check(seen.Add(v));
                        last2=last1;last1=v;
                    }
                }
            }
        });
        Test("shuffle bag patrol targets are jittered inside the corridor and cover every waypoint per bag",()=>{
            var p=Plan();var o=Observation();o.TargetExists=false;var f=new QuickRouteFollower(p,o);f.TickNearbySearch(o,0,true);f.TickNearbySearch(o,3000,true);
            o.Sequence++;f.Step(o,3000);var seen=new HashSet<int>();int refills=0;
            for(int i=0;i<40&&refills<2;i++){Check(p.DistanceToRoute(f.TargetX,f.TargetY)<=p.CorridorWidth+1e-10);seen.Add(f.TargetIndex);o.X=f.TargetX;o.Y=f.TargetY;o.Sequence++;f.Step(o,3100+i*100);if(f.Laps>refills)refills=f.Laps;}
            Check(refills>=2);
            var bag=new QuickShuffleBag(1,3);var visited=new HashSet<int>();for(int i=0;i<3;i++)visited.Add(bag.Next());Check(visited.Count==3);
        });
        Test("corpse variants retain recorded route identity and exact endpoints",()=>{var p=Plan();var r=QuickRouteVariants.Service(p,p.Vendor);r.RouteType="corpse_run";r.RouteId="recorded-ghost";foreach(var v in QuickRouteVariants.For(p,r,5))Check(v.RouteId=="recorded-ghost"&&!v.Loop&&v.Points[0].X==.5&&v.Points.Last().X==.55);});
        Test("patrol switches only after completion and advances revision each lap",()=>{var p=Plan();var o=Observation();o.TargetExists=false;var f=new QuickRouteFollower(p,o);f.TickNearbySearch(o,0,true);f.TickNearbySearch(o,3000,true);o.Sequence++;f.Step(o,3000);int previous=f.RouteRevision;for(int i=0;i<100;i++){o.X=f.TargetX;o.Y=f.TargetY;o.Sequence++;var command=f.Step(o,3100+i*100);Check(command.Action!=QuickAction.Stop);Check(f.RouteRevision==previous+f.Laps);if(f.Laps>=4)break;}Check(f.Laps>=4);});
        Test("NPC outbound and return differ and checkpoints preserve both choices and next waypoint",()=>{var p=Plan();var o=new OperationObservation{Fresh=true,Farm=Observation()};var e=new QuickVendorEngine(p,o);Check(e.OutboundChoice!=e.ReturnChoice);Files(path=>{var cp=e.Checkpoint;Check(cp.ReturnVariant!=null);QuickVendorCheckpoint.Save(path,cp);var saved=QuickVendorCheckpoint.Load(path);var restored=new QuickVendorEngine(saved,o).Checkpoint;Check(restored.OutboundChoice==cp.OutboundChoice&&restored.ReturnChoice==cp.ReturnChoice&&restored.ReturnVariant.Fingerprint()==cp.ReturnVariant.Fingerprint()&&restored.Path.Fingerprint()==cp.Path.Fingerprint()&&restored.Next==cp.Next);});});
        Test("old NPC checkpoints do not rerandomize a pending path",()=>{var p=Plan();p.RandomRoutes=false;var o=new OperationObservation{Fresh=true,Farm=Observation()};var cp=new QuickVendorEngine(p,o).Checkpoint;cp.Plan.RandomRoutes=true;var restored=new QuickVendorEngine(cp,o).Checkpoint;Check(restored.ReturnVariant==null&&restored.Outbound.Fingerprint()==cp.Outbound.Fingerprint());});
        Test("new settings survive save clone and import without sharing arrays",()=>{Files(path=>{var p=Plan();QuickRoutePlan.Save(path,p);var q=QuickRoutePlan.Load(path);Check(q.RandomRoutes&&q.TimedBreaks&&q.SkillRows[2]=="32");q.SkillRows[0]="8";Check(p.SkillRows[0]=="23");});});
        Test("one hundred unique extra times stay within two hours and repeated cycles change duration",()=>{var s=new QuickBreakSchedule();Check(s.ExtraPool.Length==100&&s.ExtraPool.Distinct().Count()==100&&s.ExtraPool.All(n=>n>=1&&n<=7200));for(int i=0;i<200;i++){int old=s.ExtraSeconds;s.ConfirmOnline(i);Check(s.ExtraSeconds!=old&&s.OnlineLimit>7200000&&s.OnlineLimit<=14400000);}});
        Test("cumulative active time includes all workflow phases but excludes explicit pause",()=>{var s=new QuickBreakSchedule();s.Activate(100);s.Tick(60100);s.Pause(120100);s.Activate(999999);s.Tick(1000099);Check(s.OnlineMilliseconds==120100);s.Tick(10);Check(s.OnlineMilliseconds==120100);});
        Test("deadline defers for combat death and casts then records actual menu confirmation",()=>{var s=new QuickBreakSchedule();s.Activate(0);s.Tick(s.OnlineLimit);Check(s.Due&&!s.RequestLogout(true,false,false)&&!s.RequestLogout(false,true,false)&&!s.RequestLogout(false,false,true));Check(s.RequestLogout(false,false,false)&&s.OfflineUntil==0);s.ConfirmOffline(1000);Check(new[]{13,15,18}.Contains(s.OfflineMinutes)&&s.OfflineUntil==1000+s.OfflineMinutes*60000L);long elapsed=s.OnlineMilliseconds;s.Tick(99999999);Check(s.OnlineMilliseconds==elapsed);});
        Test("offline deadline and chosen duration survive restart",()=>Files(path=>{var s=new QuickBreakSchedule();s.OnlineMilliseconds=s.OnlineLimit;s.RequestLogout(false,false,false);s.ConfirmOffline(1000);s.Save(path,true);var q=QuickBreakSchedule.Load(path);Check(q.Phase=="Offline"&&q.OfflineUntil==s.OfflineUntil&&q.ExtraSeconds==s.ExtraSeconds&&q.OnlineMilliseconds==s.OnlineMilliseconds);}));
        Test("menu labels require exact unambiguous matches and independent screen context",()=>{var enter=new QuickScreenText{Text="进 入 魔 兽 世 界"};Check(QuickMenuText.Find(new[]{enter},true)==enter&&!QuickMenuText.HasContext(new[]{enter},true));Check(QuickMenuText.Find(new[]{enter,enter},true)==null);Check(QuickMenuText.Find(new[]{new QuickScreenText{Text="请点击进入游戏"}},true)==null);Check(QuickMenuText.HasContext(new[]{new QuickScreenText{Text="删除角色"}},true));Check(QuickMenuText.Find(new[]{new QuickScreenText{Text="返回角色选择"}},false)!=null);Check(!QuickMenuText.HasContext(new[]{new QuickScreenText{Text="登录"}},true));});
        Test("interaction presses and loot-to-skin pause are bounded and randomized",()=>{
            QuickTimings.PressOverride=-1;QuickTimings.LootToSkinOverride=-1;
            try{
                bool pressVar=false,skinVar=false;int p0=-1,s0=-1;
                for(int i=0;i<200;i++){
                    int press=QuickTimings.Press();Check(press>=60&&press<=120);if(p0>=0&&press!=p0)pressVar=true;p0=press;
                    int skin=QuickTimings.LootToSkin();Check(skin>=500&&skin<=800);if(s0>=0&&skin!=s0)skinVar=true;s0=skin;
                }
                Check(pressVar&&skinVar);
                QuickTimings.PressOverride=77;QuickTimings.LootToSkinOverride=650;
                Check(QuickTimings.Press()==77&&QuickTimings.LootToSkin()==650);
            }finally{QuickTimings.PressOverride=80;QuickTimings.LootToSkinOverride=600;}
        });
        Test("clock exit parses 24h ranges and rejects invalid values",()=>{int m;Check(QuickClockExit.TryParse("08:20",out m)&&m==500);Check(QuickClockExit.TryParse("8 20",out m)&&m==500);Check(QuickClockExit.TryParse("23:59",out m)&&m==1439);Check(QuickClockExit.TryParse("0:00",out m)&&m==0);Check(!QuickClockExit.TryParse("24:00",out m)&&!QuickClockExit.TryParse("08:60",out m)&&!QuickClockExit.TryParse("abc",out m));Check(QuickClockExit.Format(500)=="08:20");});
        Test("clock exit draws one future time and reuses it across retries",()=>{var now=new DateTime(2026,12,20,7,0,0);var e=new QuickClockExit{Enabled=true,From="08:20",To="08:30"};e.Plan(now,false);Check(e.PlannedMinute>=500&&e.PlannedMinute<510);Check(!e.Due(now)&&!e.Due(new DateTime(2026,12,20,8,19,0))&&e.Due(new DateTime(2026,12,20,8,31,0)));long ticks=e.PlannedTicks;e.Plan(now,false);Check(e.PlannedTicks==ticks);e.Done=true;e.Plan(now,false);Check(!e.Done&&e.PlannedMinute>=500&&e.PlannedMinute<510&&e.PlannedTicks>0);});
        Test("clock exit schedules next day and handles midnight crossover",()=>{var e=new QuickClockExit{Enabled=true,From="08:20",To="08:30"};e.Plan(new DateTime(2026,12,20,9,0,0),false);Check(e.PlanDay=="2026-12-21"&&!e.Due(new DateTime(2026,12,20,23,59,0))&&e.Due(new DateTime(2026,12,21,9,0,0)));var night=new QuickClockExit{Enabled=true,From="23:50",To="00:10"};night.Plan(new DateTime(2026,12,20,23,0,0),false);Check(night.PlannedMinute>=1430||night.PlannedMinute<10);Check(night.Due(new DateTime(2026,12,21,6,0,0)));});
        Test("clock exit cancels on stop and survives restart until done",()=>Files(path=>{var e=new QuickClockExit{Enabled=true,From="08:20",To="08:30"};e.Plan(new DateTime(2026,12,20,7,0,0),false);e.Save(path);var q=QuickClockExit.Load(path);Check(q.Due(new DateTime(2026,12,20,9,0,0))&&!q.Done);q.Cancel();Check(!q.Due(new DateTime(2026,12,20,9,0,0)));q.Save(path);Check(!QuickClockExit.Load(path).Due(new DateTime(2026,12,20,9,0,0)));bool bad=false;try{var x=new QuickClockExit{Enabled=true,From="8:20",To="8:30"};x.Plan(new DateTime(2026,12,20,7,0,0),false);x.From="bad";x.Save(path);QuickClockExit.Load(path);}catch(FormatException){bad=true;}Check(bad);}));
        Test("timed break draws online and offline ranges per round and validates",()=>{var s=new QuickBreakSchedule();var p=Plan();p.OnlineHoursMin=1;p.OnlineHoursMax=1.5;p.OfflineHoursMin=.2;p.OfflineHoursMax=.3;s.Configure(p);Check(s.Configured&&s.OnlineLimit>=3600000&&s.OnlineLimit<=5400000);s.Activate(0);s.Tick(s.OnlineLimit);Check(s.Due&&s.RequestLogout(false,false,false));s.ConfirmOffline(1000);Check(s.OfflineUntil>=1000+720000&&s.OfflineUntil<=1000+1080000);s.ConfirmOnline(2000);Check(s.OnlineLimit>=3600000&&s.OnlineLimit<=5400000&&!s.Due);p.OnlineHoursMin=3;p.OnlineHoursMax=1;bool bad=false;try{p.ValidateBreakAndExit();}catch(FormatException){bad=true;}Check(bad);});
        Test("break and clock settings survive plan save clone and import",()=>Files(path=>{var p=Plan();p.OnlineHoursMin=1;p.OnlineHoursMax=2;p.OfflineHoursMin=.2;p.OfflineHoursMax=.4;p.ClockExitEnabled=true;p.ClockExitFrom="08:20";p.ClockExitTo="08:30";QuickRoutePlan.Save(path,p);var q=QuickRoutePlan.Load(path);Check(q.OnlineHoursMin==1&&q.OnlineHoursMax==2&&q.OfflineHoursMax==.4&&q.ClockExitEnabled&&q.ClockExitFrom=="08:20"&&q.ClockExitTo=="08:30");var c=p.Clone();c.ClockExitFrom="10:00";Check(p.ClockExitFrom=="08:20");bool bad=false;try{var r=Plan();r.ClockExitEnabled=true;r.ClockExitFrom="bad";r.ValidateBreakAndExit();}catch(FormatException){bad=true;}Check(bad);}));
        Console.WriteLine("Random runtime tests: "+passed+" passed, "+failed+" failed. No game input.");return failed==0?0:1;
    }
}
