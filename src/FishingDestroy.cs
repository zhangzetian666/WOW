using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
namespace WoWProbe
{
    public static class FishingDestroyPolicy
    {
        public static uint Resolve(string name,IEnumerable<string> history)
        {
            uint id=0;foreach(var line in history){var e=FishingLootJournal.Parse(line);if(e==null||!String.Equals(e.Name,name,StringComparison.Ordinal))continue;if(id!=0&&id!=e.ItemId)throw new InvalidOperationException("指定名称对应多个物品ID，不能自动摧毁。");id=e.ItemId;}
            if(id==0)throw new InvalidOperationException("工作日志中尚无该物品的准确名称及ID，请核对名称或先钓获一次："+name);return id;
        }
        public static bool Candidate(InventoryItem i,uint id)
        {return i!=null&&i.Known&&!i.Empty&&!i.Locked&&i.ItemId==id&&i.Count>0&&i.Fingerprint!=0&&i.RectangleKnown&&i.Region.Width>0&&i.Region.Height>0&&i.QuestKnown&&!i.Quest;}
        public static QuickScreenText Confirm(QuickScreenText[] lines,string name)
        {
            string text="";foreach(var l in lines??new QuickScreenText[0])text+=l.Text;
            text=Regex.Replace(text,@"\s+","");string escaped=Regex.Escape(Regex.Replace(name,@"\s+",""));
            // Exact item name bounded by the dialog's punctuation, never a substring match.
            if(!Regex.IsMatch(text,@"(?:你确定要|确定要|是否要|是否确定要|是否确定)摧毁(?:物品)?[：:]?[\[【]?"+escaped+@"[\]】]?(?:[（(]\d+[）)]|[x×]\d+)?(?:吗|么)?[？?]"))return null;
            var yes=FishingLoginScreen.Find(lines,"是","是的","确定","Yes","Okay");var no=FishingLoginScreen.Find(lines,"否","取消","不是","No","Cancel");
            return yes!=null&&no!=null&&Math.Abs(yes.Y-no.Y)<60?yes:null;
        }
        public static bool NeedsDropClick(OperationObservation o)
        {return o!=null&&o.Fresh&&o.ConfirmationKnown&&!o.ConfirmationVisible&&o.CursorKnown&&!o.CursorEmpty;}
        public static bool Removed(OperationObservation before,OperationObservation after)
        {return after!=null&&after.Fresh&&after.InventoryKnown&&after.FreeSlotsKnown&&after.InventoryRevision!=before.InventoryRevision&&after.LayoutToken==before.LayoutToken&&!after.SlotOccupied(before.Item.Bag,before.Item.Slot)&&after.FreeSlots>before.FreeSlots&&after.CursorKnown&&after.CursorEmpty&&after.ConfirmationKnown&&!after.ConfirmationVisible;}
    }
    public sealed partial class FishingNativeHost
    {
        void DestroyContext(OperationObservation o,bool carrying)
        {
            Destination();var f=o.Farm;
            if(!o.Fresh||!f.Fresh||!f.KnownCore||f.PlayerDead||f.PlayerGhost||f.InCombat||f.Casting||f.Channeling||!f.ChatOpenKnown||f.ChatOpen||!o.InventoryKnown||!o.FreeSlotsKnown||!o.GeometryKnown||!o.CursorKnown||(!carrying&&!o.CursorEmpty)||!o.MerchantKnown||o.MerchantOpen||!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,map.MapId,map.MapMode,map.Zone))
                throw new InvalidOperationException("摧毁检查：状态不完整或发生战斗/施法/聊天/光标变化，保留物品等待核对。");
        }
        public void DestroyFishingItems(FishingClientSettings settings,string directory)
        {
            string pending=Path.Combine(directory,"fishing-destroy-pending.json");
            if(File.Exists(pending))throw new InvalidOperationException("上次摧毁动作尚待核对；请检查背包和光标后点击“解除摧毁待核对”，不会重复拖拽。");
            var warnings=new List<string>();uint id=FishingDestroyPolicy.Resolve(settings.DestroyItemName.Trim(),FishingReportJournal.Read(directory,warnings));
            var first=Read();DestroyContext(first,false);if(first.FreeSlots>=settings.DestroyFreeSlots)return;if(!first.ConfirmationKnown||first.ConfirmationVisible)throw new InvalidOperationException("已有确认弹窗，不能启动摧毁。");
            report("包满清理开始：指定="+settings.DestroyItemName+" ID="+id+"，目标空格="+settings.DestroyFreeSlots+"；逐组核对，不处理其他物品。");
            bool opened=false;int removed=0;
            while(removed<settings.DestroyFreeSlots)
            {
                var current=Read();DestroyContext(current,false);if(current.FreeSlots>=settings.DestroyFreeSlots)break;
                var seen=new HashSet<int>();var rectangles=new List<Rectangle>();OperationObservation chosen=null;long until=clock()+20000;uint revision=current.InventoryRevision;int total=current.TotalSlots;
                while(clock()<until&&seen.Count<total){var o=Read();DestroyContext(o,false);if(o.ConfirmationVisible)throw new InvalidOperationException("扫描时出现弹窗，取消清理。");if(o.InventoryRevision!=revision||o.TotalSlots!=total){seen.Clear();rectangles.Clear();chosen=null;revision=o.InventoryRevision;total=o.TotalSlots;}
                    if(seen.Add(o.PageIndex)){if(o.Item.RectangleKnown)rectangles.Add(o.Item.Region);if(chosen==null&&FishingDestroyPolicy.Candidate(o.Item,id))chosen=o.Clone();}Idle(40);}
                if(total<1||seen.Count!=total)throw new InvalidOperationException("背包扫描未完成，不拖拽物品。");
                if(rectangles.Count!=total){if(opened)throw new InvalidOperationException("背包格子位置读取不完整，请展开全部背包；未摧毁。");BagPeekPulse(()=>{});opened=true;Idle(500);continue;}
                if(chosen==null)throw new InvalidOperationException("指定物品不足或被锁定，尚未达到目标空格；不删除其他物品。");
                var bounds=Native.ClientBounds(Window);Point? outside=null;
                foreach(var p in new[]{new Point(bounds.Width/2,bounds.Height/2),new Point(bounds.Width/3,bounds.Height/3),new Point(bounds.Width/4,bounds.Height/2)}){bool clear=true;foreach(var r0 in rectangles){var r=r0;r.Inflate(60,60);if(r.Contains(p)){clear=false;break;}}if(clear){outside=p;break;}}
                if(!outside.HasValue)throw new InvalidOperationException("无法找到背包外的拖拽落点，未操作。");
                current=Read();DestroyContext(current,false);if(current.InventoryRevision!=revision||current.LayoutToken!=chosen.LayoutToken||Native.ClientBounds(Window)!=bounds)continue;
                chosen.InventoryRevision=current.InventoryRevision;chosen.FreeSlots=current.FreeSlots;
                RouteFiles.Save(pending,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new {Name=settings.DestroyItemName,Item=chosen.Item,FreeBefore=chosen.FreeSlots,At=DateTime.Now}));
                report("摧毁待核对："+settings.DestroyItemName+" ID="+id+" 数量="+chosen.Item.Count+" 背包="+chosen.Item.Bag+" 格="+chosen.Item.Slot);
                var from=new Point(bounds.X+chosen.Item.Region.X+chosen.Item.Region.Width/2,bounds.Y+chosen.Item.Region.Y+chosen.Item.Region.Height/2);var to=new Point(bounds.X+outside.Value.X,bounds.Y+outside.Value.Y);
                if(Backend.IsKeyAlreadyDown(1)||Backend.IsKeyAlreadyDown(2))throw new InvalidOperationException("用户正按住鼠标，不执行拖拽。");
                Native.MoveMouse(from);Idle(150);current=Read();DestroyContext(current,false);if(current.InventoryRevision!=revision||Native.ClientBounds(Window)!=bounds)throw new InvalidOperationException("拖拽前背包或窗口变化，等待核对。");
                bool right=settings.DestroyRightDrag;try{Mouse(right,false);for(int step=1;step<=12;step++){Destination();if(Native.ClientBounds(Window)!=bounds)throw new InvalidOperationException("拖拽时窗口变化。");Native.MoveMouse(new Point(from.X+(to.X-from.X)*step/12,from.Y+(to.Y-from.Y)*step/12));Idle(25);}}finally{Mouse(right,true);}
                Idle(350);current=Read();DestroyContext(current,true);
                if(!current.ConfirmationVisible){if(!FishingDestroyPolicy.NeedsDropClick(current))throw new InvalidOperationException("拖拽未产生已确认的物品光标，或弹窗状态未知；不重复操作。");
                    if(Native.ClientBounds(Window)!=bounds||Backend.IsKeyAlreadyDown(1)||Backend.IsKeyAlreadyDown(2))throw new InvalidOperationException("放下物品前窗口或鼠标状态改变，等待核对。");
                    Native.MoveMouse(to);Destination();try{Mouse(right,false);WaitMenuHold(Timing.Tap());}finally{Mouse(right,true);}
                    report("摧毁拖拽：已在背包外补点一次"+(right?"右键":"左键")+"，等待核对指定物品的摧毁弹窗。");Idle(300);
                }
                var button=FishingDestroyPolicy.Confirm(ReadMenu(),settings.DestroyItemName.Trim());
                var verified=FishingDestroyPolicy.Confirm(ReadMenu(),settings.DestroyItemName.Trim());current=Read();DestroyContext(current,true);
                if(button==null||!FishingLoginScreen.Same(button,verified)||!current.ConfirmationKnown||!current.ConfirmationVisible||Native.ClientBounds(Window)!=bounds)throw new InvalidOperationException("未确认摧毁指定物品的弹窗，未点击是；请检查后解除待核对。");
                MenuClick(verified);bool done=false;until=clock()+6000;
                while(clock()<until){var after=Read();DestroyContext(after,true);if(FishingDestroyPolicy.Removed(chosen,after)){done=true;removed++;File.Delete(pending);report("摧毁已确认："+settings.DestroyItemName+" ×"+chosen.Item.Count+"，原格已空，现有空格="+after.FreeSlots+"，目标="+settings.DestroyFreeSlots);break;}Idle(100);}
                if(!done)throw new InvalidOperationException("点击后未确认原格清空及空格增加，不再删除，等待人工核对。");
            }
            // B is only sent after successful capacity verification, never while a dialog/cursor is pending.
            var final=Read();DestroyContext(final,false);if(final.FreeSlots<settings.DestroyFreeSlots)throw new InvalidOperationException("清理尚未达到目标空格。");BagPeekPulse(()=>{});report("包满清理完成：已达到目标空格，关闭背包并继续钓鱼。");
        }
    }
}
