using System;
using System.IO;
using System.Drawing;
using System.Collections.Generic;
using WoWProbe;
class FishingMailTests
{
    static int passed,failed;
    static void Check(bool b){if(!b)throw new Exception("Unexpected mail behavior");}
    static void Test(string n,Action a){try{a();passed++;Console.WriteLine("PASS "+n);}catch(Exception e){failed++;Console.WriteLine("FAIL "+n+": "+e.Message);}}
    static void Reject(Action a){try{a();}catch(InvalidOperationException){return;}catch(FormatException){return;}throw new Exception("Expected rejection");}
    sealed class Fake:IDisposable
    {
        public string Dir=Path.Combine(Path.GetTempPath(),"wow-mail-test-"+Guid.NewGuid());
        public FishingMailSettings Settings=new FishingMailSettings{Recipient="收件测试",Items="鱼"};
        public int Left,Count,Page,Total=30,OpenAll,AttachClicks;public uint Success,Failed,Revision=1,Sum,Recipient;
        public bool Open=true,Send,UnknownSend,WrongRecipient,UnsafeInbox,FailSend,NoAttach;public long Time,OpenAllAt,ClosedAt;public List<int> Batches=new List<int>();
        public Fake(int n){Left=n;Directory.CreateDirectory(Dir);}
        public FishingMailFrame Read()
        {
            Page=Page%Total+1;
            var m=new FishingMailFrame{Open=Open,Send=Send,Count=Count,Success=Success,Failed=Failed,Recipient=Recipient,Sum=Sum,Total=Total,Page=Page,Revision=Revision,UnsafeInbox=UnsafeInbox};
            for(int i=0;i<6;i++)m.Buttons[i]=new Rectangle(10+i*20,10,10,10);
            if(Left>0){m.Item=6289;m.Name=TargetCatalog.HashName("鱼");m.Quantity=20;m.SafeItem=true;m.ItemRect=new Rectangle(500,500,30,30);}
            return m;
        }
        public void Run()
        {
            new FishingMailDelivery{Read=Read,Clock=()=>Time,Delay=ms=>Time+=ms,Key=k=>{if(k==70)Open=true;},Report=s=>{},Recipient=n=>Recipient=TargetCatalog.HashName(WrongRecipient?"别人":n),Click=(r,right,item)=>{
                if(right){AttachClicks++;if(NoAttach)return;Check(item!=null&&item.Item==6289);Left--;Count++;Sum+=6289*20;Revision++;return;}
                int button=(r.X-10)/20;
                if(button==0)Send=true;else if(button==1)Send=false;
                else if(button==3){if(FailSend){Failed++;return;}if(UnknownSend)return;Batches.Add(Count);Count=0;Sum=0;Success++;Revision++;Recipient=0;}
                else if(button==4){OpenAll++;OpenAllAt=Time;}else if(button==5){ClosedAt=Time;Open=false;}
            }}.Run(Settings,Dir);
        }
        public void Dispose(){foreach(var file in Directory.GetFiles(Dir))File.Delete(file);Directory.Delete(Dir);}
    }
    static int Main()
    {
        Test("mail recording saves every six seconds but endpoint and manual corner bypass interval",()=>{var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;long now=0;var recorder=new FishingRouteRecorder(p.Calibration,f,()=>now){MinimumPointIntervalMs=6000};for(int i=1;i<=5;i++){now=i*1000;f.Sequence++;f.X+=.001;Check(!recorder.Observe(f,false));}now=6000;f.Sequence++;f.X+=.001;Check(recorder.Observe(f,false)&&recorder.Count==2);now=6500;f.Sequence++;f.X+=.001;Check(recorder.Observe(f,true)&&recorder.Count==3);now=7000;f.Sequence++;f.X+=.001;Check(!recorder.Observe(f,false));});
        Test("legacy straight route reduction preserves endpoints and maps return progress",()=>{var r=FishingFixtures.Plan(true).VendorRoute.Clone();r.Points.Clear();for(int i=0;i<12;i++)r.Points.Add(new Waypoint{X=.1+i*.001,Y=.2,Tolerance=.0004});var reduced=FishingMailRouteReduction.Reduce(r,1);Check(reduced.Route.Points.Count==8&&r.Points.Count==12&&reduced.OriginalIndices[0]==0&&reduced.OriginalIndices[7]==11);Check(reduced.MapProgress(12,12,false)==8);int mapped=reduced.MapProgress(3,12,true);Check(reduced.OriginalIndices[7-mapped]<=8);});
        Test("legacy reduction does not remove a right angle or explicit wait",()=>{var r=FishingFixtures.Plan(true).VendorRoute.Clone();r.Points=new List<Waypoint>{new Waypoint{X=.1,Y=.1},new Waypoint{X=.11,Y=.1},new Waypoint{X=.11,Y=.11},new Waypoint{X=.12,Y=.11,WaitMilliseconds=500},new Waypoint{X=.13,Y=.11}};var reduced=FishingMailRouteReduction.Reduce(r,1);Check(reduced.OriginalIndices.Contains(1)&&reduced.OriginalIndices.Contains(2)&&reduced.OriginalIndices.Contains(3));});
        Test("mail passes ordinary waypoints without parking but stops at final endpoint",()=>{
            var p=FishingFixtures.Plan(true);var r=p.VendorRoute.Clone();r.Points=new List<Waypoint>{new Waypoint{X=.1,Y=.1,Tolerance=.0004},new Waypoint{X=.1,Y=.2,Tolerance=.0004},new Waypoint{X=.2,Y=.2,Tolerance=.0004}};
            var n=new Navigator(r,p.Calibration,false,false,1,NavigationPurpose.VendorReturn){PassThroughWaypoints=true};
            var f=new NavigationSample{Fresh=true,KnownCore=true,MapId=r.MapId,MapMode=r.MapMode,Zone=r.Zone,X=.1,Y=.2,Sequence=1};
            n.Step(f,0);Check(n.TargetIndex==2);f.X=.2;f.Sequence++;Check(n.Step(f,100).Action==NavigationAction.None&&!n.Completed);f.Sequence++;Check(n.Step(f,200).Action==NavigationAction.Completed);
            var old=new Navigator(r,p.Calibration,false,false,1,NavigationPurpose.VendorReturn);f.X=.1;f.Sequence++;old.Step(f,0);Check(old.TargetIndex==1);
        });
        Test("mail motion detects stationary movement only on fresh distinct samples",()=>{var probe=new FishingMailMotion();var f=new FarmObservation{Sequence=1,X=.1,Y=.2};Check(!probe.Stuck(f,0,1));Check(!probe.Stuck(f,2000,1));f.Sequence++;Check(probe.Stuck(f,2000,1));f.Sequence++;f.X+=.001;Check(!probe.Stuck(f,2100,1));});
        Test("mail cruise gap and press delay draw configured independent endpoints",()=>{var s=new FishingClientSettings();var low=new FishingKeyTiming(s,n=>0);var high=new FishingKeyTiming(s,n=>n-1);Check(low.Draw(s.Mail.CruiseHold)==2500&&high.Draw(s.Mail.CruiseHold)==4000);Check(low.Draw(s.Mail.KeyGap)==30&&high.Draw(s.Mail.KeyGap)==90);Check(low.Draw(s.Mail.PressDelay)==10&&high.Draw(s.Mail.PressDelay)==40);s.Mail.CruiseHold=new FishingRange(3,3);Reject(()=>s.Mail.Validate(false,s.Fishing.Calibration));});
        Test("mail releases forward at a recorded turn instead of cutting across it",()=>{var c=FishingFixtures.Plan().Calibration;c.FacingSign=1;c.FacingOffset=0;var f=new FarmObservation{X=.1,Y=.2,Facing=Math.PI};Check(FishingMailMotion.NeedsTurn(f,new Waypoint{X=.2,Y=.2},c));Check(!FishingMailMotion.NeedsTurn(f,new Waypoint{X=.1,Y=.3},c));});
        Test("25 stacks send 12 12 1 then inbox and wait two seconds",()=>{using(var f=new Fake(25)){f.Run();Check(String.Join(",",f.Batches)=="12,12,1"&&f.AttachClicks==25&&f.OpenAll==1&&!f.Open&&f.ClosedAt-f.OpenAllAt>=2000);Check(!File.Exists(Path.Combine(f.Dir,"fishing-mail-pending.json")));}});
        Test("empty inventory still clicks open all once without sending empty mail",()=>{using(var f=new Fake(0)){f.Run();Check(f.Batches.Count==0&&f.OpenAll==1);}});
        Test("full 12 attachment batch does not send an extra empty batch",()=>{using(var f=new Fake(12)){f.Run();Check(f.Batches.Count==1&&f.Batches[0]==12);}});
        Test("unknown send acknowledgement never retries and leaves review marker",()=>{using(var f=new Fake(1)){f.UnknownSend=true;Reject(f.Run);Check(f.AttachClicks==1&&File.Exists(Path.Combine(f.Dir,"fishing-mail-pending.json")));Reject(f.Run);Check(f.AttachClicks==1);}});
        Test("failed send is not counted successful",()=>{using(var f=new Fake(1)){f.FailSend=true;Reject(f.Run);Check(f.Batches.Count==0&&f.OpenAll==0);}});
        Test("right click without attachment acknowledgement never repeats",()=>{using(var f=new Fake(1)){f.NoAttach=true;Reject(f.Run);Check(f.AttachClicks==1&&File.Exists(Path.Combine(f.Dir,"fishing-mail-pending.json")));}});
        Test("recipient mismatch cannot send",()=>{using(var f=new Fake(1)){f.WrongRecipient=true;Reject(f.Run);Check(f.Batches.Count==0);}});
        Test("preexisting attachments never get mailed",()=>{using(var f=new Fake(1)){f.Count=1;Reject(f.Run);Check(f.AttachClicks==0&&f.Batches.Count==0);}});
        Test("COD inbox is not opened automatically",()=>{using(var f=new Fake(0)){f.UnsafeInbox=true;Reject(f.Run);Check(f.OpenAll==0);}});
        Test("actual Lua packet decodes identities and scalable positions",()=>{var bytes=File.ReadAllBytes("test-output/lua-fishing-mail.bin");var a=FishingMailFrame.Decode(bytes,new Size(1920,1080));var b=FishingMailFrame.Decode(bytes,new Size(3840,2160));Check(a.Open&&a.Send&&a.Item==6289&&a.Quantity==20&&a.Recipient==TargetCatalog.HashName("收件测试")&&a.HoveredItem==6289&&a.RecipientFocused);Check(Math.Abs(b.ItemRect.X-2*a.ItemRect.X)<=1);bytes[34]^=1;Reject(()=>FishingMailFrame.Decode(bytes,new Size(1920,1080)));});
        Test("envelope rejects gold COD foreign attachments and wrong recipient",()=>{var f=new FishingMailFrame{Open=true,Send=true,Recipient=TargetCatalog.HashName("A"),Count=1,Sum=20};f.CheckEnvelope("A",1,20);f.Money=1;Reject(()=>f.CheckEnvelope("A",1,20));f.Money=0;f.Cod=1;Reject(()=>f.CheckEnvelope("A",1,20));f.Cod=0;Reject(()=>f.CheckEnvelope("A",2,20));Reject(()=>f.CheckEnvelope("B",1,20));});
        Test("whitelist exact names and unsafe items excluded",()=>{var s=new FishingMailSettings{Items="鱼\r\n另一种鱼\r\n鱼"};Check(s.Names().Count==2);var f=new FishingMailFrame{Item=1,Quantity=1,Name=TargetCatalog.HashName("鱼"),SafeItem=true};Check(f.Eligible(s.Names()));f.Name=TargetCatalog.HashName("鱼干");Check(!f.Eligible(s.Names()));f.Name=TargetCatalog.HashName("鱼");f.SafeItem=false;Check(!f.Eligible(s.Names()));});
        Test("old configurations receive disabled independent mail settings",()=>{var s=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<FishingClientSettings>("{}");Check(s.Mail!=null&&!s.Mail.Enabled&&s.Mail.Route==null);});
        Test("mail route checkpoint saves return coordinate and phase",()=>{using(var f=new Fake(0)){var route=FishingFixtures.Plan(true).VendorRoute.Clone();f.Settings.Route=route;var cp=FishingMailCheckpoint.Create(f.Settings,new FishingPoint{X=.3,Y=.2,Facing=1.2});cp.Phase="Back";cp.Index=1;string path=Path.Combine(f.Dir,"cp.json");cp.Save(path);var restored=FishingMailCheckpoint.Load(path);Check(restored.Phase=="Back"&&restored.Index==1&&restored.ReturnPoint.Facing==1.2);Check(restored.Route.Reversed().Points[0].X==route.Points[route.Points.Count-1].X);}});
        Console.WriteLine("Fishing mail tests: "+passed+" passed, "+failed+" failed");return failed==0?0:1;
    }
}
