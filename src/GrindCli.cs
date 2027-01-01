using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WoWProbe
{
    /// <summary>
    /// Headless blind-grind driver for Forever/secret-value clients.
    /// usage: WoWProbe.exe grind &lt;route.json&gt; &lt;profile.json&gt; [cycles]
    /// Auto-locates the addon color panels, measures turn/forward calibration,
    /// then drives FarmSession blind-grind cycles until stopped (Q + Enter) or death.
    /// </summary>
    public static partial class GrindCli
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

        static Stopwatch clock = Stopwatch.StartNew();
        static ProbePacket packet; static CombatPacket combatPacket;
        static Heartbeat heartbeat = new Heartbeat();
        static WindowInfo target; static Rectangle client;
        static int cell = 8; static Point firstCenter; static bool located;
        static long goldFrame=-1; static long capturedAt = -1; static string logPath;
        static object gate = new object();
        static StreamWriter logFile;

        static GrindInputGuard input;
        static FarmSession activeSession;
        static int visualHealth=255,visualPower=255;
        static OperationsPacket operationsPacket;
        static OperationObservation lastOperations;
        static Func<FarmObservation> chatReader;
        static FarmObservation ChatObservation(){return chatReader==null?Snapshot():chatReader();}
        internal static OperationObservation ReadOperations(){lock(gate){return lastOperations;}}

        internal static WindowInfo OpenTelemetry()
        {
            heartbeat = new Heartbeat(); located = false; input = null;
            target = FindWowWindow();
            if (target == null) throw new InvalidOperationException("未找到魔兽世界窗口。");
            client = Native.ClientBounds(target);
            if (!LocatePanels(null)) throw new InvalidOperationException("未找到配对的插件色块，请露出游戏左上角色块。");
            for (int i = 0; i < 6; i++) { Snapshot(); Thread.Sleep(120); }
            if (!Snapshot().Fresh) throw new InvalidOperationException("插件数据没有持续更新。");
            return target;
        }

        internal static FarmObservation ReadTelemetry() { return Snapshot(); }
        internal static FarmObservation ReadRecordingPoint()
        {
            bool reusable=false;
            try{reusable=located&&target!=null&&Native.ClientBounds(target)==client;}catch(Exception){}
            return QuickRecordingTelemetry.Read(reusable,Snapshot,()=>{OpenTelemetry();},ms=>Thread.Sleep(ms));
        }
        internal static void FocusGameWindow(){var window=FindWowWindow();if(window!=null)Activate(window.Handle);}

        public static int Move(string[] args)
        {
            int duration;ushort key;
            if(args.Length!=3||!Int32.TryParse(args[2],out duration)||duration<40||duration>1500)return 2;
            switch(args[1]){case "forward":case "jump":key=QuickMovement.Forward;break;case "back":key=83;break;case "left":key=37;break;case "right":key=39;break;case "strafeleft":key=65;break;case "straferight":key=68;break;default:return 2;}
            var window=OpenTelemetry();var backend=new WindowsInputBackend(window,null);var o=Snapshot();
            Activate(window.Handle);
            input=new GrindInputGuard(backend,Snapshot,()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),new InputFailureLatch(),o.MapId,o.MapMode,o.Zone);
            try
            {
                input.Ensure();
                if(args[1]=="jump")
                {
                    if(backend.IsKeyAlreadyDown(QuickMovement.Forward))throw new InvalidOperationException("用户正在按前进键↑。");
                    try{backend.KeyDown(QuickMovement.Forward);Pulse(backend,32,80);Pause(duration);}finally{backend.KeyUp(QuickMovement.Forward);}
                }
                else Pulse(backend,key,duration);
                return 0;
            }
            finally{input=null;}
        }

        public static int Look(string[] args)
        {
            int dx,dy;
            if(args.Length!=3||!Int32.TryParse(args[1],out dx)||!Int32.TryParse(args[2],out dy)||Math.Abs((long)dx)>160||Math.Abs((long)dy)>160||(dx==0&&dy==0))return 2;
            var window=OpenTelemetry();var backend=new WindowsInputBackend(window,null);var o=Snapshot();Activate(window.Handle);
            input=new GrindInputGuard(backend,Snapshot,()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),new InputFailureLatch(),o.MapId,o.MapMode,o.Zone);
            try
            {
                input.Ensure();if(o.PlayerDead||o.PlayerGhost||o.InCombat||o.ChatOpen||!o.ChatOpenKnown)throw new InvalidOperationException("只在存活、脱战、聊天关闭时校准视角。");
                RightMouseLook(backend,dx,dy);
                Pause(250);var after=Snapshot();
                Console.WriteLine("MouseLook dx="+dx+" dy="+dy+" FacingBefore="+o.Facing.ToString("F4")+" FacingAfter="+after.Facing.ToString("F4")+" PosBefore=("+o.X.ToString("F5")+","+o.Y.ToString("F5")+") PosAfter=("+after.X.ToString("F5")+","+after.Y.ToString("F5")+")");
                return 0;
            }
            finally{input=null;}
        }

        static void RightMouseLook(IInputBackend backend,int dx,int dy)
        {
            Action ensure=()=>{RequireInput().Ensure();if(Native.ClientBounds(target)!=client)throw new InvalidOperationException("窗口位置或大小改变，停止鼠标转向。");};
            Func<bool> held=()=>backend.IsKeyAlreadyDown(1)||backend.IsKeyAlreadyDown(2)||backend.IsKeyAlreadyDown(16)||backend.IsKeyAlreadyDown(17)||backend.IsKeyAlreadyDown(18);
            ensure();if(held())throw new InvalidOperationException("请先松开鼠标及 Shift/Ctrl/Alt。");
            Native.MoveMouse(new Point(client.Left+client.Width/2,client.Top+client.Height/2));
            MouseLookInput.Run(dx,dy,ensure,held,()=>Native.SendMouseButton(true,false),()=>Native.SendMouseButton(true,true),Native.MoveMouseRelative,ms=>Pause(ms));
        }

        internal static void RunQuick(int seconds, int interval, Func<bool> cancelled, Action<string> report,bool skinning=false,QuickRoutePlan plan=null,bool vendorFirst=false,bool repairFirst=false,QuickKillCounter killCounter=null,QuickBreakSchedule breakSchedule=null,QuickHunterState hunterState=null,QuickClockExit clockExit=null,LootMeter sessionLoot=null)
        {
            if(hunterState==null)hunterState=new QuickHunterState();
            int intervalMax=plan==null?0:plan.SkillIntervalMaxEffective;
            if(killCounter==null)killCounter=new QuickKillCounter();killCounter.BeginRun();
            if(plan==null)throw new InvalidOperationException("请先手动配置固定打怪巡航路线，再点击开始。");plan.Validate(true);plan=plan.Clone();hunterState.Pet.PetFirst=plan.PetFirst;hunterState.Pet.Configure(plan.RevivePetAfterDeath,plan.RevivePetKey,plan.SummonPetKey,plan.RevivePetWithCommand);
            string vendorCheckpointPath=QuickVendorCheckpoint.LocalPath;
            bool directPatrol=!vendorFirst&&!repairFirst&&File.Exists(vendorCheckpointPath+".patrol");
            var savedTrip=QuickVendorCheckpoint.Load(vendorCheckpointPath);
            if(savedTrip!=null&&(directPatrol||!savedTrip.MatchesService(plan))){
                QuickVendorCheckpoint.Save(vendorCheckpointPath,null);savedTrip=null;
                report("旧NPC行程已清除，使用当前保存路线。");
            }
            WindowInfo window = OpenTelemetry();Native.RequireInputIntegrity(window.ProcessId);
            Action<string> nativeReport=report;var backend = new WindowsInputBackend(window, message=>nativeReport(message));
            FarmObservation anchor = Snapshot();
            bool obsoleteRepair=savedTrip!=null&&savedTrip.ObsoleteEmergencyRepair(plan,anchor);
            bool obsoleteSale=savedTrip!=null&&savedTrip.ObsoleteAutomaticSale(plan,anchor);
            if(obsoleteRepair||obsoleteSale){QuickVendorCheckpoint.Save(vendorCheckpointPath,null);savedTrip=null;}
            if(savedTrip!=null){savedTrip.Plan.OrderedPatrol=plan.OrderedPatrol;savedTrip.Plan.ManaBelowPercent=plan.ManaBelowPercent;savedTrip.Plan.ManaResumePercent=plan.ManaResumePercent;savedTrip.Plan.DrinkKey=plan.DrinkKey;savedTrip.Plan.RestBelowPercent=plan.RestBelowPercent;savedTrip.Plan.MaintainTrueshot=plan.MaintainTrueshot;savedTrip.Plan.TrueshotKey=plan.TrueshotKey;savedTrip.Plan.HunterMode=plan.HunterMode;savedTrip.Plan.RevivePetAfterDeath=plan.RevivePetAfterDeath;savedTrip.Plan.RevivePetWithCommand=plan.RevivePetWithCommand;savedTrip.Plan.RevivePetKey=plan.RevivePetKey;savedTrip.Plan.SummonPetKey=plan.SummonPetKey;savedTrip.Plan.UseRogueVanish=plan.UseRogueVanish;savedTrip.Plan.NoChatCombat=plan.NoChatCombat;savedTrip.Plan.SkinWithInteract=plan.SkinWithInteract;savedTrip.Plan.StartAttackKey=plan.StartAttackKey;savedTrip.Plan.LastTargetKey=plan.LastTargetKey;savedTrip.Plan.StopAttackKey=plan.StopAttackKey;savedTrip.Plan.RangedCombat=plan.RangedCombat;savedTrip.Plan.SkillRows=plan.SkillRows;savedTrip.Plan.RandomRoutes=plan.RandomRoutes;savedTrip.Plan.RouteVariation=plan.RouteVariation;savedTrip.Plan.RandomRouteSeed=plan.RandomRouteSeed;savedTrip.Plan.TimedBreaks=plan.TimedBreaks;savedTrip.Plan.OnlineHoursMin=plan.OnlineHoursMin;savedTrip.Plan.OnlineHoursMax=plan.OnlineHoursMax;savedTrip.Plan.OfflineHoursMin=plan.OfflineHoursMin;savedTrip.Plan.OfflineHoursMax=plan.OfflineHoursMax;savedTrip.Plan.ClockExitEnabled=plan.ClockExitEnabled;savedTrip.Plan.ClockExitFrom=plan.ClockExitFrom;savedTrip.Plan.ClockExitTo=plan.ClockExitTo;savedTrip.Plan.Validate(true);plan=savedTrip.Plan.Clone();}
            bool skipUnavailableSkin=skinning&&(plan.SkinWithInteract?(!anchor.InteractBindingKnown||!anchor.InteractBindingCorrect):(!anchor.SkinBindingKnown||!anchor.SkinBindingCorrect));
            if(skipUnavailableSkin)skinning=false;
            if(!directPatrol&&savedTrip==null&&!vendorFirst&&!repairFirst&&!anchor.BagFull&&!QuickVendorCheckpoint.NeedsRepair(anchor)){
                QuickVendorSettings service;
                var back=QuickServicePaths.StartReturn(plan,anchor,out service);
                if(back!=null&&back.Points.Count>1&&service.Enabled)
                    savedTrip=new QuickVendorCheckpoint{Plan=plan.Clone(),Repair=service==plan.Repair,Returning=true,
                        Path=back,Next=1,Outbound=QuickRouteVariants.Service(plan,service)};
            }
            var routeFollower=new QuickRouteFollower(plan,anchor,directPatrol);
            var engine = new QuickCombat(anchor, interval,skinning,routeFollower,plan.OpeningKeys,plan.LoopKeys,plan.RestBelowPercent,QuickCombat.ConfiguredKey(plan.DrinkKey),false,plan.SkillRows,plan.RangedCombat,plan.HunterMode,hunterState,intervalMax);
            engine.BeginPatrol();
            var meleeApproach=new MeleeApproach();
            var safety = new InputFailureLatch();
            var stream=new QuickTelemetryStream(Snapshot,()=>clock.ElapsedMilliseconds,anchor);
            chatReader=stream.Read;
            Func<FarmObservation> read = () => { if(cancelled())throw new InvalidOperationException("用户停止。");return stream.Read(); };
            Func<GrindInputGuard> guard = () => new GrindInputGuard(backend,read,()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),safety,anchor.MapId,anchor.MapMode,anchor.Zone);
            input=guard();
            var searchMotion=new QuickForwardMotion(backend,()=>RequireInput().Ensure(),safety,o=>!engine.ShouldAcquire(o,clock.ElapsedMilliseconds),plan.RestBelowPercent);
            string directory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime");Directory.CreateDirectory(directory);
            string prefix=Path.Combine(directory,"quick-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            using(var frames=new StreamWriter(prefix+"-frames.tsv",false,new UTF8Encoding(false)))
            using(var journal=new StreamWriter(prefix+".log",false,new UTF8Encoding(false)))
            {
                nativeReport=message=>{journal.WriteLine(DateTimeOffset.Now.ToString("HH:mm:ss.fff")+" [input] "+message);journal.Flush();};
                Action<string> write=message=>{journal.WriteLine(DateTimeOffset.Now.ToString("HH:mm:ss.fff")+" "+message);journal.Flush();report(message);};
                frames.WriteLine("time\tsequence\thealth\tcombat\tdead\tghost\ttargetExists\ttargetToken\ttargetName\ttargetDeadKnown\ttargetDead\tattackable\tcastSuccess\tdeathToken\tdeathCount\tx\ty\tkillCreditNameHash\tkillCredits\tlootOpened\tchatOpen\tlootClosed\tskinKnown\tskinnable\tskinSuccess\tcastFailed\tfoodCount\ttargetReaction\tfacing\tclaimKnown\tclaimedByOther\ttargetCombatKnown\ttargetCombat\tvictimKnown\ttargetsPlayer\tgearKnown\tgearRed\tdurability\tactionKnown\tactionReady\tactionUsable\trangeKnown\tinRange\trangeError\tpetKnown\tpetExists\tpetDead\ttargetPetVictimKnown\ttargetTargetsPet\tcastingKnown\tcasting\tchanneling\tpetInputLocked\ttooClose\tpetUnderAttack\ttargetIsPlayer\tattackabilityKnown\tpetTargetsPlayer");

                try
                {
                    write("固定路线："+plan.Route.Name+"，路点"+plan.Route.Points.Count+(plan.OrderedPatrol?"，按录制顺序循环，末点回起点":"，洗牌巡航，避开最近最多三个点")+"；允许偏离"+(plan.CorridorWidth*100).ToString("F2")+"坐标点。");
                    if(obsoleteRepair)write("已取消过期低耐久修理行程：当前最低装备耐久="+(anchor.Durability/100.0).ToString("F2")+"%，无红装且背包未满；按当前巡航方案继续，位于NPC途中时沿录制路线返回。");
                    if(obsoleteSale)write("已取消过期包满售卖去程：当前背包未满且装备仍可用；已录NPC路线保留，使用当前巡航方案，位于NPC途中时沿录制路线返回。");
                    QuickRoutePlan.Save(prefix+"-patrol.json",plan);
                    if(breakSchedule!=null){breakSchedule.Configure(plan);write(breakSchedule.Summary);}
                    if(clockExit!=null)write(clockExit.Summary);
                    if(plan.RandomRoutes){string variants=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"random-routes");QuickRouteVariants.Export(variants,"patrol",QuickRouteVariants.For(plan,plan.Route,20));if(plan.Vendor.RouteComplete)QuickRouteVariants.Export(variants,"npc",QuickRouteVariants.For(plan,QuickRouteVariants.Service(plan,plan.Vendor),10));}
                    if(plan.RevivePetAfterDeath&&!anchor.PetCallFeedbackSupported)throw new InvalidOperationException("召唤/复活宠物需要新版状态数据，请/reload加载0.5.16插件。");
                    if(plan.RevivePetAfterDeath)write(plan.PetFirst?"角色复活后E→Q→静候11秒→吃喝→8→巡航":"宠物恢复已启用：循环中宝宝死亡优先复活；角色复活后吃喝至满血，固定E→Q→等待11秒→8雄鹰守护，然后循环打怪；平时宝宝死亡先完成战斗，脱战复活后同样静候11秒。");
                    if((plan.HunterMode||plan.RangedCombat)&&!anchor.PetVictimSupported)write("近战协助宠物需要/reload加载0.5.17；当前缺少宠物受袭身份，不猜测其他玩家的怪物。");
                    if(plan.HunterMode&&(!anchor.ExtendedActionRanges||!anchor.RangeErrorSupported||!anchor.ExtendedActionStates))throw new InvalidOperationException("猎人模式需要新版射程和技能冷却数据，请在游戏输入/reload加载0.5.14插件后开始。");
                    if(plan.HunterMode)write("猎人模式：复活后恢复满血按8雄鹰守护；战斗中实际掉血才切换1、2；正常按技能行执行，冷却等待、距离不足先接近。");
                    if(anchor.BagFull&&!plan.Vendor.Enabled)throw new InvalidOperationException("背包已满，请先填写并启用售卖NPC坐标。");
                    if(!anchor.ChatOpenKnown||anchor.ChatOpen)throw new InvalidOperationException("请先关闭聊天输入框，并确认新版插件已加载。");
                    if(anchor.InteractBindingKnown&&!anchor.InteractBindingCorrect)throw new InvalidOperationException(GrindInputGuard.InteractBindingError);
                    write(anchor.InteractBindingKnown?"已核对当前角色：F＝与目标互动。":"当前插件未提供F键核验；请更新插件并/reload。换角色后须确认F＝与目标互动。");
                    if(!plan.RangedCombat&&anchor.ClickToMoveKnown&&!anchor.ClickToMoveEnabled)throw new InvalidOperationException("当前游戏未启用“点击移动”(autoInteract)，F不能承担自动接近。请在游戏控制设置中启用后重试。");
                    write(anchor.ClickToMoveKnown?(anchor.ClickToMoveEnabled?"已核对当前角色：点击移动已启用。":"点击移动已关闭；远程技能仍可施放，靠近尸体拾取需另行核对移动设置。") :"当前插件未提供点击移动回读；请更新插件并/reload后核对。");
                    if(!plan.RangedCombat&&!anchor.MeleeEventsKnown)throw new InvalidOperationException("游戏尚未加载普攻命中检测。请在游戏输入 /reload 后重试，避免只普攻不放技能。");
                    if(skipUnavailableSkin)write("当前所选剥皮按键尚未确认，本轮跳过剥皮，继续打怪和拾取；请检查F交互或7剥皮技能设置。");
                    if(anchor.FoodCount==0)write("食物库存为0，允许开始；低血量时原地自然恢复，恢复后继续。");
                    RouteDocument recoveryRoute=null;
                    string recoveryPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-corpse-route.json");
                    if(File.Exists(recoveryPath))
                    {
                        try{var configured=RouteStore.Load(recoveryPath);if(QuickRecovery.RouteMatches(configured,anchor))recoveryRoute=configured;else if(configured.RouteId=="recorded-ghost")throw new InvalidOperationException("跑尸录制路线与当前地图不匹配，请在跑尸路线页重新录制。");else write("忽略不匹配的旧跑尸路线；死亡后使用记录的实际死亡点。");}
                        catch(Exception ex){throw new InvalidOperationException("跑尸路线无法使用，请检查或重新录制："+ex.Message);}
                    }
                    else write("跑尸按实际死亡点导航，不要求另行录制墓地路线。");
                    if(recoveryRoute!=null&&plan.RandomRoutes)QuickRouteVariants.Export(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"random-routes"),"corpse",QuickRouteVariants.For(plan,recoveryRoute,5));
                    if(plan.UseSecondCorpse&&(recoveryRoute==null||!QuickRecovery.RouteMatches(plan.SecondCorpseRoute,anchor)))throw new InvalidOperationException("请为当前地图录制两条跑尸路线。");
                    if(plan.UseSecondCorpse)write("已启用双墓地，释放灵魂后按起点选择录制原路。");
                    if(recoveryRoute!=null)write("已加载跑尸路线；沿已录路点返回，再接近本轮死亡点，不与灵魂医者交互。");
                    write(plan.NoChatCombat?"战斗无聊天模式：开始攻击="+plan.StartAttackKey+"，上一个目标="+plan.LastTargetKey+"，停止攻击="+plan.StopAttackKey+"；拾取F、剥皮"+(!skinning?"已关闭":plan.SkinWithInteract?"F交互":"7技能键")+"。":"战斗命令模式；可在技能设置配置快捷键后启用无聊天模式。");
                    if(!plan.HunterMode&&!plan.RangedCombat)write("还击优先：主动作条第10格放还击、绑定0；更新插件并/reload后输入 /wowprobe riposte on 启用本次会话反馈。未启用或状态未知时不会盲按0。");
                    write(plan.Vendor.Enabled?"包满自动前往售卖NPC，确认空位恢复后返回；修理按独立设置执行。":"未启用售卖NPC；包满将停止，请在自动售卖页填写商人坐标。");
                    write(plan.RangedCombat?"战斗类型：远程英雄，按射程接近并执行可用技能；不等待近战命中，不执行盗贼专用按键。":"战斗类型：近战英雄，确认接触后执行技能行。");
                    if(plan.RangedCombat)write("远程动作回读：射程已知="+anchor.ActionRangeKnownMask+"，射程内="+anchor.ActionsInRangeMask+"，自动射击开启="+anchor.RepeatingMask+"，远程栏="+anchor.RangedActionsMask+"，近战栏="+anchor.MeleeActionsMask+"；全零时请更新插件并/reload。");
                    write("技能设置：开场="+plan.OpeningKeys+"，循环="+plan.LoopKeys+"，间隔="+interval+"ms。生命="+anchor.Health+"%（"+(anchor.VisualHealth?"原生血条画面":"API")+"）；脱战低于"+plan.RestBelowPercent+"%吃喝。");
                    Activate(window.Handle);
                    for(int i=5;i>0;i--)
                    {
                        var ready=read();
                        if(backend.IsEmergencyPressed()||!ready.Fresh||!ready.KnownCore||ready.ReadFailures!=0||!MapIdentity.Matches(ready.MapId,ready.MapMode,ready.Zone,anchor.MapId,anchor.MapMode,anchor.Zone))throw new InvalidOperationException("倒计时期间急停或状态失效。");
                        write(i+"秒后开始，保持游戏前台，F12急停。");Thread.Sleep(1000);
                    }
                    input.Ensure();
                    if(cancelled())return;
                    if(directPatrol||vendorFirst||repairFirst)File.Delete(vendorCheckpointPath+".patrol");
                    if(directPatrol)write("重置所属阶段生效，跳过NPC断点和位置推断，直接开始巡航。");
                    long end=seconds<=0?long.MaxValue:clock.ElapsedMilliseconds+seconds*1000L;var deathRate=new QuickDeathRate();int reportedKills=0,reportedLoots=0,reportedSkins=0,frameSequence=-1,completedKills=0,completedLoots=0,completedSkins=0,recoveries=0;bool petRecallSent=false;uint picturedToken=0,autoAttackToken=0,protectedPlayer=0;bool restMovementStopped=false;
                    QuickRecovery recovery=null;
                    long nextAura=0;bool auraUnknown=false;
                    var meter=sessionLoot??new LootMeter();meter.Resume();QuickVendorEngine vendorTrip=null;bool vendorDefending=false,suppressFullBagSale=false;
                    int routeRevision=0;bool breakPendingLogged=false;
                    long recoveryLoadingUntil=-1,observationLostAt=-1;
                    while((clock.ElapsedMilliseconds<end||vendorTrip!=null||recovery!=null)&&!cancelled())
                    {
                        try
                        {
                        if(clockExit!=null&&clockExit.Due(DateTime.Now)){searchMotion.Stop();CancelQuickMovement(backend,hunterState.Pet);write("定时退出：到点，取消当前任务并释放按键，转入退出游戏流程。");RunClockExit(clockExit,()=>cancelled(),write);return;}
                        if(breakSchedule!=null){breakSchedule.Tick(QuickBreakSchedule.ClockNow);breakSchedule.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-session.json"));if(breakSchedule.Due&&!breakPendingLogged){write("本轮在线时长已到，等待当前战斗或跑尸完成后下线休息。");breakPendingLogged=true;}}
                        if(routeRevision!=routeFollower.RouteRevision){routeRevision=routeFollower.RouteRevision;write("巡航选择："+QuickRandom.Label(routeFollower.ChosenRoute)+"，已完成"+routeFollower.Laps+"圈。");}
                        if(recovery!=null&&clock.ElapsedMilliseconds<recoveryLoadingUntil)
                        {
                            if(backend.IsEmergencyPressed())throw new InvalidOperationException("复活过渡期间急停。");if(!backend.IsTargetForeground())throw new InvalidOperationException("复活过渡期间失焦。");
                            bool healthy=false;try{var transition=stream.Read();healthy=transition!=null&&transition.Fresh&&transition.KnownCore&&transition.ReadFailures==0;}catch(InvalidOperationException){}
                            if(!healthy){Thread.Sleep(80);continue;}input=guard();
                        }
                        FarmObservation observed=null;
                        try{input.Ensure();observed=read();if(observed==null||!observed.Fresh||!observed.KnownCore||observed.ReadFailures!=0)throw new InvalidOperationException("CLI observations are unavailable, unknown or stale.");}
                        catch(InvalidOperationException ex)
                        {
                            if(backend.IsEmergencyPressed()||!backend.IsTargetForeground()||safety.Faulted||(ex.Message!="CLI observations are unavailable, unknown or stale."&&ex.Message!="屏幕状态已超时。"))throw;
                            searchMotion.Stop();if(observationLostAt<0){observationLostAt=clock.ElapsedMilliseconds;write("游戏状态暂不可读，暂停输入并自动重读，恢复后继续。");}
                            input=guard();Thread.Sleep(80);continue;
                        }
                        if(observationLostAt>=0){observationLostAt=-1;write("游戏状态已恢复，继续核验当前动作。");}
                        meter.Tick(clock.ElapsedMilliseconds,!observed.PlayerDead&&!observed.PlayerGhost&&recovery==null&&vendorTrip==null&&savedTrip==null,goldFrame,write);hunterState.Observe(observed);
                        searchMotion.Observe(observed);
                        if(breakSchedule!=null&&breakSchedule.RequestLogout(observed.InCombat,observed.PlayerDead||observed.PlayerGhost||recovery!=null||hunterState.Pet.Required,observed.Casting||observed.Channeling)){searchMotion.Stop();CancelQuickMovement(backend,hunterState.Pet);breakSchedule.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-session.json"),true);write("已脱战，转入定时下线流程；NPC断点保留。");return;}
                        if(observed.Sequence!=frameSequence)
                        {
                            frameSequence=observed.Sequence;
                            frames.WriteLine(String.Join("\t",new object[]{DateTimeOffset.Now.ToString("HH:mm:ss.fff"),observed.Sequence,observed.Health,observed.InCombat,observed.PlayerDead,observed.PlayerGhost,observed.TargetExists,observed.TargetToken,observed.TargetName,observed.TargetDeadKnown,observed.TargetDead,observed.TargetCanAttack,observed.CastSuccess,observed.DeathToken,observed.TargetDeaths,observed.X,observed.Y,observed.KillCreditNameHash,observed.KillCredits,observed.LootOpened,observed.ChatOpen,observed.LootClosed,observed.SkinKnown,observed.Skinnable,observed.SkinSuccess,observed.CastFailed,observed.FoodCount,observed.TargetReaction,observed.Facing,observed.TargetClaimKnown,observed.TargetClaimedByOther,observed.TargetCombatKnown,observed.TargetInCombat,observed.TargetVictimKnown,observed.TargetTargetsPlayer,observed.GearKnown,observed.GearRed,observed.Durability,observed.KnownActionsMask,observed.ReadyActionsMask,observed.UsableActionsMask,observed.ActionRangeKnownMask,observed.ActionsInRangeMask,observed.RangeErrorActive,observed.PetStateKnown,observed.PetExists,observed.PetDead,observed.TargetPetVictimKnown,observed.TargetTargetsPet,observed.CastingKnown,observed.Casting,observed.Channeling,hunterState.Pet.InputLocked,observed.TooClose,observed.PetUnderAttack,observed.TargetIsPlayer,observed.AttackabilityKnown,observed.PetTargetsPlayer}));frames.Flush();
                            if(observed.TargetExists&&observed.TargetToken!=picturedToken){picturedToken=observed.TargetToken;write("观察目标："+observed.TargetName+" token="+picturedToken+" reaction="+observed.TargetReaction+" 玩家="+(observed.AttackabilityKnown?observed.TargetIsPlayer.ToString():"未知"));}
                        }
                        if(!observed.PetTargetsPlayer)petRecallSent=false;
                        if(observed.PetTargetsPlayer&&!observed.PlayerDead&&!observed.PlayerGhost&&!hunterState.Pet.InputLocked){
                            searchMotion.Stop();
                            if(!petRecallSent&&observed.ChatOpenKnown&&!observed.ChatOpen){
                                input=guard();
                                if(plan.NoChatCombat)Pulse(backend,QuickCombatHotkeys.Key(plan.StopAttackKey),QuickTimings.Press());
                                else ChatChecked(backend,"/petfollow",null);
                                write("宠物目标为玩家或玩家控制单位，暂停攻击。已请求召回，请核对停攻宏包含 /petfollow。");
                                petRecallSent=true;
                            }
                            Pause(100);continue;
                        }
                        if(!QuickCombat.HostilePlayerSelected(observed))protectedPlayer=0;
                        else if(protectedPlayer!=observed.TargetToken&&observed.ChatOpenKnown&&!observed.ChatOpen&&!hunterState.Pet.InputLocked){
                            searchMotion.Stop();input=guard();
                            var verify=read();
                            if(!QuickCombat.HostilePlayerSelected(verify)||verify.TargetToken!=observed.TargetToken||!verify.ChatOpenKnown||verify.ChatOpen)continue;
                            if(plan.NoChatCombat)Pulse(backend,QuickCombatHotkeys.Key(plan.StopAttackKey),QuickTimings.Press());
                            else ChatChecked(backend,"/stopattack",null);
                            protectedPlayer=observed.TargetToken;autoAttackToken=0;
                            write("跳过敌对玩家 "+observed.TargetName+"，已发送停攻指令，不对玩家反击。");
                            continue;
                        }
                        if(recovery!=null||observed.PlayerDead||observed.PlayerGhost)
                        {
                            if(recovery==null)
                            {
                                vendorTrip=null;vendorDefending=false;
                                CancelQuickMovement(backend,hunterState.Pet);
                                if(!deathRate.TryRecover(clock.ElapsedMilliseconds))throw new InvalidOperationException("10分钟内连续三次复活后再次死亡，停止检查装备、补给及怪物强度。");recoveries++;
                                if(observed.PlayerDead&&!observed.PlayerGhost){RouteFiles.Save(prefix+"-death-"+recoveries+".json",new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{map_id=observed.MapId,map_mode=observed.MapMode,zone=observed.Zone,x=observed.X,y=observed.Y,recorded_at=DateTimeOffset.Now.ToString("o"),source="observed_player_death"}));write("已记录实际死亡坐标；释放后保持幽魂，回死亡点接受尸体复活，不与灵魂医者交互。");}
                                var route=recoveryRoute;if(route!=null&&plan.RandomRoutes&&!plan.UseSecondCorpse){var variants=QuickRouteVariants.For(plan,route,5);int choice=QuickRandom.Next(variants.Count);route=variants[choice];write("跑尸选择："+QuickRandom.Label(choice));}
                                recovery=new QuickRecovery(route,plan.Calibration.Clone(),observed,true);
                                if(plan.UseSecondCorpse)recovery.EnableSecond(plan.SecondCorpseRoute,observed.PlayerGhost,s=>write(s));
                                write("确认死亡/幽魂，开始第"+recoveries+"次跑尸复活。");
                            }
                            read();var op=ReadOperations();var rc=recovery.Step(op,clock.ElapsedMilliseconds);
                            if(rc.Action==QuickRecoveryAction.Stop)throw new InvalidOperationException(rc.Reason);
                            if(rc.Action==QuickRecoveryAction.Complete)
                            {completedKills+=engine.Kills;completedLoots+=engine.Loots;completedSkins+=engine.Skins;routeFollower.Resume();engine=new QuickCombat(observed,interval,skinning,routeFollower,plan.OpeningKeys,plan.LoopKeys,plan.RestBelowPercent,QuickCombat.ConfiguredKey(plan.DrinkKey),false,plan.SkillRows,plan.RangedCombat,plan.HunterMode,hunterState,intervalMax);autoAttackToken=0;recovery=null;write(rc.Reason);input=guard();continue;}
                            if(rc.Action==QuickRecoveryAction.None){Thread.Sleep(60);continue;}
                            write(rc.Reason);
                            input=new GrindInputGuard(backend,()=>{var f=read();if(!QuickRecovery.Matches(rc,ReadOperations()))throw new InvalidOperationException("复活动作状态变化。");return f;},()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),safety,anchor.MapId,anchor.MapMode,anchor.Zone);
                            try
                            {
                                if(rc.Action==QuickRecoveryAction.Key)Pulse(backend,rc.Key,rc.Hold);
                                else {var point=new Point(client.X+rc.Region.X+rc.Region.Width/2,client.Y+rc.Region.Y+rc.Region.Height/2);write("复活鼠标目标：屏幕("+point.X+","+point.Y+") 按钮="+rc.Region);input.Click(point,false,p=>Native.ClientBounds(target)==client&&client.Contains(p),Native.MoveMouse,Native.SendMouseButton);write("复活点击已发送，尚未确认存活。");}
                            }
                            catch(InvalidOperationException ex)
                            {if((ex.Message!="复活动作状态变化。"&&ex.Message!="CLI observations are unavailable, unknown or stale."&&ex.Message!="屏幕状态已超时。")||rc.Action!=QuickRecoveryAction.Click||safety.Faulted||backend.IsEmergencyPressed()||!backend.IsTargetForeground())throw;write("复活点击状态变化："+ex.Message+"；重新读取按钮后再尝试。");}
                            input=guard();if(rc.Action==QuickRecoveryAction.Click){recoveryLoadingUntil=clock.ElapsedMilliseconds+8000;Thread.Sleep(80);}else Pause(80);continue;
                        }
                        bool brokenGear=QuickVendorCheckpoint.NeedsRepair(observed);
                        if(brokenGear&&hunterState.Pet.InputLocked&&hunterState.Pet.WaitForRevive(observed,clock.ElapsedMilliseconds)!=null){Thread.Sleep(100);continue;}
                        bool recoverForRepair=brokenGear&&!observed.InCombat&&(observed.Health<=50||engine.IsResting||engine.HunterRecoveryPending);
                        if(brokenGear&&!recoverForRepair&&observed.Durability==0&&(observed.Casting||observed.Channeling)){
                            searchMotion.Stop();input=guard();
                            if(observed.ChatOpenKnown&&!observed.ChatOpen)Pulse(backend,QuickMovement.Forward,80);
                            Pause(300);continue;
                        }
                        if(brokenGear&&plan.Vendor.Enabled){plan.Repair=plan.Vendor.Clone();plan.Repair.Enabled=true;}
                        if(vendorTrip==null&&savedTrip!=null){vendorTrip=new QuickVendorEngine(savedTrip,ReadOperations());
                            if(!vendorTrip.AvoidCombat&&savedTrip.AutomaticSale&&!savedTrip.Repair&&!savedTrip.Returning){savedTrip=vendorTrip.Checkpoint;QuickVendorCheckpoint.Save(vendorCheckpointPath,savedTrip);write("包满售卖已按当前坐标重新接入录制路线。");}if(vendorTrip.Urgent){if(vendorTrip.AvoidCombat)autoAttackToken=uint.MaxValue;searchMotion.Stop();
                            if(savedTrip.Returning)write("低耐久优先：取消旧返程，沿完整路线折返修理NPC。");
                            savedTrip=vendorTrip.Checkpoint;QuickVendorCheckpoint.Save(vendorCheckpointPath,savedTrip);}
                        write("恢复"+vendorTrip.RouteSummary);vendorFirst=repairFirst=false;write((vendorTrip.Urgent?"紧急修理已按当前位置重算去程。":"已恢复未完成NPC行程，继续原路线。")+"背包满="+observed.BagFull+"，耐久="+observed.Durability+"，当前耐久≤15%="+brokenGear+"，已在返程="+savedTrip.Returning);}
                        bool needRepair=plan.Repair.Enabled&&(repairFirst||brokenGear);
                        if(!observed.BagFull)suppressFullBagSale=false;
                        if(vendorTrip==null&&(brokenGear||!engine.HunterRecoveryPending&&!engine.IsStealthRecovery)&&(!observed.InCombat||brokenGear)&&!observed.Casting&&!observed.Channeling&&(needRepair||plan.Vendor.Enabled&&(vendorFirst||observed.BagFull&&!suppressFullBagSale)))
                        {
                            searchMotion.Stop();CancelQuickMovement(backend,hunterState.Pet);routeFollower.Interrupt(observed);vendorTrip=new QuickVendorEngine(plan,ReadOperations(),needRepair,!vendorFirst&&!repairFirst,brokenGear,false,!needRepair&&!vendorFirst&&observed.BagFull);write(vendorTrip.RouteSummary);if(vendorTrip.AvoidCombat)autoAttackToken=uint.MaxValue;if(needRepair)repairFirst=false;else vendorFirst=false;completedKills+=engine.Kills;completedLoots+=engine.Loots;completedSkins+=engine.Skins;
                            engine=new QuickCombat(observed,interval,skinning,null,plan.OpeningKeys,plan.LoopKeys,plan.RestBelowPercent,QuickCombat.ConfiguredKey(plan.DrinkKey),true,plan.SkillRows,plan.RangedCombat,plan.HunterMode,hunterState,intervalMax);engine.UseServiceCombat(plan);vendorDefending=false;write(needRepair?(brokenGear?"最低耐久"+(observed.Durability/100.0).ToString("F2")+"%触发修理：前往NPC。":"手动修理请求：前往NPC。"):observed.BagFull?"背包已满触发售卖：沿巡航路点接入录制起点，前往NPC，沿途正常寻怪战斗。":"手动售卖请求：前往NPC。");
                        }
                        if(vendorTrip!=null&&(brokenGear||vendorTrip.AvoidCombat||!engine.HunterRecoveryPending))
                        {
                            bool wasUrgent=vendorTrip.Urgent,wasAvoiding=vendorTrip.AvoidCombat;vendorTrip.PrioritizeBrokenGear(observed);
                            if(!wasUrgent&&vendorTrip.Urgent||!wasAvoiding&&vendorTrip.AvoidCombat){
                                searchMotion.Stop();savedTrip=vendorTrip.Checkpoint;QuickVendorCheckpoint.Save(vendorCheckpointPath,savedTrip);
                                write("低耐久优先：已保存前往修理NPC的新断点。");
                            }
                            if(vendorTrip.AvoidCombat&&!recoverForRepair){vendorDefending=false;if(!wasAvoiding||autoAttackToken!=0){input=guard();if(plan.NoChatCombat)Pulse(backend,QuickCombatHotkeys.Key(plan.StopAttackKey),QuickTimings.Press());else ChatChecked(backend,"/stopattack",null);autoAttackToken=0;write("装备耐久为0：停止缠斗，沿售卖路线持续前往NPC修理。");}}
                            bool transit=vendorTrip.PatrolTravel;
                            bool restForTrip=plan.LowMana(observed)||observed.Health<plan.RestBelowPercent||engine.HunterRecoveryPending;
                            bool roadside=transit&&!observed.InCombat&&!vendorDefending&&!plan.Forbidden(observed)&&QuickCombat.CanAcquire(observed,plan.AttackHostile);
                            if(!vendorDefending&&(recoverForRepair||!vendorTrip.AvoidCombat&&(observed.InCombat||roadside||transit&&restForTrip))){
                                completedKills+=engine.Kills;completedLoots+=engine.Loots;completedSkins+=engine.Skins;
                                engine=new QuickCombat(observed,interval,skinning,null,plan.OpeningKeys,plan.LoopKeys,plan.RestBelowPercent,QuickCombat.ConfiguredKey(plan.DrinkKey),true,plan.SkillRows,plan.RangedCombat,plan.HunterMode,hunterState,intervalMax);engine.UseServiceCombat(plan,recoverForRepair);vendorDefending=true;
                                write(observed.InCombat?"商人途中受到攻击，优先反击。":restForTrip?"商人途中先恢复。":"商人途中发现可攻击怪物，按巡航设置战斗。");
                            }else
                            if(vendorDefending&&!observed.InCombat&&!engine.HasActiveWork&&!plan.LowMana(observed)&&observed.Health>=plan.RestBelowPercent){completedKills+=engine.Kills;completedLoots+=engine.Loots;completedSkins+=engine.Skins;engine=new QuickCombat(observed,interval,skinning,null,plan.OpeningKeys,plan.LoopKeys,plan.RestBelowPercent,QuickCombat.ConfiguredKey(plan.DrinkKey),true,plan.SkillRows,plan.RangedCombat,plan.HunterMode,hunterState,intervalMax);vendorTrip.ResumeAfterCombat(ReadOperations(),clock.ElapsedMilliseconds);savedTrip=vendorTrip.Checkpoint;QuickVendorCheckpoint.Save(vendorCheckpointPath,savedTrip);vendorDefending=false;}
                            if(!vendorDefending)
                            {
                                if(!hunterState.Pet.InputLocked&&vendorTrip.ScanDue(observed,clock.ElapsedMilliseconds)){
                                    input=guard();Pulse(backend,9,QuickTimings.Press());Pause(120);continue;
                                }
                                var serviceFrame=ReadOperations();var vc=vendorTrip.Step(serviceFrame,clock.ElapsedMilliseconds,routeFollower.Plan);
                                savedTrip=vendorTrip.Checkpoint;QuickVendorCheckpoint.Save(vendorCheckpointPath,savedTrip);
                                if(vc.Action==QuickVendorAction.Stop)throw new InvalidOperationException(vc.Reason);
                                if(vc.Action==QuickVendorAction.Complete){observed=serviceFrame.Farm;suppressFullBagSale=observed.BagFull;vendorTrip=null;routeFollower.FinishService(observed,clock.ElapsedMilliseconds);engine=new QuickCombat(observed,interval,skinning,routeFollower,plan.OpeningKeys,plan.LoopKeys,plan.RestBelowPercent,QuickCombat.ConfiguredKey(plan.DrinkKey),suppressFullBagSale,plan.SkillRows,plan.RangedCombat,plan.HunterMode,hunterState,intervalMax);engine.BeginPatrol();write(vc.Reason+" 接入巡航点第"+routeFollower.TargetIndex+"点。");autoAttackToken=0;continue;}
                                if(vc.Action==QuickVendorAction.None){Pause(60);continue;}
                                write(vc.Reason);var activeVendor=vendorTrip;
                                input=new GrindInputGuard(backend,()=>{var f=read();if(!activeVendor.Matches(vc,ReadOperations(),vc.Action==QuickVendorAction.Select))throw new InvalidOperationException("商人操作状态变化。");return f;},()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),safety,anchor.MapId,anchor.MapMode,anchor.Zone);
                                try{if(vc.Action==QuickVendorAction.Select)ChatChecked(backend,vc.Text,null);else if(vc.Action==QuickVendorAction.Goods||vc.Action==QuickVendorAction.Repair){var point=new Point(client.X+vc.Region.X+vc.Region.Width/2,client.Y+vc.Region.Y+vc.Region.Height/2);input.Click(point,false,p=>Native.ClientBounds(target)==client&&client.Contains(p),Native.MoveMouse,Native.SendMouseButton);}else Pulse(backend,vc.Key,vc.Hold);activeVendor.ConfirmStealthCommand(vc);savedTrip=activeVendor.Checkpoint;QuickVendorCheckpoint.Save(vendorCheckpointPath,savedTrip);}
                                catch(InvalidOperationException ex){if(ex.Message!="商人操作状态变化。"||safety.Faulted||backend.IsEmergencyPressed()||!backend.IsTargetForeground())throw;input=guard();try{var edit=read();if(edit.ChatOpenKnown&&edit.ChatOpen)Pulse(backend,27,60);}catch{}CancelQuickMovement(backend,hunterState.Pet);}
                                input=guard();Pause(50);continue;
                            }
                        }
                        if(plan.MaintainTrueshot&&(vendorTrip==null&&!brokenGear||vendorDefending)){
                            if(!observed.TrueshotKnown&&!auraUnknown)write("强击光环状态未知，暂不按键。请确认猎人角色及插件已重载，必要时输入 /wowprobe aura on。");
                            auraUnknown=!observed.TrueshotKnown;
                            if(observed.TrueshotActive)nextAura=0;
                            if(clock.ElapsedMilliseconds>=nextAura&&!engine.IsResting&&!engine.IsStealthRecovery
                                &&!engine.HunterRecoveryPending&&!hunterState.Pet.InputLocked
                                &&QuickCombatHotkeys.MissingTrueshot(observed)&&QuickCombatHotkeys.MissingTrueshot(read())){
                                input=guard();Pulse(backend,QuickCombatHotkeys.Key(plan.TrueshotKey),QuickTimings.Press());
                                nextAura=clock.ElapsedMilliseconds+5000;
                                write("强击光环缺失，已按 "+plan.TrueshotKey+"，等待增益反馈。");
                                Pause(100);continue;
                            }
                        }
                        QuickCommand command=engine.Step(observed,clock.ElapsedMilliseconds);
                        if(autoAttackToken!=0&&plan.Forbidden(observed)&&!observed.TargetDead&&!observed.ChatOpen&&
                            !hunterState.Pet.InputLocked&&!observed.Casting&&!observed.Channeling&&command.Action!=QuickAction.Stop){
                            input=guard();
                            if(plan.NoChatCombat)Pulse(backend,QuickCombatHotkeys.Key(plan.StopAttackKey),QuickTimings.Press());
                            else ChatChecked(backend,"/stopattack",null);
                            autoAttackToken=0;write("已向禁打目标发送停止攻击指令，继续巡航。");
                        }
                        if(!engine.IsResting)restMovementStopped=false;
                        else searchMotion.Stop();
                        if(engine.HunterRecoveryPending&&(!observed.InCombat||hunterState.Pet.PriorityRequired||hunterState.Pet.PostDeathStarted))searchMotion.Stop();
                        if(completedKills+engine.Kills!=reportedKills){reportedKills=completedKills+engine.Kills;killCounter.Record(reportedKills);CancelQuickMovement(backend,hunterState.Pet);write("已确认目标死亡，窗口累计击杀="+killCounter.Total);}
                        if(completedLoots+engine.Loots!=reportedLoots){reportedLoots=completedLoots+engine.Loots;write("已确认拾取窗口完成，累计拾取="+reportedLoots);}
                        if(completedSkins+engine.Skins!=reportedSkins){reportedSkins=completedSkins+engine.Skins;write("已确认剥皮成功，累计剥皮="+reportedSkins);}
                        if(command.Action==QuickAction.Stop){searchMotion.Stop();write(command.Reason);break;}
                        if(command.Action==QuickAction.None){if(engine.IsResting&&!restMovementStopped){QuickRestPreparation.Wait(read,Pause,()=>Pulse(backend,QuickMovement.Forward,80));restMovementStopped=true;write("恢复等待：已停止移动，达到本次恢复目标后继续。");}if(command.Report)write(command.Reason);Pause(40);continue;}
                        bool keepMoving=!command.PauseForward&&(command.Action==QuickAction.Patrol||command.Action==QuickAction.RouteProbe||command.Action==QuickAction.Scan&&!observed.InCombat||command.Action==QuickAction.Turn&&!command.MouseTurn);
                        if(!keepMoving)searchMotion.Stop();
                        if(!QuickCombat.Matches(command,read())){searchMotion.Stop();CancelQuickMovement(backend,hunterState.Pet);Pause(40);continue;}
                        write(command.Reason+" 窗口累计击杀="+killCounter.Total);
                        if((command.Action==QuickAction.Face||command.Counterattack)&&!plan.HunterMode&&!plan.RangedCombat&&autoAttackToken!=command.Token)
                        {
                            input=guard();
                            try{if(plan.NoChatCombat){input=new GrindInputGuard(backend,()=>{var unit=read();if(plan.Forbidden(unit)||!GrindRecoveryPolicy.CanAttack(unit)||unit.TargetToken!=command.Token||QuickCombat.Contested(unit))throw new InvalidOperationException("CLI chat target context changed.");return unit;},()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),safety,anchor.MapId,anchor.MapMode,anchor.Zone);var startKey=QuickCombatHotkeys.Key(plan.StartAttackKey);if(command.Counterattack&&(startKey==70||startKey==55))throw new InvalidOperationException("反击普攻键不能使用F或7。");Pulse(backend,startKey,QuickTimings.Press());}else ChatChecked(backend,"/startattack",()=>{var unit=read();return !plan.Forbidden(unit)&&GrindRecoveryPolicy.CanAttack(unit)&&unit.TargetToken==command.Token&&!QuickCombat.Contested(unit);});}
                            catch(InvalidOperationException ex){if(ex.Message!="CLI chat target context changed."||safety.Faulted||backend.IsEmergencyPressed()||!backend.IsTargetForeground())throw;if(!plan.NoChatCombat&&CloseInterruptedChat(backend,guard()))write("普攻命令期间目标变化，已关闭输入框，重新核验目标。");continue;}
                            autoAttackToken=command.Token;write("已对核验目标开启普通攻击。");
                        }
                        bool commandUsesChat=command.UsePetReviveChat||!plan.NoChatCombat&&(command.Action==QuickAction.CorpseSelect||command.Action==QuickAction.Reacquire||command.Action==QuickAction.ReturnToRoute||command.Action==QuickAction.Scan&&observed.InCombat);
                        input=new GrindInputGuard(backend,()=>{var o=read();if(hunterState.Pet.InputLocked&&!command.InputStarted)throw new InvalidOperationException("目标状态变化，停止当前按键。");if(!(commandUsesChat?QuickCombat.MatchesChatCommand(command,o):QuickCombat.Matches(command,o)))throw new InvalidOperationException("目标状态变化，停止当前按键。");return o;},()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),safety,anchor.MapId,anchor.MapMode,anchor.Zone);
                        try
                        {
                            if(command.UsePetReviveChat){QuickPetInput.Prepare(read,Pause,()=>CancelQuickMovement(backend,hunterState.Pet));ChatChecked(backend,"/cast 复活宠物",()=>QuickCombat.MatchesChatCommand(command,read()),null,()=>{command.InputStarted=true;engine.HunterInputCompleted(command);});}
                            else if(command.Action==QuickAction.HunterRevivePet||command.Action==QuickAction.HunterSummonPet||command.Action==QuickAction.HunterAspect)
                                PetKeyChecked(backend,command,engine,hunterState.Pet,read);
                            else if(command.Action==QuickAction.StealthHold||command.Action==QuickAction.RangedStop){searchMotion.Stop();CancelQuickMovement(backend,hunterState.Pet);}
                            else if(command.Action==QuickAction.Vanish){Pulse(backend,54,80);}
                            else if(command.Action==QuickAction.ReturnToRoute){CancelQuickMovement(backend,hunterState.Pet);if(plan.NoChatCombat)Pulse(backend,QuickCombatHotkeys.ActionKey(command.Action,plan),QuickTimings.Press());else ChatChecked(backend,"/stopattack",()=>!read().InCombat);}
                            else if(command.Action==QuickAction.Reacquire||command.Action==QuickAction.CorpseSelect)
                            {CancelQuickMovement(backend,hunterState.Pet);if(plan.NoChatCombat)Pulse(backend,QuickCombatHotkeys.ActionKey(command.Action,plan),QuickTimings.Press());else if(command.Action==QuickAction.CorpseSelect&&!String.IsNullOrWhiteSpace(command.SelectName))ChatChecked(backend,"/targetexact "+command.SelectName,()=>!read().InCombat);else Chat(backend,"/targetlasttarget");}
                            else if(command.Action==QuickAction.Scan)
                            {
                                if(command.PatrolScan)RequireInput().Pulse(command.Key,80,()=>command.InputStarted=true);
                                else if(read().InCombat){searchMotion.Stop();Pulse(backend,9,80);}
                                else Pulse(backend,command.Key,80);
                            }
                            else if(command.Action==QuickAction.Patrol)
                            {
                                if(command.PauseForward){searchMotion.Stop();Pulse(backend,command.Key,command.Hold);}
                                else {searchMotion.Start();Pause(40);}
                            }
                            else if(command.Action==QuickAction.DetourTurn||command.MouseTurn)
                            {
                                CancelQuickMovement(backend,hunterState.Pet);var before=read();
                                bool turned=MouseLookInput.TurnWithFallback(()=>read().Facing,
                                    ()=>{RightMouseLook(backend,command.Key==39?120:-120,0);Pause(200);},
                                    ()=>{write("右键拖动未改变实际朝向，改用方向键转向并重新验证。");Pulse(backend,command.Key,350);Pause(200);});
                                var after=read();write("脱困转向观测："+before.Facing.ToString("F4")+" → "+after.Facing.ToString("F4")+"；实际转向="+turned+"，确认后才前进。");
                            }
                            else
                            {
                                bool detour=command.Action==QuickAction.BackOff||command.Action==QuickAction.DetourTurn||command.Action==QuickAction.DetourForward;
                                if(detour)CancelQuickMovement(backend,hunterState.Pet);
                                if((command.Action==QuickAction.Food||command.Action==QuickAction.Drink)&&!restMovementStopped){write("进食准备：等待坐标连续稳定1秒。");QuickRestPreparation.Wait(read,Pause,()=>Pulse(backend,QuickMovement.Forward,80));restMovementStopped=true;}
                                if(command.RouteMovement&&command.Action==QuickAction.Turn&&!command.PauseForward)searchMotion.Start();
                                int hold=command.Hold>0?command.Hold:command.Action==QuickAction.Turn?260:command.Action==QuickAction.BackOff?300:command.Action==QuickAction.DetourTurn?220:command.Action==QuickAction.DetourForward?600:80;
                                var beforeFace=command.Action==QuickAction.Face?read():null;
                                if(command.Riposte){var beforeRiposte=read();RequireInput().Pulse(command.Key,hold,()=>{command.InputStarted=true;engine.RiposteInputCompleted(beforeRiposte,clock.ElapsedMilliseconds);});}
                                else if(command.Action==QuickAction.Skill&&(command.RangedSkill||command.HunterSkill))RequireInput().Pulse(command.Key,hold,()=>command.InputStarted=true);else Pulse(backend,command.Key,hold);
                                if(beforeFace!=null)
                                {
                                    Pause(250);var afterFace=read();write("原交互流程：F后朝向="+beforeFace.Facing.ToString("F3")+"→"+afterFace.Facing.ToString("F3")+"；位置="+beforeFace.X.ToString("F5")+","+beforeFace.Y.ToString("F5")+"→"+afterFace.X.ToString("F5")+","+afterFace.Y.ToString("F5"));
                                    if((!plan.RangedCombat||command.AllowApproach)&&!command.MeleeConfirmed&&meleeApproach.Observe(command.Token,beforeFace,afterFace))
                                    {
                                        var activeCommand=command;
                                        input=new GrindInputGuard(backend,()=>{var fresh=read();if(!MeleeApproach.Valid(activeCommand.Token,fresh)||!QuickCombat.Matches(activeCommand,fresh))throw new InvalidOperationException("目标状态变化，停止当前按键。");return fresh;},()=>clock.ElapsedMilliseconds,ms=>Thread.Sleep(ms),safety,anchor.MapId,anchor.MapMode,anchor.Zone);
                                        var from=read();Pulse(backend,QuickMovement.Forward,700);Pause(100);var to=read();
                                        write("近战补足距离：沿本目标F实际接近时的朝向按↑700毫秒；位置="+from.X.ToString("F5")+","+from.Y.ToString("F5")+"→"+to.X.ToString("F5")+","+to.Y.ToString("F5"));
                                    }
                                }
                                if(command.Action==QuickAction.Face&&(plan.RangedCombat||plan.HunterMode)&&!command.AllowApproach)CancelQuickMovement(backend,hunterState.Pet);
                                if(command.HunterSkill)engine.HunterInputCompleted(command);
                                if(command.Action==QuickAction.Skill||command.Action==QuickAction.Face)autoAttackToken=command.Token;
                                if(command.Action==QuickAction.Food||command.Action==QuickAction.Drink)engine.RestInputCompleted(clock.ElapsedMilliseconds,command.Action==QuickAction.Food);
                                // Recheck target, contact and chase limits on the next frame;
                                // an accepted interaction key is not movement evidence.
                            }
                        }
                        catch(InvalidOperationException ex)
                        {
                            if((ex.Message!="目标状态变化，停止当前按键。"&&ex.Message!="CLI chat target context changed.")||safety.Faulted||backend.IsEmergencyPressed()||!backend.IsTargetForeground())throw;
                            searchMotion.Stop();
                            input=guard();
                            if(commandUsesChat&&CloseInterruptedChat(backend,input))write("目标在聊天命令期间变化，已关闭本工具打开的输入框，再重新核验。");
                            CancelQuickMovement(backend,hunterState.Pet);
                        }
                        input=guard();Thread.Sleep(40);
                        }
                        catch(InvalidOperationException ex)
                        {
                            if(!GrindRecoveryPolicy.TransientObservation(ex.Message)||safety.Faulted||backend.IsEmergencyPressed()||!backend.IsTargetForeground())throw;
                            searchMotion.Stop();input=guard();if(observationLostAt<0){observationLostAt=clock.ElapsedMilliseconds;write("动作期间状态暂不可读，已释放按键；自动重读后继续。");}Thread.Sleep(80);
                        }
                    }
                    write("已停止。窗口累计击杀："+killCounter.Total+"；拾取完成："+(completedLoots+engine.Loots)+"；剥皮成功："+(completedSkins+engine.Skins)+"。按键尝试不代表成功。");
                    
                }
                catch(Exception ex){write("停止："+ex.Message);if(ex.Message.IndexOf("foreground",StringComparison.OrdinalIgnoreCase)>=0)write("失焦时前台窗口："+Native.ForegroundDescription());throw;}
                finally{try{searchMotion.Stop();}finally{try{CancelQuickMovement(backend,hunterState.Pet);}finally{stream.Dispose();chatReader=null;input=null;}}}
            }
        }

        static void PetKeyChecked(IInputBackend backend,QuickCommand command,QuickCombat engine,QuickPetRecovery pet,Func<FarmObservation> read)
        {
            if(pet.InputLocked)throw new InvalidOperationException("目标状态变化，停止当前按键。");
            if(command.Action!=QuickAction.HunterAspect)QuickPetInput.Prepare(read,Pause,()=>CancelQuickMovement(backend,pet));
            RequireInput().Pulse(command.Key,80,()=>{command.InputStarted=true;engine.HunterInputCompleted(command);});
        }
        static void CancelQuickMovement(IInputBackend backend,QuickPetRecovery pet=null)
        {
            if(pet!=null&&pet.InputLocked)return;
            if(!backend.IsTargetForeground()||backend.IsKeyAlreadyDown(QuickMovement.Forward))return;
            try{var focus=ChatObservation();if(focus.ChatOpenKnown&&focus.ChatOpen||!focus.CastingKnown||focus.Casting||focus.Channeling)return;}catch{return;}
            try{backend.KeyDown(QuickMovement.Forward);}finally{backend.KeyUp(QuickMovement.Forward);}
        }

        /// <summary>
        /// Read-only status probe. Locates the addon panels, warms up the heartbeat and
        /// prints one decoded observation without sending a single key or mouse event.
        /// usage: WoWProbe.exe probe &lt;route.json&gt;
        /// </summary>
        public static int Probe(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            if (args.Length > 2) { Console.WriteLine("usage: WoWProbe.exe probe [route.json]"); return 2; }
            target = FindWowWindow();
            if (target == null) { Console.WriteLine("未找到魔兽世界窗口。"); return 1; }
            client = Native.ClientBounds(target);
            Console.WriteLine("窗口客户区: " + client + " / " + target);
            RouteDocument route = null;
            try { if (args.Length == 2) route = RouteStore.Load(args[1]); }
            catch (Exception ex) { Console.WriteLine("路线加载失败: " + ex.Message); return 1; }
            if (!LocatePanels(route)) { Console.WriteLine("未能定位插件色块（请确认插件已加载且地图与路线一致）。"); return 1; }
            for (int i = 0; i < 12; i++) { Snapshot(); Thread.Sleep(150); }
            FarmObservation o = Snapshot();
            Console.WriteLine("=== 只读状态快照（未发送任何按键/鼠标事件）===");
            Console.WriteLine("Fresh=" + o.Fresh + " KnownCore=" + o.KnownCore + " ReadFailures=" + o.ReadFailures + " Sequence=" + o.Sequence);
            Console.WriteLine("PlayerDead=" + o.PlayerDead + " PlayerGhost=" + o.PlayerGhost + " InCombat=" + o.InCombat + " BagFull=" + o.BagFull);
            Console.WriteLine("Health=" + o.Health + " Power=" + o.Power + " PowerType=" + o.PowerType + " TargetHealth=" + o.TargetHealth);
            Console.WriteLine("Pos=(" + o.X.ToString("F5") + "," + o.Y.ToString("F5") + ") Facing=" + o.Facing.ToString("F4") + " MapId=" + o.MapId + " MapMode=" + o.MapMode + " Zone=" + o.Zone);
            Console.WriteLine("TargetExists=" + o.TargetExists + " TargetName=" + o.TargetName + " Reaction="+o.TargetReaction+" TargetPositionKnown=" + o.TargetPositionKnown +
                " Target=(" + o.TargetX.ToString("F5") + "," + o.TargetY.ToString("F5") + ") TargetDead=" + o.TargetDead + " TargetCanAttack=" + o.TargetCanAttack);
            Console.WriteLine("RangeKnown=" + o.RangeKnown + " TargetInRange=" + o.TargetInRange + " IncomingEvents: LootOpened=" + o.LootOpened + " CastSuccess=" + o.CastSuccess);
            Console.WriteLine("MeleeEventsKnown="+o.MeleeEventsKnown+" MeleeHitToken="+o.MeleeHitToken+" MeleeHits="+o.MeleeHits);
            Console.WriteLine("TargetHoverKnown="+o.TargetHoverKnown+" TargetHovered="+o.TargetHovered);
            Console.WriteLine("ActionRangeKnownMask="+o.ActionRangeKnownMask+" InRangeMask="+o.ActionsInRangeMask+" RepeatKnownMask="+o.RepeatKnownMask+" RepeatingMask="+o.RepeatingMask+" RangedMask="+o.RangedActionsMask+" MeleeMask="+o.MeleeActionsMask);
            Console.WriteLine("ActionsKnown=" + o.ActionsKnown + " KnownMask=" + o.KnownActionsMask + " ReadyMask=" + o.ReadyActionsMask + " UsableMask=" + o.UsableActionsMask +
                " CastingKnown=" + o.CastingKnown + " LootKnown=" + o.LootKnown + " SkinKnown=" + o.SkinKnown);
            Console.WriteLine("TargetIdentityKnown=" + o.TargetIdentityKnown + " NameHashKnown=" + o.NameHashKnown + " AttackabilityKnown=" + o.AttackabilityKnown +
                " TargetDeadKnown=" + o.TargetDeadKnown + " PortraitKnown=" + o.PortraitKnown + " LootEventsKnown=" + o.LootEventsKnown + " CastEventsKnown=" + o.CastEventsKnown);
            Console.WriteLine("DeathEventsKnown="+o.DeathEventsKnown+" DeathToken="+o.DeathToken+" TargetDeaths="+o.TargetDeaths+" TargetToken="+o.TargetToken);
            Console.WriteLine("ChatOpenKnown="+o.ChatOpenKnown+" ChatOpen="+o.ChatOpen);
            Console.WriteLine("KillCreditsKnown="+o.KillCreditsKnown+" KillCreditNameHash="+o.KillCreditNameHash+" KillCredits="+o.KillCredits);
            Console.WriteLine("SkinBindingKnown="+o.SkinBindingKnown+" SkinBindingCorrect="+o.SkinBindingCorrect+" FoodCount="+o.FoodCount+" SkinSuccess="+o.SkinSuccess);
            Console.WriteLine("InteractBindingKnown="+o.InteractBindingKnown+" InteractBindingCorrect="+o.InteractBindingCorrect);
            Console.WriteLine("ClickToMoveKnown="+o.ClickToMoveKnown+" ClickToMoveEnabled="+o.ClickToMoveEnabled);
            var operation=ReadOperations();if(operation!=null)Console.WriteLine("OperationsFresh="+operation.Fresh+" CorpseKnown="+operation.CorpseKnown+" Corpse=("+operation.CorpseX+","+operation.CorpseY+") ReleaseKnown="+operation.ReleaseKnown+" ReleaseVisible="+operation.ReleaseVisible+" ResurrectKnown="+operation.ResurrectKnown+" ResurrectVisible="+operation.ResurrectVisible+" Delay="+operation.RecoveryDelayMs);
            return 0;
        }

        public static int Run(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { } // WinExe may have no console attached
            if (args.Length < 3)
            {
                Console.WriteLine("usage: WoWProbe.exe grind <route.json> <profile.json> [cycles]");
                return 2;
            }
            string routePath = args[1], profilePath = args[2];
            int cycles = 999;
            if (args.Length > 3 && (!Int32.TryParse(args[3], out cycles) || cycles < 1 || cycles > 10000))
            { Console.WriteLine("cycles must be between 1 and 10000."); return 2; }
            string dir = Path.GetDirectoryName(Path.GetFullPath(routePath));
            logPath = Path.Combine(Path.GetDirectoryName(profilePath) ?? ".", "grind-log.txt");
            logFile = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true };

            target = FindWowWindow();
            if (target == null) { Log("未找到魔兽世界窗口。"); logFile.Dispose(); return 1; }
            try
            {
                return RunLive(routePath, profilePath, cycles);
            }
            finally
            {
                if (activeSession != null && activeSession.IsActive) activeSession.Stop("CLI exit; release owned input.");
                activeSession = null; input = null;
                // Release any cursor clipping and close the log so the machine is left clean for the operator.
                Native.UnclipCursor();
                if (logFile != null) { try { logFile.Dispose(); } catch { } }
            }
        }

        static int RunLive(string routePath, string profilePath, int cycles)
        {
            client = Native.ClientBounds(target);
            Log("窗口: " + target + " 客户区 " + client);
            Activate(target.Handle);

            RouteDocument route;
            BattleProfile baseProfile;
            try
            {
                route = RouteStore.Load(routePath);
                baseProfile = BattleProfileStore.Load(profilePath);
                Log("技能按键方案：开场一次=" + (baseProfile.SkillOpeningSequence.Length == 0 ? "（无）" : baseProfile.SkillOpeningSequence) +
                    "，之后循环=" + baseProfile.SkillSequence + "，尝试间隔=" + baseProfile.SkillIntervalMs + "ms。发送按键不代表技能已成功施放。");
                if ((baseProfile.SkillOpeningSequence + baseProfile.SkillSequence).Contains("1"))
                    Log("盲打模式会跳过1号普攻开关；普通攻击由/startattack维持，职业技能按配置的2至4键尝试。");
            }
            catch (Exception ex) { Log("配置加载失败: " + ex.Message); return 1; }

            if (!LocatePanels(route)) { Log("未能自动定位插件色块，请确认游戏窗口化和插件已加载。"); return 1; }

            // Establish sequence freshness before auxiliary input. The emergency corner
            // remains an operator stop signal; never move the cursor out of it automatically.
            for (int i = 0; i < 12; i++) { Snapshot(); Pause(150); }
            var safety = new InputFailureLatch();
            var backend = new WindowsInputBackend(target, m => Log(m));
            input = new GrindInputGuard(backend, Snapshot, () => clock.ElapsedMilliseconds,
                ms => Thread.Sleep(ms), safety, route.MapId, route.MapMode, route.Zone);
            input.Ensure();

            // Live profile: blind grind on, all live confirmations granted by the CLI operator.
            BattleProfile profile = baseProfile.Clone();
            profile.BlindGrind = true;
            profile.BindingsConfirmed = true;
            profile.AllowApproach = true;
            profile.ApproachPositionConfirmed = true;
            profile.Calibration.Confirmed = true;
            if (profile.Calibration.MapId != route.MapId || profile.Calibration.MapMode != route.MapMode ||
                !String.Equals(profile.Calibration.Zone, route.Zone, StringComparison.Ordinal))
            {
                Log("标定地图与路线不符，改用路线地图信息。");
                profile.Calibration.MapId = route.MapId; profile.Calibration.MapMode = route.MapMode; profile.Calibration.Zone = route.Zone;
            }

            // A dead or ghost character cannot calibrate or farm; revive it first (spirit healer flow).
            if (!WaitForRevival("启动", profile)) return 1;

            bool calibrated = false;
            for (int attempt = 1; attempt <= 5 && !calibrated; attempt++)
            {
                if (attempt > 1) { Log("标定重试第 " + attempt + " 次（等待角色静止）..."); Pause(3000); }
                calibrated = MeasureCalibration(profile, route);
            }
            if (!calibrated) { Log("自动标定连续失败。"); return 1; }

            int completed = 0;
            // Kept across patrol rounds: the last mob we actually met is a much better /target
            // name than the profile's catalog entry, and TAB alone found ~1 target per 1000 presses.
            string namedQuarry = profile.Targets.Count > 0 ? profile.Targets[0].Name : "";
            long lastNamedScan = -30000;
            int namedScans = 0;
            for (int cycle = 0; cycle < cycles && !HasKey(); cycle++)
            {
                FarmObservation start = Snapshot();
                if (start.PlayerDead || start.PlayerGhost)
                {
                    if (!WaitForRevival("第 " + (cycle + 1) + " 轮", profile)) break;
                    start = Snapshot();
                }
                bool reverse = (cycle % 2) == 1; // alternate direction so the patrol sweeps back and forth
                int expand = (cycle / 4) % 2; // rarely widen the sweep line; deep extensions reach hostile camps
                RouteDocument workRoute = Expanded(route, expand);
                RouteDocument work = reverse ? workRoute.Reversed() : workRoute.Clone();
                int startIndex = NearestIndex(work, start.X, start.Y);
                Log("=== 第 " + (cycle + 1) + " 轮（" + (reverse ? "反向" : "正向") + "，扩展 " + expand + "）：从路线点 " + startIndex + " 开始，当前位置 " + Pos(start) + " ===");
                var session = new FarmSession(backend, () => clock.ElapsedMilliseconds, Snapshot, Log, safety);
                activeSession = session;
                try { session.Start(work, profile, false, false, startIndex); }
                catch (Exception ex) { Log("启动失败: " + ex.Message); return 1; }
                bool capsLogged = false;
                int capsPoll = 0;
                uint attackToken = 0;
                long lastAutoAttackAt = -100000;
                int lastObservedTargetHealth = -1;
                while (session.IsActive)
                {
                    Pause(40);
                    session.Tick();
                    if (!session.IsActive) break;
                    input.Ensure();
                    
                    // Sample once per second: capability bits, real target-damage evidence and
                    // auto-attack. Without a target, FromPackets leaves range/attackability bits
                    // at false defaults, so a no-target probe cannot tell "secret" from "out of range".
                    if ((++capsPoll % 25) == 0 && !session.IsHolding && session.Status != "Countdown")
                    {
                        FarmObservation cap = Snapshot();
                        if (cap.TargetExists)
                        {
                            if (!capsLogged)
                            {
                                Log("接战能力位快照: RangeKnown=" + cap.RangeKnown + " InRange=" + cap.TargetInRange +
                                    " PosKnown=" + cap.TargetPositionKnown + " AttackabilityKnown=" + cap.AttackabilityKnown +
                                    " IdentityKnown=" + cap.TargetIdentityKnown + " DeadKnown=" + cap.TargetDeadKnown +
                                    " ActionsKnown=" + cap.ActionsKnown + " Known=" + cap.KnownActionsMask +
                                    " Ready=" + cap.ReadyActionsMask + " Usable=" + cap.UsableActionsMask +
                                    " LootKnown=" + cap.LootKnown + " InCombat=" + cap.InCombat +
                                    " CanAttack=" + cap.TargetCanAttack + " TargetHealth=" + cap.TargetHealth +
                                    " PlayerHealth=" + cap.Health + " TargetName=" + cap.TargetName +
                                    " NameHashKnown=" + cap.NameHashKnown + " NameHash=" + cap.TargetNameHash +
                                    " Token=" + cap.TargetToken + " Dead=" + cap.TargetDead);
                                capsLogged = true;
                            }
                            if (cap.TargetHealth >= 0 && cap.TargetHealth <= 100 && cap.TargetHealth != lastObservedTargetHealth)
                            {
                                Log("目标血量: " + cap.TargetHealth + "% name=" + cap.TargetName +
                                    " InCombat=" + cap.InCombat + " PlayerHealth=" + cap.Health);
                                lastObservedTargetHealth = cap.TargetHealth;
                            }
                            // /startattack keeps melee auto-attack running while the blind engine
                            // closes the gap. Skills alone need energy and a facing target, and the
                            // client hides range, so two long fights produced swings but no damage.
                            if (GrindRecoveryPolicy.CanAttack(cap) && cap.TargetToken != attackToken)
                            {
                                attackToken = cap.TargetToken;
                                // Learn the mob we actually met: TAB found only ~1 target per
                                // thousand presses on this client, while /target <name> worked
                                // reliably during the revival flow. Reuse that name for sparse scans.
                                if (!String.IsNullOrEmpty(cap.TargetName) && cap.TargetName != "灵魂医者")
                                    namedQuarry = cap.TargetName;
                                Log("锁定目标 " + cap.TargetName + "，发送 /startattack 开启自动近战攻击。");
                                ChatAttack(backend, cap.TargetToken);
                                lastAutoAttackAt = clock.ElapsedMilliseconds;
                            }
                            else if (GrindRecoveryPolicy.CanAttack(cap) && clock.ElapsedMilliseconds - lastAutoAttackAt >= 12000)
                            {
                                // Slot 1 is the Attack *toggle* so we never press it now, but a
                                // dropped target or a movement state change can still clear
                                // auto-attack. /startattack is idempotent: refreshing is safe.
                                lastAutoAttackAt = clock.ElapsedMilliseconds;
                                Log("刷新自动近战攻击 (/startattack)。");
                                ChatAttack(backend, cap.TargetToken);
                            }
                        }
                        else
                        {
                            attackToken = 0; lastObservedTargetHealth = -1;
                            long nowMs = clock.ElapsedMilliseconds;
                            if (nowMs - lastNamedScan >= 8000)
                            {
                                lastNamedScan = nowMs;
                                namedScans++;
                                // /target <name> reaches any matching mob in the zone, so it
                                // often picked one 40+ yards away and the rogue chased it until
                                // another mob killed it. /targetenemy only picks a nearby threat.
                                // Alternate so both strategies get a chance every 8 seconds.
                                bool byName = (namedScans % 2 == 0) && namedQuarry.Length > 0;
                                string scan = byName ? "/target " + namedQuarry : "/targetenemy";
                                Log("长时间未锁定目标，补扫 (" + (byName ? "按名字" : "最近敌人") + "): " + scan);
                                Chat(backend, scan);
                            }
                        }
                    }
                    if (HasKey())
                    {
                        var key = Console.ReadKey(true).Key;
                        if (key == ConsoleKey.Q) { session.Stop("手动退出"); return 0; }
                        if (key == ConsoleKey.Enter) { session.Stop("CLI stopped by operator."); break; }
                    }
                }
                Log("本轮结束: " + session.Status + " / " + session.EngineState + " · " + session.LastReason);
                if (safety.Faulted) { Log("输入安全闩触发，停止。"); break; }
                FarmObservation end = Snapshot();
                if (GrindRecoveryPolicy.ShouldRevive(session.Status, session.LastReason, end))
                {
                    if (!WaitForRevival("本轮结束", profile)) { Log("自动复活失败，全部停止。"); break; }
                }
                else if (session.Status != "Completed") { Log("本轮已停止，不自动重新布防。"); break; }
                if (session.Status == "Completed") { completed++; if (completed >= cycles) break; }
                Pause(1500);
            }
            Log("打怪循环退出。完成整轮 " + completed + " 次。");
            return completed >= cycles ? 0 : 1;
        }

        // ---- automatic revival (spirit healer flow) ----
        // Corpse state: ENTER activates the death dialog's default button (release spirit);
        // Ghost state requires the spirit healer's verified identity and readable target position.
        // Approach must prove arrival before the recorded interaction layout is used.
        // The addon's /wowprobe rez command is read-only diagnostics and never selects a target.
        static bool WaitForRevival(string context, BattleProfile profile)
        {
            FarmObservation start = Snapshot();
            if (!start.PlayerDead && !start.PlayerGhost) return true;
            Log(context + "时角色处于死亡/幽魂状态，启动自动复活流程...");
            var backend = new WindowsInputBackend(target, m => Log(m));
            for (int attempt = 1; attempt <= 12 && !HasKey(); attempt++)
            {
                FarmObservation w = Snapshot();
                if (!w.PlayerDead && !w.PlayerGhost && w.Fresh && w.KnownCore) { Log("已复活。"); return true; }
                if (w.PlayerDead && !w.PlayerGhost)
                {
                    Log("尝试释放灵魂（回车触发死亡弹窗默认按钮，/click 兜底）...");
                    Pulse(backend, 0x0D, 60); Pause(1500);
                    Chat(backend, "/click StaticPopup1Button1");
                    Pause(2200);
                    continue;
                }
                // Select the healer by name, then verify full identity and readable coordinates.
                // Missing position never authorizes a screen sweep or guessed graveyard movement.
                w = Snapshot();
                Log("幽魂目标状态: exists=" + w.TargetExists + " name=" + w.TargetName + " pos=" + w.TargetPositionKnown +
                    (w.TargetPositionKnown ? " (" + w.TargetX.ToString("F4") + "," + w.TargetY.ToString("F4") + ")" : "") +
                    "（该客户端幽魂形态下目标坐标通常保密）");
                // A friendly target alone cannot authorize healer interaction. Secret coordinates
                // require manual revival; skill range is not evidence of interaction distance.
                bool selected = IsHealerTarget(w);
                if (!selected)
                {
                    Log("幽魂状态：按名字选中灵魂医者（/target 灵魂医者）...");
                    Chat(backend, "/target 灵魂医者");
                    Pause(900);
                    w = Snapshot();
                    Log("按名字后目标状态: exists=" + w.TargetExists + " name=" + w.TargetName + " pos=" + w.TargetPositionKnown);
                    selected = IsHealerTarget(w);
                }
                if (!selected)
                {
                    Log("未能选中任何目标，本轮放弃。");
                    Pause(1800);
                    continue;
                }
                FarmObservation healer = Snapshot();
                bool positioned = GrindRecoveryPolicy.CanApproachHealer(healer);
                if (positioned)
                {
                    double stop = attempt >= 5 ? 0.0012 : attempt >= 3 ? 0.0018 : 0.0025;
                    Log(String.Format("灵魂医者坐标 ({0:F4},{1:F4})，走近至 {2}...", healer.TargetX, healer.TargetY, stop));
                    if (!WalkTo(backend, profile, healer.TargetToken, healer.TargetX, healer.TargetY, stop))
                    { Log("Healer arrival was not verified. Stop automatic revival and revive manually."); return false; }
                }
                else
                {
                    Log("Healer position is unavailable. Skill range cannot prove interaction distance. Stop automatic revival and revive manually.");
                    return false;
                }
                var arrivedHealer = Snapshot();
                if (!GrindRecoveryPolicy.CanApproachHealer(arrivedHealer) || arrivedHealer.TargetToken != healer.TargetToken ||
                    arrivedHealer.TargetX != healer.TargetX || arrivedHealer.TargetY != healer.TargetY || client.Width != 1920 || client.Height != 1080)
                { Log("Healer identity or the recorded 1920x1080 interaction layout is unavailable."); return false; }

                Log("与灵魂医者互动（F 键 + 医者模型右键）...");
                Pulse(backend, 0x46, 60); Pause(500);
                // The healer's projected position shifts with camera pitch and distance.
                // (+20,+22) was the verified hit on 11-13, but after /reload the model was
                // projected into the LOWER half of the client (its wings filled y=+160..+320),
                // so the centre-only sweep never touched the clickable body. Cover both.
                var offsets = new[] {
                    new Point(20, 22), new Point(0, 200), new Point(0, 260),
                    new Point(-80, 200), new Point(80, 200), new Point(0, 0),
                    new Point(0, -120), new Point(-120, 260), new Point(120, 260),
                    new Point(0, 320) };
                Point hit = offsets[(attempt - 1) % offsets.Length];
                try
                {
                    Click(new Point(client.X + client.Width / 2 + hit.X, client.Y + client.Height / 2 + hit.Y), true);
                    Log("右键医者模型，中心偏移 (" + hit.X + "," + hit.Y + ")。");
                }
                catch { throw; }
                Pause(900);
                // Gossip frame / confirmation popup positions on this 1920x1080, UI scale 1 client.
                Log("选择复活对话（鼠标点选项 + /click 兜底）...");
                LeftClick(new Point(client.X + 76, client.Y + 347)); // 「让我复活吧」
                Pause(700);
                Chat(backend, "/click GossipFrameGreetingButton1");
                Pause(1200);
                Log("接受复活确认（本客户端需要连续两次接受）...");
                LeftClick(new Point(client.X + 876, client.Y + 344)); // 「接受」
                Pause(700);
                LeftClick(new Point(client.X + 876, client.Y + 344));
                Pause(900);
                Chat(backend, "/click StaticPopup1Button1");
                Pause(500);
                Chat(backend, "/click StaticPopup1Button1");
                Pause(2200);
            }
            // passive tail: the operator may still be reviving the character manually
            for (int wait = 0; wait < 60 && !HasKey(); wait++)
            {
                Pause(5000);
                FarmObservation w = Snapshot();
                if (!w.PlayerDead && !w.PlayerGhost && w.Fresh && w.KnownCore) { Log("已复活。"); return true; }
            }
            Log("自动复活未成功，等待超时。");
            return false;
        }

        static bool IsHealerTarget(FarmObservation o)
        { return GrindRecoveryPolicy.IsHealer(o); }

        static void LeftClick(Point p)
        {
            Click(p, false);
        }
        static void Click(Point p, bool right)
        { RequireInput().Click(p, right, point => Native.ClientBounds(target) == client && client.Contains(point), Native.MoveMouse, Native.SendMouseButton); }
        static GrindInputGuard RequireInput()
        { if (input == null) throw new InvalidOperationException("CLI input is not armed."); return input; }

        // Type one chat slash command: ENTER opens the edit box, per-character keys type it, ENTER submits.
        static void ChatAttack(WindowsInputBackend backend, uint token)
        { ChatChecked(backend, "/startattack", () => { var o=Snapshot(); return GrindRecoveryPolicy.CanAttack(o)&&o.TargetToken==token; }); }
        static void Chat(WindowsInputBackend backend, string text)
        { ChatChecked(backend, text, null); }
        static void CheckChatContext(Func<bool> context)
        { RequireInput().Ensure(); if(context!=null&&!context())throw new InvalidOperationException("CLI chat target context changed."); }
        static bool chatNeedsCleanup;
        static bool CloseInterruptedChat(WindowsInputBackend backend,GrindInputGuard recovery)
        {
            // Target-specific guards latch after a changed target/combat state. Cleanup
            // needs the fresh base guard, which still enforces focus, map and F12.
            input=recovery;recovery.Ensure();if(!chatNeedsCleanup)return false;var edit=ChatObservation();
            if(edit.Fresh&&edit.KnownCore&&edit.ReadFailures==0&&edit.ChatOpenKnown&&edit.ChatOpen){chatNeedsCleanup=false;Pulse(backend,27,60);Pause(250);return true;}if(edit.ChatOpenKnown&&!edit.ChatOpen)chatNeedsCleanup=false;return false;
        }
        static void ChatChecked(WindowsInputBackend backend, string text, Func<bool> context,Action<char> sender=null,Action submitted=null)
        {
            try
            {
                CheckChatContext(context);
                var before=ChatObservation();if(before.ChatOpenKnown&&before.ChatOpen)throw new InvalidOperationException("聊天输入框已经打开，拒绝重复打开。");
                chatNeedsCleanup=true;Pulse(backend, 0x0D, 150); Pause(300); // open the chat edit box
                var editing=ChatObservation();if(editing.ChatOpenKnown&&!editing.ChatOpen)throw new InvalidOperationException("聊天框未取得焦点，未发送命令文字。");
                foreach(char ch in text){CheckChatContext(context);RequireInput().TypeText(ch.ToString(),c=>{if(sender!=null)sender(c);else Native.SendUnicodeChar(c);});}
                Pause(80);
                CheckChatContext(context);
                RequireInput().Pulse(0x0D,150,()=>{chatNeedsCleanup=false;if(submitted!=null)submitted();}); Pause(300); // submit
                var after=ChatObservation();if(after.ChatOpenKnown&&after.ChatOpen)throw new InvalidOperationException("聊天命令未关闭输入框，停止。");
            }
            catch (Exception ex) { Log("聊天输入失败: " + ex.Message); throw; }
        }

        // Turn the character toward a world point using the live calibration mapping.
        static void FaceTo(WindowsInputBackend backend, BattleProfile p, double tx, double ty)
        {
            for (int step = 0; step < 12; step++)
            {
                FarmObservation o = Snapshot();
                if (!o.Fresh || !NavigationMathF(o)) { Pause(120); continue; }
                double bearing = Math.Atan2((tx - o.X) * p.Calibration.AxisScale, -(ty - o.Y));
                double facing = NavigationMath.Normalize(NavigationMath.Normalize(p.Calibration.FacingSign * o.Facing) + NavigationMath.Normalize(p.Calibration.FacingOffset));
                double delta = NavigationMath.Normalize(bearing - facing);
                if (Math.Abs(delta) <= 0.10) return;
                int hold = NavigationMath.Pulse((int)(Math.Abs(delta) / p.Calibration.TurnRadiansPerSecond * 1000), 40, 220);
                Pulse(backend, delta > 0 ? p.Movement.TurnRight : p.Movement.TurnLeft, hold);
                Pause(90);
            }
        }

        // The pure approach planner preserves the same healer context and reports actual arrival.
        static bool WalkTo(WindowsInputBackend backend, BattleProfile p, uint token, double tx, double ty, double stopDist)
        {
            var approach = new GrindHealerApproach(Snapshot, (key, ms) => Pulse(backend, key, ms), Pause);
            bool arrived = approach.Run(p, token, tx, ty, stopDist, 60);
            Log(approach.LastReason);
            return arrived;
        }

        static WindowInfo FindWowWindow()
        {
            int own = Process.GetCurrentProcess().Id;
            foreach (var w in Native.Windows())
                if (w.ProcessId != (uint)own &&
                    !w.ProcessName.Equals("WoWProbe", StringComparison.OrdinalIgnoreCase) &&
                    w.ProcessName.StartsWith("wow", StringComparison.OrdinalIgnoreCase)) return w;
            return null;
        }

        static void Activate(IntPtr h)
        {
            ShowWindow(h, 9);
            SetForegroundWindow(h);
        }

        static string Pos(FarmObservation o)
        {
            return o.X >= 0 && o.X <= 1 ? "(" + o.X.ToString("F4") + "," + o.Y.ToString("F4") + ") 朝向 " + o.Facing.ToString("F3") : "未知";
        }

        static int NearestIndex(RouteDocument route, double x, double y)
        {
            int best = 0; double bestD = double.MaxValue;
            for (int i = 0; i < route.Points.Count; i++)
            {
                double d = Math.Sqrt((route.Points[i].X - x) * (route.Points[i].X - x) + (route.Points[i].Y - y) * (route.Points[i].Y - y));
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        // Extend the recorded route line at both ends so sparse mobs are still found.
        static RouteDocument Expanded(RouteDocument baseRoute, int k)
        {
            var r = baseRoute.Clone();
            var first = r.Points[0]; var last = r.Points[r.Points.Count - 1];
            double dx = last.X - first.X, dy = last.Y - first.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9 || k <= 0) return r;
            dx /= len; dy /= len;
            double step = 0.02 * k;
            var head = new Waypoint { X = Clamp01(first.X - dx * step), Y = Clamp01(first.Y - dy * step), Tolerance = 0.004, WaitMilliseconds = 0, Action = "scan" };
            var tail = new Waypoint { X = Clamp01(last.X + dx * step), Y = Clamp01(last.Y + dy * step), Tolerance = 0.004, WaitMilliseconds = 0, Action = "scan" };
            r.Points.Insert(0, head); r.Points.Add(tail);
            return r;
        }
        static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        // ---- panel auto-location ----
        static bool LocatePanels(RouteDocument route)
        {
            // WP1 panel anchors near UIParent TOPLEFT (8,-8) with 1 UI unit = 1 physical pixel.
            // The physical cell size depends on the operator's pick, so sweep plausible sizes
            // and offsets, requiring a fully decodable packet that matches the route's map/zone.
            Rectangle search = new Rectangle(client.X, client.Y, Math.Min(client.Width, 48 + 68 * 14), Math.Min(client.Height, 48 + 12 * 14));
            using (var image = Native.Capture(search))
            for (int cs = 14; cs >= 5; cs--)
                for (int dy = 0; dy <= 48; dy += 2)
                    for (int dx = 0; dx <= 48; dx += 2)
                    {
                        var c = new Point(client.X + dx + cs / 2, client.Y + dy + cs / 2);
                        try
                        {
                            Rectangle region = Native.CaptureGeometry(c, cs, client);
                            Rectangle wide = new Rectangle(region.X, region.Y, 68 * cs, region.Height);
                            if (!client.Contains(wide)) continue;
                            {
                                int cx = dx + cs / 2, cy = dy + cs / 2;
                                var bytes = PixelCodec.Decode(image, cx, cy, cs);
                                ProbePacket p;
                                try { p = ProbePacket.Decode(bytes); } catch { continue; }
                                int margin=Math.Max(1,cs/2-1);
                                if(!bytes.SequenceEqual(PixelCodec.Decode(image,cx-margin,cy-margin,cs))||
                                   !bytes.SequenceEqual(PixelCodec.Decode(image,cx+margin,cy+margin,cs)))continue;
                                if (p.InterfaceVersion == 0 || route != null && (p.MapId != route.MapId || p.MapMode != route.MapMode ||
                                    !String.Equals(p.Zone, route.Zone, StringComparison.Ordinal))) continue;
                                CombatPacket extra = null;
                                try
                                {
                                    var raw = PixelCodec.Decode(image, dx + 34 * cs + cs / 2, cy, cs);
                                    var cand = CombatPacket.Decode(raw);
                                    if (cand.Sequence == p.Sequence) extra = cand;
                                }
                                catch { }
                                if (extra == null) { Log("WP1 在 (" + c.X + "," + c.Y + ") 格子" + cs + " 可解码，但战斗面板未配对，继续搜索。"); continue; }
                                firstCenter = c; cell = cs; located = true;
                                Log("色块定位成功: 客户区 (" + c.X + "," + c.Y + ") 格子 " + cs + "px 地图 " + p.MapId + " 区域 " + p.Zone + " 接口 " + p.InterfaceVersion);
                                return true;
                            }
                        }
                        catch { }
                    }
            return false;
        }

        // ---- observation plumbing (mirrors ProbeForm.ReadTick) ----
        static FarmObservation Snapshot()
        {
            if (!located) return new FarmObservation();
            try
            {
                Rectangle region = Native.CaptureGeometry(firstCenter, cell, client);
                Rectangle wide = new Rectangle(region.X, region.Y, 100 * cell, Math.Max(region.Height,20*cell));
                if (!client.Contains(wide)) wide = region;
                long moment = clock.ElapsedMilliseconds;
                using (var image = Native.Capture(wide))
                {
                    goldFrame=LootMeter.Decode(image,cell);var bytes = PixelCodec.Decode(image, cell / 2, cell / 2, cell);
                    var parsed = ProbePacket.Decode(bytes);
                    CombatPacket extra = null;
                    OperationsPacket ops=null;
                    if (image.Width >= 68 * cell)
                    {
                        try
                        {
                            var raw = PixelCodec.Decode(image, 34 * cell + cell / 2, cell / 2, cell);
                            var cand = CombatPacket.Decode(raw);
                            if (cand.Sequence == parsed.Sequence) extra = cand;
                        }
                        catch (FormatException) { } catch (ArgumentException) { }
                    }
                    if(image.Width>=100*cell)
                    {try{var candidate=OperationsPacket.Decode(PixelCodec.Decode(image,68*cell+cell/2,cell/2,cell));if(candidate.Sequence==parsed.Sequence)ops=candidate;}catch(FormatException){}catch(ArgumentException){}}
                    heartbeat.Observe(parsed, moment);
                    packet = parsed; combatPacket = extra;operationsPacket=ops; capturedAt = moment;
                    visualHealth=VisualVitals.Read(image,cell,0);visualPower=VisualVitals.Read(image,cell,1);
                }
            }
            catch (Exception)
            {
                heartbeat.Invalidate(); packet = null; combatPacket = null;operationsPacket=null; capturedAt = -1;visualHealth=visualPower=255;
            }
            lock (gate)
            {
                bool fresh = located && capturedAt >= 0 && clock.ElapsedMilliseconds >= capturedAt &&
                    unchecked((ulong)(clock.ElapsedMilliseconds - capturedAt)) < 900UL && heartbeat.IsFresh(clock.ElapsedMilliseconds);
                var o=FarmObservation.FromPackets(packet, combatPacket, fresh);
                if(o.Health==255&&visualHealth!=255){o.Health=visualHealth;o.VisualHealth=true;}
                if(o.Power==255&&visualPower!=255){o.Power=visualPower;o.VisualPower=true;}
                lastOperations=OperationObservation.FromPackets(packet,combatPacket,operationsPacket,fresh);lastOperations.Farm=o;
                return o;
            }
        }

        // ---- calibration measurement ----
        static bool MeasureCalibration(BattleProfile profile, RouteDocument route)
        {
            // Warm up: freshness requires two observations with an advancing sequence.
            for (int i = 0; i < 12; i++) { Snapshot(); Pause(150); }
            FarmObservation o = Snapshot();
            if (!o.Fresh || !o.KnownCore) { Log("标定前需要新鲜数据。当前 Fresh=" + o.Fresh); return false; }
            if (o.InCombat) { Log("标定时不能处于战斗中，请先脱战。"); return false; }
            if (o.X < 0 || o.X > 1) { Log("坐标不可读，无法标定。"); return false; }
            var backend = new WindowsInputBackend(target, null);
            var samples = new List<double[]>(); // facing, worldAngle
            double turnRate = 0;
            double forwardUnits = -1;
            double traveled = 0; long forwardMs = 0;
            for (int i = 0; i < 6; i++)
            {
                o = Snapshot(); if (!o.Fresh || !NavigationMathF(o)) return false;
                if (o.InCombat) { Log("标定中进入战斗，中止本次尝试。"); return false; }
                double f0 = o.Facing;
                Pulse(backend, profile.Movement.TurnRight, 250); Pause(120);
                o = Snapshot(); if (!o.Fresh || !NavigationMathF(o)) return false;
                double f1 = o.Facing;
                double turnDelta = Wrap(f1 - f0); // signed radians reported by addon for a right-turn pulse
                if (i == 0) turnRate = Math.Abs(turnDelta) / 0.25;
                else turnRate = turnRate * 0.5 + 0.5 * (Math.Abs(turnDelta) / 0.25);
                // forward displacement measurement
                double x0 = o.X, y0 = o.Y;
                Pulse(backend, profile.Movement.Forward, 250); forwardMs += 250; Pause(120);
                o = Snapshot(); if (!o.Fresh || !NavigationMathF(o)) return false;
                double dx = o.X - x0, dy = o.Y - y0;
                traveled += Math.Sqrt(dx * dx + dy * dy);
                if (Math.Abs(dx) + Math.Abs(dy) > 1e-6)
                {
                    double world = Math.Atan2(dx, -dy); // map-frame angle where 0 = north(-y), matches Navigator bearing
                    double fAfter = o.Facing;
                    samples.Add(new[] { fAfter, world });
                }
            }
            if (samples.Count < 2) { Log("位移样本不足，无法求解朝向映射。"); return false; }
            if (forwardMs > 0 && traveled > 1e-6) forwardUnits = traveled / (forwardMs / 1000.0);
            // fit world = s*facing + offset (mod 2pi); choose s with smaller circular residual
            double bestRes = double.MaxValue, bestOffset = 0; int bestSign = 1;
            foreach (int s in new[] { 1, -1 })
            {
                double[] deltas = new double[samples.Count];
                for (int i = 0; i < samples.Count; i++) deltas[i] = Wrap(samples[i][1] - s * samples[i][0]);
                double cx = 0, sx = 0;
                foreach (double d in deltas) { cx += Math.Cos(d); sx += Math.Sin(d); }
                double off = Math.Atan2(sx, cx);
                double res = 0;
                foreach (double d in deltas) res += Math.Pow(Wrap(d - off), 2);
                if (res < bestRes) { bestRes = res; bestOffset = off; bestSign = s; }
            }
            if (bestRes / samples.Count > 0.35) { Log("朝向拟合残差过大: " + (bestRes / samples.Count).ToString("F3")); return false; }
            profile.Calibration.FacingSign = bestSign;
            profile.Calibration.FacingOffset = Normalize(bestOffset);
            profile.Calibration.TurnRadiansPerSecond = Math.Max(0.1, Math.Min(10, turnRate));
            profile.Calibration.ForwardUnitsPerSecond = forwardUnits > 0 ? Math.Max(0.0001, Math.Min(0.2, forwardUnits)) : 0.01;
            Log(String.Format("标定完成: FacingSign={0} FacingOffset={1:F3} 转速={2:F3} rad/s 移速={3:F5} units/s (样本 {4})",
                bestSign, profile.Calibration.FacingOffset, profile.Calibration.TurnRadiansPerSecond, profile.Calibration.ForwardUnitsPerSecond, samples.Count));
            return true;
        }

        static bool NavigationMathF(FarmObservation o)
        {
            return !Double.IsNaN(o.X) && !Double.IsNaN(o.Y) && !Double.IsNaN(o.Facing) && o.X >= 0 && o.X <= 1 && o.Y >= 0 && o.Y <= 1;
        }

        static void Pause(int milliseconds)
        { if (input == null) Thread.Sleep(milliseconds); else input.Wait(milliseconds); }

        static void Pulse(WindowsInputBackend backend, ushort key, int ms)
        {
            RequireInput().Pulse(key, ms);
        }

        static double Wrap(double a)
        {
            a %= 2 * Math.PI; if (a >= Math.PI) a -= 2 * Math.PI; if (a < -Math.PI) a += 2 * Math.PI; return a;
        }
        static double Normalize(double a)
        {
            a %= 2 * Math.PI; if (a < 0) a += 2 * Math.PI; return a;
        }

        static void Log(string text)
        {
            string line = DateTimeOffset.Now.ToString("HH:mm:ss.fff") + " " + text;
            Console.WriteLine(line);
            if (logFile != null) logFile.WriteLine(line);
        }

        static bool HasKey()
        {
            try { return Console.KeyAvailable; } catch { return false; }
        }
    }
}

