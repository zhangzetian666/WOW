using System;
using System.IO;
using System.Drawing;
using WoWProbe;
class FishingClientTests
{
    sealed class NoInput:IInputBackend {public bool IsTargetForeground(){return true;}public bool IsEmergencyPressed(){return false;}public bool IsKeyAlreadyDown(ushort key){return false;}public void KeyDown(ushort key){throw new Exception("Unexpected input");}public void KeyUp(ushort key){throw new Exception("Unexpected input");}}
    static int passed,failed;
    static void Check(bool yes){if(!yes)throw new Exception("Unexpected fishing client behavior");}
    static void Reject(Action action){try{action();}catch(FormatException){return;}throw new Exception("Invalid input accepted");}
    static void Test(string name,Action test){try{test();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.Message);}}
    static FishingClientSettings Settings(){var s=new FishingClientSettings{Fishing=FishingFixtures.Plan(),UseAudio=false};s.VisualRegion=new FishingRegion{X=.3,Y=.3,Width=.1,Height=.1};s.Points.Add(new FishingPoint{X=.1,Y=.1});s.Points.Add(new FishingPoint{X=.2,Y=.1});s.Points.Add(new FishingPoint{X=.2,Y=.2});return s;}
    static QuickScreenText L(string s,int x=10){return new QuickScreenText{Text=s,X=x,Y=10,Width=100,Height=20};}
    static void Sum(byte[] b){int a=0,c=0;for(int i=0;i<126;i++){a=(a+b[i])%255;c=(c+a)%255;}b[126]=(byte)a;b[127]=(byte)c;}
    static int Main()
    {
        Test("slow disk writes do not block caller and keep time snapshots ordered",()=>{
            var entered=new System.Threading.ManualResetEvent(false);var release=new System.Threading.ManualResetEvent(false);var values=new System.Collections.Generic.List<string>();
            var queue=new FishingBackgroundWrites(e=>{throw new Exception("Unexpected write failure",e);});
            queue.Enqueue(()=>{entered.Set();release.WaitOne();});Check(entered.WaitOne(2000));
            long now=0;var time=new FishingRunTime("unused-test-time",()=>now,(path,json)=>queue.Enqueue(()=>values.Add(json)));
            try{time.Start();now=5000;time.Stop();time.Clear();time.Start();now=7000;time.Stop();Check(!queue.Drain().IsCompleted);}
            finally{release.Set();queue.Drain().Wait();entered.Dispose();release.Dispose();}
            Check(values.Count==5&&values[1].Contains("5000")&&values[2].Contains(":0")&&values[4].Contains("2000"));
        });
        Test("ordinary failures and unexpected cancellation retry but explicit stops do not",()=>{
            Check(FishingRetryPolicy.BlockReason(new InvalidOperationException("游戏状态不可读"),false,false,false)==null);
            Check(FishingRetryPolicy.BlockReason(new OperationCanceledException("读取操作取消"),false,false,false)==null);
            Check(FishingRetryPolicy.BlockReason(new FishingExplicitStopException("F12急停"),false,false,false)!=null);
            Check(FishingRetryPolicy.BlockReason(new InvalidOperationException("Emergency stop."),false,false,false)!=null);
            Check(FishingRetryPolicy.BlockReason(null,true,false,false)!=null);
            Check(FishingRetryPolicy.BlockReason(null,false,true,false)!=null);
            Check(FishingRetryPolicy.BlockReason(null,false,false,true)!=null);
            var restart=new FishingRestartSchedule();restart.RequestStart();Check(restart.Ready(0,false,false,true,5));
            Check(!restart.Ready(100,false,true,true,5));Check(!restart.Ready(5099,false,true,true,5));
            Check(restart.Ready(5100,false,true,true,5));restart.Cancel();Check(!restart.Ready(20000,false,true,true,5));
        });
        Test("fishing ignores mouse corner while F12 still stops",()=>{
            foreach(var p in new[]{new Point(0,0),new Point(30,30),new Point(59,59),new Point(100,100),new Point(-1,0)}){
                Check(!WindowsInputBackend.EmergencyRequested(false,p,false));
                Check(WindowsInputBackend.EmergencyRequested(true,p,false));
            }
            Check(WindowsInputBackend.EmergencyRequested(false,new Point(0,0),true));
            Check(!WindowsInputBackend.EmergencyRequested(false,new Point(60,60),true));
        });
        Test("zero slots and old errors do not authorize destruction; new game error does",()=>{
            var gate=new FishingBagFailure();var o=FishingFixtures.Observation(Settings().Fishing).Game;
            o.FreeSlots=0;o.Farm.BagFull=true;o.BagFullEvents=12;
            Check(!gate.Observe(o)&&!gate.Pending);Check(!gate.Observe(o)&&!gate.Pending);
            o.InventoryRevision++;Check(!gate.Observe(o)&&!gate.Pending); // successful stack growth
            o.BagFullEvents++;Check(gate.Observe(o)&&gate.Pending);
            Check(!gate.Observe(o)&&gate.Pending);gate.Handled();Check(!gate.Observe(o)&&!gate.Pending);
            o.BagFullEvents=0;Check(!gate.Observe(o)&&!gate.Pending); // reload
            o.BagFullEvents=1;o.Fresh=false;Check(!gate.Observe(o)&&!gate.Pending);
            o.Fresh=true;o.BagEventsKnown=false;Check(!gate.Observe(o)&&!gate.Pending);
            o.BagEventsKnown=true;o.FreeSlots=3;Check(gate.Observe(o)&&gate.Pending); // errors can occur with special bags
        });
        Test("stop does not wait for a session observation holding its lock",()=>{
            var runtime=new FishingClientRuntime(Settings(),Path.GetTempPath(),x=>{});
            var session=new FishingSession(new NoInput(),()=>0,()=>null,x=>{},new InputFailureLatch());
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            typeof(FishingClientRuntime).GetField("session",flags).SetValue(runtime,session);
            object gate=typeof(FishingSession).GetField("gate",flags).GetValue(session);
            var entered=new System.Threading.ManualResetEvent(false);var release=new System.Threading.ManualResetEvent(false);
            var holder=new System.Threading.Thread(()=>{lock(gate){entered.Set();release.WaitOne();}});holder.Start();entered.WaitOne();
            var done=new System.Threading.ManualResetEvent(false);var stopper=new System.Threading.Thread(()=>{runtime.Stop();done.Set();});
            try{stopper.Start();Check(done.WaitOne(1000));Check(!runtime.Retryable);}
            finally{release.Set();holder.Join();stopper.Join();runtime.Dispose();entered.Dispose();release.Dispose();done.Dispose();}
        });
        Test("capture current replaces points across maps and preserves service and corpse routes",()=>{
            var s=Settings();var f=new FarmObservation{Fresh=true,KnownCore=true,MapId=999,MapMode=1,Zone="new",X=.4,Y=.6,Facing=1.2};
            s.Service.Vendor.Enabled=true;s.Service.Vendor.Points.Add(new Waypoint{X=.1,Y=.2});s.CorpseRoute=new RouteDocument{MapId=42};
            var n=FishingPointList.CaptureCurrent(s,f);Check(n.Points.Count==1&&n.Points[0].X==.4&&n.Points[0].Facing==1.2&&!n.RandomSpots&&n.Fishing.Calibration.MapId==999);
            Check(n.Service.Vendor.Points.Count==1&&!n.Service.Vendor.Enabled&&n.CorpseRoute.MapId==42&&s.Points.Count==3);
            f.PlayerGhost=true;bool rejected=false;try{FishingPointList.CaptureCurrent(s,f);}catch(InvalidOperationException){rejected=true;}Check(rejected&&s.Points.Count==3);
            f.PlayerGhost=false;f.X=Double.NaN;rejected=false;try{FishingPointList.CaptureCurrent(s,f);}catch(InvalidOperationException){rejected=true;}Check(rejected&&s.Points.Count==3);
        });
        Test("single fishing point can save and start without corpse route even when requested",()=>{
            var s=Settings();s.AutoCorpse=true;s.Points.RemoveRange(1,2);s.Validate(false);s.Validate(true);Check(!s.HasUsableCorpseRoute());
            string p=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");try{s.Save(p);var restored=FishingClientSettings.Load(p);restored.Validate(true);Check(restored.AutoCorpse&&restored.CorpseRoute==null&&restored.Points.Count==1);}finally{if(File.Exists(p))File.Delete(p);}
            s.CorpseRoute=new RouteDocument();s.Validate(true);Check(!s.HasUsableCorpseRoute());
        });
        Test("clam options roundtrip and reject invalid keys or nonrandom ranges",()=>{
            var s=Settings();s.ClamKeyEnabled=true;s.ClamKey="F10";s.ClamDelay=new FishingRange(.4,1.3);s.ClamHold=new FishingRange(.09,.18);s.Validate(false);
            var copy=s.Clone();Check(copy.ClamKeyEnabled&&copy.ClamKey=="F10"&&copy.ClamDelay.Max==1.3&&copy.ClamHold.Min==.09);copy.ClamDelay.Min=.5;Check(s.ClamDelay.Min==.4);
            s.ClamKey="F12";Reject(()=>s.Validate(false));s.ClamKey="9";s.ClamDelay.Max=s.ClamDelay.Min;Reject(()=>s.Validate(false));
            var old=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<FishingClientSettings>("{}");Check(!old.ClamKeyEnabled&&old.ClamKey=="9"&&old.ClamHold.Max==.22);
        });
        Test("ordinary chat uses Enter plain text Enter with no slash channel command",()=>{
            var sent=new System.Collections.Generic.List<string>();int reads=0;
            var actions=new FishingChatActions{Open=k=>sent.Add("key:"+k),LocalSay=()=>{reads++;return true;},Type=s=>sent.Add(s),Submit=()=>sent.Add("key:13"),Cancel=()=>sent.Add("cancel")};
            Check(FishingChatExchange.Send("这里鱼挺多",false,false,actions)&&String.Join(",",sent.ToArray())=="key:13,这里鱼挺多,key:13"&&reads==2);
        });
        Test("world or unknown channel closes owned editor without typing or submitting",()=>{
            int opens=0,types=0,sends=0,cancels=0;
            var actions=new FishingChatActions{Open=k=>opens++,LocalSay=()=>false,Type=s=>types++,Submit=()=>sends++,Cancel=()=>cancels++};
            Check(!FishingChatExchange.Send("这里鱼挺多",false,false,actions)&&opens==1&&types==0&&sends==0&&cancels==1);
        });
        Test("channel changes while typing do not send the prepared message",()=>{
            int checks=0,types=0,sends=0,cancels=0;
            var actions=new FishingChatActions{Open=k=>{},LocalSay=()=>++checks==1,Type=s=>types++,Submit=()=>sends++,Cancel=()=>cancels++};
            Check(!FishingChatExchange.Send("这里鱼挺多",false,false,actions)&&types==1&&sends==0&&cancels==1);
        });
        Test("whisper uses R fixed response Enter and no ordinary-channel lookup",()=>{
            var sent=new System.Collections.Generic.List<string>();var replies=new FishingWhisperPolicy();replies.Discard(0);
            var actions=new FishingChatActions{Open=k=>sent.Add("key:"+k),LocalSay=()=>{throw new Exception("Unexpected Say lookup");},Type=s=>sent.Add(s),Submit=()=>sent.Add("key:13"),Cancel=()=>sent.Add("cancel")};
            Check(FishingChatExchange.Send(replies.Pending(1,12),true,false,actions));replies.Sent(1,12);
            Check(String.Join(",",sent.ToArray())=="key:82,这会有个电话，稍等回你,key:13"&&replies.Pending(1,12)==null&&replies.Pending(2,12)=="稍等");
        });
        Test("recipient or input failure aborts a whisper without submitting or advancing its event",()=>{
            int sends=0,cancels=0;var replies=new FishingWhisperPolicy();replies.Discard(4);
            var actions=new FishingChatActions{Open=k=>{},Type=s=>{throw new FishingChatDeferredException("recipient changed");},Submit=()=>sends++,Cancel=()=>cancels++};
            bool rejected=false;try{FishingChatExchange.Send(replies.Pending(5,123),true,false,actions);}catch(FishingChatDeferredException){rejected=true;}
            Check(rejected&&sends==0&&cancels==1&&replies.Pending(5,123)=="这会有个电话，稍等回你");
        });
        Test("ordinary phrase control characters and chat commands are rejected before opening",()=>{
            int opens=0;var actions=new FishingChatActions{Open=k=>opens++};
            foreach(var message in new[]{"你好\n/w 玩家 hi","/s hi","\t你好",""})Reject(()=>FishingChatExchange.Send(message,false,false,actions));Check(opens==0);
        });
        Test("visible local Say prefix excludes world whispers history and ambiguous editors",()=>{
            foreach(var label in new[]{"说：","说 : 这里鱼挺多","[说话]:你好","Say: hi"})Check(FishingChatText.SayEditor(new[]{L(label)})!=null);
            foreach(var label in new[]{"[5.大脚世界]：","发送给玩家：","[玩家]说：你好","[玩家]悄悄地说：你好","世界:你好","Say"})Check(FishingChatText.SayEditor(new[]{L(label)})==null);
            Check(FishingChatText.SayEditor(new[]{L("说："),L("说：",200)})==null);
            Check(FishingChatText.SameEditor(L("说："),L("说：你好"))&&!FishingChatText.SameEditor(L("说："),L("说：",30)));
        });
        Test("default and Camelot addon manifests load the same fishing feedback file",()=>{
            string normal=File.ReadAllText("addon/WoWProbe/WoWProbe.toc"),camelot=File.ReadAllText("addon/WoWProbe/WoWProbe_Camelot.toc");
            Check(normal==camelot&&normal.Contains("0.5.25-fishing")&&normal.Contains("Fishing.lua")&&normal.IndexOf("Fishing.lua")>normal.IndexOf("Operations.lua")&&normal.IndexOf("FishingLoot.lua")>normal.IndexOf("Fishing.lua")&&normal.IndexOf("FishingMail.lua")>normal.IndexOf("FishingLoot.lua")&&normal.IndexOf("FishingFlight.lua")>normal.IndexOf("FishingMail.lua"));
        });
        Test("automatic focus return waits for idle input and never overrides held keys or disabled setting",()=>{
            Check(!FishingFocusRecovery.MayReturn(true,false,true,14999,15));Check(FishingFocusRecovery.MayReturn(true,false,true,15000,15));
            Check(!FishingFocusRecovery.MayReturn(false,false,true,60000,15)&&!FishingFocusRecovery.MayReturn(true,true,true,60000,15)&&!FishingFocusRecovery.MayReturn(true,false,false,60000,15));
            var gate=new FishingFocusRecovery();gate.Suspend();Check(!gate.ResumeReady(20000,true,true,true));Check(gate.ResumeReady(20500,true,true,true));
        });
        Test("idle focus option defaults on for older profiles but retains an explicit off choice",()=>{
            var s=Settings();Check(s.ReturnFocusWhenIdle);s.ReturnFocusWhenIdle=false;Check(!s.Clone().ReturnFocusWhenIdle);string path=Path.GetTempFileName();try{s.Save(path);Check(!FishingClientSettings.Load(path).ReturnFocusWhenIdle);}finally{File.Delete(path);}
        });
        Test("expanded forward calibration survives settings clone and disk roundtrip",()=>{
            foreach(double speed in new[]{.0001,.008,.2,.5,1.0}){var s=Settings();s.Fishing.Calibration.ForwardUnitsPerSecond=speed;s.Service.Calibration=s.Fishing.Calibration.Clone();s.Validate(true);Check(s.Clone().Fishing.Calibration.ForwardUnitsPerSecond==speed);
                string path=Path.GetTempFileName();try{s.Save(path);var copy=FishingClientSettings.Load(path);Check(copy.Fishing.Calibration.ForwardUnitsPerSecond==speed&&copy.Service.Calibration.ForwardUnitsPerSecond==speed);}finally{File.Delete(path);}}
            foreach(double speed in new[]{0,.00001,1.001,Double.NaN,Double.PositiveInfinity}){var cal=Settings().Fishing.Calibration;cal.ForwardUnitsPerSecond=speed;bool rejected=false;try{cal.Validate();}catch(ArgumentException){rejected=true;}Check(rejected);}
            Check(FishingTravelPolicy.ForwardHold(.05,.0015,.5)>FishingTravelPolicy.ForwardHold(.05,.0015,1.0));
        });
        Test("missing optional social feedback permits casting and drops old whispers on recovery",()=>{
            var s=Settings();s.ChatAtLap=s.WhisperReply=true;var gate=new FishingSocialGate();var replies=new FishingWhisperPolicy();Check(!gate.Observe(new FishingSocialObservation(),replies));
            var plan=s.At(s.Points[0]);plan.Settings.BindingsConfirmed=plan.Settings.AutoLootConfirmed=plan.Settings.AudioConfirmed=true;plan.Calibration.Confirmed=true;plan.Settings.CastDelayMinMs=plan.Settings.CastDelayMaxMs=0;
            var engine=new FishingEngine(plan);var o=FishingFixtures.Observation(plan);bool cast=false;for(int i=0;i<10;i++){FishingFixtures.Frame(o,i*200);var command=engine.Step(o,i*200);if(command.Purpose==FishingPurpose.Cast){cast=true;break;}Check(command.Action!=FishingAction.Stop);}Check(cast);
            Check(gate.Observe(new FishingSocialObservation{Known=true,WhisperCount=8,SenderHash=123},replies));Check(replies.Pending(8,123)==null&&replies.Pending(9,123)!=null);
        });
        Test("only typed social loss is recoverable through input guard exception wrapping",()=>{
            Check(FishingSocialUnavailableException.Caused(new InvalidOperationException("guard",new FishingSocialUnavailableException())));
            Check(!FishingSocialUnavailableException.Caused(new InvalidOperationException("Target window lost foreground"))&&!FishingSocialUnavailableException.Caused(new InvalidOperationException("Input failure is latched"))&&!FishingSocialUnavailableException.Caused(new InvalidOperationException("聊天扩展反馈暂不可读")));
        });
        Test("whisper outage skips message backlog without suppressing ordinary lap chat",()=>{
            var gate=new FishingSocialGate();var replies=new FishingWhisperPolicy();var laps=new FishingLapChatGate();
            gate.Observe(new FishingSocialObservation{Known=true,WhisperCount=1},replies);replies.Sent(2,123);laps.Handled(1);
            gate.Observe(null,replies);Check(!gate.Available&&laps.Due(true,2));laps.Handled(2);Check(!laps.Due(true,2));
            gate.Observe(new FishingSocialObservation{Known=true,WhisperCount=7},replies);Check(replies.Pending(7,123)==null&&replies.Pending(8,123)=="稍等"&&laps.Due(true,3));
            gate.Observe(new FishingSocialObservation{Known=true,WhisperCount=8},replies);Check(replies.Pending(8,456)!=null&&!laps.Due(false,3));
        });
        Test("all active cast stages block auxiliary actions including held keys",()=>{foreach(var phase in new[]{"WaitBite","ReelDelay","WaitLoot","Vendor","Stopped"})Check(!FishingCycleBoundary.IsIdle(phase,false));foreach(var phase in new[]{"Ready","PreCast","RecastDelay","RestoreFacing"}){Check(FishingCycleBoundary.IsIdle(phase,false));Check(!FishingCycleBoundary.IsIdle(phase,true));}Check(FishingCycleBoundary.IsIdle(null,false));});
        Test("new profile defaults stay ten minutes with independently optional social features",()=>{var s=new FishingClientSettings();Check(s.StayMinutes==10&&s.RandomSpots&&!s.ChatAtLap&&!s.WhisperReply&&!s.TimedSessions);});
        Test("profile roundtrip preserves points ranges and visual area",()=>{var s=Settings();s.TimedSessions=true;s.WhisperReply=true;s.CastDelay=new FishingRange(.34,.87);string path=Path.GetTempFileName();try{s.Save(path);var copy=FishingClientSettings.Load(path);copy.Validate(true);Check(copy.Points.Count==3&&copy.CastDelay.Min==.34&&copy.WhisperReply&&copy.VisualRegion.Width==.1);copy.Points[0].X=.9;Check(s.Points[0].X==.1);}finally{File.Delete(path);}});
        Test("invalid ranges null ranges and missing visual selection are rejected",()=>{var s=Settings();s.ReelDelay.Max=1.1;Reject(()=>s.Validate(true));s.ReelDelay=new FishingRange(.8,.1);Reject(()=>s.Validate(true));s.ReelDelay=null;Reject(()=>s.Validate(false));s=Settings();s.VisualRegion=new FishingRegion();Reject(()=>s.Validate(true));});
        Test("startup joins a shoreline edge and uses the shared vertex",()=>{var s=Settings();var picker=new FishingSpotPicker(s,n=>n/2);var target=picker.Next();var r=picker.Travel(new FarmObservation{X=.2,Y=.17},target,-1);Check(r.Points.Count==4);Check(r.Points[1].X==.2&&r.Points[1].Y==.2);Check(r.Points[2].X==.1&&r.Points[2].Y==.1);Check(r.Points[3].X==target.X);});
        Test("adjacent segment change passes the shared vertex rather than crossing water",()=>{var s=Settings();var picker=new FishingSpotPicker(s,n=>n/2);var a=picker.Next();var b=picker.Next();var r=picker.Travel(new FarmObservation{X=a.X,Y=a.Y},b,0);Check(r.Points.Count==3&&r.Points[1].X==.2&&r.Points[1].Y==.1);});
        Test("unrelated OK buttons and incomplete login pages are not login evidence",()=>{Check(!FishingLoginScreen.Login(new[]{L("登录")}));Check(!FishingLoginScreen.Disconnected(new[]{L("确定")}));Check(FishingLoginScreen.Login(new[]{L("Account"),L("Password"),L("Log In")}));Check(FishingLoginScreen.Disconnected(new[]{L("您已断开连接"),L("确定")}));Check(FishingLoginScreen.Find(new[]{L("确定"),L("确定",100)},"确定")==null);Check(!FishingLoginScreen.Same(L("确定"),L("确定",90)));});
        Test("actual Lua WF1 packet decodes with sender and active reply target",()=>{var b=File.ReadAllBytes("test-output/lua-fishing-packet.bin");var s=FishingSocialObservation.Decode(b,b[4]+256*b[5]);Check(s.Known&&s.WhisperCount==2&&s.SenderHash!=0&&s.Whisper&&s.ReplyTargetHash==s.SenderHash&&s.BagsKnown&&s.BagsOpen);Reject(()=>FishingSocialObservation.Decode(b,(b[4]+256*b[5]+1)%65536));b[50]=1;Reject(()=>FishingSocialObservation.Decode(b,b[4]+256*b[5]));Sum(b);Reject(()=>FishingSocialObservation.Decode(b,b[4]+256*b[5]));});
        Test("one thousand short unique phrases load and consecutive draws differ",()=>{var p=new FishingPhrases("assets/fishing/chat-phrases.txt",n=>0);var a=p.Next();Check(a.Length>0&&p.Next()!=a);});
        Test("recording keeps moving samples and accepts a stationary finish after UI delay",()=>{long now=0;var plan=FishingFixtures.Plan();var f=FishingFixtures.Observation(plan).Game.Farm;var recorder=new FishingRouteRecorder(plan.Calibration,f,()=>now);now=500;f.Sequence++;f.X+=.001;recorder.Observe(f,false);now=5000;recorder.Observe(f,true);Check(recorder.Finish().Count==2);});
        Test("recording rejects teleport while preserving recorded points",()=>{long now=0;var plan=FishingFixtures.Plan();var f=FishingFixtures.Observation(plan).Game.Farm;var recorder=new FishingRouteRecorder(plan.Calibration,f,()=>now);now=100;f.X+=.2;bool rejected=false;try{recorder.Observe(f,true);}catch(InvalidOperationException){rejected=true;}Check(rejected&&recorder.Count==1);});
        Test("short read interruptions recover moving samples instead of permanently latching after three seconds",()=>{long now=0;var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);now=3400;f.Sequence++;f.X+=.003;Check(r.Observe(f,false));now=12500;f.Sequence++;f.X+=.004;Check(r.Observe(f,false));now=13000;f.Sequence++;f.X+=.001;Check(r.Observe(f,true)&&r.Finish().Count==4);});
        Test("a long stationary handoff finishes without rejecting the existing route",()=>{long now=0;var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);now=500;f.Sequence++;f.X+=.001;r.Observe(f,false);now=120000;f.Sequence++;r.Observe(f,true);Check(r.Finish().Count==2);});
        Test("endpoint read failure ends into a recoverable draft without fabricating coordinates",()=>{long now=0;var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);now=500;f.Sequence++;f.X+=.001;r.Observe(f,false);string path=Path.GetTempFileName();try{var result=FishingRecordingFinalizer.Finish(r,()=>{throw new InvalidOperationException("missing grid");},path);Check(!result.Complete&&result.Points.Count==2&&result.Message.Contains("missing grid"));var saved=FishingRecordingDraft.Load(path);Check(saved.Points.Count==2&&saved.LastX==f.X);}finally{File.Delete(path);}});
        Test("genuinely missing long section saves draft and reports exact recovery coordinates",()=>{long now=0;var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);now=500;f.Sequence++;f.X+=.001;r.Observe(f,false);double last=f.X;now=30000;f.Sequence++;f.X+=.01;string path=Path.GetTempFileName();try{var result=FishingRecordingFinalizer.Finish(r,()=>f,path);var saved=FishingRecordingDraft.Load(path);Check(!result.Complete&&saved.LastX==last&&saved.Points.Count==2&&result.Message.Contains(r.Location));}finally{File.Delete(path);}});
        Test("draft resumes at saved endpoint and can finish after recording more points",()=>{long now=0;var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);now=500;f.Sequence++;f.X+=.001;r.Observe(f,false);var saved=r.Draft();var resumed=FishingRouteRecorder.Resume(saved,f,()=>now);now=1000;f.Sequence++;f.Y+=.001;resumed.Observe(f,true);Check(resumed.Finish().Count==3&&saved.Points.Count==2);bool blocked=false;f.X+=.1;try{FishingRouteRecorder.Resume(saved,f);}catch(InvalidOperationException){blocked=true;}Check(blocked);});
        Test("cross-map endpoint is saved only as incomplete draft",()=>{long now=0;var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);now=500;f.Sequence++;f.X+=.001;r.Observe(f,false);f.MapId++;string path=Path.GetTempFileName();try{var result=FishingRecordingFinalizer.Finish(r,()=>f,path);Check(!result.Complete&&FishingRecordingDraft.Load(path).Map.MapId==p.Calibration.MapId);}finally{File.Delete(path);}});
        Test("valid finish creates an independent service route with the exact observed endpoint",()=>{long now=0;var p=FishingFixtures.Plan();p.Calibration.Confirmed=true;var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);now=500;f.Sequence++;f.X+=.001;r.Observe(f,false);now=700;f.Sequence++;f.X+=.000001;string path=Path.GetTempFileName();try{var done=FishingRecordingFinalizer.Finish(r,()=>f,path);var original=new QuickRoutePlan();var service=FishingRecordingFinalizer.Service(original,p.Calibration,done.Points,f,"商人",true);service.Validate(true);Check(done.Complete&&service.Vendor.X==f.X&&service.Repair.X==f.X&&original.Vendor.Points.Count==0);}finally{File.Delete(path);}});
        Test("one-point finish persists a draft instead of trapping the finish operation",()=>{var p=FishingFixtures.Plan();var f=FishingFixtures.Observation(p).Game.Farm;var r=new FishingRouteRecorder(p.Calibration,f,()=>0);string path=Path.GetTempFileName();try{var result=FishingRecordingFinalizer.Finish(r,()=>f,path);Check(!result.Complete&&FishingRecordingDraft.Load(path).Points.Count==1);}finally{File.Delete(path);}});
        Test("water selection accepts either drag direction and survives settings roundtrip",()=>{var a=FishingRegion.FromSelection(new Point(100,60),new Point(300,180),new Size(1000,600));var b=FishingRegion.FromSelection(new Point(300,180),new Point(100,60),new Size(1000,600));Check(a.Valid&&a.X==b.X&&a.Y==b.Y&&a.Width==.2&&a.Height==.2);var s=Settings();s.VisualRegion=a;string path=Path.GetTempFileName();try{s.Save(path);var loaded=FishingClientSettings.Load(path);Check(loaded.VisualRegion.Valid&&loaded.VisualRegion.X==.1);}finally{File.Delete(path);}});
        Test("a picture without a drag and a tiny click do not count as a saved water selection",()=>{Check(!new FishingRegion().Valid);Check(!FishingRegion.FromSelection(new Point(100,100),new Point(100,100),new Size(1000,600)).Valid);Check(!FishingRegion.FromSelection(new Point(100,100),new Point(102,102),new Size(1000,600)).Valid);});
        Test("water selection clips out-of-window drags and editing clones preserves original on cancel",()=>{var original=FishingRegion.FromSelection(new Point(-20,-30),new Point(1200,800),new Size(1000,600));Check(original.Valid&&original.Width==1&&original.Height==1);var copy=original.Clone();copy.Width=.2;Check(original.Width==1);Check(!FishingRegion.FromSelection(new Point(1,1),new Point(2,2),new Size(0,0)).Valid);});
        Test("manual route recording tolerates movement faster than automatic navigation calibration",()=>{long now=0;var p=FishingFixtures.Plan();p.Calibration.AxisScale=1.5;p.Calibration.ForwardUnitsPerSecond=.008;var f=FishingFixtures.Observation(p).Game.Farm;f.X=.48910;f.Y=.12564;var r=new FishingRouteRecorder(p.Calibration,f,()=>now);foreach(var xy in new[]{new[]{.49788,.12154},new[]{.50446,.11844},new[]{.51109,.11533},new[]{.51767,.11223},new[]{.52385,.10945},new[]{.52902,.11478},new[]{.53018,.12413},new[]{.53070,.13265}}){now+=400;f.Sequence++;f.X=xy[0];f.Y=xy[1];Check(r.Observe(f,false));}Check(r.Finish().Count==9);});
        Test("clock exit accepts 24 hour colon or space and rejects invalid values",()=>{Check(FishingExitSchedule.Parse("8 20")==new TimeSpan(8,20,0));Check(FishingExitSchedule.Parse("08:30")==new TimeSpan(8,30,0));Reject(()=>FishingExitSchedule.Parse("24:00"));Reject(()=>FishingExitSchedule.Parse("08:60"));Reject(()=>FishingExitSchedule.Parse("8"));});
        Test("clock exit chooses once within upcoming window and preserves its deadline",()=>{int draws=0;var c=new FishingExitSchedule("08:20","08:30",new DateTime(2026,12,5,7,0,0),n=>{draws++;return n-1;});Check(c.At==new DateTime(2026,12,5,8,30,0)&&draws==1);Check(!c.Due(c.At.AddSeconds(-1))&&c.Due(c.At));Check(draws==1);c.Handled=true;Check(!c.Due(c.At.AddDays(1)));});
        Test("expired clock window schedules tomorrow and active window never picks past",()=>{var c=new FishingExitSchedule("08:20","08:30",new DateTime(2026,12,5,9,0,0),n=>0);Check(c.At==new DateTime(2026,12,6,8,20,0));c=new FishingExitSchedule("08:20","08:30",new DateTime(2026,12,5,8,25,0),n=>0);Check(c.At==new DateTime(2026,12,5,8,25,0));});
        Test("clock exit handles overnight ranges on both sides of midnight",()=>{var c=new FishingExitSchedule("23:50","00:10",new DateTime(2026,12,5,23,55,0),n=>n-1);Check(c.At==new DateTime(2026,12,6,0,10,0));c=new FishingExitSchedule("23:50","00:10",new DateTime(2026,12,6,0,5,0),n=>0);Check(c.At==new DateTime(2026,12,6,0,5,0));});
        Test("clock exit button cannot confuse logout with exit or accept isolated text",()=>{Check(FishingNativeHost.ExitButton(new[]{L("登出"),L("返回游戏")})==null);Check(FishingNativeHost.ExitButton(new[]{L("退出游戏")})==null);Check(FishingNativeHost.ExitButton(new[]{L("退出游戏"),L("返回游戏")})!=null);});
        Test("clock exit settings survive clone and remain disabled for old profiles",()=>{var s=Settings();Check(!s.ClockExitEnabled);s.ClockExitEnabled=true;s.ClockExitFrom="8 20";s.ClockExitTo="8 30";var c=s.Clone();Check(c.ClockExitEnabled&&c.ClockExitFrom=="8 20"&&c.ClockExitTo=="8 30");});
        Test("destruction is opt in and settings persist",()=>{var s=Settings();Check(!s.DestroyWhenFull&&s.DestroyFreeSlots==2);s.DestroyWhenFull=true;s.DestroyItemName="新鲜的红腮鱼";s.DestroyFreeSlots=3;s.DestroyRightDrag=false;var c=s.Clone();Check(c.DestroyWhenFull&&c.DestroyFreeSlots==3&&!c.DestroyRightDrag&&c.DestroyItemName==s.DestroyItemName);c.DestroyFreeSlots=0;Reject(()=>c.Validate(false));c.DestroyFreeSlots=2;c.DestroyItemName=" ";Reject(()=>c.Validate(false));});
        Test("destroy dialog requires exact name context and two buttons",()=>{
            var yes=L("是");var no=L("否",130);Check(FishingDestroyPolicy.Confirm(new[]{L("你确定要摧毁[新鲜的红腮鱼]吗？"),yes,no},"新鲜的红腮鱼")==yes);
            Check(FishingDestroyPolicy.Confirm(new[]{L("你确定要摧毁新鲜的红腮鱼油吗？"),yes,no},"新鲜的红腮鱼")==null);
            Check(FishingDestroyPolicy.Confirm(new[]{L("新鲜的红腮鱼"),yes,no},"新鲜的红腮鱼")==null);
            Check(FishingDestroyPolicy.Confirm(new[]{L("你确定要摧毁新鲜的红腮鱼吗？"),yes},"新鲜的红腮鱼")==null);
        });
        Test("drop click requires held item and known absent dialog and never double clicks existing dialog",()=>{var o=new OperationObservation{Fresh=true,CursorKnown=true,CursorEmpty=false,ConfirmationKnown=true,ConfirmationVisible=false};Check(FishingDestroyPolicy.NeedsDropClick(o));o.ConfirmationVisible=true;Check(!FishingDestroyPolicy.NeedsDropClick(o));o.ConfirmationVisible=false;o.CursorEmpty=true;Check(!FishingDestroyPolicy.NeedsDropClick(o));o.CursorEmpty=false;o.ConfirmationKnown=false;Check(!FishingDestroyPolicy.NeedsDropClick(o));});
        Test("destroy identity refuses locked quest unknown or wrong items",()=>{var i=new InventoryItem{Known=true,ItemId=13758,Count=20,Fingerprint=123,RectangleKnown=true,Region=new Rectangle(100,100,30,30),QuestKnown=true};Check(FishingDestroyPolicy.Candidate(i,13758));i.Locked=true;Check(!FishingDestroyPolicy.Candidate(i,13758));i.Locked=false;i.Quest=true;Check(!FishingDestroyPolicy.Candidate(i,13758));i.Quest=false;Check(!FishingDestroyPolicy.Candidate(i,999));i.RectangleKnown=false;Check(!FishingDestroyPolicy.Candidate(i,13758));});
        Test("destroy proof needs original slot empty capacity revision and clear cursor",()=>{
            var a=new OperationObservation{InventoryRevision=1,FreeSlots=0,LayoutToken=9,Item=new InventoryItem{Bag=0,Slot=1}};
            var b=new OperationObservation{Fresh=true,InventoryKnown=true,FreeSlotsKnown=true,InventoryRevision=2,FreeSlots=1,LayoutToken=9,CursorKnown=true,CursorEmpty=true,ConfirmationKnown=true,BagSizes=new byte[]{1,0,0,0,0}};
            Check(FishingDestroyPolicy.Removed(a,b));b.CursorEmpty=false;Check(!FishingDestroyPolicy.Removed(a,b));b.CursorEmpty=true;b.ConfirmationVisible=true;Check(!FishingDestroyPolicy.Removed(a,b));b.ConfirmationVisible=false;b.Occupancy[0]=1;Check(!FishingDestroyPolicy.Removed(a,b));b.Occupancy[0]=0;b.FreeSlots=0;Check(!FishingDestroyPolicy.Removed(a,b));
        });
        Test("historical start selects an exact saved point even with random spots enabled",()=>{var s=Settings();s.RandomSpots=true;s.CaptureSpotOnStart=false;var picker=new FishingSpotPicker(s);var chosen=picker.Start(new FarmObservation{X=.201,Y=.201});Check(picker.Segment==2&&chosen.X==.2&&chosen.Y==.2&&picker.CompletedLaps==0);Check(s.Points.Count==3);});
        Test("disabled random fishing chooses the nearest saved point instead of forcing point A",()=>{var s=Settings();s.RandomSpots=false;var picker=new FishingSpotPicker(s);var chosen=picker.Start(new FarmObservation{X=.201,Y=.201});Check(picker.Segment==2&&chosen.X==s.Points[2].X&&chosen.Y==s.Points[2].Y&&picker.CompletedLaps==0);});
        Test("fast movement converges at the saved point then restores facing and reaches cast",()=>{
            foreach(double actualSpeed in new[]{.032,.064}){
                var s=Settings();s.RandomSpots=false;s.Fishing.Calibration.Confirmed=true;s.Fishing.Calibration.FacingSign=-1;s.Fishing.Calibration.ForwardUnitsPerSecond=.008;s.Fishing.Calibration.TurnRadiansPerSecond=5.85;s.Points[0].Facing=2.88;
                var from=new FarmObservation{X=.095,Y=.112};var picker=new FishingSpotPicker(s);var point=picker.Start(from);var route=picker.Travel(from,point,-1);var nav=new Navigator(route,s.Fishing.Calibration,false,false,1,NavigationPurpose.VendorReturn);
                var cal=s.Fishing.Calibration;var sample=new NavigationSample{Fresh=true,KnownCore=true,MapId=cal.MapId,MapMode=cal.MapMode,Zone=cal.Zone,X=from.X,Y=from.Y};long time=0;bool arrived=false;
                for(int i=0;i<400;i++){sample.Sequence++;var n=nav.Step(sample,time);if(n.Action==NavigationAction.Completed){arrived=true;break;}Check(n.Action!=NavigationAction.Stop);
                    var target=route.Points[n.TargetIndex];double compass=NavigationMath.Normalize(cal.FacingSign*sample.Facing+cal.FacingOffset);
                    if(n.Action==NavigationAction.Forward){n.HoldMilliseconds=FishingTravelPolicy.ForwardHold(NavigationMath.Distance(target.X-sample.X,target.Y-sample.Y,cal.AxisScale),target.Tolerance,.008);double distance=actualSpeed*n.HoldMilliseconds/1000;sample.X+=Math.Sin(compass)*distance/cal.AxisScale;sample.Y-=Math.Cos(compass)*distance;}
                    else if(n.Action==NavigationAction.TurnLeft||n.Action==NavigationAction.TurnRight){double bearing=Math.Atan2((target.X-sample.X)*cal.AxisScale,-(target.Y-sample.Y));n.HoldMilliseconds=FishingTravelPolicy.FacingHold(NavigationMath.Normalize(bearing-compass),5.85);compass+=(n.Action==NavigationAction.TurnRight?1:-1)*6.28*n.HoldMilliseconds/1000;sample.Facing=NavigationMath.PositiveAngle(cal.FacingSign*(compass-cal.FacingOffset));}
                    time+=n.HoldMilliseconds+100;
                }
                if(!arrived)throw new Exception("Did not converge: "+sample.X+","+sample.Y+" "+nav.LastReason);var plan=s.At(point);plan.Settings.CastDelayMinMs=plan.Settings.CastDelayMaxMs=0;var engine=new FishingEngine(plan);var o=FishingFixtures.Observation(plan);o.Game.Farm.X=sample.X;o.Game.Farm.Y=sample.Y;o.Game.Farm.Facing=sample.Facing;bool cast=false;
                for(int i=0;i<100;i++){long now=time+i*200;FishingFixtures.Frame(o,now);var cmd=engine.Step(o,now);if(cmd.Action==FishingAction.Stop)throw new Exception(cmd.Reason);if(cmd.Purpose==FishingPurpose.Cast){cast=true;break;}if(cmd.Purpose==FishingPurpose.RestoreFacing){double direction=cmd.Key==plan.Movement.TurnRight?-1:1;o.Game.Farm.Facing=NavigationMath.PositiveAngle(o.Game.Farm.Facing+direction*6.28*cmd.HoldMilliseconds/1000);}}
                Check(cast&&engine.Casts==1);
            }
        });
        Test("focus recovery waits for stable foreground released modifiers and closed chat",()=>{
            var gate=new FishingFocusRecovery();gate.Suspend();Check(!gate.ResumeReady(1000,false,true,true));Check(!gate.ResumeReady(2000,true,false,true));Check(!gate.ResumeReady(3000,true,true,false));
            Check(!gate.ResumeReady(4000,true,true,true));Check(!gate.ResumeReady(4499,true,true,true));Check(gate.ResumeReady(4500,true,true,true)&&!gate.Waiting);
        });
        Test("another focus interruption resets the resume countdown",()=>{
            var gate=new FishingFocusRecovery();gate.Suspend();Check(!gate.ResumeReady(0,true,true,true));Check(!gate.ResumeReady(400,false,true,true));Check(!gate.ResumeReady(500,true,true,true));Check(!gate.ResumeReady(999,true,true,true));Check(gate.ResumeReady(1000,true,true,true));
        });
        Test("only explicit focus and modifier interruptions may recover automatically",()=>{
            foreach(var reason in new[]{"Target window lost foreground.","Target window lost foreground during CLI operation.","Target window lost foreground during CLI checks.","A user-held modifier stopped fishing.","等待用户松开修饰键。"})Check(FishingFocusRecovery.Transient(reason));
            foreach(var reason in new[]{"Emergency stop.","用户停止钓鱼。","Fishing key release failed.","Fishing input destination or emergency state changed.","CLI observations are unavailable, unknown or stale.","当前地图与保存钓点不同。"})Check(!FishingFocusRecovery.Transient(reason));
        });
        Test("bag and periodic key features do not require WF1 social feedback",()=>{
            var s=Settings();s.PeekBags=s.TimedKeyEnabled=true;s.Validate(true);Check(!s.RequiresSocialFeedback());s.ChatAtLap=true;Check(!s.RequiresSocialFeedback());s.ChatAtLap=false;s.WhisperReply=true;Check(s.RequiresSocialFeedback());
        });
        Test("timed key settings survive save import and cloning with legacy defaults",()=>{
            var s=Settings();Check(!s.TimedKeyEnabled&&s.TimedKey==8&&s.KeyMinutes.Min==10&&s.KeyMinutes.Max==15);s.TimedKeyEnabled=true;s.TimedKey=0;s.KeyMinutes=new FishingRange(11,14);string path=Path.GetTempFileName();
            try{s.Save(path);var loaded=FishingClientSettings.Load(path);Check(loaded.TimedKeyEnabled&&loaded.TimedKey==0&&loaded.KeyMinutes.Min==11&&loaded.KeyMinutes.Max==14);var copy=loaded.Clone();copy.KeyMinutes.Min=12;Check(loaded.KeyMinutes.Min==11);
                var json=File.ReadAllText(path);json=System.Text.RegularExpressions.Regex.Replace(json,",?\"TimedKeyEnabled\":true","");json=System.Text.RegularExpressions.Regex.Replace(json,",?\"TimedKey\":0","");json=System.Text.RegularExpressions.Regex.Replace(json,",?\"KeyMinutes\":\\{[^}]*\\}","");File.WriteAllText(path,json);var legacy=FishingClientSettings.Load(path);Check(!legacy.TimedKeyEnabled&&legacy.TimedKey==8&&legacy.KeyMinutes.Min==10);
            }finally{File.Delete(path);}
        });
        Test("invalid timed key or interval cannot be started",()=>{
            var s=Settings();s.TimedKey=12;Reject(()=>s.Validate(true));s=Settings();s.KeyMinutes=new FishingRange(15,10);Reject(()=>s.Validate(true));s=Settings();s.KeyMinutes=null;Reject(()=>s.Validate(false));
        });
        Test("each random segment faces its saved interpolated water direction before casting",()=>{
            foreach(double sign in new[]{-1.0,1.0}){var s=Settings();s.Fishing.Calibration.FacingSign=sign;s.Points[0].Facing=6.22;s.Points[1].Facing=.08;s.Points[2].Facing=.4;var picker=new FishingSpotPicker(s,n=>n/2);
                for(int segment=0;segment<3;segment++){var target=picker.Next();var f=new FarmObservation{Facing=NavigationMath.PositiveAngle(target.Facing+2.8),X=target.X,Y=target.Y};bool done=false;
                    for(int i=0;i<70;i++){var c=FishingArrivalFacing.Next(f,target,s.Fishing.Calibration,s.Fishing.Movement);if(c.Action==FishingAction.None){done=true;break;}Check(c.Key==s.Fishing.Movement.TurnRight||c.Key==s.Fishing.Movement.TurnLeft);f.Facing=NavigationMath.PositiveAngle(f.Facing+sign*(c.Key==s.Fishing.Movement.TurnRight?1:-1)*6.28*c.HoldMilliseconds/1000.0);}
                    Check(done&&Math.Abs(NavigationMath.Normalize(target.Facing-f.Facing))<=.10&&f.X==target.X&&f.Y==target.Y);
                    var plan=s.At(target);plan.Settings.CastDelayMinMs=plan.Settings.CastDelayMaxMs=0;var o=FishingFixtures.Observation(plan);o.Game.Farm.Facing=f.Facing;Check(new FishingEngine(plan).Step(o,0).Purpose==FishingPurpose.Cast);
                }
            }
        });
        Test("matched real packet merge preserves WP1 loot state through WO4 application and cloning",()=>{
            var combat=CombatPacket.Decode(File.ReadAllBytes("test-output/lua-operations-combat.bin"));var ops=OperationsPacket.Decode(File.ReadAllBytes("test-output/lua-operations-packet.bin"));
            for(int state=0;state<3;state++){var core=File.ReadAllBytes("test-output/lua-operations-core.bin");core[125]=(byte)((core[125]&~64)|(state==0?0:64));core[6]=(byte)((core[6]&~64)|(state==2?64:0));Sum(core);
                var merged=OperationObservation.FromPackets(ProbePacket.Decode(core),combat,ops,true);Check(merged.Fresh&&merged.LootWindowKnown==(state!=0)&&merged.LootWindowOpen==(state==2));ops.ApplyTo(merged);var copy=merged.Clone();Check(copy.LootWindowKnown==(state!=0)&&copy.LootWindowOpen==(state==2));
            }
        });
        Test("decoded closed loot state permits empty reel recast without inventing a catch",()=>{
            var core=File.ReadAllBytes("test-output/lua-operations-core.bin");core[125]|=64;core[6]=(byte)(core[6]&~64);Sum(core);var merged=OperationObservation.FromPackets(ProbePacket.Decode(core),CombatPacket.Decode(File.ReadAllBytes("test-output/lua-operations-combat.bin")),OperationsPacket.Decode(File.ReadAllBytes("test-output/lua-operations-packet.bin")),true);
            var p=FishingFixtures.Plan();var o=FishingFixtures.Observation(p);o.Game.LootWindowKnown=merged.LootWindowKnown;o.Game.LootWindowOpen=merged.LootWindowOpen;var e=new FishingEngine(p);e.Step(o,0);
            FishingFixtures.Frame(o,1000);o.Game.Farm.Channeling=true;o.LastBiteAtMs=1000;o.BiteConfidence=.95;e.Step(o,1000);FishingFixtures.Frame(o,1200);o.Game.Farm.Channeling=false;e.Step(o,1200);FishingFixtures.Frame(o,1700);e.Step(o,1700);FishingFixtures.Frame(o,1800);Check(e.Step(o,1800).Purpose==FishingPurpose.Cast&&e.Casts==2&&e.ConfirmedCatches==0);
        });
        Test("legacy single stay duration imports as equal bounds and new ranges and retry settings roundtrip",()=>{
            var s=Settings();s.StayMinutes=12.5;Check(s.StayInterval().Min==12.5&&s.StayInterval().Max==12.5&&!s.AutoRetry&&s.RetrySeconds==30);s.StayRange=new FishingRange(10,15);s.AutoRetry=true;s.RetrySeconds=47;string path=Path.GetTempFileName();
            try{s.Save(path);var loaded=FishingClientSettings.Load(path);Check(loaded.StayInterval().Min==10&&loaded.StayInterval().Max==15&&loaded.AutoRetry&&loaded.RetrySeconds==47);var copy=loaded.Clone();copy.StayRange.Min=11;Check(loaded.StayRange.Min==10);}finally{File.Delete(path);}
        });
        Test("invalid stay bounds or restart delay cannot start",()=>{var s=Settings();s.StayRange=new FishingRange(15,10);Reject(()=>s.Validate(false));s=Settings();s.RetrySeconds=0;Reject(()=>s.Validate(false));s.RetrySeconds=3601;Reject(()=>s.Validate(false));});
        Test("custom bag open seconds save and import while old profiles default to three seconds",()=>{
            var s=Settings();Check(s.BagOpenSeconds==3);s.BagOpenSeconds=7.5;string path=Path.GetTempFileName();try{s.Save(path);Check(FishingClientSettings.Load(path).BagOpenSeconds==7.5);var json=System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path),",?\"BagOpenSeconds\":7\\.5","");File.WriteAllText(path,json);Check(FishingClientSettings.Load(path).BagOpenSeconds==3);}finally{File.Delete(path);}s.BagOpenSeconds=0;Reject(()=>s.Validate(false));s.BagOpenSeconds=Double.NaN;Reject(()=>s.Validate(false));
        });
        Console.WriteLine("Fishing client: "+passed+" passed, "+failed+" failed. Pure/synthetic checks; no game input.");return failed==0?0:1;
    }
}
