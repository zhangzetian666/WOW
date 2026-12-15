using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
namespace WoWProbe
{
    public sealed partial class FishingClientRuntime:IDisposable
    {
        readonly bool testFlight;readonly FishingClientSettings settings;readonly Action<string> log;readonly Stopwatch clock=Stopwatch.StartNew();readonly string directory;
        readonly object cacheGate=new object();FishingObservation cached;volatile bool stopping;Thread worker;
        readonly FishingFocusRecovery focusRecovery=new FishingFocusRecovery();long lastLootNotice=-10000;
        readonly FishingExitSchedule exitSchedule;bool exiting;
        readonly FishingAuxiliaryCycle bagPeek=new FishingAuxiliaryCycle();
        readonly FishingAuxiliaryCycle auxiliary=new FishingAuxiliaryCycle();FishingPeriodicKeyClock periodicKey;
        readonly FishingDiagnosticJournal journal;readonly FishingCatchMovement catchMovement;FishingEnvironment environment=new FishingEnvironment();long nextEnvironment,environmentAt=-10000,lastUnknown=-100000;bool moveHadInput;
        FishingLootJournal lootJournal;readonly FishingClamAction clamAction;
        readonly FishingStayClock stay=new FishingStayClock();readonly InputFailureLatch fishingSafety=new InputFailureLatch();bool focusOnStart=true;
        QuickRecovery recovery;FishingDeathCheckpoint death;string DeathPath{get{return Path.Combine(directory,"fishing-death-checkpoint.json");}}
        FishingNativeHost host;FishingSession session;FishingSoundDetector sound;FishingSplashDetector splash;WindowsFishingAudioCapture audio;
        readonly object recordingGate=new object();FishingAudioRecording recording;
        public void StartAudioRecording()
        {
            lock(recordingGate){
                if(!Running||stopping||audio==null||!audio.Running)throw new InvalidOperationException("请先启用声音识别并开始钓鱼，待游戏声音回采就绪后录音。");
                if(recording!=null&&recording.Active)throw new InvalidOperationException("正在录音，最多60秒后自动结束。");
                recording=new FishingAudioRecording(Path.Combine(directory,"audio-diagnostics"),clock.ElapsedMilliseconds,host.Window.ProcessId,log);
                log("诊断录音开始：最多60秒，仅游戏进程；文件="+recording.WavePath);
            }
        }
        public void StopAudioRecording(){lock(recordingGate){if(recording!=null)recording.Dispose();}}
        FishingActivityClock activity;FishingSpotPicker picker;FishingPoint point;FishingPhrases phrases;readonly FishingWhisperPolicy replies=new FishingWhisperPolicy();
        Navigator travel;QuickVendorEngine vendor;FarmObservation forwardAnchor;int forwardHold;double measuredTravelSpeed=.04;long arrived=-1,castStarted=-1,nextFrame,lastAudible=-100000,lastNotice=-100000;int countedCasts,countedReels,countedCatches;
        string lastLog="";int seenSessionCasts,seenSessionReels,seenSessionCatches;bool bagSuppressed,castReportPending,castHadReel;long lastSignalReport=-1,lastSignalNotice=-10000;
        readonly FishingBagFailure bagFailure=new FishingBagFailure();
        readonly FishingSocialGate socialGate=new FishingSocialGate();readonly FishingLapChatGate lapChat=new FishingLapChatGate();bool socialChecked;long nextSocialCheck,nextPopupCheck;
        public volatile bool Running;public string Status="未开始";public int Casts{get{return countedCasts;}}public int Reels{get{return countedReels;}}public int Catches{get{return countedCatches;}}public int VendorVisits{get;private set;}public int Laps{get{return picker==null?0:picker.CompletedLaps;}}
        public FishingClientRuntime(FishingClientSettings settings,string directory,Action<string> log,FishingCatchMovement catchMovement=null,FishingExitSchedule exitSchedule=null,bool testFlight=false){this.testFlight=testFlight;this.exitSchedule=exitSchedule;this.settings=settings.Clone();this.settings.AutoCorpse=settings.AutoCorpse&&settings.HasUsableCorpseRoute();if(this.settings.Points.Count==1)this.settings.RandomSpots=false;this.directory=directory;this.log=text=>{var r=recording;if(r!=null)r.Mark(clock.ElapsedMilliseconds,text);log(text);};if(settings.AutoCorpse&&!this.settings.AutoCorpse)log("本轮未启用自动跑尸：未配置有效的同地图跑尸路线；钓点与路线独立，正常开始钓鱼，死亡后等待手动复活。已保存路线不删除。");if(settings.RandomSpots&&settings.Points.Count==1)log("当前只有一个钓点，本轮按固定钓点钓鱼；录制跑尸路线不是启动条件。");journal=new FishingDiagnosticJournal(log);this.catchMovement=catchMovement??new FishingCatchMovement(settings);clamAction=new FishingClamAction(this.settings,(uint)Math.Ceiling((DateTime.UtcNow-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds));}
        public bool WorkerAlive{get{return worker!=null&&worker.IsAlive;}}public volatile bool Retryable;public string RetryBlockReason{get;private set;}
        public void Start(bool focus=true){if(worker!=null)throw new InvalidOperationException("钓鱼已启动。");settings.Validate(true);focusOnStart=focus;worker=new Thread(Run){IsBackground=true,Name="Independent fishing client"};worker.SetApartmentState(ApartmentState.MTA);Running=true;worker.Start();}
        // Do not wait for the session lock on the UI thread. Worker finally releases keys.
        public void Stop(){stopping=true;Retryable=false;}
        public void Dispose(){Stop();if(worker!=null&&worker!=Thread.CurrentThread)worker.Join(5000);}
        void Report(string text){Status=text;if(text!=lastLog||clock.ElapsedMilliseconds-lastNotice>30000){lastLog=text;lastNotice=clock.ElapsedMilliseconds;log(text);}}
        void Run()
        {
            bool owner=false;Mutex exclusive=null;
            try{
                if(stopping)throw new OperationCanceledException();
                var warnings=new System.Collections.Generic.List<string>();
                lootJournal=new FishingLootJournal(FishingReportJournal.Read(directory,warnings),log,ObserveClam);
                foreach(string warning in warnings)log("钓鱼物品历史核对："+warning);
                if(stopping)throw new OperationCanceledException();
                exclusive=new Mutex(true,"WoWProbe-QuickCombat",out owner);if(!owner)throw new InvalidOperationException("请先关闭自动打怪客户端，避免同时控制游戏。");
                if(exitSchedule!=null&&exitSchedule.Due(DateTime.Now)&&Process.GetProcessesByName("Wow").Length==0){exitSchedule.Handled=true;Retryable=false;Report("定时退出到点：游戏进程已关闭，结束本轮任务。");return;}
                if(!GrindCli.PrepareFishingWindow(focusOnStart,settings.AutoRetry&&settings.ReturnFocusWhenIdle,settings.RetrySeconds))throw new InvalidOperationException("等待游戏前台；启用自动切回时，键鼠空闲"+settings.RetrySeconds+"秒后重试。当前前台："+Native.ForegroundDescription());
                host=new FishingNativeHost(settings.Fishing.Calibration,()=>{if(!stopping&&!exiting&&exitSchedule!=null&&exitSchedule.Due(DateTime.Now))throw new FishingScheduledExitException();return stopping;},()=>clock.ElapsedMilliseconds,Report,settings);
                host.Observed=ObserveDiagnostic;
                host.Unavailable=reason=>journal.ReadFailed(reason,clock.ElapsedMilliseconds);host.LoginObserved=frame=>journal.Login(frame,activity==null?"启动":activity.Phase);
                log("运行配置：自动跑尸="+settings.AutoCorpse+" 跑尸点数="+(settings.CorpseRoute==null?0:settings.CorpseRoute.Points.Count)+" 定时活动="+settings.CatchMovementEnabled+" 间隔="+settings.MoveMinutes.Min+"–"+settings.MoveMinutes.Max+"分钟，数字1抛竿按住0.12–0.35秒，通用按键范围="+settings.KeyHoldRange.Min+"–"+settings.KeyHoldRange.Max+"秒"+"；每10秒状态摘要，位置变化及伤害/死亡事件另记，日志轮转上限约10MB，不保存截图。");
                activity=new FishingActivityClock(settings,clock.ElapsedMilliseconds);
                var first=FishingConnectionRecovery.ReadInitial(host,activity,()=>clock.ElapsedMilliseconds,()=>stopping,Report,settings.AutoRetry&&settings.ReturnFocusWhenIdle,settings.RetrySeconds);if(first.ConfirmationKnown&&first.ConfirmationVisible&&host.TryDismissAddonPopup())first=host.Read();if(settings.Flight.Enabled&&(testFlight||File.Exists(Path.Combine(directory,"fishing-flight-checkpoint.json")))){new FishingFlightRunner(host,settings,directory,Report,()=>clock.ElapsedMilliseconds).Run(settings.Points[0],testFlight);first=host.Read();}ValidateWorld(first);periodicKey=new FishingPeriodicKeyClock(settings,clock.ElapsedMilliseconds);picker=new FishingSpotPicker(settings);point=picker.Start(first.Farm);stay.Select(settings.StayInterval());
                splash=new FishingSplashDetector(settings.SplashSensitivity,settings.QuadrantThresholds?new[]{settings.QuadrantSensitivity(0),settings.QuadrantSensitivity(1),settings.QuadrantSensitivity(2),settings.QuadrantSensitivity(3)}:null);if(settings.ChatAtLap)phrases=new FishingPhrases(Path.Combine(directory,"assets","fishing","chat-phrases.txt"));
                if(settings.UseAudio){sound=new FishingSoundDetector(Path.Combine(directory,"assets","fishing"),settings.UseVisual?(double?)null:settings.AudioThreshold);audio=new WindowsFishingAudioCapture((samples,rate,end,broken)=>{var r=recording;if(r!=null)r.Push(samples,rate,end,broken);if(broken){sound.Reset();return;}double energy=0;foreach(float v in samples)energy+=v*v;if(samples.Length>0&&energy/samples.Length>1e-14)Interlocked.Exchange(ref lastAudible,end);sound.Push(samples,rate,end);},()=>clock.ElapsedMilliseconds,host.Window.ProcessId);audio.Start();FishingAudioStartup.Wait(()=>audio.Running,()=>audio.LastPacketMs,()=>audio.Error,()=>clock.ElapsedMilliseconds,ms=>host.Idle(ms),()=>host.CheckCancelled(),Report);Report("声音来源：仅魔兽世界进程 PID="+host.Window.ProcessId+"（含子进程），不采集其他应用，不使用麦克风。");Report(!settings.UseVisual?"纯声音模式：图像关闭，本轮触发阈值="+sound.BiteThreshold.ToString("F4")+"；不使用额外谱形门槛；修改阈值后重新开始生效。":settings.AudioPrimary?"声画主判：声音≥0.700配合0.8秒内浮标变化；≥0.800允许声音独立触发。关闭图像时声音阈值0.720。":"声音与视觉均可提供鱼讯候选。");}
                if(settings.RequiresSocialFeedback())ObserveSocial(host.Social(first));
                Report("钓鱼准备完成；F12急停，进入钓点后倒计时开始抛竿。");
                if(settings.TimedKeyEnabled)Report("定时键"+settings.TimedKey+"已启用，本轮约"+((periodicKey.NextDue-clock.ElapsedMilliseconds)/60000.0).ToString("F2")+"分钟后执行；当前杆结束后按键并留足10秒。");
                var checkpoint=Path.Combine(directory,"fishing-vendor-checkpoint.json");
                if(!first.Farm.PlayerDead&&!first.Farm.PlayerGhost){if(File.Exists(DeathPath))File.Delete(DeathPath);if(File.Exists(checkpoint)){var cp=QuickVendorCheckpoint.Load(checkpoint);if(cp.Plan.MapMatches(first.Farm)){vendor=new QuickVendorEngine(cp,host.Read());Report("继续未完成的钓鱼售卖路线。");}else{Report("保存的售卖断点属于其他地图，本轮保留断点并从当前钓点开始。");BeginTravel(first.Farm,-1);}}else BeginTravel(first.Farm,-1);}
                if(!settings.Flight.Enabled)ResumeMail();
                while(!stopping)
                {
                    try{
                    host.CheckCancelled();
                    if(!host.Foreground){SuspendInput("游戏窗口失去前台");if(host.TryReturnFocus(settings.AutoRetry&&settings.ReturnFocusWhenIdle,settings.RetrySeconds))Report("键鼠已空闲，已自动切回游戏；核对当前状态后恢复。");host.Idle(200);continue;}
                    if(!host.ModifiersReleased){SuspendInput("检测到Alt/Ctrl/Shift仍按住");host.Idle(200);continue;}
                    var o=host.Read();if(!host.Foreground){SuspendInput("读取画面期间游戏失去前台");continue;}ValidateWorld(o);long now=clock.ElapsedMilliseconds;
                    if(o.ConfirmationKnown&&o.ConfirmationVisible&&now>=nextPopupCheck){nextPopupCheck=now+5000;CancelSession("核对游戏中的插件弹窗。");if(host.TryDismissAddonPopup())continue;}
                    if(o.Farm.ChatOpen){CancelSession("用户打开了聊天框。");focusRecovery.Suspend();Report("等待用户关闭聊天框。");host.Idle(200);continue;}
                    if(focusRecovery.Waiting){if(!focusRecovery.ResumeReady(now,host.Foreground,host.ModifiersReleased,!o.Farm.ChatOpen)){host.Idle(100);continue;}
                        if(!o.Farm.PlayerDead&&!o.Farm.PlayerGhost){if(mail!=null)mailNavigation=null;else if(vendor!=null)vendor=new QuickVendorEngine(vendor.Checkpoint,o);else if(travel!=null)BeginTravel(o.Farm,picker.Segment);}
                        Report("游戏已回到前台且按键已松开，自动恢复钓鱼任务。");}
                    if(settings.AutoCorpse&&(recovery!=null||o.Farm.PlayerDead||o.Farm.PlayerGhost)){if(catchMovement.Active){log("死亡/跑尸中断收获活动，取消剩余动作。");catchMovement.Complete();}TickRecovery(o,now,checkpoint);host.Idle(60);continue;}
                    if(catchMovement.Active){TickCatchMovement(o,now);host.Idle(50);continue;}
                    if(auxiliary.Active){TickAuxiliary(o,now);host.Idle(50);continue;}
                    if(mail==null&&vendor==null&&travel==null&&FishingCycleBoundary.IsIdle(session==null?null:session.EngineStatus,session!=null&&session.IsHolding)&&TickClam(o,now)){host.Idle(50);continue;}
                        if(mail==null&&activity.LogoutDue(now)&&FishingCycleBoundary.IsIdle(session==null?null:session.EngineStatus,session!=null&&session.IsHolding)&&!o.Farm.Casting&&!o.Farm.Channeling)
                        {
                            CancelSession("本轮在线时长达到随机下线点。");bagPeek.Clear();activity.BagClosed(now);activity.LogoutRequested();Report("已结束当前杆，开始登出。");
                            var vendorProgress=vendor==null?null:vendor.Checkpoint;
                            new FishingLoginRunner(host,activity,()=>clock.ElapsedMilliseconds,()=>stopping,Report,settings.AutoRetry&&settings.ReturnFocusWhenIdle,settings.RetrySeconds).Run();if(stopping)break;
                            GrindCli.OpenTelemetry();var online=host.Read();ValidateWorld(online);if(vendorProgress!=null){vendor=new QuickVendorEngine(vendorProgress,online);Report("重新上线，继续未完成的商人路线。");}else BeginTravel(online.Farm,picker.Segment);continue;
                        }
                    if(mail!=null){TickMail(o,now);host.Idle(mailNavigationWait);continue;}
                    if(vendor!=null){TickVendor(o,now,checkpoint);host.Idle(50);continue;}
                    if(!bagSuppressed&&bagFailure.Pending)
                    {
                        if(settings.Mail.Enabled||settings.Flight.Enabled){if(o.Farm.Casting||o.Farm.Channeling||session!=null&&session.IsHolding){UpdateObservation(o,now);if(session!=null)session.Tick();host.Idle(60);continue;}if(settings.Flight.Enabled){CancelSession("包满，开始飞行邮寄。");bagPeek.Clear();activity.BagClosed(now);point=new FishingFlightRunner(host,settings,directory,Report,()=>clock.ElapsedMilliseconds).Run(point);bagFailure.Handled();BeginTravel(host.Read().Farm,picker.Segment);}else StartMail();continue;}
                        if(settings.DestroyWhenFull){
                            if(o.Farm.Casting||o.Farm.Channeling||session!=null&&session.IsHolding){UpdateObservation(o,now);if(session!=null)session.Tick();host.Idle(60);continue;}
                            CancelSession("游戏已反馈背包已满、无法拾取，清理指定物品。");bagPeek.Clear();host.DestroyFishingItems(settings,directory);bagFailure.Handled();activity.BagClosed(clock.ElapsedMilliseconds);continue;
                        }
                        if(!settings.Service.Vendor.Enabled)throw new InvalidOperationException("背包已满；请录制并启用自动售卖路线。");
                        CancelSession("背包满，前往售卖。");if(o.Farm.Casting||o.Farm.Channeling)host.Pulse(27);host.Idle(200);o=host.Read();
                        bagFailure.Handled();vendor=new QuickVendorEngine(settings.Service,o,false,true,false,false,true);QuickVendorCheckpoint.Save(checkpoint,vendor.Checkpoint);Report("背包满，沿录制路线前往NPC。");continue;
                    }
                    if(travel!=null){if(o.Farm.Casting||o.Farm.Channeling)Report("等待当前读条结束再移动到钓点。");else TickTravel(o,now);host.Idle(50);continue;}
                    if(File.Exists(ReturnBaitPath)&&session==null){
                        if(o.Farm.Casting||o.Farm.Channeling){host.Idle(100);continue;}
                        if(!AlignToWater(o)){host.Idle(50);continue;}
                        returnBaitActive=true;auxiliary.Start(FishingAuxiliaryKind.TimedKey,56);
                        Report("邮寄返程已抵达钓点：先按8上鱼饵，等待至少10秒及读条结束后抛竿。");continue;
                    }
                    bool idle=FishingCycleBoundary.IsIdle(session==null?null:session.EngineStatus,session!=null&&session.IsHolding);
                    if(idle&&!o.Farm.Casting&&!o.Farm.Channeling)
                    {
                        if(TickSocial(o,now))continue;
                        if(periodicKey.Due(now)){CancelSession("定时技能已到期，当前杆已结束。");auxiliary.Start(FishingAuxiliaryKind.TimedKey,(ushort)(48+settings.TimedKey));Report("准备定时按键"+settings.TimedKey+"，按下后保留10秒施法时间。");continue;}
                        if(catchMovement.Due&&!o.LootWindowOpen&&o.LootWindowKnown){
                            string blocked=FishingCatchMovement.BlockReason(o,environment,now-environmentAt);
                            if(blocked!=null){Report("本轮定时活动跳过："+blocked+"；继续钓鱼，重新抽取活动间隔。");catchMovement.Complete();}
                            else{CancelSession("随机活动间隔已到，准备左右移动及两次跳跃。");catchMovement.Start(now);moveHadInput=false;log("活动开始：随机时间间隔已到，累计成功收获="+catchMovement.Progress+" 空格次数="+catchMovement.JumpCount+"；"+FishingDiagnosticJournal.Position(o.Farm));continue;}
                        }
                        if(settings.RandomSpots&&arrived>=0&&(stay.Due(now)||settings.ChangeAfterCatch&&seenSessionCatches>0))
                        {CancelSession("本钓点驻留结束，沿连线换点。");int previous=picker.Segment;point=picker.Next();stay.Select(settings.StayInterval());BeginTravel(o.Farm,previous);continue;}
                    }
                    if(session==null)
                    {
                        if(o.Farm.Casting||o.Farm.Channeling){Report("等待当前施法完成，再恢复钓鱼。");host.Idle(100);continue;}
                        if(!AlignToWater(o)){host.Idle(50);continue;}
                        PrepareSession(o,now);
                    }
                    UpdateObservation(o,now);session.Tick();
                    // Release a pressed fishing/facing key on time before doing expensive captures.
                    while(session.IsHolding&&!stopping){host.Idle(5);session.Tick();}
                    CountSession();
                    if(!session.IsActive){string reason=session.LastReason;CancelSession(reason);throw new InvalidOperationException(reason);}
                    var command=session.LastCommand;if(command!=null&&command.Action==FishingAction.None)Report(command.Reason);
                    TickBagPeek(clock.ElapsedMilliseconds);
                    host.Idle(60);
                    }catch(InvalidOperationException ex){if(File.Exists(Path.Combine(directory,"fishing-flight-checkpoint.json")))throw;if(stopping||host.InputFaulted||fishingSafety.Faulted||(File.Exists(Path.Combine(directory,"fishing-destroy-pending.json"))||false /* mailbox reconciles current inventory on restart */))throw;if(!FishingFocusRecovery.Transient(ex.Message)){if(RecoverConnection())continue;if(recovery==null&&settings.AutoCorpse&&DeathObserved()){CancelSession("检测到死亡，切入跑尸。");continue;}throw;}SuspendInput(ex.Message.Contains("modifier")||ex.Message.Contains("修饰键")?"输入检查发现Alt/Ctrl/Shift按住":"输入检查发现游戏失去前台");host.Idle(100);}
                }
            }
            catch(FishingScheduledExitException){exiting=true;Retryable=false;Report("已到指定退出时间，结束当前钓鱼任务。");}
            
            catch(Exception e){RetryBlockReason=FishingRetryPolicy.BlockReason(e,stopping,fishingSafety.Faulted||(host!=null&&host.InputFaulted),(File.Exists(Path.Combine(directory,"fishing-destroy-pending.json"))||false /* mailbox reconciles current inventory on restart */));Retryable=RetryBlockReason==null;if(!Retryable)log("自动重启未执行："+RetryBlockReason+"；需处理后点击开始。");Report((Retryable?"钓鱼暂停：":"任务已结束，不会自动重连；点击开始恢复。原因：")+e.Message);}
            finally{if(catchMovement.Active){log("收获活动中断：已执行的按键不重放，下轮重新累计。");catchMovement.Complete();}if(session!=null)session.Stop("钓鱼退出，释放按键。");if(fishingSafety.Faulted||stopping)Retryable=false;ReportCastEnd("任务退出");if(audio!=null)audio.Dispose();StopAudioRecording();if(exiting&&host!=null&&!stopping){try{host.ScheduledExitGame(settings.AutoRetry&&settings.ReturnFocusWhenIdle,settings.RetrySeconds);}catch(Exception e){Report("定时退出："+e.Message);}finally{exitSchedule.Handled=true;Retryable=false;}}if(owner&&exclusive!=null)exclusive.ReleaseMutex();if(exclusive!=null)exclusive.Dispose();Running=false;}
        }
        void ObserveDiagnostic(OperationObservation o)
        {
            long now=clock.ElapsedMilliseconds;
            if(bagFailure.Observe(o)){bagSuppressed=false;log("检测到新的游戏背包已满错误：事件="+o.BagFullEvents+"，空格="+(o.FreeSlotsKnown?o.FreeSlots.ToString():"未知")+"；按无法拾取反馈处理，不按零空格判断。");}
            if(!FishingDiagnosticJournal.Valid(o)){journal.ReadFailed("角色核心状态未知或过期",now);if(now-lastUnknown>=10000){lastUnknown=now;log("状态记录：实际坐标/血量/死亡状态暂不可读，不使用目标钓点代替实际位置。");}return;}
            if(now>=nextEnvironment&&(!host.ReadingForInput||host.PollEnvironmentDuringInput)){nextEnvironment=now+1000;var info=GrindCli.FishingSocial(o.Sequence);journal.Whisper(info);if(!host.ReadingForInput)lootJournal.Observe(GrindCli.FishingLoot(),now);if(info.Environment.Available){environment=info.Environment;environmentAt=now;}}
            journal.Observe(o,now-environmentAt<=2000?environment:null,now,recovery!=null?"跑尸":mail!=null?"邮箱/"+mail.Phase:vendor!=null?"售卖":catchMovement.Active?"收获活动":travel!=null?"前往钓点":activity!=null&&activity.Phase!="Online"?"上下线/"+activity.Phase:session==null?"准备":session.EngineStatus);
        }
        void TickCatchMovement(OperationObservation o,long now)
        {
            string blocked=FishingCatchMovement.BlockReason(o,environment,now-environmentAt);
            // A jump may still be landing. Wait, without issuing any additional key.
            if(environment.Falling&&now-environmentAt<=2000&&now<catchMovement.LandingDeadline){Report("收获活动：等待本次跳跃落地。");return;}
            if(blocked!=null){log("收获活动中断："+blocked+"；"+FishingDiagnosticJournal.Position(o.Farm));catchMovement.Complete();if(moveHadInput&&FishingDiagnosticJournal.Valid(o)&&!o.Farm.InCombat&&!o.Farm.PlayerDead&&!o.Farm.PlayerGhost)BeginTravel(o.Farm,picker.Segment);return;}
            if(catchMovement.Finished(now)){catchMovement.Complete();log("收获活动完成："+FishingDiagnosticJournal.Position(o.Farm)+"；已重新抽取下一轮随机活动间隔。");BeginTravel(o.Farm,picker.Segment);return;}
            ushort key=catchMovement.Key(now);if(key==0)return;int hold=catchMovement.Hold(key);
            host.MovementPulse(key,hold,x=>FishingCatchMovement.BlockReason(x,environment,clock.ElapsedMilliseconds-environmentAt)==null,()=>{moveHadInput=true;catchMovement.Sent(clock.ElapsedMilliseconds+hold);log("收获活动按键已发送："+(key==32?"空格":((char)key).ToString())+" 持续="+hold+"毫秒；按键前"+FishingDiagnosticJournal.Position(o.Farm));});
            var after=host.Read();if(FishingDiagnosticJournal.Valid(after))log("收获活动按键后："+FishingDiagnosticJournal.Position(after.Farm));
        }
        bool RecoverConnection()
        {
            try{
                if(catchMovement.Active){log("连接异常中断收获活动，不重放剩余按键。");catchMovement.Complete();}
                CancelSession("核对是否连接中断。");OperationObservation online;
                if(!FishingConnectionRecovery.TryResume(host,activity,()=>clock.ElapsedMilliseconds,()=>stopping,Report,settings.AutoRetry&&settings.ReturnFocusWhenIdle,settings.RetrySeconds,out online))return false;
                ValidateWorld(online);auxiliary.Clear();recovery=null;travel=null;
                if(!online.Farm.PlayerDead&&!online.Farm.PlayerGhost){if(vendor!=null)vendor=new QuickVendorEngine(vendor.Checkpoint,online);else BeginTravel(online.Farm,picker.Segment);}
                Report("连接已恢复，沿原钓点/未完成的售卖流程继续。");return true;
            }catch(InvalidOperationException ex){if(stopping||host.InputFaulted||fishingSafety.Faulted||!FishingFocusRecovery.Transient(ex.Message))throw;SuspendInput("连接恢复时输入条件变化："+ex.Message);return true;}
        }
        void SuspendInput(string cause)
        {if(catchMovement.Active){log("收获活动因失焦/用户操作中断，不补发剩余按键。");catchMovement.Complete();}CancelSession(cause+"，释放本轮按键。");if(!focusRecovery.Waiting)log("暂停输入诊断："+cause+"；当前前台："+Native.ForegroundDescription());focusRecovery.Suspend();Report("等待恢复："+cause+"；任务仍保留。"+(settings.AutoRetry&&settings.ReturnFocusWhenIdle?"键鼠空闲"+settings.RetrySeconds+"秒后自动切回游戏；":"请切回游戏；")+"前台稳定且按键松开后继续，停止/F12结束任务。");}
        void ObserveSocial(FishingSocialObservation info)
        {
            bool previous=socialGate.Available;socialGate.Observe(info,replies);
            if(!socialChecked||previous!=socialGate.Available)Report(socialGate.Available?"新私信反馈已就绪，收到新消息后按R回复；普通说话直接按回车。":"新私信反馈暂不可读，仅暂缓自动回复；普通说话、钓鱼及定时动作继续。请重载已有WoWProbe，无需大脚插件。");
            socialChecked=true;nextSocialCheck=clock.ElapsedMilliseconds+5000;
        }
        bool TickSocial(OperationObservation o,long now)
        {
            if(settings.WhisperReply&&now>=nextSocialCheck)try{
                var info=host.Social(o);ObserveSocial(info);
                if(socialGate.Available){string answer=replies.Pending(info.WhisperCount,info.SenderHash);if(answer!=null){CancelSession("回复新私信。");if(host.Chat(answer,true,info.SenderHash,info.WhisperCount))replies.Sent(info.WhisperCount,info.SenderHash);return true;}}
            }catch(InvalidOperationException ex){if(stopping||host.InputFaulted||fishingSafety.Faulted)throw;if(FishingSocialUnavailableException.Caused(ex))ObserveSocial(null);else if(FishingChatDeferredException.Caused(ex)){Report("私信对象已变化，本条未发送；重新核对最新私信。");nextSocialCheck=now+1000;}else throw;}
            if(lapChat.Due(settings.ChatAtLap,picker.CompletedLaps)){
                CancelSession("全部钓点连线轮换完成，回车发送普通说话。");
                try{host.Chat(phrases.Next(),false);}catch(InvalidOperationException ex){if(!FishingChatDeferredException.Caused(ex)||stopping||host.InputFaulted||fishingSafety.Faulted)throw;Report("本圈交流跳过：聊天条件发生变化，继续钓鱼。");}
                lapChat.Handled(picker.CompletedLaps);return true;
            }
            return false;
        }
        void ObserveClam(FishingLootEvent item,long now)
        {var p=clamAction.Observe(item,now,(uint)(DateTime.UtcNow-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds);if(p!=null)log("蚌壳按键排队：新拾取巨型蚌壳，事件="+p.Id+"；随机等待="+((p.Due-now)/1000.0).ToString("0.000")+"秒，快捷键="+settings.ClamKey+"，按住="+(p.Hold/1000.0).ToString("0.000")+"秒；等待当前杆及拾取结束。");}
        bool TickClam(OperationObservation o,long now)
        {
            var p=clamAction.Peek(now);if(p==null)return false;
            CancelSession("处理新拾取的巨型蚌壳。");
            if(clamAction.Finish(now,o)){log("蚌壳单次按键流程结束：已等待2秒且施法、拾取窗口结束；不把按键发送等同开壳成功。");return true;}
            if(!clamAction.Due(now,o))return true;
            host.ClamPulse(QuickCombatHotkeys.Key(settings.ClamKey),p.Hold,()=>{clamAction.Sent(clock.ElapsedMilliseconds);log("蚌壳按键已发送："+settings.ClamKey+"；事件="+p.Id+"；识别至按下实际等待="+((clock.ElapsedMilliseconds-p.Detected)/1000.0).ToString("0.000")+"秒；计划按住="+(p.Hold/1000.0).ToString("0.000")+"秒。");});return true;
        }
        // Fishing ticks and F take priority; a bag wait never cancels the session.
        void TickBagPeek(long now)
        {
            if(!bagPeek.Active&&activity.BagDue(now))bagPeek.Start(FishingAuxiliaryKind.Bag,66,(long)Math.Round(settings.BagOpenSeconds*1000));
            if(!bagPeek.Active)return;
            if(bagPeek.KeyDue(now,false)!=0)host.BagPeekPulse(()=>{
                bagPeek.InputSent(clock.ElapsedMilliseconds);
                log(bagPeek.Finished(clock.ElapsedMilliseconds,false)?"独立查看背包：已按B关闭，钓鱼继续。":"独立查看背包：已按B打开，保持"+settings.BagOpenSeconds.ToString("0.0")+"秒；继续监听鱼讯和收竿，不暂停钓鱼。");
            });
            if(bagPeek.Finished(clock.ElapsedMilliseconds,false)){bagPeek.Clear();activity.BagClosed(clock.ElapsedMilliseconds);}
        }
        bool returnBaitActive;
        string ReturnBaitPath{get{return Path.Combine(directory,"fishing-mail-return-bait.pending");}}
        void TickAuxiliary(OperationObservation o,long now)
        {
            bool casting=o.Farm.Casting||o.Farm.Channeling;ushort key=auxiliary.KeyDue(now,casting);
            if(key!=0){host.AuxiliaryPulse(key,()=>{auxiliary.InputSent(clock.ElapsedMilliseconds);Report("定时动作已按"+(key==66?"B":((char)key).ToString())+(auxiliary.Kind==FishingAuxiliaryKind.TimedKey?"，等待至少10秒且读条结束。":"。"));});return;}
            if(!auxiliary.Finished(now,casting))return;
            if(auxiliary.Kind==FishingAuxiliaryKind.Bag){activity.BagClosed(now);Report("B两次切换完成，重新计算下一次背包间隔。");}
            else if(returnBaitActive){File.Delete(ReturnBaitPath);returnBaitActive=false;if(settings.TimedKeyEnabled&&settings.TimedKey==8)periodicKey.Completed(now);Report("邮寄返程上饵：按8后已等待至少10秒且读条结束，开始恢复抛竿。");}
            else{periodicKey.Completed(now);Report("定时技能等待完成；下一次约"+((periodicKey.NextDue-now)/60000.0).ToString("F2")+"分钟后执行。");}
            auxiliary.Clear();
        }
        bool AlignToWater(OperationObservation o)
        {
            var f=o.Farm;if(NavigationMath.Distance(f.X-point.X,f.Y-point.Y,settings.Fishing.Calibration.AxisScale)>FishingTravelPolicy.ArrivalTolerance){BeginTravel(f,picker.Segment);return false;}
            var command=FishingArrivalFacing.Next(f,point,settings.Fishing.Calibration,settings.Fishing.Movement);
            if(command.Action==FishingAction.None){Report(command.Reason);return true;}
            Report(command.Reason);host.Pulse(command.Key,command.HoldMilliseconds,x=>!x.Farm.Casting&&!x.Farm.Channeling);return false;
        }
        void ValidateWorld(OperationObservation o)
        {
            var f=o==null?null:o.Farm;var c=settings.Fishing.Calibration;
            if(f==null||!o.Fresh||!f.Fresh||!f.KnownCore||f.ReadFailures!=0)throw new InvalidOperationException("游戏状态暂不可读，请露出游戏左上角状态面板。");
            if(!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,c.MapId,c.MapMode,c.Zone))throw new InvalidOperationException("当前地图与保存钓点不同。");
            if(settings.AutoCorpse&&(f.PlayerDead||f.PlayerGhost||recovery!=null))return;
            if(f.InteractBindingKnown&&!f.InteractBindingCorrect)throw new InvalidOperationException(GrindInputGuard.InteractBindingError);
            if(f.PlayerGhost)throw new InvalidOperationException("角色处于幽魂状态；自动跑尸="+settings.AutoCorpse+"，请核对跑尸路线。");
            if(f.PlayerDead)throw new InvalidOperationException("已观察到角色死亡；自动跑尸="+settings.AutoCorpse+"，请核对跑尸路线。");
            if(f.InCombat)throw new InvalidOperationException("角色进入战斗，暂缓钓鱼；死亡=False，幽魂=False。");
        }
        bool DeathObserved(){try{var o=host.Read();return o.Fresh&&o.Farm.Fresh&&o.Farm.KnownCore&&(o.Farm.PlayerDead||o.Farm.PlayerGhost);}catch{return false;}}
        void TickRecovery(OperationObservation o,long now,string vendorPath)
        {
            if(recovery!=null&&!o.Farm.PlayerDead&&!o.Farm.PlayerGhost&&o.Farm.InCombat){Report("复活后仍在战斗，等待脱战再返回钓点。");return;}
            if(recovery==null){CancelSession("死亡/幽魂：暂停钓鱼并记录死亡点。");auxiliary.Clear();bagPeek.Clear();activity.BagClosed(now);travel=null;vendor=null;var route=settings.CorpseRoute;
                death=File.Exists(DeathPath)?FishingDeathCheckpoint.Load(DeathPath):null;
                if(o.Farm.PlayerDead&&!o.Farm.PlayerGhost||death==null||!death.Matches(route,o.Farm)||o.CorpseKnown&&NavigationMath.Distance(death.X-o.CorpseX,death.Y-o.CorpseY,settings.Fishing.Calibration.AxisScale)>.005)death=FishingDeathCheckpoint.From(route,o);
                death.Save(DeathPath);recovery=new QuickRecovery(route,settings.Fishing.Calibration,death.Death(),true,true,death.EndReached,true);
                Report("自动跑尸：死亡点("+(death.X*100).ToString("F3")+", "+(death.Y*100).ToString("F3")+")，先沿录制路线到终点，再去死亡点复活；"+(death.Facing.HasValue?"死亡朝向="+death.Facing.Value.ToString("F4")+"，复活前后核对。":"死亡朝向未记录，不能用当前幽魂朝向代替。"));}
            var command=recovery.Step(o,now);if(recovery.RecordedEndReached&&!death.EndReached){death.EndReached=true;death.Save(DeathPath);Report("已到跑尸路线终点，接下来前往本轮死亡点。");}
            if(command.Action==QuickRecoveryAction.Stop)throw new InvalidOperationException(command.Reason);
            if(command.Action==QuickRecoveryAction.Complete){recovery=null;death=null;if(File.Exists(DeathPath))File.Delete(DeathPath);point=picker.Start(o.Farm);stay.Select(settings.StayInterval());
                if(File.Exists(vendorPath))vendor=new QuickVendorEngine(QuickVendorCheckpoint.Load(vendorPath),o);else BeginTravel(o.Farm,picker.Segment);
                Report("已由连续存活状态确认复活，返回钓点后继续钓鱼。");return;}
            Report(command.Reason);if(command.Action==QuickRecoveryAction.Key||command.Action==QuickRecoveryAction.Click)recovery.ObserveInput(command,host.RecoveryInput(command,settings.Fishing.Movement));
        }
        void BeginTravel(FarmObservation from,int previous)
        {
            forwardAnchor=null;var route=picker.Travel(from,point,previous);travel=route.Points.Count<2?null:new Navigator(route,settings.Fishing.Calibration,false,false,1,NavigationPurpose.VendorReturn){ForwardPulseLimit=1500};
            if(travel==null){arrived=clock.ElapsedMilliseconds;stay.Arrive(arrived);}else{arrived=-1;stay.Depart();}
            Report((settings.RandomSpots?"随机钓点：第"+(picker.Segment+1)+"条连线":"固定钓点"+(picker.Segment+1))+"，目标("+(point.X*100).ToString("F2")+", "+(point.Y*100).ToString("F2")+")"+(settings.RandomSpots?"；本点随机驻留"+(stay.DurationMs/60000.0).ToString("F2")+"分钟，到点开始计时。":"；固定驻留。"));
        }
        void TickTravel(OperationObservation o,long now)
        {
            var f=o.Farm;
            if(forwardAnchor!=null&&f.Sequence!=forwardAnchor.Sequence){double moved=NavigationMath.Distance(f.X-forwardAnchor.X,f.Y-forwardAnchor.Y,settings.Fishing.Calibration.AxisScale);if(moved>.0001&&forwardHold>0)measuredTravelSpeed=Math.Max(measuredTravelSpeed,Math.Min(NavigationCalibration.MaximumForwardSpeed,moved*1000/forwardHold*1.15));forwardAnchor=null;}
            var action=travel.Step(new NavigationSample{Fresh=f.Fresh,KnownCore=f.KnownCore,ReadFailures=f.ReadFailures,Sequence=f.Sequence,MapId=f.MapId,MapMode=f.MapMode,Zone=f.Zone,X=f.X,Y=f.Y,Facing=f.Facing,Dead=f.PlayerDead,Ghost=f.PlayerGhost,Combat=f.InCombat},now);
            if(action.Action==NavigationAction.Stop)throw new InvalidOperationException(action.Reason);
            if(action.Action==NavigationAction.Completed){travel=null;arrived=now;stay.Arrive(now);Report("已到达钓点并停稳，恢复面水朝向后按抛竿键。");return;}
            if(action.Action==NavigationAction.None)return;
            var target=travel.WorkingRoute.Points[action.TargetIndex];var cal=settings.Fishing.Calibration;double distance=NavigationMath.Distance(target.X-f.X,target.Y-f.Y,cal.AxisScale);
            int hold=action.HoldMilliseconds;Func<FarmObservation,bool> release=null;
            if(action.Action==NavigationAction.Forward){hold=FishingTravelPolicy.ForwardHold(distance,target.Tolerance,Math.Max(cal.ForwardUnitsPerSecond,measuredTravelSpeed));release=current=>NavigationMath.Distance(target.X-current.X,target.Y-current.Y,cal.AxisScale)<=target.Tolerance||NavigationMath.Distance(target.X-current.X,target.Y-current.Y,cal.AxisScale)>distance+.001;}
            else if(action.Action==NavigationAction.TurnLeft||action.Action==NavigationAction.TurnRight){double bearing=Math.Atan2((target.X-f.X)*cal.AxisScale,-(target.Y-f.Y));double delta=NavigationMath.Normalize(bearing-NavigationMath.Normalize(cal.FacingSign*f.Facing+cal.FacingOffset));hold=FishingTravelPolicy.FacingHold(delta,cal.TurnRadiansPerSecond);}
            Report(String.Format(System.Globalization.CultureInfo.InvariantCulture,"接近钓点：{0} {1}ms，当前位置({2:F3},{3:F3}) → 路点({4:F3},{5:F3})，距离{6:F3}坐标点。",action.Action,hold,f.X*100,f.Y*100,target.X*100,target.Y*100,distance*100));
            if(action.Action==NavigationAction.Forward){forwardAnchor=f;forwardHold=hold;}
            int actual=host.Pulse(settings.Fishing.Movement.For(action.Action),hold,x=>!x.Farm.Casting&&!x.Farm.Channeling,release);if(action.Action==NavigationAction.Forward)forwardHold=actual;
        }
        void PrepareSession(OperationObservation o,long now)
        {
            var plan=settings.At(point);plan.Settings.BindingsConfirmed=plan.Settings.AutoLootConfirmed=plan.Settings.AudioConfirmed=true;plan.Calibration.Confirmed=true;
            castStarted=-1;nextFrame=0;lastSignalReport=-1;lastSignalNotice=lastLootNotice=-10000;splash.Reset();if(sound!=null)sound.Reset();seenSessionCasts=seenSessionReels=seenSessionCatches=0;UpdateObservation(o,now);
            session=new FishingSession(host.Backend,()=>clock.ElapsedMilliseconds,()=>{lock(cacheGate)return cached==null?null:cached.Clone();},message=>{if(message.StartsWith("Fishing pulse"))Report(message);},fishingSafety,host.Timing.ForFishing,host.Backend.Plan);session.Start(plan);
        }
        readonly FishingBiteFusion biteFusion=new FishingBiteFusion();long lastCandidateNotice=-1,lastVisualNotice=-1;
        void UpdateObservation(OperationObservation o,long now)
        {
            if(settings.UseVisual&&now>=nextFrame){using(var image=host.Capture())splash.Push(image,settings.VisualRegion,now,castStarted,session!=null&&(session.EngineStatus=="WaitBite"||session.EngineStatus=="ReelDelay")&&(o.Farm.Casting||o.Farm.Channeling));nextFrame=now+80;}
            if(audio!=null&&audio.Error.Length>0)throw new InvalidOperationException("声音回采失败："+audio.Error+"；请核对Windows进程音频支持和当前游戏进程。不会退回系统混音。");
            now=clock.ElapsedMilliseconds;
            var s=sound==null?null:sound.Snapshot();bool audioReady=audio!=null&&audio.Running;
            bool audioFresh=audioReady&&audio.LastPacketMs>=0&&now-audio.LastPacketMs<1000;
            biteFusion.Observe(castStarted,now,s,audioFresh,settings.AudioPrimary&&settings.UseAudio,settings.UseVisual,splash.LastBiteAtMs,splash.Confidence,splash.Evidence,splash.TrackingBobber);
            long bite=biteFusion.BiteAt;double confidence=biteFusion.Confidence;
            if(session!=null&&session.EngineStatus=="WaitBite"){
                if(splash.LastBiteAtMs>=castStarted&&splash.LastBiteAtMs!=lastVisualNotice){lastVisualNotice=splash.LastBiteAtMs;log("视觉候选："+splash.Evidence+"；本杆经过="+(now-castStarted)+"ms，声音候选年龄="+(s==null||s.CandidateAtMs<0?-1:now-s.CandidateAtMs)+"ms。");}
                if(s!=null&&s.LastBiteAtMs>=castStarted&&s.LastBiteAtMs!=lastCandidateNotice){lastCandidateNotice=s.LastBiteAtMs;log("声音候选："+s.BiteConfidence.ToString("F3")+"；模板="+s.BiteTemplateName+" 窗口="+s.BiteWindowMs+"ms；仅按声音相似度判定"+"；本杆经过="+(now-castStarted)+"ms，视觉候选年龄="+(splash.LastBiteAtMs<0?-1:now-splash.LastBiteAtMs)+"ms，联合判定="+(bite>=0?"通过":"等待，尚不收竿")+"。");}
                if(bite>=0&&bite!=lastSignalReport){lastSignalReport=bite;Report(("鱼讯确认："+biteFusion.Source)+"，匹配分="+confidence.ToString("F3")+"；进入收竿延迟核验。");}
                else if(now-lastSignalNotice>=5000){lastSignalNotice=now;Report("鱼讯监测：声音"+(!settings.UseAudio?"未启用":!audioReady?"回采未就绪":now-Interlocked.Read(ref lastAudible)>=5000?"游戏进程回采正常但持续静音，请检查游戏音效":"有输入")+(s==null?"":"，本杆声音相似度峰值（非分贝，无额外谱形过滤）="+s.PeakBiteScore.ToString("F4")+"/触发"+sound.BiteThreshold.ToString("F4")+(settings.UseVisual?"/声画独立0.800":"（纯声音）")+",高置信事件年龄="+(s.StrongBiteAtMs<0?-1:now-s.StrongBiteAtMs)+"ms")+"；"+(settings.UseVisual?"图像"+(splash.Ready?"可用":"未就绪")+(settings.VisualCanReel?"（可触发）":"（声画辅助）")+"，浮标"+(splash.TrackingBobber?"已跟踪":"未锁定")+"，分区="+splash.RegionLabel+"，灵敏度="+splash.ActiveSensitivity.ToString("F1")+String.Format(System.Globalization.CultureInfo.InvariantCulture,"，水花{0:F3}/阈值{1:F3}，最大下沉{2:F1}/阈值{3:F1}，读条{4}",splash.LocalWhiteChange,splash.Threshold,splash.PeakDrop,splash.DropThreshold,o.Farm.Casting||o.Farm.Channeling):"图像未启用"));}
            }
            if(session!=null&&session.EngineStatus=="LootWait"&&now-lastLootNotice>=3000){lastLootNotice=now;Report("收竿核对：读条="+(o.Farm.Casting||o.Farm.Channeling)+"，拾取窗口="+(!o.LootWindowKnown?"未知":o.LootWindowOpen?"打开":"关闭")+"，拾取事件="+o.Farm.LootOpened+"/"+o.Farm.LootClosed+"；本杆结束后按抛竿前随机等待继续。");}
            var observation=new FishingObservation{Game=o,CapturedAtMs=now,AudioReady=audioReady,VisualReady=settings.VisualCanReel&&splash.Ready,LastBiteAtMs=bite,BiteConfidence=confidence,BiteThreshold=settings.UseVisual?.7:settings.AudioThreshold,LastBagVoiceAtMs=-1,BagVoiceConfidence=0};
            lock(cacheGate)cached=observation;
        }
        void CountSession()
        {if(session==null)return;if(session.Casts>seenSessionCasts){ReportCastEnd("进入下一杆");castReportPending=true;castHadReel=false;countedCasts+=session.Casts-seenSessionCasts;seenSessionCasts=session.Casts;castStarted=clock.ElapsedMilliseconds;biteFusion.Reset(castStarted);if(sound!=null)sound.BeginCast();lastSignalReport=lastCandidateNotice=lastVisualNotice=-1;}if(session.Reels>seenSessionReels){castHadReel=true;countedReels+=session.Reels-seenSessionReels;seenSessionReels=session.Reels;}if(session.ConfirmedCatches>seenSessionCatches){int added=session.ConfirmedCatches-seenSessionCatches;countedCatches+=added;catchMovement.ConfirmCatches(added);seenSessionCatches=session.ConfirmedCatches;Report("已由拾取反馈确认收获，累计"+countedCatches+"次；本次="+added+"。"+(settings.CatchMovementEnabled&&!settings.MoveOnTimer?" 收获活动进度="+catchMovement.Progress+"/"+catchMovement.Threshold:""));}}
        void ReportCastEnd(string reason)
        {if(!castReportPending)return;castReportPending=false;var s=sound==null?null:sound.Snapshot();log("本杆声音总结：收竿="+(castHadReel?"已发送F":"未发送F")+"，最终相似度峰值="+(s==null?"不可用":s.PeakBiteScore.ToString("F4"))+"，阈值="+settings.AudioThreshold.ToString("F4")+"，经过="+Math.Max(0,clock.ElapsedMilliseconds-castStarted)+"ms，结束原因="+reason+"；未发送F不等同已确认漏收。");}
        void CancelSession(string reason){if(session==null)return;CountSession();ReportCastEnd(reason);session.Stop(reason);session=null;castStarted=-1;}
        void TickVendor(OperationObservation o,long now,string checkpoint)
        {
            var command=vendor.Step(o,now);Report(command.Reason);
            if(command.Action==QuickVendorAction.Stop)throw new InvalidOperationException(command.Reason);
            if(command.Action==QuickVendorAction.Complete){VendorVisits++;bagSuppressed=vendor.NoSaleObserved;log("商人往返完成："+(vendor.NoSaleObserved?"未观察到售卖，不计售出物品。":"已完成商人流程，具体售出数量未记录。"));vendor=null;if(File.Exists(checkpoint))File.Delete(checkpoint);BeginTravel(o.Farm,picker.Segment);return;}
            if(command.Action==QuickVendorAction.None)return;
            Func<OperationObservation,bool> context=x=>vendor.Matches(command,x,command.Action==QuickVendorAction.Select);
            if(command.Action==QuickVendorAction.Select)host.Chat(command.Text,false,0,0,true);
            else if(command.Action==QuickVendorAction.Goods||command.Action==QuickVendorAction.Repair)host.Click(command.Region,context);
            else host.Pulse(command.Key,command.Hold,context);
            vendor.ConfirmStealthCommand(command);QuickVendorCheckpoint.Save(checkpoint,vendor.Checkpoint);
        }
    }
}
