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
        Test("six second recording persists observed tail before ending without altering cadence",()=>{var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;long now=0;var recorder=new FishingRouteRecorder(p.Calibration,f,()=>now){MinimumPointIntervalMs=6000};now=1000;f.Sequence++;f.X+=.003;Check(!recorder.Observe(f,false));var draft=recorder.Draft();draft.Validate();Check(recorder.Count==1&&draft.Points.Count==2&&draft.LastX==draft.Points[1].X);using(var files=new Fake(0)){string path=Path.Combine(files.Dir,"draft.json");draft.Save(path);var loaded=FishingRecordingDraft.Load(path);Check(loaded.LastX==f.X);var result=FishingRecordingFinalizer.Finish(recorder,()=>f,path);Check(result.Complete&&result.Points.Count==2);}});
        Test("failed endpoint read retains last valid tail and rejects forged mismatch",()=>{var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;long now=0;var recorder=new FishingRouteRecorder(p.Calibration,f,()=>now){MinimumPointIntervalMs=6000};now=1000;f.Sequence++;f.X+=.003;recorder.Observe(f,false);using(var files=new Fake(0)){string path=Path.Combine(files.Dir,"draft.json");var result=FishingRecordingFinalizer.Finish(recorder,()=>{throw new InvalidOperationException("unreadable");},path);Check(!result.Complete);var d=FishingRecordingDraft.Load(path);Check(d.Points.Count==2&&d.LastX==f.X);d.LastX+=.1;Reject(d.Validate);}});
        Test("resume refreshes delivery fields without resetting route progress",()=>{var p=FishingFixtures.Plan(true);var cp=FishingMailCheckpoint.Create(new FishingMailSettings{Route=p.VendorRoute,Items="旧物品",Recipient="旧收件人"},new FishingPoint());cp.Index=1;cp.Phase="Mail";var route=cp.Route;FishingMailRecoveryRoute.RefreshDelivery(cp,new FishingMailSettings{Items="羊排",Recipient="新收件人",InteractKey="F"});Check(cp.Settings.Items=="羊排"&&cp.Settings.Recipient=="新收件人"&&cp.Index==1&&cp.Phase=="Mail"&&cp.Route==route);});
        Test("changed recorded route invalidates old progress but identical route preserves it",()=>{var p=FishingFixtures.Plan(true);var s=new FishingMailSettings{Route=p.VendorRoute.Clone()};var cp=FishingMailCheckpoint.Create(s,new FishingPoint());var current=new FishingMailSettings{Route=s.Route.Clone()};Check(!FishingMailRecoveryRoute.Changed(cp,current));current.Route.Points[0].X+=.001;Check(FishingMailRecoveryRoute.Changed(cp,current));});
        Test("observed forward displacement corrects excessive speed without changing global calibration",()=>{var p=FishingFixtures.Plan(true);var r=p.VendorRoute.Clone();var a=r.Points[0];r.Points[1].X=a.X;r.Points[1].Y=a.Y-.01;p.Calibration.ForwardUnitsPerSecond=.2;var n=new Navigator(r,p.Calibration,false,false,1,NavigationPurpose.VendorReturn){AdaptForwardSpeed=true,ForwardPulseLimit=600};var s=new NavigationSample{Fresh=true,KnownCore=true,MapId=r.MapId,MapMode=r.MapMode,Zone=r.Zone,Sequence=1,X=a.X,Y=a.Y,Facing=0};var first=n.Step(s,0);Check(first.Action==NavigationAction.Forward&&first.HoldMilliseconds==60);s.Sequence++;s.Y-=.0003;var next=n.Step(s,140);Check(next.Action==NavigationAction.Forward&&next.HoldMilliseconds>60&&next.HoldMilliseconds<=600);Check(p.Calibration.ForwardUnitsPerSecond==.2);});
        Test("mail and corpse navigation share identical command timing and arrival cadence",()=>{var p=FishingFixtures.Plan(true);var r=p.VendorRoute;var mail=QuickServicePaths.RecordedNavigator(r,p.Calibration,false,0,NavigationPurpose.VendorReturn);var ghost=QuickServicePaths.RecordedNavigator(r,p.Calibration,false,0,NavigationPurpose.CorpseRun);for(int i=0;i<8;i++){var point=r.Points[Math.Min(i/3,r.Points.Count-1)];var sample=new NavigationSample{Fresh=true,KnownCore=true,MapId=r.MapId,MapMode=r.MapMode,Zone=r.Zone,Sequence=i,X=point.X,Y=point.Y,Facing=0};var a=mail.Step(sample,i*100);sample.Ghost=true;var b=ghost.Step(sample,i*100);Check(a.Action==b.Action&&a.HoldMilliseconds==b.HoldMilliseconds&&a.TargetIndex==b.TargetIndex);}Check(mail.ForwardPulseLimit==3000);});
        Test("old custom mail timing values are ignored rather than blocking startup",()=>{var s=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<FishingMailSettings>("{\"CruiseHold\":null,\"KeyGap\":{\"Min\":99,\"Max\":0},\"PressDelay\":null}");s.Validate(false,FishingFixtures.Plan().Calibration);});
        Test("mail checkpoint migration uses corpse straight segments and preserves return endpoint",()=>{var p=FishingFixtures.Plan(true);var settings=new FishingMailSettings{Route=p.VendorRoute.Clone()};var cp=FishingMailCheckpoint.Create(settings,new FishingPoint());cp.Phase="Back";cp.Index=1;var expected=QuickServicePaths.StraightSegments(new QuickRoutePlan{Route=settings.Route,Calibration=p.Calibration},settings.Route);FishingMailRecoveryRoute.Prepare(cp,p.Calibration);Check(cp.RecoveryNavigation&&cp.Phase=="Back"&&cp.Route.Points.Count==expected.Points.Count);for(int i=0;i<expected.Points.Count;i++)Check(cp.Route.Points[i].X==expected.Points[i].X&&cp.Route.Points[i].Y==expected.Points[i].Y);});
        Test("mail recording saves every six seconds but endpoint and manual corner bypass interval",()=>{var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;long now=0;var recorder=new FishingRouteRecorder(p.Calibration,f,()=>now){MinimumPointIntervalMs=6000};for(int i=1;i<=5;i++){now=i*1000;f.Sequence++;f.X+=.001;Check(!recorder.Observe(f,false));}now=6000;f.Sequence++;f.X+=.001;Check(recorder.Observe(f,false)&&recorder.Count==2);now=6500;f.Sequence++;f.X+=.001;Check(recorder.Observe(f,true)&&recorder.Count==3);now=7000;f.Sequence++;f.X+=.001;Check(!recorder.Observe(f,false));});
        Test("legacy straight route reduction preserves endpoints and maps return progress",()=>{var r=FishingFixtures.Plan(true).VendorRoute.Clone();r.Points.Clear();for(int i=0;i<12;i++)r.Points.Add(new Waypoint{X=.1+i*.001,Y=.2,Tolerance=.0004});var reduced=FishingMailRouteReduction.Reduce(r,1);Check(reduced.Route.Points.Count==8&&r.Points.Count==12&&reduced.OriginalIndices[0]==0&&reduced.OriginalIndices[7]==11);Check(reduced.MapProgress(12,12,false)==8);int mapped=reduced.MapProgress(3,12,true);Check(reduced.OriginalIndices[7-mapped]<=8);});
        Test("legacy reduction does not remove a right angle or explicit wait",()=>{var r=FishingFixtures.Plan(true).VendorRoute.Clone();r.Points=new List<Waypoint>{new Waypoint{X=.1,Y=.1},new Waypoint{X=.11,Y=.1},new Waypoint{X=.11,Y=.11},new Waypoint{X=.12,Y=.11,WaitMilliseconds=500},new Waypoint{X=.13,Y=.11}};var reduced=FishingMailRouteReduction.Reduce(r,1);Check(reduced.OriginalIndices.Contains(1)&&reduced.OriginalIndices.Contains(2)&&reduced.OriginalIndices.Contains(3));});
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
