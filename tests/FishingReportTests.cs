using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using WoWProbe;
class FishingReportTests
{
    static int passed,failed;static void Check(bool b){if(!b)throw new Exception("Unexpected work report behavior");}
    static void Test(string name,Action a){try{a();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.Message);}}
    static string Line(DateTime t,string m){return t.ToString("yyyy-MM-dd HH:mm:ss")+" "+m;}
    static uint Epoch(DateTime local){return (uint)(local.ToUniversalTime()-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;}
    static FishingLootEvent Item(DateTime t,uint serial=1){return new FishingLootEvent{Serial=serial,AtUtcSeconds=Epoch(t),Player=42,ItemId=6289,Quantity=3,Name="新鲜的长嘴泥鳅"};}
    static void Put(byte[] b,int at,uint n){for(int i=0;i<4;i++)b[at+i]=(byte)(n>>(8*i));}
    static void Sum(byte[] b){int a=0,c=0;for(int i=0;i<126;i++){a=(a+b[i])%255;c=(c+a)%255;}b[126]=(byte)a;b[127]=(byte)c;}
    static byte[] Packet(){var b=new byte[128];b[0]=87;b[1]=76;b[2]=49;b[3]=1;b[6]=1;b[7]=1;Put(b,8,1);Put(b,12,Epoch(DateTime.Now));Put(b,16,42);Put(b,20,6289);Put(b,24,3);var name=Encoding.UTF8.GetBytes("新鲜的长嘴泥鳅");b[28]=(byte)name.Length;Array.Copy(name,0,b,29,name.Length);Put(b,118,1);Put(b,122,1);Sum(b);return b;}
    static int Main(string[] args)
    {
        Test("clam ignores disabled other items history and future events",()=>{
            var s=new FishingClientSettings();var e=Item(DateTime.Now);e.ItemId=7973;var a=new FishingClamAction(s,e.AtUtcSeconds);Check(a.Observe(e,0,e.AtUtcSeconds)==null);
            s.ClamKeyEnabled=true;a=new FishingClamAction(s,e.AtUtcSeconds+1);Check(a.Observe(e,0,e.AtUtcSeconds)==null);
            a=new FishingClamAction(s,e.AtUtcSeconds);Check(a.Observe(e,0,e.AtUtcSeconds-1)==null);Check(a.Observe(e,0,e.AtUtcSeconds+301)==null);
            e.ItemId=7974;Check(a.Observe(e,0,e.AtUtcSeconds)==null);
        });
        Test("clam waits random delay and loot close then sends once per event",()=>{
            var s=new FishingClientSettings{ClamKeyEnabled=true};int draws=0;var e=Item(DateTime.Now);e.ItemId=7973;
            var a=new FishingClamAction(s,e.AtUtcSeconds,n=>{draws++;return n-1;});var p=a.Observe(e,100,e.AtUtcSeconds);Check(p!=null&&p.Due==1100&&p.Hold==220&&draws==2);Check(a.Observe(e,200,e.AtUtcSeconds)==null&&draws==2);
            var o=FishingFixtures.Observation(FishingFixtures.Plan()).Game;o.Fresh=o.Farm.Fresh=o.Farm.KnownCore=o.Farm.ChatOpenKnown=o.LootWindowKnown=true;o.Farm.Casting=o.Farm.Channeling=o.Farm.ChatOpen=o.Farm.InCombat=o.Farm.PlayerDead=o.Farm.PlayerGhost=false;o.LootWindowOpen=false;
            Check(!a.Due(1099,o));o.LootWindowOpen=true;Check(!a.Due(1100,o));o.LootWindowOpen=false;o.Farm.Casting=true;Check(!a.Due(1100,o));o.Farm.Casting=false;Check(a.Due(1100,o));a.Sent(1100);Check(!a.Due(5000,o));Check(!a.Finish(3099,o));o.LootWindowOpen=true;Check(!a.Finish(3100,o));o.LootWindowOpen=false;Check(a.Finish(3100,o)&&a.Peek(3100)==null);Check(a.Observe(e,4000,e.AtUtcSeconds)==null);
        });
        Test("clam random durations redraw for distinct loot records and pending expires",()=>{
            var s=new FishingClientSettings{ClamKeyEnabled=true};int calls=0;var e=Item(DateTime.Now);e.ItemId=7973;
            var a=new FishingClamAction(s,e.AtUtcSeconds,n=>++calls<=2?0:n-1);var p=a.Observe(e,0,e.AtUtcSeconds);e.Serial++;var q=a.Observe(e,0,e.AtUtcSeconds);Check(p.Due==300&&q.Due==1000&&p.Hold==80&&q.Hold==220);Check(a.Peek(300001)==null);
        });
        Test("clam input refuses combat death ghost chat stale and unknown loot",()=>{
            var o=FishingFixtures.Observation(FishingFixtures.Plan()).Game;o.Fresh=o.Farm.Fresh=o.Farm.KnownCore=o.Farm.ChatOpenKnown=o.LootWindowKnown=true;o.Farm.Casting=o.Farm.Channeling=o.Farm.ChatOpen=o.Farm.InCombat=o.Farm.PlayerDead=o.Farm.PlayerGhost=false;o.LootWindowOpen=false;
            Check(FishingClamAction.InputReady(o));o.Farm.InCombat=true;Check(!FishingClamAction.InputReady(o));o.Farm.InCombat=false;o.Farm.PlayerDead=true;Check(!FishingClamAction.InputReady(o));o.Farm.PlayerDead=false;o.Farm.PlayerGhost=true;Check(!FishingClamAction.InputReady(o));o.Farm.PlayerGhost=false;o.Farm.ChatOpen=true;Check(!FishingClamAction.InputReady(o));o.Farm.ChatOpen=false;o.LootWindowKnown=false;Check(!FishingClamAction.InputReady(o));o.LootWindowKnown=true;o.Fresh=false;Check(!FishingClamAction.InputReady(o));
        });
        Test("loot callback runs only for new records and never replays persisted history",()=>{
            var p=FishingLootPacket.Decode(Packet());p.Item.ItemId=7973;var logs=new List<string>();int calls=0;
            var j=new FishingLootJournal(new string[0],logs.Add,(e,n)=>calls++);j.Observe(p,0);j.Observe(p,100);Check(calls==1);
            j=new FishingLootJournal(logs,logs.Add,(e,n)=>calls++);j.Observe(p,200);Check(calls==1);
        });
        if(args.Length==3&&args[0]=="--export"){var warnings=new List<string>();var lines=FishingReportJournal.Read(args[1],warnings);File.WriteAllText(args[2],FishingWorkReport.Build(lines,DateTime.Now,24,warnings).Markdown(),new UTF8Encoding(true));Console.WriteLine("REPORT_EXPORTED");return 0;}
        Test("supported windows cross midnight and exclude future and boundary-external records",()=>{
            var now=new DateTime(2026,12,1,1,0,0);foreach(int hours in new[]{3,6,8,12,24}){var lines=new[]{Line(now.AddHours(-hours).AddSeconds(-1),"Fishing pulse Cast VK=49 100ms"),Line(now.AddHours(-hours),"Fishing pulse Cast VK=49 100ms"),Line(now,"Fishing pulse Reel VK=70 100ms"),Line(now.AddSeconds(1),"Fishing pulse Reel VK=70 100ms")};var r=FishingWorkReport.Build(lines,now,hours);Check(r.Casts==1&&r.Reels==1);}
        });
        Test("catches count events across restarts without summing displayed cumulative totals",()=>{
            var t=DateTime.Now;var r=FishingWorkReport.Build(new[]{Line(t.AddMinutes(-3),"已由拾取反馈确认收获，累计200次。"),Line(t.AddMinutes(-2),"已由拾取反馈确认收获，累计201次。"),Line(t.AddMinutes(-1),"已由拾取反馈确认收获，累计1次。")},t,3);Check(r.Catches==3);
        });
        Test("read failures are not disconnects and baseline whispers are not new messages",()=>{
            var t=DateTime.Now;var lines=new[]{"首次状态读取中断：unavailable","连接画面变化：服务器断线弹窗；当前流程=Login","连接画面变化：重新连接页面","私信监测基线：本次插件会话累计=50","收到新私信反馈：新增=2 累计=52","已确认离开角色，开始随机离线等待。","已确认上线且插件弹窗已清除，重新计时并恢复钓鱼。"};var list=new List<string>();foreach(var m in lines)list.Add(Line(t,m));var r=FishingWorkReport.Build(list,t,3);Check(r.Disconnects==1&&r.ReadFailures==1&&r.Whispers==2&&r.Logouts==1&&r.Logins==1);
        });
        Test("loot is deduplicated and assigned by original event time rather than replay time",()=>{
            var now=DateTime.Now;var item=Item(now.AddHours(-1));string json=new JavaScriptSerializer().Serialize(item);var lines=new[]{Line(now,FishingLootJournal.Prefix+json),Line(now,FishingLootJournal.Prefix+json),Line(now,FishingLootJournal.Prefix+new JavaScriptSerializer().Serialize(Item(now.AddHours(-4),2)))};var r=FishingWorkReport.Build(lines,now,3);Check(r.ItemQuantity==3&&r.Markdown().Contains("新鲜的长嘴泥鳅"));
        });
        Test("missing date or missing historical loot is explicit instead of invented",()=>{
            var t=DateTime.Now;var r=FishingWorkReport.Build(new[]{"23:00:00 已由拾取反馈确认收获，累计100次。",Line(t,"B两次切换完成，重新计算下一次背包间隔。")},t,24);Check(r.Catches==0&&r.Bags==1&&r.Undated==1&&r.Markdown().Contains("未覆盖")&&r.Markdown().Contains("无法补算"));
        });
        Test("retained summary and rotating runtime merge preserve legitimate same-second duplicate events",()=>{
            string dir=Path.Combine(Path.GetTempPath(),"fishing-report-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);try{var t=DateTime.Now;string line=Line(t,"Fishing pulse Cast VK=49 100ms");File.WriteAllLines(Path.Combine(dir,"fishing-runtime.log"),new[]{line,line});var j=new FishingReportJournal(dir);j.Append(line);j.Append(line);var warnings=new List<string>();var r=FishingWorkReport.Build(FishingReportJournal.Read(dir,warnings),t,3,warnings);Check(r.Casts==2);}finally{foreach(string file in Directory.GetFiles(dir,"*",SearchOption.AllDirectories))File.Delete(file);Directory.Delete(Path.Combine(dir,"work-journal"));Directory.Delete(dir);}
        });
        Test("death sightings repeated by restart remain one episode until alive evidence",()=>{
            var t=DateTime.Now;var r=FishingWorkReport.Build(new[]{Line(t.AddMinutes(-4),"死亡观察：血量=0"),Line(t.AddMinutes(-3),"死亡观察：血量=0"),Line(t.AddMinutes(-2),"状态记录：死亡=False 幽魂=False"),Line(t.AddMinutes(-1),"死亡观察：血量=0")},t,3);Check(r.Deaths==2);
        });
        Test("WL1 decodes quantity and UTF8 name and rejects corrupt payload",()=>{
            var b=Packet();var p=FishingLootPacket.Decode(b);Check(p.Known&&p.Item.Quantity==3&&p.Item.Name=="新鲜的长嘴泥鳅");b[24]++;bool rejected=false;try{FishingLootPacket.Decode(b);}catch(FormatException){rejected=true;}Check(rejected);
        });
        Test("persistent event history prevents double counting after runtime restart",()=>{
            var p=FishingLootPacket.Decode(Packet());var logs=new List<string>();var journal=new FishingLootJournal(new string[0],logs.Add);journal.Observe(p,0);journal.Observe(p,1000);Check(logs.FindAll(s=>s.StartsWith(FishingLootJournal.Prefix)).Count==1);var restarted=new FishingLootJournal(logs,logs.Add);restarted.Observe(p,0);Check(logs.FindAll(s=>s.StartsWith(FishingLootJournal.Prefix)).Count==1);
        });
        Test("Lua loot packet fixture agrees with CSharp decoder",()=>{
            var p=FishingLootPacket.Decode(File.ReadAllBytes("test-output/lua-fishing-loot.bin"));Check(p.Known&&p.Item.ItemId==6289&&p.Item.Quantity==3&&p.Item.Name=="新鲜的长嘴泥鳅");
        });
        Console.WriteLine("Fishing report tests: "+passed+" passed, "+failed+" failed. Synthetic and local-log checks; no game input.");return failed==0?0:1;
    }
}
