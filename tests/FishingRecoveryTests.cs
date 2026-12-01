using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using WoWProbe;
class FishingRecoveryTests
{
    static int passed,failed;
    static void Check(bool b){if(!b)throw new Exception("Unexpected fishing recovery behavior");}
    static void Test(string name,Action a){try{a();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.Message);}}
    static NavigationCalibration Map(){return new NavigationCalibration{MapId=42,MapMode=2,Zone="TEST"};}
    static RouteDocument Route(){return FishingRecoveryRoutes.Create(Map(),new List<Waypoint>{new Waypoint{X=.3,Y=.4},new Waypoint{X=.3,Y=.5},new Waypoint{X=.4,Y=.5}});}
    static OperationObservation O(){var o=FishingFixtures.Observation().Game;o.Farm.X=.3;o.Farm.Y=.4;o.Farm.PlayerDead=true;o.Farm.Health=0;o.ReleaseKnown=o.ReleaseVisible=o.ReleaseEnabled=true;o.ReleaseRegion=new Rectangle(10,20,100,30);o.ResurrectKnown=o.RecoveryDelayKnown=true;o.RecoveryDelayMs=0;o.ResurrectRegion=new Rectangle(200,20,100,30);o.CorpseKnown=true;o.CorpseX=.39;o.CorpseY=.49;return o;}
    static QuickRecoveryCommand Step(QuickRecovery e,OperationObservation o,long now){o.Sequence++;o.Farm.Sequence=o.Sequence;return e.Step(o,now);}
    static int Main()
    {
        Test("ghost recording allows resurrection before finish and keeps its independent draft",()=>{
            var f=O().Farm;f.PlayerDead=false;f.PlayerGhost=true;long now=0;var r=new FishingRouteRecorder(Map(),f,()=>now,true);now=1000;f.Sequence++;f.X+=.002;r.Observe(f,false);f.PlayerGhost=false;f.X+=.002;now=2000;r.Observe(f,true);Check(r.Finish().Count==3&&r.Draft().AllowGhost);string p=Path.GetTempFileName();try{r.Draft().Save(p);var draft=FishingRecordingDraft.Load(p);Check(draft.AllowGhost&&FishingRouteRecorder.Resume(draft,f).Count==3);}finally{File.Delete(p);}
        });
        Test("NPC recording still rejects ghost samples while corpse route preserves corners",()=>{
            var f=O().Farm;f.PlayerDead=false;f.PlayerGhost=true;bool rejected=false;try{new FishingRouteRecorder(Map(),f);}catch(InvalidOperationException){rejected=true;}Check(rejected);var r=Route();Check(r.RouteId=="recorded-ghost"&&r.RouteType=="corpse_run"&&r.Points.Count==3&&r.Points[1].Y==.5);
        });
        Test("death coordinate and reached endpoint persist across restart and reject changed route",()=>{
            var o=O();var route=Route();var cp=FishingDeathCheckpoint.From(route,o);cp.EndReached=true;string p=Path.GetTempFileName();try{cp.Save(p);var restored=FishingDeathCheckpoint.Load(p);Check(restored.EndReached&&restored.X==o.Farm.X&&restored.Death().PlayerDead&&restored.Matches(route,o.Farm));route.Points[1].X+=.01;Check(!restored.Matches(route,o.Farm));}finally{File.Delete(p);}
        });
        Test("cold ghost start uses actual corpse position and never invents a missing body",()=>{
            var o=O();o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;var cp=FishingDeathCheckpoint.From(Route(),o);Check(cp.X==o.CorpseX&&cp.Y==o.CorpseY);o.CorpseKnown=false;bool rejected=false;try{FishingDeathCheckpoint.From(Route(),o);}catch(InvalidOperationException){rejected=true;}Check(rejected);
        });
        Test("fishing recovery does not resurrect before recorded endpoint even if button appears",()=>{
            var o=O();o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;o.Farm.X=.39;o.Farm.Y=.49;o.ResurrectVisible=o.ResurrectEnabled=true;var cp=FishingDeathCheckpoint.From(Route(),o);var e=new QuickRecovery(Route(),Map(),cp.Death(),true,true);
            Check(Step(e,o,0).Action!=QuickRecoveryAction.Click&&!e.RecordedEndReached);o.Farm.X=.4;o.Farm.Y=.5;Check(Step(e,o,1000).Action==QuickRecoveryAction.Click&&e.RecordedEndReached);
        });
        Test("release ghost endpoint corpse resurrection and fishing handoff use observed state",()=>{
            var o=O();o.Farm.X=o.CorpseX;o.Farm.Y=o.CorpseY;var cp=FishingDeathCheckpoint.From(Route(),o);var e=new QuickRecovery(Route(),Map(),cp.Death(),true,true);var release=Step(e,o,0);Check(release.Release&&QuickRecovery.Matches(release,o));
            o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;o.Farm.X=.3;o.Farm.Y=.4;Check(Step(e,o,1000).Action!=QuickRecoveryAction.Stop);o.Farm.X=.4;o.Farm.Y=.5;Step(e,o,2000);Check(e.RecordedEndReached);o.Farm.X=o.CorpseX;o.Farm.Y=o.CorpseY;o.ResurrectVisible=o.ResurrectEnabled=true;var revive=Step(e,o,3000);Check(revive.Action==QuickRecoveryAction.Click&&!revive.Release&&QuickRecovery.Matches(revive,o));
            o.Farm.PlayerGhost=false;o.Farm.Health=50;Check(Step(e,o,4000).Action==QuickRecoveryAction.None);Check(Step(e,o,4200).Action==QuickRecoveryAction.Complete);var s=new FishingClientSettings{Fishing=FishingFixtures.Plan(),RandomSpots=false};s.Points.Add(new FishingPoint{X=o.Farm.X,Y=o.Farm.Y,Facing=o.Farm.Facing});var target=new FishingSpotPicker(s).Start(o.Farm);var plan=s.At(target);plan.Settings.CastDelayMinMs=plan.Settings.CastDelayMaxMs=0;Check(new FishingEngine(plan).Step(FishingFixtures.Observation(plan),0).Purpose==FishingPurpose.Cast);
        });
        Test("restarted final approach retains reached endpoint and configured movement bindings",()=>{
            var o=O();o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;o.Farm.X=o.CorpseX;o.Farm.Y=o.CorpseY;o.ResurrectVisible=o.ResurrectEnabled=true;var cp=FishingDeathCheckpoint.From(Route(),o);var e=new QuickRecovery(Route(),Map(),cp.Death(),true,true,true);Check(Step(e,o,0).Action==QuickRecoveryAction.Click);var keys=new RouteKeyBindings{Forward=87,Backward=40,TurnLeft=65,TurnRight=68};Check(FishingRecoveryRoutes.Key(38,keys)==87&&FishingRecoveryRoutes.Key(83,keys)==40&&FishingRecoveryRoutes.Key(37,keys)==65&&FishingRecoveryRoutes.Key(39,keys)==68);
        });
        Test("strict fishing recovery walks past an early revive button to the recorded death point",()=>{
            var o=O();var cp=FishingDeathCheckpoint.From(Route(),o);var e=new QuickRecovery(Route(),Map(),cp.Death(),true,true,false,true);
            o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;o.ResurrectVisible=o.ResurrectEnabled=true;o.CorpseX=cp.X;o.CorpseY=cp.Y;
            o.Farm.X=.4;o.Farm.Y=.5;var c=Step(e,o,0);Check(e.RecordedEndReached&&c.Action==QuickRecoveryAction.Key&&c.PreciseMovement);
            o.Farm.X=cp.X;o.Farm.Y=cp.Y;Check(Step(e,o,100).Action==QuickRecoveryAction.None);Check(Step(e,o,350).Action==QuickRecoveryAction.None);c=Step(e,o,600);Check(c.Action==QuickRecoveryAction.Click&&c.RequireDeathPosition&&QuickRecovery.Matches(c,o));
        });
        Test("precise revive rechecks coordinates and map immediately before input",()=>{
            var o=O();o.Farm.X=o.CorpseX;o.Farm.Y=o.CorpseY;var e=new QuickRecovery(Route(),Map(),FishingDeathCheckpoint.From(Route(),o).Death(),true,true,true,true);o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;o.ResurrectVisible=o.ResurrectEnabled=true;
            Step(e,o,0);Step(e,o,250);var c=Step(e,o,500);Check(QuickRecovery.Matches(c,o));o.Farm.X+=.0001;Check(!QuickRecovery.Matches(c,o));o.Farm.X=o.CorpseX;o.Farm.MapId++;Check(!QuickRecovery.Matches(c,o));
        });
        Test("duplicate samples and a long unreadable gap cannot establish stationary arrival",()=>{
            var o=O();o.Farm.PlayerGhost=true;o.Farm.PlayerDead=false;var arrival=new CorpseArrival(Map(),o.Farm.X,o.Farm.Y);
            Check(arrival.Step(o.Farm,0)!=null);Check(arrival.Step(o.Farm,500)!=null);o.Farm.Sequence++;Check(arrival.Step(o.Farm,1200)!=null);o.Farm.Sequence++;Check(arrival.Step(o.Farm,1450)!=null);o.Farm.Sequence++;Check(arrival.Step(o.Farm,1700)==null);
        });
        Test("duplicate frames cannot hide a gap between fresh stationary samples",()=>{
            var o=O();o.Farm.PlayerGhost=true;var a=new CorpseArrival(Map(),o.Farm.X,o.Farm.Y);a.Step(o.Farm,0);for(int t=100;t<=1000;t+=100)Check(a.Step(o.Farm,t)!=null);o.Farm.Sequence++;Check(a.Step(o.Farm,1100)!=null);o.Farm.Sequence++;Check(a.Step(o.Farm,1350)!=null);o.Farm.Sequence++;Check(a.Step(o.Farm,1600)==null);
        });
        Test("leaving the tiny death position tolerance resets settling",()=>{
            var o=O();o.Farm.PlayerGhost=true;o.Farm.PlayerDead=false;double x=o.Farm.X;var a=new CorpseArrival(Map(),x,o.Farm.Y);a.Step(o.Farm,0);o.Farm.Sequence++;o.Farm.X+=.0001;Check(a.Step(o.Farm,250).Action==QuickRecoveryAction.Key);o.Farm.Sequence++;o.Farm.X=x;Check(a.Step(o.Farm,500)!=null);o.Farm.Sequence++;Check(a.Step(o.Farm,750)!=null);o.Farm.Sequence++;Check(a.Step(o.Farm,1000)==null);
        });
        Test("saved death point remains target when API corpse position differs slightly",()=>{
            var o=O();double x=o.Farm.X,y=o.Farm.Y;var e=new QuickRecovery(Route(),Map(),FishingDeathCheckpoint.From(Route(),o).Death(),true,true,true,true);o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;o.CorpseX=x+.001;o.CorpseY=y;o.Farm.X=o.CorpseX;o.ResurrectVisible=o.ResurrectEnabled=true;Check(Step(e,o,0).Action==QuickRecoveryAction.Key);o.Farm.X=x;Step(e,o,100);Step(e,o,350);var c=Step(e,o,600);Check(c.Action==QuickRecoveryAction.Click&&c.DeathX==x);
        });
        Test("strict final movement converges in simulated coordinates and never clicks off point",()=>{
            var o=O();o.Farm.PlayerGhost=true;o.Farm.PlayerDead=false;o.Farm.X=.305;o.Farm.Y=.404;var cal=Map();cal.ForwardUnitsPerSecond=.2;var a=new CorpseArrival(cal,.3,.4);bool done=false;long now=0;
            for(int i=0;i<500;i++){o.Farm.Sequence++;var c=a.Step(o.Farm,now);if(c==null){done=true;break;}Check(c.Action!=QuickRecoveryAction.Stop);if(c.Action==QuickRecoveryAction.Key){double seconds=c.Hold/1000.0;if(c.Key==37||c.Key==39)o.Farm.Facing=NavigationMath.PositiveAngle(o.Farm.Facing+cal.FacingSign*(c.Key==39?1:-1)*cal.TurnRadiansPerSecond*seconds);else{double heading=cal.FacingSign*o.Farm.Facing;o.Farm.X+=Math.Sin(heading)*.004*seconds/cal.AxisScale;o.Farm.Y-=Math.Cos(heading)*.004*seconds;}a.ObserveInput(c,c.Hold);}now+=Math.Max(100,c.Hold+60);}
            Check(done&&CorpseArrival.At(o.Farm,.3,.4));
        });
        Test("death facing persists but cold ghost and old checkpoints never invent it",()=>{
            var o=O();o.Farm.Facing=1.2;var cp=FishingDeathCheckpoint.From(Route(),o);string path=Path.GetTempFileName();try{cp.Save(path);Check(FishingDeathCheckpoint.Load(path).Death().Facing==1.2);File.WriteAllText(path,"{\"Version\":1,\"X\":0.3,\"Y\":0.4}");Check(Double.IsNaN(FishingDeathCheckpoint.Load(path).Death().Facing));}finally{File.Delete(path);}o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;Check(!FishingDeathCheckpoint.From(Route(),o).Facing.HasValue);
        });
        Test("strict revival aligns death facing before settling and rechecks at click",()=>{
            var o=O();o.Farm.Facing=1.2;o.Farm.X=o.CorpseX;o.Farm.Y=o.CorpseY;var e=new QuickRecovery(Route(),Map(),FishingDeathCheckpoint.From(Route(),o).Death(),true,true,true,true);o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;o.Farm.Facing=.2;o.ResurrectVisible=o.ResurrectEnabled=true;
            var turn=Step(e,o,0);Check(turn.Action==QuickRecoveryAction.Key&&turn.FacingOnly&&!turn.AfterResurrection&&QuickRecovery.Matches(turn,o));o.Farm.Facing=1.2;Step(e,o,100);Step(e,o,350);var c=Step(e,o,600);Check(c.Action==QuickRecoveryAction.Click&&c.RequireDeathFacing&&QuickRecovery.Matches(c,o));o.Farm.Facing=1.4;Check(!QuickRecovery.Matches(c,o));
        });
        Test("post revival orientation changes are corrected before fishing handoff",()=>{
            var o=O();o.Farm.Facing=1.2;var e=new QuickRecovery(Route(),Map(),FishingDeathCheckpoint.From(Route(),o).Death(),true,true,true,true);o.Farm.PlayerDead=false;o.Farm.Health=50;o.Farm.Facing=.2;
            Check(Step(e,o,0).Action==QuickRecoveryAction.None);var c=Step(e,o,100);Check(c.Action==QuickRecoveryAction.Key&&c.AfterResurrection&&c.FacingOnly&&QuickRecovery.Matches(c,o));o.Farm.PlayerGhost=true;Check(!QuickRecovery.Matches(c,o));o.Farm.PlayerGhost=false;o.Farm.Facing=1.2;Check(Step(e,o,200).Action==QuickRecoveryAction.None);Check(Step(e,o,300).Action==QuickRecoveryAction.Complete);
        });
        Test("facing comparison wraps zero and unknown angles never match",()=>{
            Check(CorpseArrival.FacingAt(.01,Math.PI*2-.01));Check(!CorpseArrival.FacingAt(Double.NaN,0));Check(!CorpseArrival.FacingAt(0,Math.PI));
        });
        Test("append supports five points without overwriting and cycles all interior segments",()=>{
            var s=new FishingClientSettings{Fishing=FishingFixtures.Plan()};foreach(var p in new[]{new PointF(.3f,.3f),new PointF(.4f,.3f),new PointF(.4f,.4f),new PointF(.35f,.45f),new PointF(.3f,.4f)})FishingPointList.Append(s,new FarmObservation{X=p.X,Y=p.Y,Facing=0});Check(s.Points.Count==5&&Math.Abs(s.Points[0].X-.3)<.000001&&FishingPointList.Describe(s.Points).Contains("5：X="));var picker=new FishingSpotPicker(s,n=>n/2);for(int i=0;i<5;i++){var p=picker.Next();var a=s.Points[i];var b=s.Points[(i+1)%5];Check(picker.Segment==i&&picker.PositionOnSegment>0&&picker.PositionOnSegment<1&&Math.Abs(p.X-(a.X+b.X)/2)<.000001);}Check(picker.CompletedLaps==0);picker.Next();Check(picker.CompletedLaps==1&&picker.Segment==0);
        });
        Test("five point settings roundtrip preserves independent NPC and corpse routes",()=>{
            var s=new FishingClientSettings{Fishing=FishingFixtures.Plan(),UseVisual=false,AutoCorpse=true,CorpseRoute=Route()};for(int i=0;i<5;i++)s.Points.Add(new FishingPoint{X=.3+i*.01,Y=.3});s.Validate(true);string p=Path.GetTempFileName();try{s.Save(p);var copy=FishingClientSettings.Load(p);Check(copy.Points.Count==5&&copy.CorpseRoute.Points.Count==3&&copy.Service.Vendor.Points.Count==0);copy.CorpseRoute.Points[0].X=.7;Check(s.CorpseRoute.Points[0].X==.3);}finally{File.Delete(p);}
        });
        Test("actual cast and reel timing messages select red and blue without coloring ordinary waits",()=>{
            var p=FishingFixtures.Plan();p.Settings.CastDelayMinMs=p.Settings.CastDelayMaxMs=300;p.Settings.ReelDelayMinMs=p.Settings.ReelDelayMaxMs=500;var o=FishingFixtures.Observation(p);var e=new FishingEngine(p);Check(FishingLogColors.For(e.Step(o,0).Reason)==Color.Red);FishingFixtures.Frame(o,300);e.Step(o,300);FishingFixtures.Frame(o,1500);o.Game.Farm.Channeling=true;o.LastBiteAtMs=1500;o.BiteConfidence=.95;Check(FishingLogColors.For(e.Step(o,1500).Reason)==Color.Blue);Check(FishingLogColors.For("等待本杆鱼讯")==SystemColors.WindowText);
        });
        Console.WriteLine("Fishing recovery tests: "+passed+" passed, "+failed+" failed. Synthetic observations; no game input.");return failed==0?0:1;
    }
}
