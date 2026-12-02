using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    public sealed class FishingLootEvent
    {
        public uint Serial,AtUtcSeconds,Player,ItemId,Quantity;public string Name="";
        public string Id{get{return Player+":"+AtUtcSeconds+":"+Serial;}}
        public DateTime LocalTime{get{return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(AtUtcSeconds).ToLocalTime();}}
    }
    public sealed class FishingLootPacket
    {
        public bool Known;public uint Oldest,Newest;public FishingLootEvent Item;
        static uint U32(byte[] b,int i){return (uint)b[i]|(uint)b[i+1]<<8|(uint)b[i+2]<<16|(uint)b[i+3]<<24;}
        public static FishingLootPacket Decode(byte[] b)
        {
            if(b==null||b.Length!=128||b[0]!=87||b[1]!=76||b[2]!=49||b[3]!=1)throw new FormatException("WL1帧头无效。");
            int a=0,c=0;for(int i=0;i<126;i++){a=(a+b[i])%255;c=(c+a)%255;}if(a!=b[126]||c!=b[127]||b[6]>1||b[7]>64||b[28]>88)throw new FormatException("WL1校验或字段无效。");
            var p=new FishingLootPacket{Known=b[6]==1,Oldest=U32(b,118),Newest=U32(b,122)};
            for(int i=29+b[28];i<118;i++)if(b[i]!=0)throw new FormatException("WL1保留位无效。");
            if(b[7]==0){for(int i=8;i<126;i++)if(b[i]!=0)throw new FormatException("WL1空记录无效。");return p;}
            var e=new FishingLootEvent{Serial=U32(b,8),AtUtcSeconds=U32(b,12),Player=U32(b,16),ItemId=U32(b,20),Quantity=U32(b,24)};
            if(e.Serial==0||e.AtUtcSeconds<1577836800||e.Player==0||e.ItemId==0||e.Quantity<1||e.Quantity>1000000||b[28]==0||e.Serial<p.Oldest||e.Serial>p.Newest)throw new FormatException("WL1物品记录无效。");
            e.Name=new UTF8Encoding(false,true).GetString(b,29,b[28]).Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');p.Item=e;return p;
        }
    }
    public sealed class FishingLootJournal
    {
        public const string Prefix="钓鱼物品入账：";
        readonly HashSet<string> seen=new HashSet<string>();readonly Action<string> log;readonly Action<FishingLootEvent,long> onNew;bool? available;long reported=-100000;
        public FishingLootJournal(IEnumerable<string> history,Action<string> log,Action<FishingLootEvent,long> onNew=null){this.log=log;this.onNew=onNew;foreach(string line in history){var e=Parse(line);if(e!=null)seen.Add(e.Id);}}
        public static FishingLootEvent Parse(string line)
        {int at=line.IndexOf(Prefix,StringComparison.Ordinal);if(at<0)return null;try{var e=new JavaScriptSerializer().Deserialize<FishingLootEvent>(line.Substring(at+Prefix.Length));return e!=null&&e.Serial>0&&e.Player>0&&e.ItemId>0&&e.Quantity>0&&e.Quantity<=1000000&&e.AtUtcSeconds>=1577836800&&!String.IsNullOrWhiteSpace(e.Name)?e:null;}catch{return null;}}
        public void Observe(FishingLootPacket packet,long now)
        {
            bool known=packet!=null&&packet.Known;
            if(available!=known&&now-reported>=30000){available=known;reported=now;log(known?"钓鱼物品明细反馈已就绪；仅记录已捕获的本人钓鱼拾取事件，按事件去重。":"钓鱼物品明细暂不可读：旧插件或反馈受限；可继续钓鱼，报告将标明鱼名/数量记录不完整。");}
            if(!known||packet.Item==null)return;var item=packet.Item;
            if(item.LocalTime>DateTime.Now.AddMinutes(5)||item.LocalTime<DateTime.Now.AddDays(-3)||seen.Contains(item.Id))return;
            log(Prefix+new JavaScriptSerializer().Serialize(item));seen.Add(item.Id);if(onNew!=null)onNew(item,now);
        }
    }
}
