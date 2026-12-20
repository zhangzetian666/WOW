using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    // Clock-range random exit: a single local 24h time is drawn once when a run starts,
    // remembered across auto-retries, and fires without forcing the game process or logging back in.
    public sealed class QuickClockExit
    {
        public bool Enabled;
        public string From="08:20",To="08:30";
        public long PlannedTicks;          // DateTime.Ticks of the planned local exit, 0 = none
        public int PlannedMinute=-1;       // minute of day (0..1439) that was drawn
        public string PlanDay="";          // local yyyy-MM-dd the plan belongs to
        public string Signature="";        // From/To the plan was drawn for; change forces a redraw
        public bool Done;                  // exit executed; the worker must not restart the game

        // Accept HH:mm, H:mm and "H mm" (also full-width colon/space).
        public static bool TryParse(string text,out int minuteOfDay)
        {
            minuteOfDay=-1;
            if(String.IsNullOrWhiteSpace(text))return false;
            string value=text.Trim().Replace('：',':').Replace('　',' ');
            int hour,minute;
            int colon=value.IndexOf(':');
            if(colon>0)
            {
                if(!Int32.TryParse(value.Substring(0,colon),out hour)||!Int32.TryParse(value.Substring(colon+1),out minute))return false;
            }
            else
            {
                string[] parts=value.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                if(parts.Length!=2)return false;
                if(!Int32.TryParse(parts[0],out hour)||!Int32.TryParse(parts[1],out minute))return false;
            }
            if(hour<0||hour>23||minute<0||minute>59)return false;
            minuteOfDay=hour*60+minute;return true;
        }
        public static string Format(int minuteOfDay){return (minuteOfDay/60).ToString("00")+":"+(minuteOfDay%60).ToString("00");}

        public bool Due(DateTime now)
        {
            if(!Enabled||PlannedTicks<=0)return false;
            return now.Ticks>=PlannedTicks;
        }
        public string Summary
        {
            get
            {
                if(!Enabled)return "";
                if(PlannedTicks<=0||PlannedMinute<0)return "定时退出已启用："+From+"–"+To+"，等待开始后抽取退出时刻。";
                return "定时退出："+From+"–"+To+"，本次抽中 "+PlanDay+" "+Format(PlannedMinute)+" 退出；到点取消当前任务并退出游戏，不强杀进程、不自动上线。";
            }
        }
        static string CurrentSignature(string from,string to){return (from??"").Trim()+"|"+(to??"").Trim();}

        // Draw once per manual start. Auto-retry keeps an existing plan for the same day and window.
        public void Plan(DateTime now,bool forceNew)
        {
            int from,to;
            if(!TryParse(From,out from)||!TryParse(To,out to))throw new FormatException("定时退出时间须为24小时制HH:mm。");
            if(from==to)throw new FormatException("定时退出的起止时间不能相同。");
            string signature=CurrentSignature(From,To),day=now.ToString("yyyy-MM-dd");
            if(!forceNew&&!Done&&PlannedTicks>0&&PlanDay==day&&Signature==signature&&PlannedMinute>=0&&new DateTime(PlannedTicks)>now)return;
            int span;
            if(to>from)span=to-from;
            else span=(1440-from)+to;   // window crosses midnight
            int drawn=from+QuickRandom.Next(span==0?1:span);
            DateTime target;
            if(drawn>=1440){drawn-=1440;target=now.Date.AddDays(1).AddMinutes(drawn);}
            else target=(to>from||drawn>=from)?now.Date.AddMinutes(drawn):now.Date.AddDays(1).AddMinutes(drawn);
            if(target<=now)target=target.AddDays(1); // today's window already passed -> next day
            PlannedMinute=drawn;PlannedTicks=target.Ticks;PlanDay=target.ToString("yyyy-MM-dd");Signature=signature;Done=false;
        }
        public void Cancel(){PlannedTicks=0;PlannedMinute=-1;PlanDay="";Signature="";}

        public void Save(string path)
        {
            string temp=path+".tmp";File.WriteAllText(temp,new JavaScriptSerializer().Serialize(this));
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }
        public static QuickClockExit Load(string path)
        {
            if(!File.Exists(path))return new QuickClockExit();
            var value=new JavaScriptSerializer().Deserialize<QuickClockExit>(File.ReadAllText(path));
            if(value==null)throw new FormatException("定时退出记录无效。");
            int from,to;
            if(!TryParse(value.From,out from)||!TryParse(value.To,out to))throw new FormatException("定时退出记录的时间无效。");
            if(value.PlannedMinute<-1||value.PlannedMinute>1439)throw new FormatException("定时退出记录的时刻无效。");
            if(value.PlannedTicks<0)throw new FormatException("定时退出记录的日期无效。");
            return value;
        }
    }
}
