using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    public static partial class GrindCli
    {
        static QuickScreenText[] MenuRead(Rectangle bounds,Func<bool> cancelled)
        {
            string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"assets","read-menu.ps1");
            if(!File.Exists(script))throw new InvalidOperationException("缺少菜单识别组件assets/read-menu.ps1。");
            var psi=new ProcessStartInfo("powershell.exe","-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\" -X "+bounds.X+" -Y "+bounds.Y+" -Width "+bounds.Width+" -Height "+bounds.Height){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            using(var process=Process.Start(psi))
            {
                var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();var elapsed=Stopwatch.StartNew();
                while(!process.WaitForExit(50))if(cancelled()||(Native.GetAsyncKeyState(123)&0x8000)!=0||elapsed.ElapsedMilliseconds>12000){process.Kill();throw new InvalidOperationException(cancelled()||((Native.GetAsyncKeyState(123)&0x8000)!=0)?"Emergency stop during menu recognition.":"菜单识别超时。");}
                if(process.ExitCode!=0)throw new InvalidOperationException("菜单文字识别不可用："+errors.Result.Trim());
                return new JavaScriptSerializer().Deserialize<QuickScreenText[]>(output.Result)??new QuickScreenText[0];
            }
        }
        // White stroke samples from the supplied Chinese exit label, 100 x 23.
        static readonly int[] exitInk={236,287,314,336,360,392,411,436,465,494,516,567,588,616,688,730,759,783,789,811,830,843,865,883,888,905,918,967,993,1017,1037,1042,1062,1089,1111,1131,1136,1166,1192,1211,1230,1258,1268,1271,1290,1311,1336,1363,1366,1390,1411,1418,1443,1481,1491,1530,1553,1584,1591,1636,1660,1689,1703,1730,1753,1760,1796,1830,1836,1866,1912,1915,1918,1921,1931,1964,1994,2015,2018,2030,2094,2196};
        public static Point LocateExitLabel(Bitmap b)
        {
            int cx=b.Width/2;
            for(int y=Math.Max(70,b.Height/2+100);y<Math.Min(b.Height-100,b.Height/2+340);y++)
            for(int x=cx-18;x<=cx+18;x++)
            {
                if(x<140||x+140>=b.Width)continue;
                bool bars=true;
                foreach(int dy in new[]{-51,0,78})
                foreach(int dx in new[]{-115,115})
                {
                    Color c=b.GetPixel(x+dx,y+dy);
                    if(c.R<65||c.R<c.G+45||c.R<c.B+45)bars=false;
                }
                if(!bars)continue;
                int misses=0;
                foreach(int i in exitInk)
                {
                    Color c=b.GetPixel(x-50+i%100,y-11+i/100);
                    if((c.G<145||c.B<145)&&++misses>exitInk.Length/5)break;
                }
                if(misses<=exitInk.Length/5)return new Point(x,y);
            }
            return Point.Empty;
        }
        static QuickScreenText ClockButton(Rectangle bounds,Func<bool> cancelled,Action<string> report)
        {
            using(var b=new Bitmap(bounds.Width,bounds.Height))
            {
                using(var g=Graphics.FromImage(b))g.CopyFromScreen(bounds.Location,Point.Empty,b.Size);
                Point p=LocateExitLabel(b);
                if(!p.IsEmpty){report("定时退出：匹配退出游戏图形 "+p);return new QuickScreenText{X=p.X,Y=p.Y};}
            }
            try{return QuickMenuText.FindExit(MenuRead(bounds,cancelled));}
            catch(InvalidOperationException e)
            {
                if(cancelled()||(Native.GetAsyncKeyState(123)&0x8000)!=0||e.Message.StartsWith("Emergency"))throw;
                report("文字识别失败，继续图形检查。"+e.Message);
                return null;
            }
        }
        static FarmObservation SessionObservation()
        {try{if(!located&&!LocatePanels(null))return null;var o=Snapshot();return o!=null&&o.Fresh&&o.KnownCore&&o.ReadFailures==0?o:null;}catch{return null;}}

        // Clock-range random exit: click "退出游戏" only after double-frame confirmation, then wait
        // for the game process to end by itself. Never force-kill, never log back in.
        internal static void RunClockExit(QuickClockExit exit,Func<bool> cancelled,Action<string> report)
        {
            var uiReport=report;report=message=>{File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-session.log"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+message+Environment.NewLine);uiReport(message);};
            exit.Done=true; // exit flow has begun; the worker must not restart the game even if confirmation fails
            var window=FindWowWindow();if(window==null){exit.Cancel();report("定时退出：未找到魔兽世界窗口，退出计划已取消。");return;}
            Native.RequireInputIntegrity(window.ProcessId);
            target=window;client=Native.ClientBounds(window);located=false;heartbeat=new Heartbeat();var bounds=client;var backend=new WindowsInputBackend(window,null);
            Action abort=()=>{if(cancelled()||backend.IsEmergencyPressed())throw new InvalidOperationException("Emergency stop during scheduled exit.");if(Native.ClientBounds(window)!=bounds)throw new InvalidOperationException("Target window geometry changed during scheduled exit.");};
            Func<bool> ready=()=>backend.IsTargetForeground()&&!backend.IsKeyAlreadyDown(16)&&!backend.IsKeyAlreadyDown(17)&&!backend.IsKeyAlreadyDown(18);
            Action<ushort> key=k=>{abort();if(!ready()||backend.IsKeyAlreadyDown(k))throw new InvalidOperationException("等待用户松开按键并把游戏置于前台。");try{backend.KeyDown(k);Thread.Sleep(80);}finally{backend.KeyUp(k);}};
            long started=QuickBreakSchedule.ClockNow,lastEscape=-60000,lastClick=-60000,lastNotice=0;bool clicked=false;
            while(!cancelled()&&QuickBreakSchedule.ClockNow-started<90000)
            {
                if(backend.IsEmergencyPressed())throw new InvalidOperationException("Emergency stop during scheduled exit.");
                if(FindWowWindow()==null){exit.Cancel();report("定时退出：游戏进程已自行结束，不自动上线。");return;}
                abort();
                // Focus loss or held modifiers defer input instead of aborting (fishing-script design).
                if(!ready()){Thread.Sleep(300);continue;}
                var exitButton=ClockButton(bounds,cancelled,report);abort();
                if(exitButton!=null)
                {
                    Thread.Sleep(200);
                    var verified=ClockButton(bounds,cancelled,report);abort();
                    if(verified!=null&&Math.Abs(verified.X-exitButton.X)<8&&Math.Abs(verified.Y-exitButton.Y)<8&&QuickBreakSchedule.ClockNow-lastClick>30000)
                    {
                        if(!ready()){Thread.Sleep(300);continue;}
                        var point=new Point(bounds.X+verified.X+verified.Width/2,bounds.Y+verified.Y+verified.Height/2);
                        if(!bounds.Contains(point))throw new InvalidOperationException("退出游戏按钮超出游戏窗口。");
                        if(backend.IsKeyAlreadyDown(1)||backend.IsKeyAlreadyDown(2))throw new InvalidOperationException("等待用户松开鼠标。");
                        Native.MoveMouse(point);abort();try{Native.SendMouseButton(false,false);Thread.Sleep(80);}finally{Native.SendMouseButton(false,true);}
                        lastClick=QuickBreakSchedule.ClockNow;clicked=true;report("定时退出：已确认“退出游戏”按钮并点击，等待游戏自行倒计时结束。");
                    }
                }
                else if(!clicked&&QuickBreakSchedule.ClockNow-lastEscape>30000)
                {key(27);lastEscape=QuickBreakSchedule.ClockNow;report("定时退出：打开ESC菜单，识别“退出游戏”按钮。");}
                if(QuickBreakSchedule.ClockNow-lastNotice>30000){report(clicked?"定时退出：已点击退出，等待游戏进程结束；不自动上线。":"定时退出：等待可确认的退出按钮；失焦或修饰键按住时顺延。");lastNotice=QuickBreakSchedule.ClockNow;}
                Thread.Sleep(500);
            }
            if(!cancelled())throw new InvalidOperationException("定时退出：90秒内未能确认退出游戏，已停止，不冒充退出成功。");
        }
        internal static void ResumeScheduledBreak(QuickBreakSchedule schedule,QuickRoutePlan plan,Func<bool> cancelled,Action<string> report,string path,QuickClockExit clockExit=null)
        {
            var uiReport=report;report=message=>{File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quick-session.log"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+message+Environment.NewLine);uiReport(message);};var window=FindWowWindow();if(window==null)throw new InvalidOperationException("定时休息等待魔兽世界窗口。");Native.RequireInputIntegrity(window.ProcessId);
            target=window;client=Native.ClientBounds(window);located=false;heartbeat=new Heartbeat();var bounds=client;var backend=new WindowsInputBackend(window,null);
            Action ensure=()=>{if(cancelled()||backend.IsEmergencyPressed())throw new InvalidOperationException("Emergency stop during scheduled break.");if(!backend.IsTargetForeground()||Native.ClientBounds(window)!=bounds)throw new InvalidOperationException("Target window lost foreground during scheduled break.");};
            Action<ushort> key=k=>{ensure();if(backend.IsKeyAlreadyDown(k)||backend.IsKeyAlreadyDown(16)||backend.IsKeyAlreadyDown(17)||backend.IsKeyAlreadyDown(18))throw new InvalidOperationException("等待用户松开按键。");try{backend.KeyDown(k);Thread.Sleep(80);}finally{backend.KeyUp(k);}};
            long lastNotice=0,lastEscape=-60000,lastLogout=-60000,lastEnter=-60000;bool first=true;
            while(schedule.Phase!="Online"&&!cancelled())
            {
                long now=QuickBreakSchedule.Now;
                if(backend.IsEmergencyPressed())throw new InvalidOperationException("Emergency stop during scheduled break.");
                // Scheduled exit also applies while waiting offline / during logout (fishing-script design).
                if(clockExit!=null&&clockExit.Due(DateTime.Now)){RunClockExit(clockExit,cancelled,report);return;}
                // Offline time may pass while another app is foreground; input is only
                // allowed after the bound game window is foreground again.
                if(schedule.Phase=="Offline"&&now<schedule.OfflineUntil)
                {if(first||now-lastNotice>60000){report("已确认角色菜单；休息剩余"+(int)Math.Ceiling((schedule.OfflineUntil-now)/60000.0)+"分钟。");lastNotice=now;first=false;}Thread.Sleep(250);continue;}
                ensure();var online=SessionObservation();
                if(online!=null&&(schedule.Phase=="Login"||schedule.Phase=="Offline"))
                {if(!plan.MapMatches(online))throw new InvalidOperationException("重新上线的地图与当前路线不匹配。");schedule.ConfirmOnline(QuickBreakSchedule.ClockNow);schedule.Save(path,true);report("确认重新进入游戏，恢复巡航。"+schedule.Summary);return;}
                if(schedule.Phase=="Logout"&&online!=null&&(online.InCombat||online.PlayerDead||online.PlayerGhost))
                {schedule.Phase="Online";schedule.Save(path,true);report("下线前状态变化，先完成战斗或跑尸，再尝试休息。");return;}
                var lines=MenuRead(bounds,cancelled);ensure();var enter=QuickMenuText.HasContext(lines,true)?QuickMenuText.Find(lines,true):null;
                if(enter!=null)
                {
                    var checkedLines=MenuRead(bounds,cancelled);var verified=QuickMenuText.HasContext(checkedLines,true)?QuickMenuText.Find(checkedLines,true):null;ensure();
                    if(verified==null||Math.Abs(verified.X-enter.X)>8||Math.Abs(verified.Y-enter.Y)>8){Thread.Sleep(300);continue;}
                    if(schedule.Phase=="Logout"){schedule.ConfirmOffline(QuickBreakSchedule.Now);schedule.Save(path,true);report(schedule.StayOfflineAfterLogout?"已确认返回角色菜单，按设置保持离线，不自动重新上线。":"已确认返回角色菜单，开始休息"+schedule.OfflineMinutes+"分钟。");if(schedule.StayOfflineAfterLogout){while(!cancelled()){Thread.Sleep(1000);}return;}continue;}
                    if(now-lastEnter>=30000){schedule.Phase="Login";schedule.Save(path,true);key(13);lastEnter=now;report("休息结束，已确认进入游戏按钮，按回车并等待有效游戏状态。");}
                }
                else if(schedule.Phase=="Logout")
                {
                    var logout=QuickMenuText.HasContext(lines,false)?QuickMenuText.Find(lines,false):null;
                    if(logout!=null&&now-lastLogout>30000)
                    {
                        var checkedLines=MenuRead(bounds,cancelled);var verified=QuickMenuText.HasContext(checkedLines,false)?QuickMenuText.Find(checkedLines,false):null;ensure();var fresh=SessionObservation();
                        if(fresh!=null&&!fresh.InCombat&&!fresh.PlayerDead&&!fresh.PlayerGhost&&fresh.ChatOpenKnown&&!fresh.ChatOpen&&!fresh.Casting&&!fresh.Channeling&&verified!=null&&Math.Abs(verified.X-logout.X)<8&&Math.Abs(verified.Y-logout.Y)<8)
                        {var point=new Point(bounds.X+verified.X+verified.Width/2,bounds.Y+verified.Y+verified.Height/2);if(!bounds.Contains(point))throw new InvalidOperationException("下线按钮超出游戏窗口。");if(backend.IsKeyAlreadyDown(1)||backend.IsKeyAlreadyDown(2))throw new InvalidOperationException("等待用户松开鼠标。");Native.MoveMouse(point);ensure();try{Native.SendMouseButton(false,false);Thread.Sleep(80);}finally{Native.SendMouseButton(false,true);}lastLogout=now;report("已点击返回角色菜单，等待实际下线确认。");}
                    }
                    else if(online!=null&&now-lastEscape>30000&&now-lastLogout>35000)
                    {var fresh=SessionObservation();if(fresh!=null&&fresh.ChatOpenKnown&&!fresh.ChatOpen&&!fresh.InCombat&&!fresh.PlayerDead&&!fresh.PlayerGhost&&!fresh.Casting&&!fresh.Channeling){key(27);lastEscape=now;report("定时休息：打开ESC菜单，识别返回角色菜单按钮。");}}
                }
                if(now-lastNotice>30000){report("定时休息：等待可确认的角色菜单或有效上线状态；未确认时不继续输入。");lastNotice=now;}
                Thread.Sleep(500);
            }
        }
    }
}
