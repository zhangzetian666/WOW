using System;
using System.Collections.Generic;
using System.IO;
namespace WoWProbe
{
    public static class QuickRandom
    {
        static readonly Random random=new Random();
        public static int Next(int count){lock(random)return random.Next(count);}
        public static int Between(int minInclusive,int maxInclusive){if(maxInclusive<minInclusive)throw new ArgumentException("Invalid random range.");if(maxInclusive==minInclusive)return minInclusive;lock(random)return random.Next(minInclusive,maxInclusive+1);}
        public static double Fraction(){lock(random)return random.NextDouble();}
        public static int Except(int count,int previous){if(count<2)return 0;int n=Next(count-1);return n>=previous?n+1:n;}
        public static string Label(int index){return index==0?"原录制路线":"随机路线"+index;}
    }

    // Shuffle bag: every value in [first,last] is issued exactly once per bag in a
    // random full permutation; the bag is reshuffled when exhausted. This guarantees
    // no value repeats before all waypoints are visited, unlike a repeating A→B→C loop.
    // With recentExclusion the last N issued values are also kept out of the draw even
    // after a refill, so a new lap cannot start on the waypoints just walked.
    public sealed class QuickShuffleBag
    {
        readonly int first,last,recentExclusion;
        readonly List<int> bag=new List<int>();
        readonly List<int> recent=new List<int>();
        public int Refills{get;private set;}
        public QuickShuffleBag(int firstInclusive,int lastInclusive):this(firstInclusive,lastInclusive,2){}
        public QuickShuffleBag(int firstInclusive,int lastInclusive,int recentExclusion)
        {
            if(lastInclusive<firstInclusive)throw new ArgumentException("洗牌袋区间无效。");
            if(recentExclusion<0)throw new ArgumentException("最近排除数量无效。");
            first=firstInclusive;last=lastInclusive;this.recentExclusion=Math.Min(last-first,recentExclusion);Refill();
        }
        void Refill()
        {
            Refills++;bag.Clear();
            for(int i=first;i<=last;i++)bag.Add(i);
            for(int i=bag.Count-1;i>0;i--){int j=QuickRandom.Next(i+1);int swap=bag[i];bag[i]=bag[j];bag[j]=swap;}
        }
        int DrawIndex()
        {
            int top=bag.Count-1;
            if(recentExclusion==0||!recent.Contains(bag[top]))return top;
            // 末尾这张正是最近走过的路点：只在袋中未被排除的位置里随机换一张出来，
            // 若袋里只剩被排除的点（路点数量不足以回避）才照常取出。
            int allowed=0;for(int i=0;i<=top;i++)if(!recent.Contains(bag[i]))allowed++;
            if(allowed==0)return top;
            int pick=QuickRandom.Next(allowed);
            for(int i=0;i<=top;i++)if(!recent.Contains(bag[i])){if(pick--==0){int swap=bag[top];bag[top]=bag[i];bag[i]=swap;break;}}
            return top;
        }
        // 记录一个刚走过的路点（用于非洗牌抽取的目标，如起始投影点、返程归位点），
        // 让它进入“最近排除”窗口，避免下一次随机又抽回刚去过的坐标。
        public void NoteRecent(int value)
        {
            if(recentExclusion<=0)return;
            bag.Remove(value);recent.Remove(value);recent.Add(value);
            while(recent.Count>recentExclusion)recent.RemoveAt(0);
        }
        public int Next(){return Next(null,false);}
        public int Next(Func<int,double> distance,bool far)
        {
            if(bag.Count==0)Refill();
            int index=DrawIndex();
            if(distance!=null){
                var choices=bag.FindAll(i=>!recent.Contains(i));
                if(choices.Count>0){
                    choices.Sort((a,b)=>distance(a).CompareTo(distance(b)));
                    int offset=QuickRandom.Next((choices.Count+2)/3);
                    index=bag.IndexOf(choices[far?choices.Count-1-offset:offset]);
                }
            }
            int value=bag[index];bag.RemoveAt(index);
            NoteRecent(value);
            return value;
        }
    }
    // Bounded random timing for interaction presses and the loot→skin pause.
    // Every draw is jittered per use; tests pin values via the overrides.
    public static class QuickTimings
    {
        internal static int PressOverride=-1,LootToSkinOverride=-1;
        public static int Press(){return PressOverride>=0?PressOverride:QuickRandom.Between(60,120);}
        public static int LootToSkin(){return LootToSkinOverride>=0?LootToSkinOverride:QuickRandom.Between(500,800);}
    }

