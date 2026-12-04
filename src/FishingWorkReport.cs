using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
namespace WoWProbe
{
    public sealed class FishingReportEntry
    {
        public DateTime At;public string Message,Raw;
        public static FishingReportEntry Parse(string line)
        {DateTime at;if(line==null||line.Length<20||!DateTime.TryParseExact(line.Substring(0,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out at))return null;return new FishingReportEntry{At=at,Message=line.Substring(20),Raw=line};}
    }
    public sealed class FishingReportJournal
    {
        readonly string directory;string lastPosition="";DateTime lastState=DateTime.MinValue,lastCleanup=DateTime.MinValue;
        public FishingReportJournal(string root){directory=Path.Combine(root,"work-journal");}
        public static bool Relevant(string message)
        {
            foreach(string p in new[]{"插件弹窗图像诊断：","插件弹窗图像后备识别：","已核对插件错误/受限UI提示，","登录未就绪诊断：","蚌壳按键","蚌壳单次按键","本杆声音总结：","Fishing pulse Cast ","Fishing pulse Reel ","已由拾取反馈确认收获","本杆已结束但未确认收获","B两次切换完成","自动跑尸：","已由连续存活状态确认复活","死亡观察：","状态记录：","连接画面变化：","首次状态读取中断：","状态读取恢复：","已确认离开角色","已确认上线且","上下线动作已发送：","已按回车发送圈末普通说话：","已按R和回车回复新私信：","收到新私信反馈：","私信监测基线：","活动开始：","活动完成：","收获活动完成：","商人往返完成：","累计时长继续：","累计时长暂停：","钓鱼物品","钓鱼已停止","钓鱼暂停：","等待恢复：","运行配置：","独立钓鱼客户端已打开"})if(message.StartsWith(p,StringComparison.Ordinal))return true;
            return false;
        }
        public void Append(string line)
        {
            var entry=FishingReportEntry.Parse(line);if(entry==null||!Relevant(entry.Message))return;
            if(entry.Message.StartsWith("状态记录：")){var m=Regex.Match(entry.Message,@"实际地图=(\S+).*实际坐标=\(([^)]+)\).*死亡=(\w+) 幽魂=(\w+)");string signature=m.Success?m.Value.Substring(0,m.Value.IndexOf("实际坐标="))+m.Groups[2].Value+":"+m.Groups[3].Value+":"+m.Groups[4].Value:entry.Message;
                if(signature==lastPosition&&(entry.At-lastState).TotalSeconds<30)return;lastPosition=signature;lastState=entry.At;}
            Directory.CreateDirectory(directory);string path=Path.Combine(directory,entry.At.ToString("yyyy-MM-dd")+".log");
            if(File.Exists(path)&&new FileInfo(path).Length>=4*1024*1024){if(File.Exists(path+".1"))File.Delete(path+".1");File.Move(path,path+".1");}
            File.AppendAllText(path,line+Environment.NewLine,new UTF8Encoding(false));
            if(entry.At.Date!=lastCleanup){lastCleanup=entry.At.Date;foreach(string file in Directory.GetFiles(directory,"*.log*")){DateTime day;string name=Path.GetFileName(file);if(Regex.IsMatch(name,@"^\d{4}-\d{2}-\d{2}\.log(\.1)?$")&&DateTime.TryParseExact(name.Substring(0,10),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day)&&day<entry.At.Date.AddDays(-2))File.Delete(file);}}
        }
        static List<string> ReadFiles(IEnumerable<string> paths,List<string> warnings)
        {
            var lines=new List<string>();foreach(string path in paths)try{if(!File.Exists(path))continue;if(new FileInfo(path).Length>8*1024*1024){warnings.Add("文件过大未读取："+Path.GetFileName(path));continue;}
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var reader=new StreamReader(stream,Encoding.UTF8,true)){string line;while((line=reader.ReadLine())!=null)lines.Add(line);}}
            catch(IOException){warnings.Add("文件正在轮转或读取失败："+Path.GetFileName(path));}catch(UnauthorizedAccessException){warnings.Add("文件无读取权限："+Path.GetFileName(path));}return lines;
        }
        public static List<string> Read(string root,List<string> warnings)
        {
            var runtime=new List<string>();for(int i=4;i>=1;i--)runtime.Add(Path.Combine(root,"fishing-runtime.log."+i));runtime.Add(Path.Combine(root,"fishing-runtime.log"));
            var a=ReadFiles(runtime,warnings);string folder=Path.Combine(root,"work-journal");var paths=Directory.Exists(folder)?Directory.GetFiles(folder,"*.log*"):new string[0];Array.Sort(paths,StringComparer.Ordinal);var b=ReadFiles(paths,warnings);
            // The journal mirrors runtime events. Keep the maximum multiplicity,
            // not a set: two identical legitimate events within one second still count twice.
            var counts=new Dictionary<string,int>(StringComparer.Ordinal);foreach(string line in a){int n;counts.TryGetValue(line,out n);counts[line]=n+1;}
            var used=new Dictionary<string,int>(StringComparer.Ordinal);foreach(string line in b){int n,old;used.TryGetValue(line,out n);used[line]=++n;counts.TryGetValue(line,out old);if(n>old)a.Add(line);}return a;
        }
    }
    public sealed class FishingWorkReport
    {
        public int Casts,Reels,Catches,EmptyCasts,Bags,RecoveryStarts,Revives,Deaths,Logouts,Logins,Disconnects,ReadFailures,Chats,Replies,Whispers,Moves,Activities,Vendors;
        public long ItemQuantity;public DateTime From,To;public int Records,Undated;public DateTime? First,Last;public string FirstPosition="",LastPosition="";
        readonly Dictionary<string,long> items=new Dictionary<string,long>();readonly Dictionary<string,int> sayings=new Dictionary<string,int>();readonly List<string> timeline=new List<string>();readonly List<string> warnings=new List<string>();
        public static FishingWorkReport Build(IEnumerable<string> lines,DateTime now,int hours,IEnumerable<string> warnings=null)
        {
            if(hours!=3&&hours!=6&&hours!=8&&hours!=12&&hours!=24)throw new ArgumentOutOfRangeException("hours");
            var report=new FishingWorkReport{From=now.AddHours(-hours),To=now};if(warnings!=null)report.warnings.AddRange(warnings);
            var entries=new List<FishingReportEntry>();foreach(string line in lines){var entry=FishingReportEntry.Parse(line);if(entry==null){if(!String.IsNullOrWhiteSpace(line))report.Undated++;continue;}entries.Add(entry);}entries.Sort((a,b)=>a.At.CompareTo(b.At));
            var lootSeen=new HashSet<string>();bool dead=false;string lastPosition="";DateTime? earliest=null;
            foreach(var entry in entries){if(entry.At>now)continue;if(!earliest.HasValue)earliest=entry.At;string m=entry.Message;bool inside=entry.At>=report.From;
                var item=FishingLootJournal.Parse(m);if(item!=null&&lootSeen.Add(item.Id)&&item.LocalTime>=report.From&&item.LocalTime<=now){string key=item.Name+"（ID "+item.ItemId+"）";long n;report.items.TryGetValue(key,out n);report.items[key]=n+item.Quantity;report.ItemQuantity+=item.Quantity;}
                if(m.StartsWith("状态记录：")&&m.Contains("死亡=False 幽魂=False"))dead=false;
                if(m.StartsWith("死亡观察：")){if(!dead&&inside){report.Deaths++;report.Event(entry);}dead=true;}
                var pos=Regex.Match(m,@"^状态记录：.*?(实际地图=\S+ 区域=.*? 实际坐标=\([^)]+\))");
                if(pos.Success){string position=pos.Groups[1].Value;if(inside){if(report.FirstPosition.Length==0)report.FirstPosition=position;report.LastPosition=position;if(lastPosition.Length>0&&lastPosition!=position)report.Moves++;}lastPosition=position;}
                if(!inside)continue;report.Records++;if(!report.First.HasValue)report.First=entry.At;report.Last=entry.At;
                if(m.StartsWith("Fishing pulse Cast "))report.Casts++;
                if(m.StartsWith("Fishing pulse Reel "))report.Reels++;
                if(m.StartsWith("已由拾取反馈确认收获")){var n=Regex.Match(m,@"本次=(\d+)");report.Catches+=n.Success?Int32.Parse(n.Groups[1].Value,CultureInfo.InvariantCulture):1;}
                if(m.StartsWith("本杆已结束但未确认收获"))report.EmptyCasts++;
                if(m.StartsWith("B两次切换完成"))report.Bags++;
                if(m.StartsWith("自动跑尸："))report.RecoveryStarts++;
                if(m.StartsWith("已由连续存活状态确认复活")){report.Revives++;report.Event(entry);dead=false;}
                if(m.StartsWith("已确认离开角色")){report.Logouts++;report.Event(entry);}
                if(m.StartsWith("已确认上线且")){report.Logins++;report.Event(entry);}
                if(m.StartsWith("连接画面变化：服务器断线弹窗")){report.Disconnects++;report.Event(entry);}
                if(m.StartsWith("首次状态读取中断："))report.ReadFailures++;
                const string chat="已按回车发送圈末普通说话：";if(m.StartsWith(chat)){report.Chats++;string say=m.Substring(chat.Length);int n;report.sayings.TryGetValue(say,out n);report.sayings[say]=n+1;}
                if(m.StartsWith("已按R和回车回复新私信："))report.Replies++;
                if(m.StartsWith("收到新私信反馈：")){var n=Regex.Match(m,@"新增=(\d+)");if(n.Success)report.Whispers+=Int32.Parse(n.Groups[1].Value,CultureInfo.InvariantCulture);}
                if(m.StartsWith("活动完成：")||m.StartsWith("收获活动完成："))report.Activities++;
                if(m.StartsWith("商人往返完成："))report.Vendors++;
            }
            if(!earliest.HasValue||earliest.Value>report.From)report.warnings.Add("现存日志未覆盖所选时段的起点，之前的活动可能未记录或已轮转；不能把缺失时段算作零活动。");
            if(report.Undated>0)report.warnings.Add("忽略"+report.Undated+"行无完整日期/格式不完整的记录，未猜测其所属日期。");
            return report;
        }
        void Event(FishingReportEntry entry){timeline.Add(entry.At.ToString("MM-dd HH:mm:ss")+" "+entry.Message);}
        static string Escape(string s){return (s??"").Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;").Replace("|","\\|").Replace("[","\\[").Replace("]","\\]").Replace("*","\\*").Replace("_","\\_").Replace("`","\\`").Replace("\r"," ").Replace("\n"," ");}
        static void Row(StringBuilder b,string name,string value){b.AppendLine("| "+name+" | "+value+" |");}
        public string Markdown()
        {
            var b=new StringBuilder();b.AppendLine("# 钓鱼角色工作总结");b.AppendLine();b.AppendLine("统计范围："+From.ToString("yyyy-MM-dd HH:mm:ss")+" 至 "+To.ToString("yyyy-MM-dd HH:mm:ss")+"（本机时间）");b.AppendLine();
            b.AppendLine(Records==0?"本时间范围没有可用日志，无法判定角色是否工作。":"现存范围内记录 "+Records+" 条；首条 "+First.Value.ToString("MM-dd HH:mm:ss")+"，末条 "+Last.Value.ToString("MM-dd HH:mm:ss")+"。");b.AppendLine();
            b.AppendLine("已确认收获 **"+Catches+" 次**，记录抛竿 **"+Casts+" 次**、收竿 **"+Reels+" 次**。"+(items.Count==0?"鱼名及数量：**无可用明细，不能推断为没有鱼**。":"记录到的钓鱼拾取物品 **"+ItemQuantity+" 件 / "+items.Count+" 种**；物品数不等于成功钓鱼次数。"));b.AppendLine();
            b.AppendLine("| 项目 | 本时段记录 |");b.AppendLine("| --- | ---: |");
            Row(b,"抛竿 / 收竿指令",Casts+" / "+Reels);Row(b,"拾取反馈确认收获",Catches+" 次");Row(b,"本杆结束但未确认收获",EmptyCasts+" 次");Row(b,"背包查看流程完成",Bags+" 次");Row(b,"跑尸启动或重试 / 确认复活",RecoveryStarts+" / "+Revives);Row(b,"死亡或首次发现已死亡",Deaths+" 次");Row(b,"确认退出角色 / 确认上线",Logouts+" / "+Logins);Row(b,"识别服务器断线 / 状态读取中断",Disconnects+" / "+ReadFailures);Row(b,"普通发言 / 私信发送",Chats+" / "+Replies);Row(b,"新私信反馈",Whispers+" 条");Row(b,"实际坐标采样变化",Moves+" 次");Row(b,"随机活动完成 / 商人往返完成",Activities+" / "+Vendors);b.AppendLine();
            b.AppendLine("## 鱼及其他钓鱼拾取物品");b.AppendLine();
            if(items.Count==0)b.AppendLine("没有可用的鱼名与数量明细。旧版日志只记录收获次数；新版需加载配套0.5.21-fishing插件后才开始记录，无法补算旧记录。");
            else{b.AppendLine("| 名称 | 数量 |");b.AppendLine("| --- | ---: |");var keys=new List<string>(items.Keys);keys.Sort(StringComparer.Ordinal);foreach(string key in keys)Row(b,Escape(key),items[key].ToString(CultureInfo.InvariantCulture));}
            b.AppendLine();b.AppendLine("物品表按游戏本人钓鱼拾取事件统计，包含鱼和杂物；不是当前背包库存，也不将卖出/移动背包格子计为新收获。事件按原始时间归入范围，同一事件重复读取不累计。反馈不可读或回放队列溢出可能漏记，表中只列已收到的明细。");
            b.AppendLine();b.AppendLine("## 位置与重要情况");b.AppendLine();b.AppendLine(FirstPosition.Length==0?"没有实际坐标记录。":"- 起始采样："+Escape(FirstPosition)+"\n- 最后采样："+Escape(LastPosition));
            if(timeline.Count==0)b.AppendLine("未记录到死亡、复活、上下线或断线事件；不据此推断缺失时段没有发生。");else{int start=Math.Max(0,timeline.Count-20);if(start>0)b.AppendLine("共"+timeline.Count+"条重要事件，以下展示最近20条：");foreach(string entry in timeline.GetRange(start,timeline.Count-start))b.AppendLine("- "+Escape(entry));}
            b.AppendLine();b.AppendLine("## 发言摘要");b.AppendLine();if(sayings.Count==0)b.AppendLine("本时段无普通发言发送记录。");else{var keys=new List<string>(sayings.Keys);keys.Sort(StringComparer.Ordinal);int take=Math.Min(keys.Count,20);for(int i=0;i<take;i++)b.AppendLine("- "+Escape(keys[i])+"（"+sayings[keys[i]]+"次）");if(keys.Count>take)b.AppendLine("其余"+(keys.Count-take)+"种话术略。");}
            b.AppendLine();b.AppendLine("## 统计说明");b.AppendLine();foreach(string warning in warnings)b.AppendLine("- "+Escape(warning));
            b.AppendLine("- 按键发送记录不保证游戏已施法；确认收获依据拾取反馈。背包次数指完成B开关流程，发言指完成发送操作，均不冒充服务器确认。");
            b.AppendLine("- 跑尸启动可能包含重试，确认复活单独列出；退出角色与关闭游戏程序不同。状态读取中断不自动当作服务器断线。");
            b.AppendLine("- 坐标变化是采样变化次数，不能当成路程或完整轨迹；近期伤害不自动等同于致死原因。未记录的鱼名、数量、死因和离线空白不会推测补齐。");
            b.AppendLine("- 明细日志轮转保留，工作摘要另保留最近3个自然日，每日最多8MB；报告按当前可用记录统计。停止/重启不抹掉历史。");return b.ToString();
        }
    }
}
