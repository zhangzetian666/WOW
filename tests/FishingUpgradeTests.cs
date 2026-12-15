using System;
using System.Collections.Generic;
using System.IO;
using WoWProbe;
class FishingUpgradeTests
{
    static int passed,failed;
    static void Check(bool ok){if(!ok)throw new Exception("Unexpected upgrade behavior");}
    static void Test(string name,Action run){try{run();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e);}}
    sealed class Fake:IInputBackend{public bool Focus=true,Emergency,Fail;public int Downs,Ups;public bool IsTargetForeground(){return Focus;}public bool IsEmergencyPressed(){return Emergency;}public bool IsKeyAlreadyDown(ushort k){return false;}public void KeyDown(ushort k){if(Fail)throw new InvalidOperationException("transport");Downs++;}public void KeyUp(ushort k){Ups++;}}
    static int Main()
    {
        Test("elapsed time resumes across stop and saved reload without counting downtime",()=>{long now=0;string path=Path.GetTempFileName();File.Delete(path);try{var t=new FishingRunTime(path,()=>now);t.Start();now=1000;t.Save();now=2000;t.Stop();now=9000;Check(t.Milliseconds==2000);t.Start();now=10000;t.Stop();var loaded=new FishingRunTime(path,()=>now);Check(loaded.Milliseconds==3000&&!loaded.Counting&&loaded.Display=="00:00:03");}finally{File.Delete(path);}});
        Test("repeated start and checkpoints do not double count; clear waits for next start",()=>{long now=0;var t=new FishingRunTime(null,()=>now);t.Start();now=1000;t.Start();t.Save();now=3000;Check(t.Milliseconds==3000);t.Clear();now=4000;Check(t.Milliseconds==0&&!t.Counting);t.Start();now=5000;Check(t.Milliseconds==1000);});
        Test("invalid elapsed file is rejected without overwriting saved evidence",()=>{string path=Path.GetTempFileName();try{File.WriteAllText(path,"{\"Version\":1,\"ElapsedMilliseconds\":-10}");bool bad=false;try{new FishingRunTime(path,()=>0);}catch(FormatException){bad=true;}Check(bad&&File.ReadAllText(path).Contains("-10"));}finally{File.Delete(path);}});
        Test("timer jumps draw inclusive counts once per activity",()=>{
            long now=0;int choice=0;
            var s=new FishingClientSettings{CatchMovementEnabled=true,TimerJumpMin=1,TimerJumpMax=3};
            var c=new FishingCatchMovement(s,n=>n==3?choice:0,()=>now);
            for(choice=0;choice<3;choice++){
                now=c.NextDue;c.Start(now);Check(c.JumpCount==choice+1);
                for(int i=0;i<choice+3;i++){Check(c.Key(now)==(i==0?65:i==1?68:32));c.Sent(now);now+=1500;}
                Check(c.Finished(now)&&c.Key(now)==0);c.Complete();
            }
        });
        Test("timer movement ignores catches and draws a new deadline after the two jumps",()=>{long now=0;var s=new FishingClientSettings{CatchMovementEnabled=true};var c=new FishingCatchMovement(s,n=>0,()=>now);c.ConfirmCatches(10000);Check(!c.Due&&c.NextDue==600000);now=600000;Check(c.Due);c.Start(now);Check(c.JumpCount==2);Check(c.Key(now)==65);c.Sent(now+1000);Check(c.Key(now+1250)==68);c.Sent(now+2250);Check(c.Key(now+2500)==32);c.Sent(now+2600);Check(c.Key(now+4000)==32);c.Sent(now+4100);Check(c.Finished(now+5500));now+=5500;c.Complete();Check(c.NextDue==now+600000&&!c.Due);});
        Test("A D and both space presses draw separate durations in configured ranges",()=>{int i=0;var s=new FishingClientSettings();var c=new FishingCatchMovement(s,n=>(i++%2==0?0:n-1));int a=c.Hold(65),d=c.Hold(68),j1=c.Hold(32),j2=c.Hold(32);Check(a>=1000&&a<=2000&&d>=1000&&d<=2000&&a!=d&&j1>=80&&j2<=220&&j1!=j2);});
        Test("only digit one casting uses 120 to 350 ms",()=>{
            int i=0;
            var timing=new FishingKeyTiming(new FishingClientSettings(),n=>i++%2==0?0:n-1);
            var c=new FishingCommand{Purpose=FishingPurpose.Cast,Key=49};
            Check(timing.ForFishing(c)==120&&timing.ForFishing(c)==350);
            c.Key=56;
            Check(timing.ForFishing(c)==80&&timing.ForFishing(c)==220);
            c.Purpose=FishingPurpose.Reel;c.Key=70;
            Check(timing.ForFishing(c)==80&&timing.ForFishing(c)==220);
        });
        Test("tap timing varies within bounds and calibrated navigation stays close to its target",()=>{int i=0;var t=new FishingKeyTiming(new FishingClientSettings(),n=>i++%2==0?0:n-1);int a=t.Tap(),b=t.Tap();Check(a==80&&b==220);for(int n=0;n<20;n++){int v=t.Navigation(100);Check(v>=90&&v<=110);Check(t.Navigation(5000)<=5000);}});
        Test("duration audit reports actual interrupted hold instead of planned time",()=>{long now=0;var logs=new List<string>();var raw=new Fake();var b=new FishingAuditedInput(raw,()=>now,logs.Add);b.Plan(70,200);b.KeyDown(70);now=75;b.KeyUp(70);Check(logs.Count==2&&logs[0].Contains("0.200")&&logs[1].Contains("0.075")&&raw.Ups==1);raw.Fail=true;try{b.KeyDown(49);}catch(InvalidOperationException){}Check(logs.Count==2);});
        Test("fishing session uses selected hold and still releases immediately on focus loss",()=>{long now=0;var raw=new Fake();var p=FishingFixtures.Plan();p.Settings.BindingsConfirmed=p.Settings.AudioConfirmed=p.Settings.AutoLootConfirmed=p.Calibration.Confirmed=true;var o=FishingFixtures.Observation(p);var session=new FishingSession(raw,()=>now,()=>{FishingFixtures.Frame(o,now);return o;},null,new InputFailureLatch(),c=>560);session.Start(p);now=5000;session.Tick();Check(session.IsHolding&&raw.Downs==1);now=5300;session.Tick();Check(session.IsHolding);raw.Focus=false;session.Tick();Check(!session.IsActive&&raw.Ups==1);});
        Test("randomized unicode press is released after a wait interruption",()=>{var sent=new List<bool>();var seen=new List<bool>();var sender=new CharacterInputSender(c=>-1,(k,u)=>{},(c,u)=>sent.Add(u),n=>{});bool interrupted=false;try{sender.SendUnicode('鱼',100,n=>{throw new InvalidOperationException("focus lost");},seen.Add);}catch(InvalidOperationException){interrupted=true;}Check(interrupted&&sent.Count==2&&!sent[0]&&sent[1]&&seen.Count==2);});
        Test("new duration settings survive save clone and legacy settings remain loadable",()=>{string p=Path.GetTempFileName();try{var s=new FishingClientSettings();s.MoveHoldRange=new FishingRange(.25,.56);s.KeyHoldRange=new FishingRange(.1,.3);s.Save(p);var c=FishingClientSettings.Load(p);Check(c.MoveHoldRange.Max==.56&&c.KeyHoldRange.Max==.3&&c.MoveOnTimer);c.Clone().MoveMinutes.Min=11;Check(c.MoveMinutes.Min==10);File.WriteAllText(p,"{}");Check(FishingClientSettings.Load(p).KeyHoldRange.Min==.08);}finally{File.Delete(p);}});
        Test("unknown world is logged separately from a confirmed disconnect page",()=>{var logs=new List<string>();var j=new FishingDiagnosticJournal(logs.Add);j.ReadFailed("missing",1000);j.ReadFailed("missing",2000);Check(logs.Count==1&&logs[0].Contains("不等同"));var f=new FishingLoginFrame{Lines=new[]{new QuickScreenText{Text="已从服务器断开（WOW51900319）"},new QuickScreenText{Text="确定"}}};j.Login(f,"Online");j.Login(f,"Online");Check(logs.Count==2&&logs[1].Contains("服务器断线弹窗"));});
        Test("rewritten phrase pack has 1000 short unique plain lines without stock prefaces",()=>{var a=File.ReadAllLines("assets/fishing/chat-phrases.txt");var set=new HashSet<string>(a);Check(a.Length==1000&&set.Count==1000);foreach(var x in a)Check(x.Length<=36&&!x.Contains("顺便聊句")&&!x.Contains("朋友们")&&!x.Contains("/"));});
        Console.WriteLine("Fishing upgrade: "+passed+" passed, "+failed+" failed. Synthetic checks; no game input.");return failed==0?0:1;
    }
}
