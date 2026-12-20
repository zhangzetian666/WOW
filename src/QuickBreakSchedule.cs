using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    public sealed class QuickBreakSchedule
    {
        public long OnlineMilliseconds,OfflineUntil;
        public int[] ExtraPool;
        public int ExtraSeconds,OfflineMinutes;
        public string Phase="Online";
        // Configurable ranges drawn once per round (fishing-script design). Zero values keep the legacy schedule.
        public long OnlineMinMs,OnlineMaxMs,OfflineMinMs,OfflineMaxMs;
        public long RoundOnlineLimitMs;
        public bool StayOfflineAfterLogout=true;
        long last=-1,lastSave;bool active;
        public static long Now {get{return DateTime.UtcNow.Ticks/TimeSpan.TicksPerMillisecond;}}
        public static long ClockNow {get{return (long)(System.Diagnostics.Stopwatch.GetTimestamp()*1000.0/System.Diagnostics.Stopwatch.Frequency);}}
        public bool Configured {get{return OnlineMaxMs>0&&OfflineMaxMs>0;}}
        public long OnlineLimit {get{return Configured?RoundOnlineLimitMs:7200000L+ExtraSeconds*1000L;}}
        public bool Due {get{return OnlineMilliseconds>=OnlineLimit;}}
        public QuickBreakSchedule()
        {
            var values=new HashSet<int>();while(values.Count<100)values.Add(1+QuickRandom.Next(7200));ExtraPool=new int[100];values.CopyTo(ExtraPool);ExtraSeconds=ExtraPool[QuickRandom.Next(100)];
            DrawRound();
        }
        public void Configure(QuickRoutePlan plan)
        {
            if(plan==null)return;
            OnlineMinMs=(long)Math.Round(plan.OnlineHoursMin*3600000);OnlineMaxMs=(long)Math.Round(plan.OnlineHoursMax*3600000);
            OfflineMinMs=(long)Math.Round(plan.OfflineHoursMin*3600000);OfflineMaxMs=(long)Math.Round(plan.OfflineHoursMax*3600000);
            if(Phase=="Online"&&RoundOnlineLimitMs<=0)DrawRound();
        }
        static long Between(long min,long max){return max<=min?min:min+(long)(QuickRandom.Fraction()*(max-min+1));}
        void DrawRound(){if(Configured)RoundOnlineLimitMs=Between(OnlineMinMs,OnlineMaxMs);else RoundOnlineLimitMs=0;}
        public void Activate(long now){last=now;active=true;}
        public void Tick(long now){if(now<last)return;if(active&&last>=0&&Phase=="Online")OnlineMilliseconds+=now-last;last=now;}
        public void Pause(long now){Tick(now);active=false;}
        public bool RequestLogout(bool inCombat,bool dead,bool casting)
        {if(Phase!="Online"||!Due||inCombat||dead||casting)return false;Phase="Logout";return true;}
        public void ConfirmOffline(long now)
        {if(Phase!="Logout")return;long ms=Configured?Between(OfflineMinMs,OfflineMaxMs):new[]{13L,15L,18L}[QuickRandom.Next(3)]*60000L;OfflineMinutes=(int)(ms/60000L);OfflineUntil=now+ms;Phase="Offline";}
        public void ConfirmOnline(long now)
        {int old=ExtraSeconds;do{ExtraSeconds=ExtraPool[QuickRandom.Next(ExtraPool.Length)];}while(ExtraSeconds==old);OnlineMilliseconds=0;OfflineUntil=0;Phase="Online";last=now;active=true;DrawRound();}
        public string Summary
        {
            get
            {
                if(!Configured)return "本轮在线上限：2小时 + "+(ExtraSeconds/60)+"分"+(ExtraSeconds%60)+"秒；售卖、修理、跑尸均计时。";
                return "本轮在线上限："+(RoundOnlineLimitMs/3600000.0).ToString("F2")+"小时（"+(OnlineMinMs/3600000.0).ToString("F2")+"–"+(OnlineMaxMs/3600000.0).ToString("F2")+"随机），休息："+(OfflineMinMs/3600000.0).ToString("F2")+"–"+(OfflineMaxMs/3600000.0).ToString("F2")+"小时随机；售卖、修理、跑尸均计时。";
            }
        }
        public void Save(string path,bool force=false)
        {
            long now=ClockNow;if(!force&&now-lastSave<30000)return;lastSave=now;
            string temp=path+".tmp";File.WriteAllText(temp,new JavaScriptSerializer().Serialize(this));if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }
        public static QuickBreakSchedule Load(string path)
        {
            if(!File.Exists(path))return new QuickBreakSchedule();var s=new JavaScriptSerializer().Deserialize<QuickBreakSchedule>(File.ReadAllText(path));
            if(s==null||s.ExtraPool==null||s.ExtraPool.Length!=100||new HashSet<int>(s.ExtraPool).Count!=100||Array.Exists(s.ExtraPool,n=>n<1||n>7200)||Array.IndexOf(s.ExtraPool,s.ExtraSeconds)<0||s.OnlineMilliseconds<0||!(s.Phase=="Online"||s.Phase=="Logout"||s.Phase=="Offline"||s.Phase=="Login"))throw new FormatException("定时休息记录无效，请检查quick-session.json。");
            if(s.OnlineMinMs<0||s.OnlineMaxMs<0||s.OfflineMinMs<0||s.OfflineMaxMs<0||s.OnlineMaxMs<s.OnlineMinMs||s.OfflineMaxMs<s.OfflineMinMs)throw new FormatException("定时休息时长范围无效，请检查quick-session.json。");
            if(s.OnlineMaxMs>86400000||s.OfflineMaxMs>86400000)throw new FormatException("定时休息时长不能超过24小时。");
            if(s.Configured&&s.RoundOnlineLimitMs<=0)s.DrawRound();
            return s;
        }
    }
    public sealed class QuickScreenText
    {public string Text;public int X,Y,Width,Height;}
    public static class QuickMenuText
    {
        static string Clean(string s){return (s??"").Replace(" ","").Replace("\r","").Replace("\n","").ToLowerInvariant();}
        public static bool HasContext(QuickScreenText[] lines,bool enter)
        {foreach(var line in lines??new QuickScreenText[0]){string s=Clean(line.Text);if(enter?(s=="创建角色"||s=="创建新角色"||s=="创建新的角色"||s=="删除角色"||s=="更改服务器"||s=="选择服务器"||s=="createcharacter"||s=="deletecharacter"):(s=="返回游戏"||s=="返回魔兽世界"||s=="returntogame"))return true;}return false;}
        public static QuickScreenText FindExit(QuickScreenText[] lines)
        {
            QuickScreenText found=null;foreach(var line in lines??new QuickScreenText[0])
            {
                string s=Clean(line.Text);bool match=(s=="退出游戏"||s=="exitgame");
                if(match){if(found!=null)return null;found=line;}
            }
            return found;
        }
        public static QuickScreenText Find(QuickScreenText[] lines,bool enter)
        {
            QuickScreenText found=null;foreach(var line in lines??new QuickScreenText[0])
            {
                string s=Clean(line.Text);bool match=enter?(s=="进入魔兽世界"||s=="进入游戏"||s=="进入世界"||s=="enterworld"):(s=="返回角色选择"||s=="返回角色菜单"||s=="返回角色列表"||s=="logout");
                if(match){if(found!=null)return null;found=line;}
            }
            return found;
        }
    }
}