    public sealed class QuickSkillRows
    {
        readonly string[] rows;readonly List<int> available=new List<int>();
        public int Selected {get;private set;}
        public string Keys {get{return rows[Selected];}}
        public QuickSkillRows(string[] values)
        {
            if(values==null||values.Length!=5)throw new FormatException("技能顺序须为5行。");
            rows=new string[5];for(int i=0;i<5;i++){rows[i]=QuickCombat.CleanKeys(values[i]??"",true);if(rows[i].Length>0)available.Add(i);}
            if(available.Count==0)throw new FormatException("请至少填写一行技能顺序。");Selected=available[0];
        }
        public int Choose(){Selected=available[QuickRandom.Next(available.Count)];return Selected;}
    }
    public static class QuickRouteVariants
    {
        // Keep the recorded start and closing point. Each generated variant shuffles
        // the interior waypoints and applies a small bounded offset around them.
        public static List<RouteDocument> Create(RouteDocument source,int count,double width,double scale,int seed)
        {
            source.Validate();if(count<0||count>20||!NavigationMath.InRange(width,.0001,.002)||scale<=0)throw new ArgumentException("Invalid route variation.");
            var result=new List<RouteDocument>{source.Clone()};
            for(int variant=1;variant<=count;variant++)
            {
                var r=source.Clone();r.Name="随机路线"+variant;
                var rng=new Random(unchecked(seed+variant*104729));
                var interior=new List<Waypoint>();
                for(int i=1;i<source.Points.Count-1;i++)interior.Add(source.Points[i].Clone());
                for(int i=interior.Count-1;i>0;i--){int j=rng.Next(i+1);var swap=interior[i];interior[i]=interior[j];interior[j]=swap;}
                r.Points.Clear();r.Points.Add(source.Points[0].Clone());
                for(int i=0;i<interior.Count;i++)
                {
                    var w=interior[i];double angle=rng.NextDouble()*Math.PI*2, distance=width*(.25+.75*rng.NextDouble());
                    w.X=Math.Max(0,Math.Min(1,w.X+Math.Cos(angle)*distance/scale));
                    w.Y=Math.Max(0,Math.Min(1,w.Y+Math.Sin(angle)*distance));
                    w.Tolerance=Math.Min(.0002,w.Tolerance);w.Action="wait";r.Points.Add(w);
                }
                r.Points.Add(source.Points[source.Points.Count-1].Clone());
                r.Validate();result.Add(r);
            }
            return result;
        }
        public static List<RouteDocument> For(QuickRoutePlan p,RouteDocument route,int count)
        {return p.RandomRoutes?Create(route,count,Math.Min(p.RouteVariation,p.CorridorWidth/4),p.Calibration.AxisScale,p.RandomRouteSeed):new List<RouteDocument>{route.Clone()};}
        public static RouteDocument Service(QuickRoutePlan p,QuickVendorSettings s)
        {var r=new RouteDocument{RouteId="recorded-service",Name="NPC原录制路线",RouteType="vendor_return",MapId=p.Route.MapId,MapMode=p.Route.MapMode,Zone=p.Route.Zone};foreach(var w in s.Points)r.Points.Add(w.Clone());return r;}
        public static void Export(string directory,string prefix,List<RouteDocument> routes)
        {Directory.CreateDirectory(directory);for(int i=0;i<routes.Count;i++)RouteStore.Save(Path.Combine(directory,prefix+"-"+i.ToString("00")+".json"),routes[i]);}
    }
}
