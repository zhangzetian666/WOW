using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
namespace WoWProbe
{
    public static partial class GrindCli
    {
        internal static Bitmap FishingCapture(){return Native.Capture(Native.ClientBounds(target));}
        internal static FishingSocialObservation FishingSocial(int expectedSequence)
        {
            if(!located)return new FishingSocialObservation();
            try{var region=new Rectangle(firstCenter.X-cell/2,firstCenter.Y-cell/2+20*cell,32*cell,12*cell);if(!client.Contains(region))return new FishingSocialObservation();using(var bitmap=Native.Capture(region))return FishingSocialObservation.Decode(PixelCodec.Decode(bitmap,cell/2,cell/2,cell),expectedSequence);}catch(FormatException){return new FishingSocialObservation();}
        }
        internal static QuickScreenText[] FishingMenus(Func<bool> cancel){return MenuRead(Native.ClientBounds(target),cancel);}
        internal static FishingLootPacket FishingLoot()
        {
            if(!located)return null;
            try{var region=new Rectangle(firstCenter.X-cell/2,firstCenter.Y-cell/2+32*cell,32*cell,12*cell);if(!client.Contains(region))return null;using(var bitmap=Native.Capture(region))return FishingLootPacket.Decode(PixelCodec.Decode(bitmap,cell/2,cell/2,cell));}
            catch(FormatException){return null;}catch(System.Text.DecoderFallbackException){return null;}
        }
        internal static void FishingForgetPanels(){located=false;heartbeat=new Heartbeat();}
        internal static bool FishingTryWorld(){return SessionObservation()!=null;}
        internal static WindowInfo AttachFishingWindow()
        {
            var window=FindWowWindow();if(window==null)throw new InvalidOperationException("未找到魔兽世界窗口。");
            Native.RequireInputIntegrity(window.ProcessId);target=window;client=Native.ClientBounds(window);located=false;heartbeat=new Heartbeat();input=null;lastOperations=null;return window;
        }
        internal static OperationObservation FishingReadWorld()
        {if(!located)OpenTelemetry();ReadTelemetry();var value=ReadOperations();if(value==null)throw new InvalidOperationException("游戏状态暂不可读。");return value.Clone();}
        internal static bool PrepareFishingWindow(bool manual,bool autoReturn,int seconds)
        {
            var window=FindWowWindow();if(window==null)throw new InvalidOperationException("未找到魔兽世界窗口。");
            var keys=new WindowsInputBackend(window,null,false);if(keys.IsEmergencyPressed())throw new FishingExplicitStopException("F12急停。");
            bool released=!keys.IsKeyAlreadyDown(16)&&!keys.IsKeyAlreadyDown(17)&&!keys.IsKeyAlreadyDown(18)&&!keys.IsKeyAlreadyDown(1)&&!keys.IsKeyAlreadyDown(2);
            if(manual||FishingFocusRecovery.MayReturn(autoReturn,keys.IsTargetForeground(),released,Native.IdleMilliseconds(),seconds)){Native.RequireInputIntegrity(window.ProcessId);Activate(window.Handle);Thread.Sleep(150);}
            return keys.IsTargetForeground();
        }
        internal static void FocusFishingWindow(WindowInfo window){if(Native.Matches(window))Activate(window.Handle);}
    }
    public sealed partial class FishingNativeHost:IFishingWorldHost
    {
        readonly RouteKeyBindings mailMovement;readonly Func<bool> cancel;readonly Func<long> clock;readonly InputFailureLatch safety=new InputFailureLatch();readonly NavigationCalibration map;
        readonly Action<string> report;public readonly WindowInfo Window;public readonly FishingAuditedInput Backend;public readonly FishingKeyTiming Timing;
        public FishingNativeHost(NavigationCalibration map,Func<bool> cancel,Func<long> clock,Action<string> report,FishingClientSettings settings=null)
        {mailMovement=settings==null?new RouteKeyBindings():settings.Fishing.Movement.Clone();this.map=map;this.cancel=cancel;this.clock=clock;this.report=report;Window=GrindCli.AttachFishingWindow();Backend=new FishingAuditedInput(new WindowsInputBackend(Window,null,false),clock,report);Timing=new FishingKeyTiming(settings??new FishingClientSettings());}
        public Action<OperationObservation> Observed;
        public Action<string> Unavailable;public Action<FishingLoginFrame> LoginObserved;
        public bool ReadingForInput{get;private set;}
        public bool PollEnvironmentDuringInput{get;private set;}
        public OperationObservation Read(){CheckCancelled();OperationObservation o;try{o=GrindCli.FishingReadWorld();}catch(InvalidOperationException e){if(Unavailable!=null)Unavailable(e.Message);throw;}if(Observed!=null)Observed(o);return o;}
        OperationObservation ReadForInput(){ReadingForInput=true;try{return Read();}finally{ReadingForInput=false;}}
        public void RefreshWorld(){CheckCancelled();GrindCli.OpenTelemetry();}
        public FishingSocialObservation Social(OperationObservation o)
        {var s=GrindCli.FishingSocial(o.Sequence);for(int i=0;i<2&&!s.Known;i++){Idle(30);o=Read();s=GrindCli.FishingSocial(o.Sequence);}return s;}
        public Bitmap Capture(){return GrindCli.FishingCapture();}
        public bool Foreground{get{return Backend.IsTargetForeground();}}
        public bool InputFaulted{get{return safety.Faulted;}}
        public bool ModifiersReleased{get{return !Backend.IsKeyAlreadyDown(16)&&!Backend.IsKeyAlreadyDown(17)&&!Backend.IsKeyAlreadyDown(18);}}
        public void Focus(){CheckCancelled();GrindCli.FocusFishingWindow(Window);}
        long nextFocusAttempt,nextLoginDiagnostic;
        Rectangle menuBounds;
        public bool TryReturnFocus(bool enabled,int seconds)
        {
            CheckCancelled();long now=clock();if(now<nextFocusAttempt||!FishingFocusRecovery.MayReturn(enabled,Foreground,ModifiersReleased&&!Backend.IsKeyAlreadyDown(1)&&!Backend.IsKeyAlreadyDown(2),Native.IdleMilliseconds(),seconds))return false;
            nextFocusAttempt=now+5000;Focus();return Foreground;
        }
        public void CheckCancelled(){if(cancel())throw new FishingExplicitStopException("收到停止请求。");if(Backend.IsEmergencyPressed())throw new FishingExplicitStopException("F12急停。");}
        public void ForgetPanels(){GrindCli.FishingForgetPanels();}
        QuickScreenText[] ReadMenu()
        {
            Destination();var bounds=Native.ClientBounds(Window);var lines=GrindCli.FishingMenus(cancel);Destination();
            if(bounds!=Native.ClientBounds(Window))throw new InvalidOperationException("菜单识别期间窗口尺寸变化，等待重新识别。");menuBounds=bounds;
            if(FishingLoginScreen.AddonContext(lines)&&FishingLoginScreen.Find(lines,"忽略","ignore")==null){string path=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"assets","fishing","addon-ignore-button.png");if(System.IO.File.Exists(path)){using(var capture=GrindCli.FishingCapture())using(var template=new Bitmap(path)){double score;var button=FishingAddonButtonVision.Find(capture,template,new Rectangle(capture.Width/5,0,capture.Width*3/5,capture.Height*4/5),out score);report("插件弹窗图像诊断：最佳匹配="+score.ToString("F3"));if(button!=null){var all=new System.Collections.Generic.List<QuickScreenText>(lines);all.Add(button);lines=all.ToArray();report("插件弹窗图像后备识别：忽略按钮="+button.X+","+button.Y+","+button.Width+","+button.Height+" 匹配="+score.ToString("F3")+"；点击前仍需第二帧核对。");}}}}
            if(bounds!=Native.ClientBounds(Window))throw new InvalidOperationException("弹窗识别期间窗口尺寸变化，等待重新识别。");return lines;
        }
        public bool TryDismissAddonPopup()
        {
            Destination();var button=FishingLoginScreen.AddonIgnore(ReadMenu());if(button==null)return false;
            var verified=FishingLoginScreen.AddonIgnore(ReadMenu());if(!FishingLoginScreen.Same(button,verified))return false;
            MenuClick(verified);report("已核对插件错误/受限UI提示，点击“忽略”；没有禁用插件。");Idle(500);return true;
        }
        public FishingLoginFrame ReadLoginFrame()
        {
            Destination();var frame=new FishingLoginFrame{Lines=ReadMenu(),Foreground=Foreground,Released=ModifiersReleased};
            if(FishingLoginScreen.OfflineScreen(frame.Lines)){if(LoginObserved!=null)LoginObserved(frame);return frame;}
            frame.World=GrindCli.FishingTryWorld();if(frame.World){var o=Read();var f=o.Farm;frame.Sequence=o.Sequence;
                frame.ReadyWorld=o.Fresh&&f.Fresh&&f.KnownCore&&o.CursorKnown&&o.CursorEmpty&&o.ConfirmationKnown&&!o.ConfirmationVisible&&o.IncomingResurrectionKnown&&!o.IncomingResurrection&&f.ChatOpenKnown&&!f.ChatOpen;
                if(!frame.ReadyWorld&&clock()>=nextLoginDiagnostic){nextLoginDiagnostic=clock()+30000;var bounds=Native.ClientBounds(Window);report("登录未就绪诊断：客户区="+bounds.Width+"x"+bounds.Height+" 位置="+bounds.X+","+bounds.Y+"；OCR行数="+frame.Lines.Length+"；忽略按钮="+(FishingLoginScreen.Find(frame.Lines,"忽略","ignore")!=null)+"；插件弹窗匹配="+(FishingLoginScreen.AddonIgnore(frame.Lines)!=null)+"；新鲜="+o.Fresh+"/"+f.Fresh+" 核心="+f.KnownCore+"；光标已知/空="+o.CursorKnown+"/"+o.CursorEmpty+"；确认窗已知/显示="+o.ConfirmationKnown+"/"+o.ConfirmationVisible+"；复活窗已知/显示="+o.IncomingResurrectionKnown+"/"+o.IncomingResurrection+"；聊天已知/打开="+f.ChatOpenKnown+"/"+f.ChatOpen);}
                frame.CanLogout=frame.ReadyWorld&&!f.PlayerDead&&!f.PlayerGhost&&!f.InCombat&&!f.Casting&&!f.Channeling;}
            Destination();if(LoginObserved!=null)LoginObserved(frame);return frame;
        }
        public void Idle(int ms){for(int n=0;n<ms;n+=50){CheckCancelled();Thread.Sleep(Math.Min(50,ms-n));}}
        public void Destination()
        {CheckCancelled();if(!Foreground)throw new InvalidOperationException("游戏失去前台；切回游戏后继续。");foreach(ushort k in new ushort[]{16,17,18})if(Backend.IsKeyAlreadyDown(k))throw new InvalidOperationException("等待用户松开修饰键。");}
        GrindInputGuard Guard(Func<OperationObservation,bool> context,bool chat=false,NavigationCalibration routeMap=null)
        {
            return new GrindInputGuard(Backend,()=>{
                CheckCancelled();var o=ReadForInput();var f=o.Farm;
                if(f.PlayerDead||f.PlayerGhost||f.InCombat||!f.ChatOpenKnown||(!chat&&f.ChatOpen))throw new InvalidOperationException("角色死亡、战斗或聊天状态改变，停止当前钓鱼动作。");
                if(context!=null&&!context(o))throw new InvalidOperationException("钓鱼输入条件已改变。");return f;
            },clock,ms=>Thread.Sleep(ms),safety,(routeMap??map).MapId,(routeMap??map).MapMode,(routeMap??map).Zone);
        }
        public int Pulse(ushort key,int hold=80,Func<OperationObservation,bool> context=null,Func<FarmObservation,bool> releaseWhen=null)
        {Destination();TimedPulse(Guard(context),key,Timing.ForKey(key,hold),null,releaseWhen);return Backend.LastHoldMilliseconds;}
        public int RecordedRoutePulse(ushort key,int hold)
        {Destination();TimedPulse(Guard(o=>!o.Farm.Casting&&!o.Farm.Channeling),key,hold);return Backend.LastHoldMilliseconds;}
        void TimedPulse(GrindInputGuard guard,ushort key,int hold,Action sent=null,Func<FarmObservation,bool> release=null)
        {Backend.Plan(key,hold);guard.Pulse(key,hold,sent,release);}
        void Mouse(bool right,bool up){ushort key=right?(ushort)2:(ushort)1;Native.SendMouseButton(right,up);if(up)Backend.Released(key);else Backend.Pressed(key);}
        void WaitMenuHold(int hold){long until=clock()+hold;while(clock()<until){Destination();long left=until-clock();if(left>0)Thread.Sleep((int)Math.Min(15,left));}}
        public void Click(Rectangle region,Func<OperationObservation,bool> context)
        {Destination();var bounds=Native.ClientBounds(Window);var point=new Point(bounds.X+region.X+region.Width/2,bounds.Y+region.Y+region.Height/2);bool clicked=false;int hold=Timing.Tap();Backend.Plan(1,hold);Guard(o=>clicked||context==null||context(o)).Click(point,false,p=>Native.ClientBounds(Window)==bounds&&bounds.Contains(p),Native.MoveMouse,(right,up)=>{Mouse(right,up);if(!up)clicked=true;},hold);}
        public void MenuKey(ushort key)
        {Destination();if(Backend.IsKeyAlreadyDown(key))throw new InvalidOperationException("用户正按住菜单键。");int hold=Timing.Tap();Backend.Plan(key,hold);try{Backend.KeyDown(key);WaitMenuHold(hold);}finally{Backend.KeyUp(key);}}
        public void MenuClick(QuickScreenText text)
        {Destination();var bounds=Native.ClientBounds(Window);if(bounds!=menuBounds)throw new InvalidOperationException("菜单识别期间窗口尺寸变化，等待重新识别。");var p=new Point(bounds.X+text.X+text.Width/2,bounds.Y+text.Y+text.Height/2);if(!bounds.Contains(p))throw new InvalidOperationException("菜单按钮超出游戏窗口。");if(Backend.IsKeyAlreadyDown(1)||Backend.IsKeyAlreadyDown(2))throw new InvalidOperationException("用户正按住鼠标。");Native.MoveMouse(p);Destination();int hold=Timing.Tap();Backend.Plan(1,hold);try{Mouse(false,false);WaitMenuHold(hold);}finally{Mouse(false,true);}}
        public bool Chat(string message,bool whisper,uint expectedSender=0,uint expectedEvent=0,bool command=false)
        {
            Destination();var before=Read();if(before.Farm.ChatOpen||before.Farm.Casting||before.Farm.Channeling)throw new FishingChatDeferredException("已有聊天或施法，暂不自动聊天。");
            Func<OperationObservation,bool> recipient=o=>{
                if(!whisper)return true;var info=Social(o);if(!info.Known)throw new FishingSocialUnavailableException();
                if(expectedSender==0||info.WhisperCount!=expectedEvent||info.SenderHash!=expectedSender)throw new FishingChatDeferredException("最后私信发送者或消息已变化。");return true;
            };
            Func<OperationObservation,bool> edit=o=>{
                if(!recipient(o)||!o.Farm.ChatOpen)return false;if(!whisper)return true;
                var info=Social(o);if(!info.Known||!info.ChatTypeKnown)throw new FishingSocialUnavailableException();
                if(!info.Whisper||info.ReplyTargetHash!=expectedSender)throw new FishingChatDeferredException("R回复框的收件人不匹配。");return true;
            };
            bool owned=false;QuickScreenText sayLabel=null;
            var actions=new FishingChatActions{
                Open=key=>{bool opened=false;TimedPulse(Guard(o=>recipient(o)&&(opened||!o.Farm.ChatOpen&&!o.Farm.Casting&&!o.Farm.Channeling),true),key,Timing.Tap(),()=>{opened=true;owned=true;});Idle(250);},
                LocalSay=()=>{
                    var current=Read();if(!current.Farm.ChatOpen)return false;
                    var info=Social(current);if(info.ChatTypeKnown)return info.Say;
                    var label=FishingChatText.SayEditor(ReadMenu());if(label==null)return false;
                    bool same=sayLabel==null||FishingChatText.SameEditor(sayLabel,label);sayLabel=label;return same;
                },
                Type=text=>{var guard=Guard(edit,true);guard.TypeText(text,ch=>{int hold=Timing.Tap();long at=-1;Native.SendUnicodeChar(ch,hold,guard.WaitForHeldCharacter,up=>{if(!up){at=clock();report("文字按键按下：U+"+((int)ch).ToString("X4")+" 计划="+(hold/1000.0).ToString("0.000")+"秒。");}else if(at>=0)report("文字按键松开：U+"+((int)ch).ToString("X4")+" 实际="+((clock()-at)/1000.0).ToString("0.000")+"秒。");});});guard.Ensure();},
                Submit=()=>{bool submitted=false;TimedPulse(Guard(o=>submitted||edit(o),true),13,Timing.Tap(),()=>submitted=true);owned=false;},
                Cancel=()=>{if(owned&&Foreground&&!cancel())try{var o=Read();if(o.Farm.ChatOpen)TimedPulse(Guard(null,true),27,Timing.Tap());}catch{}}
            };
            bool sent=FishingChatExchange.Send(message,whisper,command,actions);
            report(sent?(whisper?"已按R和回车回复新私信："+message:command?"已选择录制的商人目标。":"已按回车发送圈末普通说话："+message):"本圈交流跳过：未确认普通说话输入框；请先把游戏聊天频道切为普通说话。不会发到大脚世界或旧私信。");
            return sent;
        }
        public void BagPeekPulse(Action sent)
        {Destination();TimedPulse(Guard(null),66,Timing.Tap(),sent);}
        public void AuxiliaryPulse(ushort key,Action sent)
        {
            bool pressed=false;Destination();TimedPulse(Guard(o=>pressed||!o.Farm.Casting&&!o.Farm.Channeling),key,Timing.Tap(),()=>{pressed=true;sent();});
        }
        public void ClamPulse(ushort key,int hold,Action sent)
        {bool pressed=false;Destination();TimedPulse(Guard(o=>pressed||FishingClamAction.InputReady(o)),key,hold,()=>{pressed=true;sent();});}
        public void MovementPulse(ushort key,int hold,Func<OperationObservation,bool> context,Action sent)
        {bool pressed=false;Destination();PollEnvironmentDuringInput=key!=32&&hold>=500;try{TimedPulse(Guard(o=>key==32&&pressed||context(o)),key,hold,()=>{pressed=true;sent();});}finally{PollEnvironmentDuringInput=false;}}
        public int RecoveryInput(QuickRecoveryCommand command,RouteKeyBindings keys)
        {
            Destination();bool clicked=false;
            var guard=new GrindInputGuard(Backend,()=>{CheckCancelled();var o=Read();var f=o.Farm;bool completed=clicked&&(command.Release?f.PlayerGhost:!f.PlayerDead&&!f.PlayerGhost&&f.Health>0);
                if(!f.ChatOpenKnown||f.ChatOpen||f.InCombat||(!completed&&!QuickRecovery.Matches(command,o)))throw new InvalidOperationException("跑尸/复活输入状态发生变化。");return f;},clock,ms=>Thread.Sleep(ms),safety,map.MapId,map.MapMode,map.Zone);
            if(command.Action==QuickRecoveryAction.Key){ushort key=FishingRecoveryRoutes.Key(command.Key,keys);Func<FarmObservation,bool> arrived=command.FacingOnly?(Func<FarmObservation,bool>)(f=>CorpseArrival.FacingAt(f.Facing,command.DeathFacing)):command.PreciseMovement?(Func<FarmObservation,bool>)(f=>CorpseArrival.At(f,command.DeathX,command.DeathY)):null;if(arrived!=null&&arrived(Read().Farm))return 0;TimedPulse(guard,key,command.PreciseMovement?Timing.PreciseNavigation(command.Hold):Timing.ForKey(key,command.Hold),null,arrived);return Backend.LastHoldMilliseconds;}
            if(command.Action!=QuickRecoveryAction.Click)return 0;var bounds=Native.ClientBounds(Window);var r=command.Region;var point=new Point(bounds.X+r.X+r.Width/2,bounds.Y+r.Y+r.Height/2);
            int hold=Timing.Tap();Backend.Plan(1,hold);guard.Click(point,false,p=>Native.ClientBounds(Window)==bounds&&bounds.Contains(p),Native.MoveMouse,(right,up)=>{Mouse(right,up);if(!up)clicked=true;},hold);return Backend.LastHoldMilliseconds;
        }
    }
    public static class FishingLoginScreen
    {
        public static string Clean(string s){return (s??"").Replace(" ","").Replace("\r","").Replace("\n","").ToLowerInvariant();}
        public static QuickScreenText Find(QuickScreenText[] lines,params string[] words)
        {QuickScreenText found=null;foreach(var l in lines??new QuickScreenText[0])foreach(var w in words)if(Clean(l.Text)==Clean(w)){if(found!=null)return null;found=l;break;}return found;}
        public static bool Contains(QuickScreenText[] lines,params string[] words)
        {foreach(var l in lines??new QuickScreenText[0])foreach(var w in words)if(Clean(l.Text).Contains(w))return true;return false;}
        public static bool Login(QuickScreenText[] l){return Contains(l,"账号","帐户","account","战网")&&Contains(l,"密码","password")&&Find(l,"登录","登入","登录游戏","log in","login")!=null;}
        public static bool Disconnected(QuickScreenText[] l){return Contains(l,"断开连接","连接中断","disconnected","连接已断开","服务器断开","wow51900319")&&Find(l,"确定","确认","okay","ok")!=null;}
        public static bool Reconnect(QuickScreenText[] l){return Find(l,"重新连接","reconnect")!=null&&Find(l,"登出","logout")!=null&&(Find(l,"创建账号","创建帐号","create account")!=null||Find(l,"菜单","menu")!=null);}
        public static bool OfflineScreen(QuickScreenText[] l){return Disconnected(l)||Reconnect(l)||Login(l)||QuickMenuText.HasContext(l,true)&&QuickMenuText.Find(l,true)!=null;}
        public static bool Same(QuickScreenText a,QuickScreenText b){return a!=null&&b!=null&&Math.Abs(a.X-b.X)<=8&&Math.Abs(a.Y-b.Y)<=8&&Clean(a.Text)==Clean(b.Text);}
        public static bool LogoutCountdown(QuickScreenText[] lines)
        {return Find(lines,"取消","cancel")!=null&&Contains(lines,"登出","logout","loggingout")&&Contains(lines,"秒","second");}
        public static QuickScreenText AddonIgnore(QuickScreenText[] lines){return AddonContext(lines)?Find(lines,"忽略","ignore"):null;}
        public static bool AddonContext(QuickScreenText[] lines)
        {
            string text="";foreach(var line in lines??new QuickScreenText[0])text+=Clean(line.Text);
            bool error=(text.Contains("错误")||text.Contains("error"))&&(text.Contains("插件")||text.Contains("lua")||text.Contains("addon")||text.Contains("脚本")||text.Contains("script"));
            bool blocked=(text.Contains("wowprobe")||text.Contains("插件")||text.Contains("addon"))&&(text.Contains("禁用")||text.Contains("blocked"))&&(text.Contains("只对暴雪")||text.Contains("blizzard")&&text.Contains("ui"));
            return error||blocked;
        }
    }
    public sealed class FishingLoginRunner
    {
        readonly IFishingLoginHost host;readonly FishingActivityClock schedule;readonly Action<string> log;readonly Func<long> now;readonly Func<bool> cancelled;
        readonly bool autoReturn;readonly int idleSeconds;string lastText;long lastNotice=-60000;
        public FishingLoginRunner(IFishingLoginHost h,FishingActivityClock schedule,Func<long> now,Func<bool> cancelled,Action<string> log,bool autoReturn=false,int idleSeconds=30)
        {host=h;this.schedule=schedule;this.now=now;this.cancelled=cancelled;this.log=log;this.autoReturn=autoReturn;this.idleSeconds=idleSeconds;}
        void Report(string text){long time=now();if(text!=lastText||time-lastNotice>=30000){log(text);lastText=text;lastNotice=time;}}
        public void Run()
        {
            var flow=new FishingLoginFlow(schedule);
            while(!cancelled())
            {
                try{
                    host.CheckCancelled();long time=now();
                    if(schedule.Phase=="Offline"&&time<schedule.OfflineDue){Report("离线等待，剩余"+Math.Ceiling((schedule.OfflineDue-time)/60000.0)+"分钟。");host.Idle(250);continue;}
                    if(!host.Foreground){if(host.TryReturnFocus(autoReturn,idleSeconds))Report("上下线：键鼠已空闲，自动切回游戏。");else Report("上下线任务保留：等待游戏前台或键鼠空闲后自动切回。");host.Idle(250);continue;}
                    if(!host.ModifiersReleased){Report("上下线任务保留：等待Alt/Ctrl/Shift松开。");host.Idle(250);continue;}
                    var frame=host.ReadLoginFrame();string previous=schedule.Phase;var action=flow.Step(frame,now());
                    if(previous=="Logout"&&schedule.Phase=="Offline")host.ForgetPanels();
                    Report(action.Reason);if(action.Action==FishingLoginAction.Complete)return;
                    if(action.Action==FishingLoginAction.Wait){host.Idle(250);continue;}
                    // Confirm the same screen and button immediately before each input.
                    var fresh=host.ReadLoginFrame();var verified=flow.Step(fresh,now());if(!FishingLoginFlow.Same(action,verified)){host.Idle(250);continue;}
                    host.Destination();
                    if(action.Action==FishingLoginAction.OpenMenu)host.MenuKey(27);
                    else if(action.Action==FishingLoginAction.Enter)host.MenuKey(13);
                    else host.MenuClick(verified.Button);
                    flow.Sent(verified,now());Report("上下线动作已发送："+verified.Reason);host.Idle(250);
                }catch(InvalidOperationException ex){
                    if(cancelled()||host.InputFaulted)throw;
                    if(!FishingFocusRecovery.Transient(ex.Message)&&ex.Message!="菜单识别超时。"&&!ex.Message.StartsWith("菜单文字识别不可用："))throw;
                    Report("上下线任务保留："+ex.Message);host.Idle(500);
                }
            }
        }
    }
}
