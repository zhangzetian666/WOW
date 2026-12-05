using System;
using System.Globalization;
using System.Text.RegularExpressions;
namespace WoWProbe
{
    public sealed class FishingScheduledExitException:OperationCanceledException {}
    public sealed class FishingExitSchedule
    {
        public DateTime At{get;private set;}public volatile bool Handled;
        public bool Due(DateTime now){return !Handled&&now>=At;}
        public static TimeSpan Parse(string text)
        {
            var m=Regex.Match((text??"").Trim(),@"^(\d{1,2})(?:[:：]|\s+)(\d{1,2})$");int h,n;
            if(!m.Success||!Int32.TryParse(m.Groups[1].Value,out h)||!Int32.TryParse(m.Groups[2].Value,out n)||h>23||n>59)throw new FormatException("退出时间请使用24小时制，例如08:20或8 20；小时0–23，分钟0–59。");return new TimeSpan(h,n,0);
        }
        public FishingExitSchedule(string from,string to,DateTime now,Func<int,int> random=null)
        {
            var a=Parse(from);var b=Parse(to);var start=now.Date+a;var end=now.Date+b;
            if(b<a){end=end.AddDays(1);if(now<=now.Date+b){start=start.AddDays(-1);end=end.AddDays(-1);}}
            if(now>end){start=start.AddDays(1);end=end.AddDays(1);}if(now>start)start=now;
            int range=checked((int)Math.Floor((end-start).TotalSeconds)+1);At=start.AddSeconds((random??QuickRandom.Next)(range));
        }
    }
    public sealed partial class FishingNativeHost
    {
        bool ExitProcessGone(){try{using(var p=System.Diagnostics.Process.GetProcessById(checked((int)Window.ProcessId)))return p.HasExited;}catch(ArgumentException){return true;}}
        public static QuickScreenText ExitButton(QuickScreenText[] lines)
        {
            var button=FishingLoginScreen.Find(lines,"退出游戏","Exit Game");
            return button!=null&&(FishingLoginScreen.Find(lines,"返回游戏","Return to Game","登出","Log Out","系统","System")!=null)?button:null;
        }
        public void ScheduledExitGame(bool autoReturn,int idleSeconds)
        {
            long deadline=clock()+90000,nextEscape=0;int escapes=0;bool clicked=false;
            report("定时退出到点：停止钓鱼及自动重新上线，准备ESC→退出游戏。");
            while(clock()<deadline)
            {
                CheckCancelled();if(ExitProcessGone()){report("定时退出成功：已确认魔兽世界进程结束，本轮任务结束，不自动上线。");return;}
                if(!Foreground){TryReturnFocus(autoReturn,idleSeconds);Idle(200);continue;}
                if(!ModifiersReleased){Idle(200);continue;}
                if(clicked){Idle(200);continue;}
                var button=ExitButton(ReadMenu());
                if(button!=null){var verified=ExitButton(ReadMenu());if(!FishingLoginScreen.Same(button,verified)){Idle(200);continue;}MenuClick(verified);clicked=true;report("定时退出：已点击核对后的“退出游戏”，等待游戏退出倒计时及进程结束。");continue;}
                if(escapes<3&&clock()>=nextEscape){MenuKey(27);escapes++;nextEscape=clock()+1500;}
                Idle(250);
            }
            throw new InvalidOperationException(clicked?"已点击退出游戏，但90秒内未确认游戏进程结束；任务已停止，不自动重新登录。":"未识别到可确认的退出游戏菜单；任务已停止，不自动重新登录，请手动检查。");
        }
    }
}
