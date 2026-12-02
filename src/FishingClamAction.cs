using System;
using System.Collections.Generic;
namespace WoWProbe
{
    // Only new, personal loot events from this run can schedule a single key press.
    public sealed class FishingClamAction
    {
        public sealed class Pending
        {public string Id;public long Detected,Due,Expires;public int Hold;public bool Sent;public long SentAt;}
        readonly FishingClientSettings settings;readonly Func<int,int> random;
        readonly uint startedUtc;readonly HashSet<string> seen=new HashSet<string>();readonly Queue<Pending> queue=new Queue<Pending>();
        public FishingClamAction(FishingClientSettings settings,uint startedUtc,Func<int,int> random=null)
        {this.settings=settings;this.startedUtc=startedUtc;this.random=random??QuickRandom.Next;}
        public Pending Observe(FishingLootEvent item,long now,uint utc)
        {
            if(!settings.ClamKeyEnabled||item==null||item.ItemId!=7973||item.Quantity==0||item.AtUtcSeconds<startedUtc||item.AtUtcSeconds>utc||utc-item.AtUtcSeconds>300||!seen.Add(item.Id)||queue.Count>=64)return null;
            var p=new Pending{Id=item.Id,Detected=now,Due=now+settings.ClamDelay.DrawMilliseconds(1000,random),Expires=now+300000,Hold=(int)settings.ClamHold.DrawMilliseconds(1000,random)};
            queue.Enqueue(p);return p;
        }
        public Pending Peek(long now){while(queue.Count>0&&!queue.Peek().Sent&&now>queue.Peek().Expires)queue.Dequeue();return queue.Count==0?null:queue.Peek();}
        public static bool InputReady(OperationObservation o)
        {return o!=null&&o.Fresh&&o.Farm.Fresh&&o.Farm.KnownCore&&o.Farm.ChatOpenKnown&&!o.Farm.ChatOpen&&!o.Farm.PlayerDead&&!o.Farm.PlayerGhost&&!o.Farm.InCombat&&!o.Farm.Casting&&!o.Farm.Channeling&&o.LootWindowKnown&&!o.LootWindowOpen;}
        public bool Due(long now,OperationObservation o){var p=Peek(now);return p!=null&&!p.Sent&&now>=p.Due&&InputReady(o);}
        public void Sent(long now){var p=Peek(now);if(p==null||p.Sent)throw new InvalidOperationException("蚌壳按键没有待执行事件。");p.Sent=true;p.SentAt=now;}
        public bool Finish(long now,OperationObservation o)
        {var p=Peek(now);if(p==null||!p.Sent||now<p.SentAt+2000||!InputReady(o))return false;queue.Dequeue();return true;}
    }
}
