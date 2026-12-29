using System;
using System.Drawing;
using WoWProbe;
class QuickVendorTests
{
    static int passed,failed;static void Check(bool x){if(!x)throw new Exception("Vendor behavior differs.");}
    static QuickRoutePlan Plan(){var r=new RouteDocument{RouteId="test",Name="test",RouteType="farm",MapId=42,MapMode=1,Zone="TEST",Loop=true};r.Points.Add(new Waypoint{X=.5,Y=.5,Tolerance=.001});r.Points.Add(new Waypoint{X=.52,Y=.5,Tolerance=.001});r.Points.Add(new Waypoint{X=.5,Y=.5,Tolerance=.001});return new QuickRoutePlan{Route=r,Calibration=new NavigationCalibration{MapId=42,MapMode=1,Zone="TEST",Confirmed=true},Vendor=new QuickVendorSettings{Enabled=true,X=.5,Y=.5,RouteComplete=true,Points=new System.Collections.Generic.List<Waypoint>{new Waypoint{X=.5005,Y=.5,Tolerance=.0004},new Waypoint{X=.5,Y=.5,Tolerance=.0004}}}};}
    static OperationObservation O(){return new OperationObservation{Fresh=true,CursorKnown=true,CursorEmpty=true,ConfirmationKnown=true,FreeSlotsKnown=true,InventoryEventsKnown=true,InventoryKnown=true,InventoryRevision=1,MerchantKnown=true,Farm=new FarmObservation{Fresh=true,KnownCore=true,MapId=42,MapMode=1,Zone="TEST",X=.5,Y=.5,Facing=0,ChatOpenKnown=true,CastingKnown=true,Health=100,BagFull=true}};}
    static void Npc(OperationObservation o){var f=o.Farm;f.TargetExists=f.TargetIdentityKnown=f.NameHashKnown=f.AttackabilityKnown=f.TargetDeadKnown=true;f.TargetName="商人";f.TargetNameHash=TargetCatalog.HashName(f.TargetName);f.TargetToken=9;}
    static QuickVendorCommand Step(QuickVendorEngine e,OperationObservation o,long t){o.Sequence++;o.Farm.Sequence=o.Sequence;return e.Step(o,t);}
    static void SecondVisit(QuickVendorEngine e,OperationObservation o,long t){o.MerchantOpen=true;o.MerchantOpened++;Step(e,o,t);Check(Step(e,o,t+2999).Action==QuickVendorAction.None);var c=Step(e,o,t+3000);if(c.Key!=27)c=Step(e,o,t+3600);Check(c.Key==27);o.MerchantOpen=false;o.MerchantClosed++;Step(e,o,t+3700);FinishReturn(e,o,t+3800);}
    static void FinishReturn(QuickVendorEngine e,OperationObservation o,long t){for(int i=0;i<4;i++)Step(e,o,t+i*100);o.Farm.X=.5005;for(int i=4;i<12;i++)if(Step(e,o,t+i*100).Action==QuickVendorAction.Complete)return;throw new Exception("Did not finish recorded return.");}
    static void Test(string name,Action f){try{f();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.Message);}}
    static int Main()
    {
        Test("resolved automatic full bag outbound expires while manual legacy return and uncertain trips remain",()=>{
            var p=Plan();var o=O();var cp=new QuickVendorEngine(p,o,false,true,false,false,true).Checkpoint;
            Check(cp.AutomaticSale);o.Farm.GearKnown=true;o.Farm.Durability=9000;o.Farm.BagFull=false;
            Check(cp.ObsoleteAutomaticSale(p,o.Farm));
            for(int i=0;i<16;i++){
                var f=O().Farm;f.GearKnown=true;f.Durability=9000;f.BagFull=false;
                var c=new QuickVendorEngine(p,O(),false,true,false,false,true).Checkpoint;
                switch(i){case 0:f.Fresh=false;break;case 1:f.KnownCore=false;break;case 2:f.ReadFailures=1;break;case 3:f.PlayerDead=true;break;case 4:f.PlayerGhost=true;break;case 5:f.MapId++;break;case 6:f.GearKnown=false;break;case 7:f.GearRed=true;break;case 8:f.Durability=0;break;case 9:f.BagFull=true;break;case 10:c.Returning=true;break;case 11:c.Repair=true;break;case 12:c.Emergency=true;break;case 13:c.AutomaticSale=false;break;case 14:c.Plan=null;break;case 15:f=null;break;}
                Check(!c.ObsoleteAutomaticSale(p,f));
            }
            Check(!cp.ObsoleteAutomaticSale(null,o.Farm));Check(p.Vendor.Points.Count==2&&p.Vendor.RouteComplete);
            o.Farm.BagFull=true;Check(!cp.ObsoleteAutomaticSale(p,o.Farm));var resumed=new QuickVendorEngine(cp,o);Check(resumed.Checkpoint.AutomaticSale&&resumed.Checkpoint.Next==cp.Next);
        });
        Test("automatic sale origin round trips and missing legacy origin never implies automatic",()=>{
            var cp=new QuickVendorEngine(Plan(),O(),false,true,false,false,true).Checkpoint;
            string file=System.IO.Path.GetTempFileName();try{
                QuickVendorCheckpoint.Save(file,cp);var loaded=QuickVendorCheckpoint.Load(file);Check(loaded.AutomaticSale&&loaded.Outbound.Points.Count==cp.Outbound.Points.Count);
                var json=System.IO.File.ReadAllText(file);json=System.Text.RegularExpressions.Regex.Replace(json,",?\"AutomaticSale\":true","");System.IO.File.WriteAllText(file,json);
                loaded=QuickVendorCheckpoint.Load(file);Check(!loaded.AutomaticSale);
                var o=O();o.Farm.GearKnown=true;o.Farm.Durability=10000;o.Farm.BagFull=false;Check(!loaded.ObsoleteAutomaticSale(Plan(),o.Farm));
            }finally{System.IO.File.Delete(file);}
            Check(!new QuickVendorEngine(Plan(),O()).Checkpoint.AutomaticSale);
        });
        Test("15 percent includes boundary without red icon and retains pending repairs",()=>{
            var p=Plan();p.Repair=p.Vendor.Clone();var o=O();o.Farm.BagFull=false;
            o.Farm.Durability=1500;Check(!QuickVendorCheckpoint.NeedsRepair(o.Farm));o.Farm.GearKnown=true;
            var cp=new QuickVendorEngine(p,o,true,false,true).Checkpoint;Check(cp.Emergency);
            foreach(int d in new[]{-1,0,1,1499,1500,1501,10000,10001}){
                o.Farm.Durability=d;Check(QuickVendorCheckpoint.NeedsRepair(o.Farm)==(d>=0&&d<=1500));
                Check(cp.ObsoleteEmergencyRepair(p,o.Farm)==(d>1500&&d<=10000));
            }
        });
        Test("repaired outbound emergency checkpoint expires without discarding manual full bag or return trips",()=>{
            var p=Plan();p.Repair=p.Vendor.Clone();var o=O();o.Farm.GearKnown=o.Farm.GearRed=true;o.Farm.Durability=0;
            var cp=new QuickVendorEngine(p,o,true,false,true).Checkpoint;o.Farm.GearRed=false;o.Farm.BagFull=false;
            foreach(int durability in new[]{1501,9375,10000}){o.Farm.Durability=durability;Check(cp.ObsoleteEmergencyRepair(p,o.Farm));}
            for(int i=0;i<13;i++){
                var f=O().Farm;f.GearKnown=true;f.Durability=10000;f.BagFull=false;
                switch(i){case 0:f.Fresh=false;break;case 1:f.KnownCore=false;break;case 2:f.ReadFailures=1;break;case 3:f.PlayerDead=true;break;case 4:f.PlayerGhost=true;break;case 5:f.MapId++;break;case 6:f.GearKnown=false;break;case 7:f.GearRed=true;break;case 8:f.Durability=0;break;case 9:f.Durability=-1;break;case 10:f.Durability=10001;break;case 11:f.BagFull=true;break;case 12:f=null;break;}
                Check(!cp.ObsoleteEmergencyRepair(p,f));
            }
            cp.Returning=true;Check(!cp.ObsoleteEmergencyRepair(p,o.Farm));cp.Returning=false;cp.Emergency=false;Check(!cp.ObsoleteEmergencyRepair(p,o.Farm));cp.Emergency=true;cp.Repair=false;Check(!cp.ObsoleteEmergencyRepair(p,o.Farm));
        });
        Test("repaired full bag checkpoint keeps exact pending waypoint and defends instead of using stale emergency",()=>{
            foreach(bool combat in new[]{false,true}){
                var p=Plan();p.Repair=p.Vendor.Clone();p.Repair.X=.55;p.Repair.Points[1].X=.55;p.UseRogueVanish=false;
                var o=O();o.Farm.GearKnown=o.Farm.GearRed=true;o.Farm.Durability=0;var e=new QuickVendorEngine(p,o,true,false,true);Step(e,o,0);var cp=e.Checkpoint;
                o.Farm.GearRed=false;o.Farm.Durability=10000;o.Farm.InCombat=combat;Check(!cp.ObsoleteEmergencyRepair(p,o.Farm));
                var resumed=new QuickVendorEngine(cp,o);Check(!resumed.AvoidCombat&&resumed.Checkpoint.Next==cp.Next&&!resumed.Checkpoint.Emergency);
                var c=Step(resumed,o,100);Check(c.Action!=QuickVendorAction.Stealth);if(combat)Check(c.Action==QuickVendorAction.None);
            }
        });
        Test("emergency NPC stealth requires energy and enabled rogue setting at departure and arrival",()=>{
            foreach(bool enabled in new[]{false,true})foreach(int power in new[]{0,3,255})foreach(bool arrival in new[]{false,true}){
                var p=Plan();p.UseRogueVanish=enabled;p.Repair=p.Vendor.Clone();if(!arrival){p.Repair.X=.55;p.Repair.Points[1].X=.55;}
                var o=O();o.Farm.PowerType=power;o.Farm.GearKnown=o.Farm.GearRed=o.Farm.StealthKnown=true;o.Farm.Durability=0;o.Farm.Stealthed=arrival;if(arrival)Npc(o);
                var e=new QuickVendorEngine(p,o,true,false,true);Check((Step(e,o,0).Action==QuickVendorAction.Stealth)==(enabled&&power==3));
            }
        });
        Test("emergency repair enters stealth once and does not toggle an already stealthed character",()=>{foreach(bool stealthed in new[]{false,true}){var p=Plan();p.Repair=p.Vendor.Clone();p.Repair.X=.55;p.Repair.Points[1].X=.55;var o=O();o.Farm.PowerType=3;o.Farm.GearKnown=o.Farm.GearRed=o.Farm.StealthKnown=true;o.Farm.Durability=0;o.Farm.Stealthed=stealthed;var e=new QuickVendorEngine(p,o,true,false,true);var c=Step(e,o,0);Check((c.Action==QuickVendorAction.Stealth)==!stealthed);if(!stealthed){Check(c.Key==81);e.ConfirmStealthCommand(c);o.Farm.Stealthed=true;Check(Step(e,o,100).Action!=QuickVendorAction.Stealth);}}});
        Test("NPC arrival exits stealth before interaction",()=>{var p=Plan();p.Repair=p.Vendor.Clone();var o=O();Npc(o);o.Farm.PowerType=3;o.Farm.GearKnown=o.Farm.GearRed=o.Farm.StealthKnown=o.Farm.Stealthed=true;o.Farm.Durability=0;var e=new QuickVendorEngine(p,o,true,false,true);var c=Step(e,o,0);Check(c.Action==QuickVendorAction.Stealth&&c.Key==81);e.ConfirmStealthCommand(c);Check(Step(e,o,100).Action==QuickVendorAction.None);o.Farm.Stealthed=false;Check(Step(e,o,200).Key==70);});
        Test("Trueshot configuration and guard",()=>{
            var p=Plan();p.MaintainTrueshot=true;bool rejected=false;
            try{p.ValidateSkills();}catch(FormatException){rejected=true;}Check(rejected);
            p.TrueshotKey="F4";p.ValidateSkills();Check(p.Clone().MaintainTrueshot&&p.Clone().TrueshotKey=="F4");
            var f=O().Farm;Check(!QuickCombatHotkeys.MissingTrueshot(f));
            f.TrueshotKnown=true;Check(QuickCombatHotkeys.MissingTrueshot(f));
            f.TrueshotActive=true;Check(!QuickCombatHotkeys.MissingTrueshot(f));
            f.TrueshotActive=false;f.Casting=true;Check(!QuickCombatHotkeys.MissingTrueshot(f));
            f.Casting=false;f.ChatOpen=true;Check(!QuickCombatHotkeys.MissingTrueshot(f));
        });
        Test("roadside encounters use patrol rest threshold instead of startup recovery",()=>{
            var p=Plan();p.RestBelowPercent=65;
            foreach(int hp in new[]{99,80,65,64}){
                var f=O().Farm;f.Health=hp;f.PowerType=0;f.Power=30;f.FoodCount=5;f.Sequence=1;
                var combat=new QuickCombat(f,750,false,null,"2","2",65,49,true);
                combat.UseServiceCombat(p);
                var cmd=combat.Step(f,0);
                Check(combat.IsResting==(hp<65));
                if(hp>=65)Check(cmd.Action!=QuickAction.Food&&cmd.Action!=QuickAction.Drink);
                else{
                    Check(cmd.Action==QuickAction.Food);
                    f.Health=100;f.Sequence++;combat.Step(f,1000);Check(!combat.IsResting);
                    f.Power=100;f.Sequence++;combat.Step(f,2000);Check(!combat.IsResting);
                }
            }
            var revived=O().Farm;revived.Health=50;revived.FoodCount=2;revived.Sequence=1;
            var recovery=new QuickCombat(revived,750,false,null,"2","2",40,0,true);
            recovery.UseServiceCombat(p,true);Check(recovery.Step(revived,0).Action==QuickAction.Food);
        });
        Test("straight NPC travel extends forward to 1250ms without advancing past a corner",()=>{
            var p=Plan();p.Calibration.ForwardUnitsPerSecond=.003;
            var path=QuickServicePaths.Empty(p);
            for(int i=0;i<4;i++)path.Points.Add(new Waypoint{X=.5+i*.002,Y=.55,Tolerance=.0004});
            path.Points.Add(new Waypoint{X=.506,Y=.56,Tolerance=.0004});
            var n=new Navigator(path,p.Calibration,false,false,1,NavigationPurpose.VendorReturn){SmoothService=true,ForwardPulseLimit=3000};
            var s=new NavigationSimulator(path,p.Calibration,false,false,1).Sample();s.Facing=3*Math.PI/2;
            var c=n.Step(s,0);Check(c.Action==NavigationAction.Forward&&c.HoldMilliseconds==1250&&n.TargetIndex==1);
            s.Sequence++;s.X=.5058;s.Y=.5506;n.Step(s,1400);Check(n.TargetIndex==3);
        });
        Test("both NPC legs settle steering then adapt stride to measured movement",()=>{
            foreach(bool returning in new[]{false,true}){
                var p=Plan();var o=O();var cp=new QuickVendorEngine(p,o).Checkpoint;
                cp.Returning=returning;cp.Path=QuickServicePaths.Empty(p);cp.Next=0;
                foreach(double x in new[]{.504,.505})cp.Path.Points.Add(new Waypoint{X=x,Y=.55,Tolerance=.0004});
                o.Farm.Y=.55;o.Farm.Facing=0;o.Farm.BagFull=false;
                var e=new QuickVendorEngine(cp,o);var turn=Step(e,o,0);
                Check(turn.Key==39&&Step(e,o,turn.Hold+80).Action==QuickVendorAction.None);
                o.Farm.Facing=3*Math.PI/2;
                var go=Step(e,o,500);Check(go.Key==QuickMovement.Forward);
                o.Farm.X=.501;var next=Step(e,o,500+go.Hold+100);
                Check(next.Key==QuickMovement.Forward&&next.Hold>go.Hold&&next.Hold<=700);
            }
        });
        Test("return blends dense straight points but preserves corner and waits for actual movement",()=>{
            foreach(double x in new[]{.50205,.5021,.5022}){
            var p=Plan();var o=O();var cp=new QuickVendorEngine(p,o).Checkpoint;
            cp.Returning=true;cp.Path=QuickServicePaths.Empty(p);cp.Next=0;
            for(int i=1;i<=6;i++)cp.Path.Points.Add(new Waypoint{X=.5+i*.0005,Y=.55,Tolerance=.0004});
            cp.Path.Points.Add(new Waypoint{X=.503,Y=.555,Tolerance=.0004});
            o.Farm.Y=.55;o.Farm.Facing=3*Math.PI/2;o.Farm.BagFull=false;
            var e=new QuickVendorEngine(cp,o);var go=Step(e,o,0);
            if(go.Key!=QuickMovement.Forward||go.Hold<250||go.Hold>300||e.Checkpoint.Next!=0)throw new Exception(go.Reason+" hold="+go.Hold);
            Step(e,o,300);Check(e.Checkpoint.Next==0);
            o.Farm.X=x;Step(e,o,600);Check(e.Checkpoint.Next==5); // approach the corner, never skip it
            o.Farm.X=.503;Step(e,o,900);Step(e,o,1000);
            Check(e.Checkpoint.Next==6);var turn=Step(e,o,1100);Check(turn.Key==37||turn.Key==39);
            }
        });
        Test("restored return joins current corridor only after combat for both services",()=>{
            foreach(bool repair in new[]{true,false}){
                var p=Plan();p.Repair=p.Vendor.Clone();var o=O();o.Farm.BagFull=false;
                var cp=new QuickVendorEngine(p,o,repair).Checkpoint;cp.Returning=true;cp.Path=QuickServicePaths.Empty(p);
                foreach(double x in new[]{.5,.501,.502})cp.Path.Points.Add(new Waypoint{X=x,Y=.5,Tolerance=.0004});
                cp.Next=1;var e=new QuickVendorEngine(cp,o);
                var current=Plan();foreach(var w in current.Route.Points)w.Y=.6;
                o.Sequence=o.Farm.Sequence=1;
                Check(e.Step(o,0,current).Action!=QuickVendorAction.Complete&&e.Checkpoint.Returning);
                o.Farm.Y=.6;o.Farm.X=.519;o.Farm.InCombat=true;o.Sequence=o.Farm.Sequence=2;
                Check(e.Step(o,100,current).Action==QuickVendorAction.None&&e.Checkpoint.Returning);
                o.Farm.InCombat=false;o.Sequence=o.Farm.Sequence=3;
                Check(e.Step(o,200,current).Action==QuickVendorAction.Complete&&e.Checkpoint==null);
            }
        });
        Test("return preserves every outstanding point across combat and restart for both services",()=>{
            foreach(bool repair in new[]{false,true}){
                var p=Plan();p.Repair=p.Vendor.Clone();var o=O();o.Farm.BagFull=false;
                var cp=new QuickVendorEngine(p,o,repair).Checkpoint;cp.Returning=true;cp.Path=QuickServicePaths.Empty(p);
                foreach(double x in new[]{.5,.501,.502,.503})cp.Path.Points.Add(new Waypoint{X=x,Y=.5,Tolerance=.0004});
                cp.Next=1;var e=new QuickVendorEngine(cp,o);
                Check(e.ScanDue(o.Farm,0));o.Farm.InCombat=true;
                Check(Step(e,o,100).Action==QuickVendorAction.None);
                o.Farm.InCombat=false;o.Farm.X=.504;e.ResumeAfterCombat(o,200);
                var saved=e.Checkpoint;Check(saved.Returning&&saved.Next==1&&saved.Path.Points.Count==4&&saved.Path.Points[1].X==.501);
                Check(new QuickVendorEngine(saved,o).Checkpoint.Next==1);
            }
        });
        Test("automatic sale and positive low durability scan, yield combat and resume outbound",()=>{
            foreach(bool repair in new[]{false,true}){
                var p=Plan();p.Vendor.X=p.Vendor.Points[1].X=.55;p.Repair=p.Vendor.Clone();
                var o=O();o.Farm.GearKnown=true;o.Farm.Durability=repair?1000:9000;o.Farm.BagFull=!repair;
                var e=new QuickVendorEngine(p,o,repair,true,repair,false,!repair);
                Check(e.PatrolOutbound&&e.ScanDue(o.Farm,0)&&!e.ScanDue(o.Farm,100));
                o.Farm.InCombat=true;Check(!e.ScanDue(o.Farm,2000)&&Step(e,o,2000).Action==QuickVendorAction.None);
                o.Farm.InCombat=false;o.Farm.X=.53;e.ResumeAfterCombat(o,2100);
                Check(e.PatrolOutbound&&e.Checkpoint.Path.Points[0].X==.53&&e.ScanDue(o.Farm,4000));
                o.Farm.Durability=0;e.PrioritizeBrokenGear(o.Farm);Check(e.AvoidCombat&&!e.PatrolOutbound);
            }
        });
        Test("full bag defends then replans after combat and restart until gear becomes urgent",()=>{
            var p=Plan();p.Vendor.X=p.Vendor.Points[1].X=.55;
            var o=O();o.Farm.GearKnown=true;o.Farm.Durability=1501;
            var e=new QuickVendorEngine(p,o,false,true,false,false,true);
            o.Farm.InCombat=true;Check(!e.AvoidCombat&&Step(e,o,0).Action==QuickVendorAction.None);
            o.Farm.InCombat=false;o.Farm.X=.53;e.ResumeAfterCombat(o,100);
            Check(e.Checkpoint.Path.Points[0].X==.53&&!e.AvoidCombat);
            o.Farm.X=.54;e=new QuickVendorEngine(e.Checkpoint,o);
            Check(e.Checkpoint.Path.Points[0].X==.54&&!e.AvoidCombat);
            o.Farm.Durability=1500;e.PrioritizeBrokenGear(o.Farm);Check(e.Urgent&&!e.AvoidCombat);
        });
        Test("revived repair skips stale approach and continues toward merchant",()=>{
            var p=Plan();p.Repair=p.Vendor.Clone();p.Repair.X=p.Repair.Points[1].X=.55;
            var o=O();o.Farm.GearKnown=true;o.Farm.Durability=0;
            var cp=new QuickVendorEngine(p,o,true,false,true).Checkpoint;
            o.Farm.X=.53;
            var e=new QuickVendorEngine(cp,o);var next=e.Checkpoint;
            Check(e.AvoidCombat&&next.Path.Points[0].X==.53&&next.Path.Points[next.Next].X==.55);
        });
        Test("saved repair restores exact pending waypoint and ignores elapsed waypoint limit",()=>{var p=Plan();p.Repair=p.Vendor.Clone();p.Repair.X=.55;p.Repair.Points[1].X=.55;var o=O();o.Farm.PowerType=3;o.Farm.GearKnown=o.Farm.GearRed=o.Farm.StealthKnown=o.Farm.Stealthed=true;o.Farm.Durability=0;var e=new QuickVendorEngine(p,o,true,false,true);Step(e,o,0);Step(e,o,100);var cp=e.Checkpoint;Check(cp.Next>0);string file=System.IO.Path.GetTempFileName();try{QuickVendorCheckpoint.Save(file,cp);var loaded=QuickVendorCheckpoint.Load(file);var resumed=new QuickVendorEngine(loaded,o);Check(resumed.Checkpoint.Next==cp.Next);Check(resumed.Checkpoint.Path.Points[cp.Next].X==cp.Path.Points[cp.Next].X);Step(resumed,o,200);var c=Step(resumed,o,9000000);Check(c.Action!=QuickVendorAction.Stop);QuickVendorCheckpoint.Save(file,null);Check(!System.IO.File.Exists(file));}finally{if(System.IO.File.Exists(file))System.IO.File.Delete(file);}});
        Test("outbound resumes after long combat without expiring the whole trip",()=>{var p=Plan();p.Vendor.X=.55;p.Vendor.Points[1].X=.55;var o=O();var e=new QuickVendorEngine(p,o);Step(e,o,0);o.Farm.InCombat=true;Check(Step(e,o,400000).Action==QuickVendorAction.None);o.Farm.InCombat=false;e.ResumeAfterCombat(o,700000);Check(Step(e,o,700100).Action!=QuickVendorAction.Stop);});
        Test("return navigation starts after six minutes without the old total-trip cutoff",()=>{var p=Plan();p.Repair=p.Vendor.Clone();p.Vendor.Enabled=false;var o=O();Npc(o);o.Farm.GearKnown=true;o.Farm.Durability=10000;var e=new QuickVendorEngine(p,o,true);Check(Step(e,o,0).Key==70);o.MerchantOpen=true;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;Check(Step(e,o,100).Key==27);o.MerchantOpen=false;o.MerchantClosed++;Step(e,o,200);FinishReturn(e,o,700000);});
        Test("zero durability emergency travels under attack while ordinary trips still defend",()=>{foreach(bool broken in new[]{false,true}){var p=Plan();p.Repair=p.Vendor.Clone();p.Repair.X=.55;p.Repair.Points[1].X=.55;var o=O();o.Farm.GearKnown=true;o.Farm.GearRed=broken;o.Farm.Durability=broken?0:1501;var e=new QuickVendorEngine(p,o,true,false,true);Check(e.AvoidCombat==broken);o.Farm.InCombat=true;bool moved=false;for(int t=0;t<2000;t+=100){var c=Step(e,o,t);if(c.Action==QuickVendorAction.Key){Check(broken&&e.Matches(c,o,false));moved=true;break;}Check(c.Action==QuickVendorAction.None);}Check(moved==broken);}var q=Plan();q.Repair=q.Vendor.Clone();var attacked=O();attacked.Farm.InCombat=attacked.Farm.GearKnown=attacked.Farm.GearRed=true;attacked.Farm.Durability=0;Check(new QuickVendorEngine(q,attacked,true,false,true).AvoidCombat);});
        Test("inventory changes restart idle wait and unknown inventory never implies nothing to sell",()=>{var o=O();Npc(o);var e=new QuickVendorEngine(Plan(),o);Step(e,o,0);o.MerchantOpen=true;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;Step(e,o,100);o.InventoryRevision++;Check(Step(e,o,3000).Action==QuickVendorAction.None);Check(Step(e,o,5000).Action==QuickVendorAction.None);o.InventoryKnown=false;Check(Step(e,o,6100).Action==QuickVendorAction.None);o.InventoryKnown=true;Step(e,o,6200);Check(Step(e,o,9300).Key==27);});
        Test("blocked NPC travel backs off turns and verifies heading before trying forward",()=>{var p=Plan();p.Vendor.X=.55;p.Vendor.Points[0].X=.5;p.Vendor.Points[1].X=.55;var o=O();o.Farm.Facing=3*Math.PI/2;var e=new QuickVendorEngine(p,o);bool recovered=false;for(long t=0;t<20000;t+=500){var c=Step(e,o,t);if(c.Key==83){Check(Step(e,o,t+100).Key==39);o.Farm.Facing+=.5;Check(Step(e,o,t+200).Key==QuickMovement.Forward);recovered=true;break;}}Check(recovered);});
        Test("low gear overrides live and restored return even when emergency flag is already set",()=>{
            foreach(int durability in new[]{0,1499,1500})foreach(bool restored in new[]{true,false})foreach(bool emergency in new[]{true,false}){
                var p=Plan();p.Repair=p.Vendor.Clone();var o=O();o.Farm.BagFull=false;o.Farm.GearKnown=true;o.Farm.Durability=7800;
                var cp=new QuickVendorEngine(p,o,true).Checkpoint;
                cp.Returning=true;cp.Emergency=emergency;cp.Next=1;
                cp.Outbound=QuickServicePaths.Empty(p);
                foreach(double x in new[]{.54,.53,.52,.51,.5})cp.Outbound.Points.Add(new Waypoint{X=x,Y=.5,Tolerance=.0004});
                cp.Path=QuickServicePaths.Empty(p);
                foreach(double x in new[]{.52,.53,.54})cp.Path.Points.Add(new Waypoint{X=x,Y=.5,Tolerance=.0004});
                o.Farm.X=.524;var e=new QuickVendorEngine(cp,o);Check(e.Checkpoint.Returning&&!e.AvoidCombat);
                o.Farm.InCombat=true;o.Farm.GearRed=durability==0;o.Farm.Durability=durability;
                if(restored)e=new QuickVendorEngine(cp,o);else e.PrioritizeBrokenGear(o.Farm);
                var saved=e.Checkpoint;Check(e.Urgent&&e.AvoidCombat==(durability==0)&&!saved.Returning&&saved.Repair&&saved.Emergency);
                Check(saved.Path.Points[saved.Path.Points.Count-1].X==.5);
                foreach(var pt in saved.Path.Points)Check(pt.X<=.52401);
                Check(Step(e,o,0).Action!=QuickVendorAction.Stop);
                var again=new QuickVendorEngine(saved,o);Check(again.Urgent&&again.AvoidCombat==(durability==0)&&!again.Checkpoint.Returning);
            }
        });
        Test("shared merchant waits for both automatic sale and repair before reverse return",()=>{var p=Plan();p.Repair=p.Vendor.Clone();var o=O();Npc(o);o.Farm.GearKnown=true;o.Farm.Durability=100;var e=new QuickVendorEngine(p,o);Check(Step(e,o,0).Key==70);o.MerchantOpen=true;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;Step(e,o,100);o.FreeSlots=5;o.InventoryRevision++;o.Farm.BagFull=false;Check(Step(e,o,700).Action==QuickVendorAction.None);o.Farm.Durability=10000;Step(e,o,800);Check(Step(e,o,3100).Action==QuickVendorAction.None);Check(Step(e,o,3700).Key==27);o.MerchantOpen=false;o.MerchantClosed++;Check(Step(e,o,3800).Key==70);SecondVisit(e,o,3900);});
        Test("coordinate-only selection merchant goods actual capacity and return complete",()=>{var p=Plan();var o=O();var e=new QuickVendorEngine(p,o);Check(Step(e,o,0).Action==QuickVendorAction.Select);Npc(o);var c=Step(e,o,100);Check(c.Action==QuickVendorAction.Key&&c.Key==70&&e.Matches(c,o,false));o.Farm.GossipGoodsVisible=true;o.Farm.GossipGoodsRegion=new Rectangle(20,30,120,30);c=Step(e,o,200);Check(c.Action==QuickVendorAction.Goods&&e.Matches(c,o,false));o.Farm.InCombat=true;Check(!e.Matches(c,o,false));o.Farm.InCombat=false;o.MerchantOpen=true;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;o.MerchantOpened=1;Check(Step(e,o,300).Action==QuickVendorAction.None);o.FreeSlots=5;o.InventoryRevision=2;o.Farm.BagFull=false;Step(e,o,400);Check(Step(e,o,3300).Action==QuickVendorAction.None);Check(Step(e,o,3900).Key==27);o.MerchantOpen=false;o.MerchantClosed=1;Check(Step(e,o,4000).Key==70);SecondVisit(e,o,4100);});
        Test("idle merchant returns without inventing a successful sale",()=>{var o=O();Npc(o);var e=new QuickVendorEngine(Plan(),o);Step(e,o,0);o.MerchantOpen=true;o.MerchantOpened=1;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;Step(e,o,100);Check(Step(e,o,3200).Key==27&&e.NoSaleObserved);});
        Test("wrong npc players changed goods rectangles and stale input are rejected",()=>{var o=O();Npc(o);var e=new QuickVendorEngine(Plan(),o);var c=Step(e,o,0);o.Farm.TargetIsPlayer=true;Check(!e.Matches(c,o,false));o.Farm.TargetIsPlayer=false;o.Farm.GossipGoodsVisible=true;o.Farm.GossipGoodsRegion=new Rectangle(1,2,100,30);c=Step(e,o,100);o.Farm.GossipGoodsRegion=new Rectangle(2,2,100,30);Check(!e.Matches(c,o,false));o.Fresh=false;Check(!e.Matches(c,o,false));});
        Test("food or loot capacity changes before a merchant do not imply a completed sale",()=>{var p=Plan();p.Vendor.X=.6;p.Vendor.Points[1].X=.6;var o=O();var e=new QuickVendorEngine(p,o);o.FreeSlots=1;o.InventoryRevision=2;o.Farm.BagFull=false;e.ResumeAfterCombat(o,100);Check(Step(e,o,200).Action!=QuickVendorAction.Complete);});
        Test("owned selection chat is allowed while ordinary merchant clicks reject open chat",()=>{var o=O();var e=new QuickVendorEngine(Plan(),o);var c=Step(e,o,0);o.Farm.ChatOpen=true;Check(e.Matches(c,o,true)&&!e.Matches(c,o,false));o.Farm.InCombat=true;Check(!e.Matches(c,o,true));});
        Test("repair is one verified button click followed by actual full durability and return",()=>{var p=Plan();p.Repair=p.Vendor.Clone();p.Vendor.Enabled=false;var o=O();Npc(o);o.Farm.GearKnown=o.Farm.GearRed=true;o.Farm.Durability=0;var e=new QuickVendorEngine(p,o,true);Step(e,o,0);o.MerchantOpen=true;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;o.Farm.RepairButtonVisible=o.Farm.RepairButtonEnabled=o.Farm.RepairCostKnown=o.Farm.MoneyKnown=true;o.Farm.RepairCost=50;o.Farm.Money=100;o.Farm.RepairRegion=new Rectangle(10,20,24,24);var c=Step(e,o,100);Check(c.Action==QuickVendorAction.Repair&&e.Matches(c,o,false));o.Farm.RepairCost=60;Check(!e.Matches(c,o,false));o.Farm.RepairCost=50;Check(Step(e,o,150).Action==QuickVendorAction.None);o.Farm.Durability=10000;o.Farm.GearRed=false;Check(Step(e,o,200).Key==27);o.MerchantOpen=false;o.MerchantClosed=1;Step(e,o,300);FinishReturn(e,o,400);});
        Test("insufficient money never clicks the repair button",()=>{var p=Plan();p.Repair=p.Vendor.Clone();p.Vendor.Enabled=false;var o=O();Npc(o);o.Farm.GearKnown=o.Farm.GearRed=true;var e=new QuickVendorEngine(p,o,true);Step(e,o,0);o.MerchantOpen=true;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;o.Farm.RepairButtonVisible=o.Farm.RepairButtonEnabled=o.Farm.RepairCostKnown=o.Farm.MoneyKnown=true;o.Farm.RepairCost=200;o.Farm.Money=100;Check(Step(e,o,100).Action==QuickVendorAction.Stop);});
        Test("combat resumption closes a still-open repaired merchant before returning",()=>{var p=Plan();p.Repair=p.Vendor.Clone();p.Vendor.Enabled=false;var o=O();Npc(o);o.Farm.GearKnown=true;var e=new QuickVendorEngine(p,o,true);Step(e,o,0);o.MerchantOpen=true;o.MerchantTargetToken=9;o.MerchantNameHash=o.Farm.TargetNameHash;Step(e,o,100);o.Farm.Durability=10000;e.ResumeAfterCombat(o,200);Check(Step(e,o,300).Key==27);o.MerchantOpen=false;o.MerchantClosed=1;Step(e,o,400);FinishReturn(e,o,500);});
        Console.WriteLine("Quick vendor tests: "+passed+" passed, "+failed+" failed. Fake observations only; no item or native input.");return failed==0?0:1;
    }
}
