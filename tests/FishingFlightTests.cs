using System;
using System.IO;
using System.Drawing;
using WoWProbe;
class FishingFlightTests
{
    static int passed,failed;
    static void Check(bool x){if(!x)throw new Exception("Unexpected flight behavior");}
    static void Test(string name,Action action){try{action();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.Message);}}
    static void Reject(Action a){try{a();}catch(InvalidOperationException){return;}catch(FormatException){return;}throw new Exception("Expected rejection");}
    sealed class Fake:IFishingFlightHost,IDisposable
    {
        public readonly string Dir=Path.Combine(Path.GetTempPath(),"wow-flight-"+Guid.NewGuid());
        public string PathName{get{return Path.Combine(Dir,"fishing-flight-checkpoint.json");}}
        public FishingClientSettings Settings=new FishingClientSettings();public long Time;public int Clicks,Mail,State=1,Map=42,Sequence;public bool Open,Unknown,Stale,WrongLanding,InCombat;long landAt;
        public Fake(){Directory.CreateDirectory(Dir);var p=FishingFixtures.Plan(true);p.Calibration.Confirmed=true;var other=p.VendorRoute.Clone();other.MapId=43;other.Zone="MAIL";var cal=p.Calibration.Clone();cal.MapId=43;cal.Zone="MAIL";
            Settings.Flight=new FishingFlightSettings{Enabled=true,HomeRoute=p.VendorRoute,HomeCalibration=p.Calibration,MailCalibration=cal,HomeNpc=new FishingRegion{X=.5,Y=.5,Width=.02,Height=.02},MailNpc=new FishingRegion{X=.5,Y=.5,Width=.02,Height=.02}};
            Settings.Mail=new FishingMailSettings{Route=other,Recipient="收件人",Items="羊排",Facing=0};}
        public bool Foreground{get{return true;}}public bool ModifiersReleased{get{return true;}}
        public bool TryReturnFocus(bool enabled,int seconds){return true;}public void CheckCancelled(){if(Time>120000)throw new Exception("Simulation exceeded deadline");}
        public void Idle(int ms){Time+=ms;if(State==2&&Time>=landAt){State=1;Map=WrongLanding?99:Map==42?43:42;}}
        public OperationObservation Read(){var o=FishingFixtures.Observation().Game;var f=o.Farm;f.MapId=(uint)Map;f.Zone=Map==42?"TEST":"MAIL";f.InCombat=InCombat;f.Sequence=++Sequence;
            if(File.Exists(PathName)){var cp=FishingFlightCheckpoint.Load(PathName);bool home=cp.Phase=="GoHome"||cp.Phase=="BackHome";var r=home?Settings.Flight.HomeRoute:Settings.Mail.Route;if(cp.Phase=="BackHome"||cp.Phase=="BackNpc")r=r.Reversed();var point=r.Points[Math.Min(cp.Index,r.Points.Count-1)];f.X=point.X;f.Y=point.Y;}
            return o;}
        public FishingFlightFrame FlightRead(){return new FishingFlightFrame{Sequence=Stale?1:++Sequence,State=Unknown?0:State,Open=Open,Reachable=true,Name=FishingFlightFrame.NameHash(Map==42?Settings.Flight.Outbound:Settings.Flight.Inbound),Node=new Rectangle(10,10,20,20),Count=1,Page=1};}
        public void MenuKey(ushort key){Check(State==1);Open=false;}
        public void FlightMove(ushort key,int hold,NavigationCalibration c){Check(State==1&&c.MapId==Map&&hold>0&&hold<=3000);Time+=hold;}
        public void FlightNpc(FishingRegion r,NavigationCalibration c){Check(State==1&&Map==c.MapId);Open=true;}
        public void FlightClick(Rectangle r,NavigationCalibration c,uint hash){Check(Open&&Map==c.MapId&&State==1);Clicks++;Open=false;State=2;landAt=Time+3000;}
        public void MailItems(FishingMailSettings s,string dir){Check(State==1&&Map==43);Mail++;}
        public void Run(){RunFresh(false);}
        public void RunFresh(bool fresh){new FishingFlightRunner(this,Settings,Dir,s=>{},()=>Time).Run(new FishingPoint{X=.5,Y=.5},fresh);}
        public void ResumeAir(){new FishingFlightCheckpoint{Phase="Outbound",Clicked=true,SeenFlying=true,Fingerprint=FishingFlightRunner.Fingerprint(Settings),ReturnPoint=new FishingPoint{X=.5,Y=.5}}.Save(PathName);State=2;landAt=3000;}
        public void Dispose(){foreach(var f in Directory.GetFiles(Dir))File.Delete(f);Directory.Delete(Dir);}
    }
    static int Main()
    {
        Test("real Lua packet decodes normalized node geometry and hover identity",()=>{var f=FishingFlightFrame.Decode(File.ReadAllBytes("test-output/lua-fishing-flight.bin"),new Size(1920,1080));Check(f.State==1&&f.Open&&f.Reachable&&f.Name==FishingFlightFrame.NameHash("奥伯丁，黑海岸")&&f.Hover==f.Name&&f.Node.Width>15&&f.NpcRegion().Valid);});
        Test("packet corruption rejected",()=>{var b=File.ReadAllBytes("test-output/lua-fishing-flight.bin");b[12]++;Reject(()=>FishingFlightFrame.Decode(b,new Size(1920,1080)));});
        Test("full round trip without full bags mails and returns",()=>{using(var f=new Fake()){f.Run();Check(f.Clicks==2&&f.Mail==1&&f.Map==42&&!File.Exists(f.PathName)&&File.ReadAllText(Path.Combine(f.Dir,"fishing-mail-return-bait.pending"))=="8");}});
        Test("restart during flight never repeats outbound click",()=>{using(var f=new Fake()){f.ResumeAir();f.Run();Check(f.Clicks==1&&f.Mail==1&&f.Map==42);}});
        Test("manual test from destination starts with mailbox",()=>{using(var f=new Fake()){f.Map=43;f.Run();Check(f.Clicks==1&&f.Mail==1&&f.Map==42);}});
        Test("unknown flight state retains checkpoint without movement or click",()=>{using(var f=new Fake()){f.Unknown=true;Reject(f.Run);Check(f.Clicks==0&&f.Mail==0&&File.Exists(f.PathName)&&!File.Exists(Path.Combine(f.Dir,"fishing-mail-return-bait.pending")));}});
        Test("stale feedback retains current flight",()=>{using(var f=new Fake()){f.ResumeAir();f.Stale=true;Reject(f.Run);Check(f.Clicks==0&&File.Exists(f.PathName));}});
        Test("wrong landing map never starts mailbox route",()=>{using(var f=new Fake()){f.WrongLanding=true;Reject(f.Run);Check(f.Clicks==1&&f.Mail==0&&File.Exists(f.PathName));}});
        Test("combat does not send ground movement or mail",()=>{using(var f=new Fake()){f.InCombat=true;Reject(f.Run);Check(f.Clicks==0&&f.Mail==0);}});
        Test("manual test uses latest route and preserves unsent mail record",()=>{using(var f=new Fake()){f.ResumeAir();f.State=1;f.Map=43;f.Settings.Mail.Route.Points[0].X+=.001;string pending=Path.Combine(f.Dir,"fishing-mail-pending.json");File.WriteAllText(pending,"pending");f.RunFresh(true);Check(f.Clicks==1&&f.Mail==1&&File.Exists(f.PathName+".before-manual-test")&&File.ReadAllText(pending)=="pending");}});
        Test("manual restart refuses to discard midair progress",()=>{using(var f=new Fake()){f.ResumeAir();Reject(()=>f.RunFresh(true));Check(FishingFlightCheckpoint.Load(f.PathName).SeenFlying&&f.Clicks==0);}});
        Test("changed route preserves pending checkpoint",()=>{using(var f=new Fake()){f.ResumeAir();f.Settings.Mail.Route.Points[0].X+=.001;Reject(f.Run);Check(File.Exists(f.PathName)&&f.Clicks==0);}});
        Test("mail recipient required even when ordinary mail checkbox off",()=>{using(var f=new Fake()){f.Settings.Mail.Recipient="";Reject(f.Run);}});
        Console.WriteLine("Flight tests: "+passed+" passed, "+failed+" failed");return failed==0?0:1;
    }
}
