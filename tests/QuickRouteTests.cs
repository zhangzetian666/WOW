using System;
using System.IO;
using WoWProbe;
class QuickRouteTests
{
    static int passed,failed;static void Check(bool b){if(!b)throw new Exception("Fixed route behavior differs.");}
    static QuickRoutePlan Plan()
    {
        var r=new RouteDocument{RouteId="manual",Name="ABCDA",MapId=1432,MapMode=1,Zone="TEST",Loop=true};
        foreach(var p in new[]{new[]{.5,.5},new[]{.56,.5},new[]{.56,.56},new[]{.5,.56},new[]{.5,.5}})r.Points.Add(new Waypoint{X=p[0],Y=p[1],Tolerance=.001});
        return new QuickRoutePlan{Route=r,Calibration=new NavigationCalibration{MapId=1432,MapMode=1,Zone="TEST",AxisScale=1.5,TurnRadiansPerSecond=5.85,Confirmed=true}};
    }
    static FarmObservation O(){return new FarmObservation{Fresh=true,KnownCore=true,MapId=1432,MapMode=1,Zone="TEST",X=.5,Y=.5,Facing=3*Math.PI/2,Health=100,PowerType=3,FoodCount=10,CastingKnown=true,ChatOpenKnown=true};}
    static QuickCommand Step(QuickRouteFollower f,FarmObservation o,long time){o.Sequence++;return f.Step(o,time);}
    static QuickCommand Step(QuickCombat f,FarmObservation o,long time){o.Sequence++;return f.Step(o,time);}
    static void Reject(Action a){bool rejected=false;try{a();}catch(ArgumentException){rejected=true;}catch(FormatException){rejected=true;}catch(InvalidOperationException){rejected=true;}Check(rejected);}
    static void Test(string s,Action a){try{a();passed++;Console.WriteLine("PASS "+s);}catch(Exception e){failed++;Console.WriteLine("FAIL "+s+": "+e.Message);}}
    static void Target(FarmObservation o){o.TargetExists=o.TargetIdentityKnown=o.AttackabilityKnown=o.TargetCanAttack=o.TargetDeadKnown=true;o.TargetToken=8;o.TargetReaction=4;}
    static int Main()
    {
        QuickCorpse.SettleDelayOverride=500;QuickCorpse.LootHoldOverride=80;QuickTimings.PressOverride=80;QuickTimings.LootToSkinOverride=600;
        Test("ordered patrol follows ABCDA twice, keeps next point after combat and persists",()=>{
            var p=Plan();Check(!p.OrderedPatrol);p.OrderedPatrol=true;p.RandomRoutes=true;
            var file=Path.GetTempFileName();try{QuickRoutePlan.Save(file,p);Check(QuickRoutePlan.Load(file).OrderedPatrol);}finally{File.Delete(file);}
            var o=O();var f=new QuickRouteFollower(p,o);
            for(int i=0;i<8;i++){
                Check(f.Hop==(i+1)%4);
                if(i==1){f.Interrupt(o);f.Resume();Step(f,o,150);Check(f.Hop==2);}
                o.X=f.TargetX;o.Y=f.TargetY;Step(f,o,100+i*100);
            }
            Check(f.Hop==1&&f.Laps==2);
        });
        Test("mana thresholds persist, only mana users rest below trigger and resume at goal",()=>{
            var p=Plan();p.ManaBelowPercent=30;p.ManaResumePercent=75;
            Reject(()=>p.ValidateSkills());p.DrinkKey="F6";p.ManaResumePercent=30;Reject(()=>p.ValidateSkills());p.ManaResumePercent=75;
            var file=Path.GetTempFileName();try{QuickRoutePlan.Save(file,p);var loaded=QuickRoutePlan.Load(file);Check(loaded.ManaBelowPercent==30&&loaded.ManaResumePercent==75&&loaded.DrinkKey=="F6");}finally{File.Delete(file);}
            var o=O();o.Power=10;Check(!p.LowMana(o));o.PowerType=0;o.Power=30;Check(!p.LowMana(o));o.Power=29;
            foreach(int health in new[]{100,90,50}){
                o.Health=health;o.Power=29;
                var engine=new QuickCombat(o,750,false,new QuickRouteFollower(p,o),"","2",80,QuickCombat.ConfiguredKey(p.DrinkKey));engine.BeginPatrol();
                if(health==50)Check(Step(engine,o,0).Action==QuickAction.Food);
                var c=Step(engine,o,100);Check(c.Action==QuickAction.Drink&&c.Key==117&&engine.IsResting);
                o.Power=74;Step(engine,o,200);Check(engine.IsResting);
                o.Power=75;Step(engine,o,300);Check(engine.IsResting==(health==50));
                if(health==50){o.Health=100;Step(engine,o,400);Check(!engine.IsResting);}
            }
        });
        Test("command pet revival needs only summon key while legacy defaults keep key mode",()=>{
            var p=Plan();Check(!p.RevivePetWithCommand);p.RevivePetAfterDeath=p.RevivePetWithCommand=true;p.RevivePetKey="";p.SummonPetKey="E";p.ValidateSkills();Check(p.Clone().RevivePetWithCommand);
            string file=Path.GetTempFileName();try{QuickRoutePlan.Save(file,p);var loaded=QuickRoutePlan.Load(file);Check(loaded.RevivePetWithCommand&&loaded.RevivePetKey==""&&loaded.SummonPetKey=="E");}finally{File.Delete(file);}
        });
        Test("pet recovery option and key survive plan draft clone and legacy imports independently of hunter combat",()=>{
            var p=Plan();Check(!p.RevivePetAfterDeath);p.RevivePetAfterDeath=true;p.RevivePetKey="r";p.SummonPetKey="e";Check(p.Clone().SummonPetKey=="e"&&p.Clone().RevivePetKey=="r"&&!p.Clone().HunterMode);
            string file=Path.GetTempFileName();try{QuickRoutePlan.Save(file,p);var loaded=QuickRoutePlan.Load(file);Check(loaded.RevivePetAfterDeath&&loaded.RevivePetKey=="r"&&loaded.SummonPetKey=="e");QuickRoutePlan.SaveRecording(file,p);Check(QuickRoutePlan.LoadRecording(file).RevivePetAfterDeath);
            var json=File.ReadAllText(file).Replace("\"RevivePetAfterDeath\":true,","").Replace("\"RevivePetKey\":\"r\",","");File.WriteAllText(file,json);Check(!QuickRoutePlan.LoadRecording(file).RevivePetAfterDeath);
            }finally{File.Delete(file);}p.RevivePetWithCommand=false;p.RevivePetKey="F12";bool rejected=false;try{p.ValidateSkills();}catch(FormatException){rejected=true;}Check(rejected);
        });
        Test("hunter setting persists in plans recordings clones and defaults off for legacy files",()=>{
            var p=Plan();Check(!p.HunterMode);p.HunterMode=true;Check(p.Clone().HunterMode);var file=Path.GetTempFileName();try{
                QuickRoutePlan.Save(file,p);Check(QuickRoutePlan.Load(file).HunterMode);QuickRoutePlan.SaveRecording(file,p);Check(QuickRoutePlan.LoadRecording(file).HunterMode);
                File.WriteAllText(file,File.ReadAllText(file).Replace("\"HunterMode\":true,",""));Check(!QuickRoutePlan.LoadRecording(file).HunterMode);
            }finally{File.Delete(file);}
        });
        Test("skill sequences stay valid while invalid single key fields identify their own label",()=>{
            var p=Plan();p.SkillRows=new[]{"242223","123","212","321","22"};p.OpeningKeys="242223";p.ValidateSkills();
            foreach(string field in new[]{"开始攻击","选上一个目标","停止攻击"}){
                p=Plan();p.SkillRows=new[]{"242223","","","",""};
                if(field=="开始攻击")p.StartAttackKey="242223";else if(field=="选上一个目标")p.LastTargetKey="242223";else p.StopAttackKey="242223";
                bool rejected=false;try{p.ValidateSkills();}catch(FormatException ex){rejected=ex.Message.Contains("“"+field+"”单键框")&&ex.Message.Contains("技能行1–5");}Check(rejected);
            }
        });
        Test("food stealth requires both energy and enabled rogue setting irrespective of melee mode",()=>{
            foreach(bool enabled in new[]{false,true})foreach(int powerType in new[]{0,3,255}){
                var p=Plan();p.UseRogueVanish=enabled;var o=O();o.PowerType=powerType;o.Power=100;o.Health=25;
                var e=new QuickCombat(o,750,false,new QuickRouteFollower(p,o));Check(Step(e,o,0).Action==QuickAction.Food);e.RestInputCompleted(1500,true);
                bool stealth=enabled&&powerType==3;Check(Step(e,o,1600).Action==(stealth?QuickAction.StealthEnter:QuickAction.None));
                o.Health=99;o.Power=5;Check(Step(e,o,1700).Action==QuickAction.None&&e.IsResting);
                o.Health=100;Check(Step(e,o,1800).Action==(stealth?QuickAction.StealthExit:QuickAction.None)&&!e.IsResting);
            }
        });
        Test("multiple failed targets stay skipped while patrol advances but attackers override cooldown",()=>{var o=O();Target(o);var f=new QuickRouteFollower(Plan(),o);f.TickNearbySearch(o,0,true);f.TickNearbySearch(o,2600,true);Step(f,o,2600);var e=new QuickCombat(o,750,false,f);Step(e,o,2700);Check(Step(e,o,14700).Action==QuickAction.ReturnToRoute);Step(e,o,14800);o.TargetToken=9;Step(e,o,14900);Check(Step(e,o,26900).Action==QuickAction.ReturnToRoute);o.TargetToken=8;var c=Step(e,o,27000);Check(c.RouteMovement&&QuickCombat.Matches(c,o)&&!e.ShouldAcquire(o,27000));o.TargetToken=9;Check(QuickCombat.Matches(c,o)&&!e.ShouldAcquire(o,27100));o.TargetToken=10;Check(!QuickCombat.Matches(c,o)&&e.ShouldAcquire(o,27200));o.TargetToken=8;o.InCombat=true;Check(e.ShouldAcquire(o,27300)&&!QuickCombat.Matches(c,o));o.InCombat=false;Check(e.ShouldAcquire(o,44700));o.TargetToken=9;Check(!e.ShouldAcquire(o,44700)&&e.ShouldAcquire(o,56900));});
        Test("crossing pursuit boundary abandons target and rejoins without stopping",()=>{var o=O();Target(o);var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Step(e,o,0);o.X=.53;o.Y=.525;Check(!f.CanOperate(o));var c=Step(e,o,100);Check(c.Action==QuickAction.ReturnToRoute&&f.Joining&&f.Returning&&!f.SearchingNearby&&QuickCombat.Matches(c,o)&&e.Kills==0);o.TargetToken++;Check(!e.ShouldAcquire(o,200));c=Step(e,o,200);Check(c.RouteMovement&&QuickCombat.Matches(c,o));o.X=o.Y=.5;Step(e,o,300);Check(!f.Joining&&!f.Returning&&e.ShouldAcquire(o,400));Check(Step(e,o,400).Action!=QuickAction.Stop);});
        Test("rejoin rejects unreadable changed-map dead ghost and combat observations",()=>{for(int i=0;i<10;i++){var o=O();var f=new QuickRouteFollower(Plan(),o);switch(i){case 0:o.Fresh=false;break;case 1:o.KnownCore=false;break;case 2:o.ReadFailures=1;break;case 3:o.MapId++;break;case 4:o.X=Double.NaN;break;case 5:o.Y=1.1;break;case 6:o.PlayerDead=true;break;case 7:o.PlayerGhost=true;break;case 8:o.InCombat=true;break;case 9:o.Facing=Double.NaN;break;}Check(!f.TryRejoin(o)&&!f.Joining);}});
        Test("moving pursuit continues past twelve seconds while a bounded failed attempt returns to patrol",()=>{var o=O();Target(o);var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Step(e,o,0);for(int t=500;t<=30000;t+=500){o.X+=.0001;var c=Step(e,o,t);Check(c.Action!=QuickAction.ReturnToRoute&&c.Action!=QuickAction.Stop);}var end=Step(e,o,45000);Check(end.Action==QuickAction.ReturnToRoute&&QuickCombat.Matches(end,o));});
        Test("ranged combat option is saved cloned and defaults to melee",()=>{var p=Plan();Check(!p.RangedCombat);p.RangedCombat=true;Check(p.Clone().RangedCombat);var file=Path.GetTempFileName();try{QuickRoutePlan.Save(file,p);Check(QuickRoutePlan.Load(file).RangedCombat);var text=File.ReadAllText(file).Replace("\"RangedCombat\":true,","");File.WriteAllText(file,text);Check(!QuickRoutePlan.Load(file).RangedCombat);}finally{File.Delete(file);}});
        Test("hostile option persists and allows only eligible hostile NPCs",()=>{var p=Plan();Check(!p.AttackHostile);p.AttackHostile=true;Check(p.Clone().AttackHostile);string path=Path.GetTempFileName();try{QuickRoutePlan.Save(path,p);Check(QuickRoutePlan.Load(path).AttackHostile);}finally{File.Delete(path);}foreach(bool enabled in new[]{false,true})foreach(int reaction in new[]{1,2,3,4,5,255}){p=Plan();p.AttackHostile=enabled;var o=O();Target(o);o.TargetReaction=reaction;var e=new QuickCombat(o,750,false,new QuickRouteFollower(p,o));Check(e.ShouldAcquire(o,0)==(reaction==4||enabled&&reaction>=1&&reaction<=3));o.TargetClaimKnown=o.TargetClaimedByOther=true;Check(!e.ShouldAcquire(o,0));o.TargetClaimedByOther=false;o.TargetIsPlayer=true;Check(!e.ShouldAcquire(o,0));}});
        Test("no chat hotkeys and interaction skin round trip with saved route",()=>{var p=Plan();p.NoChatCombat=true;p.SkinWithInteract=true;p.StartAttackKey="1";p.LastTargetKey="F8";p.StopAttackKey="F9";string file=Path.Combine(Path.GetTempPath(),"wow-hotkeys-"+Guid.NewGuid()+".json");try{QuickRoutePlan.Save(file,p);var q=QuickRoutePlan.Load(file);Check(q.NoChatCombat&&q.SkinWithInteract&&q.Clone().SkinWithInteract&&q.StartAttackKey=="1"&&q.LastTargetKey=="F8"&&q.StopAttackKey=="F9");Check(QuickCombatHotkeys.ActionKey(QuickAction.Skin,q)==70&&QuickCombatHotkeys.ActionKey(QuickAction.Loot,q)==70&&QuickCombatHotkeys.ActionKey(QuickAction.CorpseSelect,q)==119);File.WriteAllText(file,File.ReadAllText(file).Replace("\"SkinWithInteract\":true,",""));q=QuickRoutePlan.Load(file);Check(!q.SkinWithInteract&&QuickCombatHotkeys.ActionKey(QuickAction.Skin,q)==55);}finally{if(File.Exists(file))File.Delete(file);}});
        Test("forbidden names persist and moving patrol ignores alternating excluded targets",()=>{
            var p=Plan();p.ForbiddenTargets=" 湿地鳄鱼幼崽，杂斑迅猛龙;很长很长很长很长很长的怪物名字";
            string path=Path.GetTempFileName();
            try{QuickRoutePlan.Save(path,p);p=QuickRoutePlan.Load(path);p.Calibration.Confirmed=true;}finally{File.Delete(path);}
            var o=O();Target(o);var f=new QuickRouteFollower(p,o);var e=new QuickCombat(o,750,false,f);
            for(int i=0;i<20;i++){
                o.TargetName=i%2==0?"湿地鳄鱼幼崽":"杂斑迅猛龙";o.TargetToken=(uint)(8+i%2);
                Check(!e.ShouldAcquire(o,100*i));var c=Step(e,o,100*i);
                Check(c.RouteMovement&&QuickCombat.Matches(c,o));o.X+=.0002;
            }
            o.TargetName="湿地鳄鱼";Check(e.ShouldAcquire(o,2100));
            var attack=new QuickCommand{Action=QuickAction.Face,Token=o.TargetToken,RouteContext=f};
            Check(QuickCombat.Matches(attack,o));o.TargetName="杂斑迅猛龙";Check(!QuickCombat.Matches(attack,o));
            o.TargetName="很长很长";o.NameHashKnown=true;o.TargetNameHash=TargetCatalog.HashName("很长很长很长很长很长的怪物名字");
            Check(!e.ShouldAcquire(o,2200));
        });
        Test("forbidden target with unknown victim does not trigger counter or rapid tab",()=>{
            var p=Plan();p.ForbiddenTargets="杂斑迅猛龙";p.AttackHostile=true;var o=O();Target(o);
            o.TargetName=p.ForbiddenTargets;o.TargetReaction=2;o.InCombat=true;o.TargetVictimKnown=false;
            var e=new QuickCombat(o,750,false,new QuickRouteFollower(p,o));
            for(int t=0;t<2800;t+=200){var c=Step(e,o,t);Check(c.RouteMovement&&QuickCombat.Matches(c,o));o.X+=.0002;}
            o.TargetToken++;o.TargetName="其他怪";Check(e.ShouldAcquire(o,2900));
        });
        Test("forbidden target can be fought only while attacking player or own pet",()=>{
            foreach(bool pet in new[]{false,true}){
                var p=Plan();p.ForbiddenTargets="杂斑迅猛龙";p.AttackHostile=false;
                var o=O();Target(o);o.TargetName=p.ForbiddenTargets;o.TargetReaction=2;
                var f=new QuickRouteFollower(p,o);var e=new QuickCombat(o,750,false,f);
                Check(!e.ShouldAcquire(o,0));Check(Step(e,o,0).RouteMovement);
                o.InCombat=o.TargetCombatKnown=o.TargetInCombat=o.TargetVictimKnown=o.TargetPetVictimKnown=true;
                Check(!e.ShouldAcquire(o,100));
                o.TargetTargetsPlayer=!pet;o.TargetTargetsPet=pet;
                Check(e.ShouldAcquire(o,200));Step(e,o,200);
                var attack=Step(e,o,400);Check(attack.Action==QuickAction.Face&&QuickCombat.Matches(attack,o));
                o.TargetTargetsPlayer=o.TargetTargetsPet=false;
                Check(!QuickCombat.Matches(attack,o)&&!e.ShouldAcquire(o,500));
                o.TargetTargetsPet=true;o.TargetClaimKnown=o.TargetClaimedByOther=true;
                Check(!e.ShouldAcquire(o,600));
                o.TargetClaimedByOther=false;o.TargetIsPlayer=true;Check(!e.ShouldAcquire(o,700));
            }
        });
        Test("Loch Modan wall position ignores synthetic closing edge and walks adjacent nodes",()=>{
            var p=Plan();p.Route.Points.Clear();
            double[] xy={.57018,.18332,.57863,.22295,.58591,.26591,.59882,.26150,.59957,.24937,.60584,.21393,.61093,.18976,.60121,.17898,.58029,.20923,.61534,.26563,.63433,.29064,.66694,.34451,.70623,.37091,.75085,.38786,.75787,.41173,.57018,.18332};
            for(int i=0;i<xy.Length;i+=2)p.Route.Points.Add(new Waypoint{X=xy[i],Y=xy[i+1],Tolerance=.001});
            var o=O();o.X=.69874;o.Y=.33981;var f=new QuickRouteFollower(p,o);Check(f.Joining);
            int entry=f.TargetIndex-1;Check(entry==12);
            o.X=xy[entry*2];o.Y=xy[entry*2+1];Step(f,o,0);
            for(int i=1;i<=300;i++){
                Check(Math.Abs(f.Hop-entry)<=1);
                if(i%10==0&&f.Hop!=entry){
                    int hop=f.Hop;f.Interrupt(o);f.Resume();Step(f,o,i*100-50);Check(f.Hop==hop);
                }
                entry=f.Hop;o.X=f.TargetX;o.Y=f.TargetY;
                Check(Step(f,o,i*100).Action!=QuickAction.Stop);
            }
            Check(f.Laps>0);
        });
        Test("blocked edge retreats to last point and routes the other way",()=>{
            var o=O();var f=new QuickRouteFollower(Plan(),o);Step(f,o,0);
            long t=0;
            for(int k=0;k<3;k++){
                t+=2700;Check(Step(f,o,t).Action==QuickAction.BackOff);
                Check(Step(f,o,t+100).Action==QuickAction.DetourTurn);o.Facing+=.8;
                Check(Step(f,o,t+200).Action==QuickAction.DetourForward);t+=200;
            }
            Step(f,o,t+2700);Check(f.Hop==0);
            Step(f,o,t+2800);Check(f.Hop==3);
        });
        Test("shuffle bag visits every goal once per lap via recorded points",()=>{var p=Plan();var o=O();var f=new QuickRouteFollower(p,o);Step(f,o,0);long t=100;var seen=new bool[5];int distinct=0,laps=0;for(int i=0;i<60&&laps<3;i++){Check(p.DistanceToRoute(f.TargetX,f.TargetY)<=p.CorridorWidth+1e-10);if(!seen[f.TargetIndex]){seen[f.TargetIndex]=true;distinct++;}o.X=f.TargetX;o.Y=f.TargetY;Check(Step(f,o,t).Action!=QuickAction.Stop);t+=100;if(f.Laps>laps){laps=f.Laps;Check(distinct==4);seen=new bool[5];distinct=1;seen[f.TargetIndex]=true;}}Check(laps>=3&&f.Laps==laps);});
        Test("patrol never reselects either of the last two visited waypoints",()=>{var p=Plan();var o=O();var f=new QuickRouteFollower(p,o);Step(f,o,0);long t=100;int prev1=-1,prev2=-1,changes=0;for(int i=0;i<240;i++){int idx=f.TargetIndex;if(idx!=prev1){Check(idx!=prev1&&idx!=prev2);prev2=prev1;prev1=idx;changes++;}o.X=f.TargetX;o.Y=f.TargetY;Check(Step(f,o,t).Action!=QuickAction.Stop);t+=100;}Check(changes>30);});
        Test("corridor follows segments instead of accepting the polygon interior",()=>{var p=Plan();Check(p.Contains(.53,.5));Check(!p.Contains(.53,.53));Check(!p.Contains(Double.NaN,.5));Check(!p.Contains(.53,.51));});
        Test("loop closure invalid numbers wrong purpose and mismatched calibration are rejected",()=>{for(int i=0;i<5;i++){var p=Plan();if(i==0)p.Route.Points[4].X=.51;if(i==1)p.Route.Points[1].X=Double.NaN;if(i==2)p.Route.RouteType="vendor_return";if(i==3)p.Calibration.MapId++;if(i==4)p.Calibration.Confirmed=false;Reject(()=>p.Validate(true));}});
        Test("input snapshots are isolated from subsequent edits",()=>{var p=Plan();var o=O();var f=new QuickRouteFollower(p,o);p.Route.Points[1].X=.9;p.CorridorWidth=.02;Check(f.Plan.Route.Points[1].X==.56&&f.Plan.CorridorWidth==.005);});
        Test("map change and route departure stop without joining an arbitrary remote segment",()=>{var o=O();var f=new QuickRouteFollower(Plan(),o);o.X=.53;o.Y=.53;Check(Step(f,o,0).Action==QuickAction.Stop);o=O();f=new QuickRouteFollower(Plan(),o);o.MapId++;Check(Step(f,o,0).Action==QuickAction.Stop);Reject(()=>new QuickRouteFollower(Plan(),o));});
        Test("combat interruption returns to the original leg before advancing",()=>{var o=O();o.X=.53;var f=new QuickRouteFollower(Plan(),o);Step(f,o,0);f.Interrupt(o);o.Y=.502;f.Resume();Check(f.Returning&&f.TargetIndex==1);Step(f,o,100);Check(f.Returning&&f.TargetIndex==1);o.Y=.5;Step(f,o,200);Check(!f.Returning&&f.TargetIndex==1);});
        Test("unknown-position nearby neutral is locked and approached instead of waiting on the line",()=>{var o=O();Target(o);var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Check(Step(e,o,0).Action==QuickAction.None);var c=Step(e,o,200);Check(c.Action==QuickAction.Face&&QuickCombat.Matches(c,o));o.X=o.Y=.51;Check(!f.OnRoute(o)&&f.CanOperate(o)&&QuickCombat.Matches(c,o));o.RangeKnown=o.TargetInRange=true;o.InCombat=true;Check(Step(e,o,600).Action==QuickAction.Skill);});
        Test("known off-route targets never authorize proactive facing or skill attacks",()=>{var o=O();Target(o);o.TargetPositionKnown=true;o.TargetX=.53;o.TargetY=.53;var e=new QuickCombat(o,750,false,new QuickRouteFollower(Plan(),o));Check(Step(e,o,0).Action==QuickAction.Scan);Check(Step(e,o,200).Action!=QuickAction.Face);});
        Test("route motion authorization is revoked at the boundary or on combat",()=>{var o=O();var f=new QuickRouteFollower(Plan(),o);var c=Step(f,o,0);Check(QuickCombat.Matches(c,o));o.InCombat=true;Check(!QuickCombat.Matches(c,o));o.InCombat=false;o.X=.53;o.Y=.53;Check(!QuickCombat.Matches(c,o));});
        Test("confirmed kill and loot search nearby before resuming a waypoint",()=>{var o=O();Target(o);o.TargetPositionKnown=true;o.TargetX=.501;o.TargetY=.5;var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Step(e,o,0);Step(e,o,100);o.LootKnown=o.Lootable=true;o.TargetDead=true;o.TargetCanAttack=false;Step(e,o,200);Step(e,o,300);Check(Step(e,o,800).Action==QuickAction.Loot);o.LootEventsKnown=true;o.LootOpened=o.LootClosed=1;Step(e,o,1500);o.TargetExists=false;o.Y=.502;var c=Step(e,o,1600);Check(e.Kills==1&&e.Loots==1&&f.SearchingNearby&&f.TargetIndex==1&&c.Action==QuickAction.Scan);});
        Test("death outside the farm corridor can initialize separate configured recovery without enabling patrol",()=>{var o=O();o.PlayerGhost=true;o.X=.32;o.Y=.47;var f=new QuickRouteFollower(Plan(),o);Check(!f.OnRoute(o)&&f.Returning);});
        Test("saved plans round-trip points and clear machine calibration confirmation",()=>{var p=Plan();string file=Path.Combine(Path.GetTempPath(),"wow-route-"+Guid.NewGuid()+".json");try{QuickRoutePlan.Save(file,p);var q=QuickRoutePlan.Load(file);Check(q.Route.Fingerprint()==p.Route.Fingerprint()&&!q.Calibration.Confirmed);Reject(()=>q.Validate(true));}finally{if(File.Exists(file))File.Delete(file);}});
        Test("stationary path starts recovery and duplicate frames never silently advance",()=>{var o=O();var f=new QuickRouteFollower(Plan(),o);Step(f,o,0);Check(f.Step(o,100).Action==QuickAction.None&&f.TargetIndex==1);Check(Step(f,o,2600).Action==QuickAction.BackOff);Check(Step(f,o,2900).Action==QuickAction.DetourTurn);Check(Step(f,o,3100).Action==QuickAction.None);Check(Step(f,o,6000).Action==QuickAction.Stop);});
        Test("known nearby mob may be off the patrol line but inside the pursuit area",()=>{var o=O();Target(o);o.TargetPositionKnown=true;o.TargetX=.53;o.TargetY=.51;var f=new QuickRouteFollower(Plan(),o);Check(!f.Plan.Contains(o.TargetX,o.TargetY)&&f.MayAcquire(o));var e=new QuickCombat(o,750,false,f);Step(e,o,0);Check(Step(e,o,100).Action==QuickAction.Face);});
        Test("off-line kill and loot allow the next nearby mob before returning",()=>{var o=O();o.X=.53;Target(o);var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Step(e,o,0);o.Y=.51;o.InCombat=true;Step(e,o,100);o.LootKnown=o.Lootable=true;o.TargetDead=true;o.TargetCanAttack=false;o.InCombat=false;Step(e,o,200);Step(e,o,300);Check(Step(e,o,800).Action==QuickAction.Loot);o.LootEventsKnown=true;o.LootOpened=o.LootClosed=1;Step(e,o,1500);o.TargetToken=9;o.TargetDead=false;o.TargetCanAttack=true;Step(e,o,1600);Check(e.Kills==1&&e.Loots==1&&f.SearchingNearby);Check(Step(e,o,1700).Action==QuickAction.Face);});
        Test("unreachable target times out into return and is not immediately reacquired",()=>{var o=O();Target(o);var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Step(e,o,0);var c=Step(e,o,12000);Check(c.Action==QuickAction.ReturnToRoute&&QuickCombat.Matches(c,o)&&e.Kills==0);c=Step(e,o,12100);Check(c.RouteMovement&&QuickCombat.Matches(c,o)&&!e.ShouldAcquire(o,12100));o.TargetToken++;Check(e.ShouldAcquire(o,12200)&&!QuickCombat.Matches(c,o));});
        Test("approach at pursuit boundary returns but combat interrupts return to defend",()=>{var o=O();Target(o);var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Step(e,o,0);o.X=.53;o.Y=.5195;Check(Step(e,o,100).Action==QuickAction.ReturnToRoute);o.InCombat=true;o.TargetReaction=2;Step(e,o,200);Check(Step(e,o,300).Action==QuickAction.Face);});
        Test("attacks during food or return interrupt movement and food even with full bags",()=>{for(int i=0;i<2;i++){var o=O();var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);if(i==0){o.Health=60;Check(Step(e,o,0).Action==QuickAction.Food);}else{f.Interrupt(o);o.Y=.51;f.Resume();}o.InCombat=true;o.BagFull=true;Target(o);o.TargetReaction=2;Step(e,o,100);Check(Step(e,o,200).Action==QuickAction.Face);o.TargetDead=true;o.TargetCanAttack=false;Step(e,o,300);Step(e,o,400);Check(e.Kills==1);}});
        Test("empty route segments keep scanning and advancing for many patrol laps",()=>{var o=O();var p=Plan();var f=new QuickRouteFollower(p,o);f.TickNearbySearch(o,0,true);f.TickNearbySearch(o,2600,true);Step(f,o,2600);int motion=0;for(int i=0;i<300;i++){o.X=f.TargetX;o.Y=f.TargetY;var c=Step(f,o,2700+i*250);Check(c.Action!=QuickAction.Stop);if(c.RouteMovement)motion++;}Check(motion>150&&f.Laps>1);});
        Test("off course correction keeps destination and ranged scan checks both sides via Tab",()=>{
            var o=O();var p=Plan();p.RangedCombat=p.HunterMode=true;
            var f=new QuickRouteFollower(p,o);var e=new QuickCombat(o,750,false,f,"456","3",80,0,false,null,true,true);
            Check(Step(e,o,0).PatrolScan);Step(e,o,200);Check(Step(e,o,500).PatrolScan);
            int i=f.TargetIndex;double x=f.TargetX,y=f.TargetY;o.X=.53;o.Y=.53;
            f.TickNearbySearch(o,3000,true);Check(f.Joining&&f.TargetIndex==i&&f.TargetX==x&&f.TargetY==y);
        });
        Test("nearby timeout during movement keeps the current destination",()=>{
            var o=O();var f=new QuickRouteFollower(Plan(),o);f.TickNearbySearch(o,0,true);
            Step(f,o,100);int goal=f.TargetIndex;o.X=.514;
            f.TickNearbySearch(o,2700,true);Check(!f.Joining&&!f.Returning&&goal==f.TargetIndex);
        });
        Test("self defense on route resumes patrol without nearest point reversal",()=>{var o=O();var f=new QuickRouteFollower(Plan(),o);f.Interrupt(o);o.Y=.53;o.InCombat=true;Target(o);o.TargetReaction=2;var e=new QuickCombat(O(),750,false,f);Step(e,o,0);Check(Step(e,o,100).Action==QuickAction.Face);o.TargetDead=true;o.TargetCanAttack=false;o.InCombat=false;Step(e,o,200);Step(e,o,300);o.LootEventsKnown=true;o.LootOpened=o.LootClosed=1;Step(e,o,1000);o.TargetExists=false;Step(e,o,1100);var c=Step(e,o,3700);if(c.PatrolScan)c=Step(e,o,3800);Check(e.Kills==1&&!f.Joining&&c.RouteMovement&&QuickCombat.Matches(c,o));});
        Test("faster patrol scans yield to movement and immediately reserve a live target",()=>{
            var o=O();var e=new QuickCombat(o,750,false,new QuickRouteFollower(Plan(),o));
            Target(o);o.TargetDead=true;
            Check(Step(e,o,0).PatrolScan);Check(!Step(e,o,150).PatrolScan);
            Check(Step(e,o,280).PatrolScan);Check(!Step(e,o,600).PatrolScan);
            Check(Step(e,o,700).PatrolScan);Step(e,o,800);
            var scan=Step(e,o,1000);Check(scan.PatrolScan&&scan.Reason.Contains("同一尸体"));
            o.TargetDead=false;o.TargetToken=123;Check(!QuickCombat.Matches(scan,o));
            Check(Step(e,o,1050).Reason.Contains("锁定怪物"));
        });
        Test("patrol Tab reserves fresh candidates and skips contested mobs",()=>{
            var o=O();var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);
            var scan=Step(e,o,0);Check(scan.PatrolScan&&QuickCombat.Matches(scan,o));
            Target(o);Check(!QuickCombat.Matches(scan,o));
            o.TargetClaimKnown=o.TargetClaimedByOther=true;
            Check(QuickCombat.Matches(scan,o)&&!e.ShouldAcquire(o,100));
            Check(!Step(e,o,150).PatrolScan);
            Check(Step(e,o,500).PatrolScan);
            o.TargetClaimedByOther=false;Check(e.ShouldAcquire(o,600));
            Step(e,o,600);Check(Step(e,o,700).Action==QuickAction.Face);
        });
        Test("melee scans while returning and accepts a live flank target inside pursuit bounds",()=>{
            var o=O();o.X=.53;o.Y=.51;
            var f=new QuickRouteFollower(Plan(),o);f.TickNearbySearch(o,0,true);f.TickNearbySearch(o,2600,true);
            var e=new QuickCombat(o,750,false,f);
            Check(f.Returning&&Step(e,o,2650).RouteMovement);Check(Step(e,o,2700).Action==QuickAction.Scan);
            Target(o);o.TargetPositionKnown=true;o.TargetX=.53;o.TargetY=.54;
            Check(!e.ShouldAcquire(o,2800));o.TargetY=.512;o.TargetIsPlayer=true;
            Check(!e.ShouldAcquire(o,2800));o.TargetIsPlayer=false;
            Check(e.ShouldAcquire(o,2800));Step(e,o,2800);
            Check(Step(e,o,2900).Action==QuickAction.Face);
        });
        Test("off-route startup first permits nearby mobs then joins the nearest waypoint",()=>{var p=Plan();var o=O();o.X=.60;o.Y=.565;var f=new QuickRouteFollower(p,o);Check(f.Joining&&f.Returning&&f.TargetIndex==3&&f.CanOperate(o));Target(o);Check(f.MayAcquire(o));o.TargetExists=false;f.TickNearbySearch(o,0,true);f.TickNearbySearch(o,2600,true);var c=Step(f,o,2600);Check(c.RouteMovement&&QuickCombat.Matches(c,o));o.X=.56;o.Y=.56;Step(f,o,2700);Check(!f.Joining&&!f.Returning&&f.TargetIndex==3);});
        Test("an observed roadside skinnable corpse is approached and skinned without kill credit",()=>{var o=O();Target(o);o.TargetDead=true;o.TargetCanAttack=false;o.SkinKnown=o.Skinnable=o.SkinBindingKnown=o.SkinBindingCorrect=o.SkinSuccessKnown=o.CastEventsKnown=o.LootKnown=true;var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,true,f);Check(Step(e,o,0).Action==QuickAction.None);var c=Step(e,o,500);Check(c.Action==QuickAction.CorpseApproach&&e.Kills==0&&QuickCombat.Matches(c,o));Check(Step(e,o,1600).Action==QuickAction.Skin);o.SkinSuccess=1;Step(e,o,3200);Check(e.Skins==1&&e.Kills==0);});
        Test("manual skill configuration persists with the route",()=>{var p=Plan();p.OpeningKeys="24";p.LoopKeys="242223";p.SkillIntervalMs=1225;string path=Path.Combine(Path.GetTempPath(),"wow-skills-"+Guid.NewGuid()+".json");try{QuickRoutePlan.Save(path,p);var q=QuickRoutePlan.Load(path);Check(q.OpeningKeys=="24"&&q.LoopKeys=="242223"&&q.SkillIntervalMs==1225);q.LoopKeys="";Reject(()=>q.Validate(false));}finally{if(File.Exists(path))File.Delete(path);}});
        Test("far off-route startup can approach a mob beside the current position first",()=>{var o=O();o.X=o.Y=.65;Target(o);var f=new QuickRouteFollower(Plan(),o);var e=new QuickCombat(o,750,false,f);Step(e,o,0);var c=Step(e,o,100);Check(c.Action==QuickAction.Face&&QuickCombat.Matches(c,o)&&f.PursuitDistance(o)==0);});
        Test("pre-skill-config JSON imports with defaults instead of requiring the new optional fields",()=>{string path=Path.Combine(Path.GetTempPath(),"wow-legacy-"+Guid.NewGuid()+".json");try{var js=new System.Web.Script.Serialization.JavaScriptSerializer();var fields=js.Deserialize<System.Collections.Generic.Dictionary<string,object>>(js.Serialize(Plan()));foreach(string k in new[]{"CombatRadius","OpeningKeys","LoopKeys","SkillIntervalMs"})fields.Remove(k);File.WriteAllText(path,js.Serialize(fields));var p=QuickRoutePlan.Load(path);Check(p.OpeningKeys=="242223"&&p.LoopKeys=="2"&&p.SkillIntervalMs==750&&p.Route.Points.Count==5);Check(QuickRoutePlan.Import(path).Route.Points.Count==5);fields.Remove("Calibration");File.WriteAllText(path,js.Serialize(fields));Reject(()=>QuickRoutePlan.Load(path));}finally{if(File.Exists(path))File.Delete(path);}});
        Test("old recorded route JSON imports through either route entry without changing its source",()=>{string path=Path.Combine(Path.GetTempPath(),"wow-old-route-"+Guid.NewGuid()+".json");try{var r=Plan().Route;r.Points.RemoveAt(4);r.Loop=false;RouteStore.Save(path,r);string original=File.ReadAllText(path);var p=QuickRoutePlan.Import(path);Check(p.Route.Points.Count==5&&p.Route.Points[1].X==r.Points[1].X&&p.Route.Loop&&!p.Calibration.Confirmed&&File.ReadAllText(path)==original);r.RouteType="corpse_run";RouteStore.Save(path,r);Reject(()=>QuickRoutePlan.Import(path));}finally{if(File.Exists(path))File.Delete(path);}});
        Test("idle patrol departure joins a nearby waypoint rather than stopping the run",()=>{var o=O();var f=new QuickRouteFollower(Plan(),o);f.TickNearbySearch(o,0,true);f.TickNearbySearch(o,2600,true);Step(f,o,2600);o.X=.5;o.Y=.5;var e=new QuickCombat(o,750,false,f);o.X=.49;o.Y=.49;var c=Step(e,o,2700);Check(c.Action!=QuickAction.Stop&&f.Joining&&QuickCombat.Matches(c,o));});
        Test("sharp near-point correction releases forward motion to avoid orbiting the point",()=>{var o=O();o.X=.53;var f=new QuickRouteFollower(Plan(),o);f.Interrupt(o);o.Y=.502;o.Facing=Math.PI;f.Resume();var c=Step(f,o,0);Check(c.Action==QuickAction.Turn&&c.PauseForward);});
        Test("without a confirmed previous point three failed attempts stop",()=>{var o=O();o.X=.53;var f=new QuickRouteFollower(Plan(),o);Step(f,o,0);long t=2600;for(int i=0;i<3;i++){Check(Step(f,o,t).Action==QuickAction.BackOff);var c=Step(f,o,t+300);Check(c.Action==QuickAction.DetourTurn&&c.MouseTurn);o.Facing+=.3;Check(Step(f,o,t+600).Action==QuickAction.DetourForward);t+=3300;}Check(Step(f,o,t).Action==QuickAction.Stop&&f.TargetIndex==1);});
        Test("0.8.92 plans without timer and clock-exit fields load with defaults so settings are not lost",()=>{string path=Path.Combine(Path.GetTempPath(),"wow-089-"+Guid.NewGuid()+".json");try{var js=new System.Web.Script.Serialization.JavaScriptSerializer();var p=Plan();p.OpeningKeys="24";p.LoopKeys="242223";p.SkillIntervalMs=1100;var fields=js.Deserialize<System.Collections.Generic.Dictionary<string,object>>(js.Serialize(p));foreach(string k in new[]{"SkillIntervalMaxMs","OnlineHoursMin","OnlineHoursMax","OfflineHoursMin","OfflineHoursMax","ClockExitEnabled","ClockExitFrom","ClockExitTo","StayOfflineAfterLogout"})fields.Remove(k);File.WriteAllText(path,js.Serialize(fields));var q=QuickRoutePlan.Load(path);Check(q.OpeningKeys=="24"&&q.LoopKeys=="242223"&&q.SkillIntervalMs==1100&&q.Route.Fingerprint()==p.Route.Fingerprint());Check(q.SkillIntervalMaxMs==0&&q.OnlineHoursMin==2&&q.OnlineHoursMax==4&&!q.ClockExitEnabled&&q.StayOfflineAfterLogout);QuickRoutePlan.Save(path,q);var r=QuickRoutePlan.Load(path);Check(r.Route.Fingerprint()==p.Route.Fingerprint()&&r.SkillIntervalMs==1100);}finally{if(File.Exists(path))File.Delete(path);}});
        Console.WriteLine("Fixed route tests: "+passed+" passed, "+failed+" failed. No game or native input.");return failed==0?0:1;
    }
}
