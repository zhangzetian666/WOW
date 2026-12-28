using System;
using System.Collections.Generic;
namespace WoWProbe
{
    // Recording reads coordinates only; it never injects movement or changes focus.
    public sealed class QuickServiceRecording
    {
        readonly QuickRoutePlan plan;readonly bool ghost;long lastTime=-1,lastGood,lastPoint;double sampleX,sampleY;int sequence=-1;
        readonly List<Waypoint> points=new List<Waypoint>();
        public int Count {get{return points.Count;}}
        public QuickServiceRecording(QuickRoutePlan plan,FarmObservation start,long now,bool ghost=false)
        {
            plan.Validate(false);this.plan=plan.Clone();this.ghost=ghost;Check(start);
            Add(start);lastPoint=lastGood=lastTime=now;sampleX=start.X;sampleY=start.Y;sequence=start.Sequence;
        }
        void Check(FarmObservation o)
        {
            if(o==null||!o.Fresh)throw new InvalidOperationException("坐标采样暂不可读或已过期；录制保留，切回游戏露出左上色块后重试。");
            if(!o.KnownCore||o.ReadFailures!=0)throw new InvalidOperationException("插件核心状态不完整，读取错误码="+o.ReadFailures+"；等待有效坐标，已录点保留。");
            if(ghost?o.PlayerDead&&!o.PlayerGhost:o.PlayerDead||o.PlayerGhost)throw new InvalidOperationException(ghost?"角色尚未释放灵魂；跑尸路线可在存活或灵魂状态录制。":"当前角色死亡或处于灵魂状态；自动售卖路线需要存活时录制。");
            if(!plan.MapMatches(o))throw new InvalidOperationException("坐标地图发生变化：原地图"+plan.Route.MapId+"/模式"+plan.Route.MapMode+"（"+plan.Route.Zone+"），当前"+o.MapId+"/模式"+o.MapMode+"（"+o.Zone+"）；不能把不同地图坐标串接为一条路线。");
            if(!NavigationMath.InRange(o.X,0,1)||!NavigationMath.InRange(o.Y,0,1))throw new InvalidOperationException("当前坐标超出有效范围，已录点保留，请等待坐标恢复。");
        }
        void Add(FarmObservation o){if(points.Count>=4990)throw new InvalidOperationException("NPC路线已达到4990点，请结束录制。");points.Add(new Waypoint{X=o.X,Y=o.Y,Tolerance=.0004});}
        // Keep every accepted sample of the current short leg so a gradual bend cannot drift.
        readonly List<Waypoint> leg=new List<Waypoint>();
        bool ExtendStraightLeg(FarmObservation o)
        {
            if(points.Count<2||leg.Count>=32)return false;
            var a=points[points.Count-2];double scale=plan.Calibration.AxisScale;
            double dx=(o.X-a.X)*scale,dy=o.Y-a.Y,len=dx*dx+dy*dy;
            if(len<1e-12||len>.0025*.0025)return false;
            double previous=0;
            foreach(var w in leg){
                double x=(w.X-a.X)*scale,y=w.Y-a.Y,t=(x*dx+y*dy)/len;
                if(t<previous||t>1||Math.Abs(x*dy-y*dx)>.00008*Math.Sqrt(len))return false;
                previous=t;
            }
            var end=new Waypoint{X=o.X,Y=o.Y,Tolerance=.0004};
            points[points.Count-1]=end;leg.Add(end);return true;
        }
        public bool Observe(FarmObservation o,long now,bool endpoint=false)
        {
            if(now<0||now<lastTime)throw new InvalidOperationException("录制时钟异常。");lastTime=now;Check(o);
            var p=points[points.Count-1];double distance=NavigationMath.Distance(o.X-p.X,o.Y-p.Y,plan.Calibration.AxisScale);
            double sampleDistance=NavigationMath.Distance(o.X-sampleX,o.Y-sampleY,plan.Calibration.AxisScale);
            long gap=now-lastGood;double limit=Math.Max(.004,gap/1000.0*plan.Calibration.ForwardUnitsPerSecond*2+.001);
            string location=String.Format(System.Globalization.CultureInfo.InvariantCulture,"最后有效坐标({0:F3}, {1:F3})，当前({2:F3}, {3:F3})；已录{4}点保留。",sampleX*100,sampleY*100,o.X*100,o.Y*100,points.Count);
            if(sampleDistance>limit)throw new InvalidOperationException("单次坐标位移过大："+(sampleDistance*100).ToString("F3")+"坐标点，超过本次允许的"+(limit*100).ToString("F3")+"。"+location+"请回到最后有效坐标继续补录。");
            if(gap>3000&&sampleDistance>.001)throw new InvalidOperationException("连续"+(gap/1000.0).ToString("F1")+"秒未收到有效采样，期间移动"+(sampleDistance*100).ToString("F3")+"坐标点。"+location+"请露出游戏色块，回到最后有效坐标继续补录；到NPC后站定再结束。");
            if(!endpoint&&sequence==o.Sequence)return false;sequence=o.Sequence;lastGood=now;sampleX=o.X;sampleY=o.Y;
            if(ghost&&!endpoint&&now-lastPoint<6000)return false;
            if(distance<(endpoint?1e-8:.00035))return false;
            if(ghost||!ExtendStraightLeg(o)){
                Add(o);leg.Clear();leg.Add(points[points.Count-1]);
            }
            lastPoint=now;return true;
        }
        public List<Waypoint> Snapshot(){var c=new List<Waypoint>();foreach(var p in points)c.Add(p.Clone());return c;}
        public QuickVendorSettings Finish(FarmObservation o,long now,QuickVendorSettings settings)
        {
            Observe(o,now,true);if(points.Count<2)throw new InvalidOperationException("请实际走到NPC旁，路线至少需要两个不同位置。");
            if(ghost&&!plan.WithinCombatArea(o.X,o.Y))throw new InvalidOperationException("请沿可通行路线走到打怪巡航区域附近，再结束跑尸录制。");
            var s=settings.Clone();s.Points=Snapshot();s.RouteComplete=true;s.Enabled=true;s.X=o.X;s.Y=o.Y;
            if(o.TargetExists&&o.TargetIdentityKnown&&!o.TargetIsPlayer&&o.AttackabilityKnown&&!o.TargetCanAttack&&o.TargetDeadKnown&&!o.TargetDead)s.Name=o.TargetName;
            s.RequireRoute();return s;
        }
    }
    public static class QuickRecordingTelemetry
    {
        // Reuse a located grid at finish; opening the full locator again can
        // turn a normal UI handoff into a false multi-second recording gap.
        public static FarmObservation Read(bool located,Func<FarmObservation> capture,Action initialize,Action<int> wait)
        {
            if(located)for(int i=0;i<4;i++)
            {
                var o=capture();if(o!=null&&o.Fresh&&o.KnownCore&&o.ReadFailures==0)return o;
                if(i<3)wait(120);
            }
            initialize();return capture();
        }
    }
    public static class QuickServicePaths
    {
        static int NearbyServicePoint(QuickRoutePlan p,QuickVendorSettings s,FarmObservation o,out double distance)
        {distance=Double.PositiveInfinity;int index=-1;for(int i=0;i<s.Points.Count;i++){var w=s.Points[i];double d=NavigationMath.Distance(o.X-w.X,o.Y-w.Y,p.Calibration.AxisScale);if(d<distance){distance=d;index=i;}}return index;}
        public static RouteDocument StartReturn(QuickRoutePlan p,FarmObservation start)
        {QuickVendorSettings selected;return StartReturn(p,start,out selected);}
        public static RouteDocument StartReturn(QuickRoutePlan p,FarmObservation start,out QuickVendorSettings selected)
        {
            selected=null;
            if(!p.MapMatches(start)||start.PlayerDead||start.PlayerGhost)return null;
            double best=Double.PositiveInfinity;int selectedIndex=-1;
            foreach(var s in new[]{p.Vendor,p.Repair})
            {
                if(s==null||!s.RouteComplete||s.Points==null||s.Points.Count<2)continue;
                double d;int index=NearbyServicePoint(p,s,start,out d);
                if(index>0&&d<best&&(d<=.0015||!p.Contains(start.X,start.Y)&&d<p.DistanceToRoute(start.X,start.Y))){selected=s;selectedIndex=index;best=d;}
            }
            if(selected==null)return null;
            selected.RequireRoute();
            var outbound=Empty(p);for(int i=0;i<=selectedIndex;i++)Add(outbound,selected.Points[i]);
            return Return(p,outbound,start);
        }
        static void Add(RouteDocument r,Waypoint p){if(r.Points.Count==0||NavigationMath.Distance(r.Points[r.Points.Count-1].X-p.X,r.Points[r.Points.Count-1].Y-p.Y,1)>1e-8)r.Points.Add(p.Clone());}
        public static RouteDocument Empty(QuickRoutePlan p){return new RouteDocument{RouteId="recorded-service",Name="录制NPC往返",RouteType="vendor_return",MapId=p.Route.MapId,MapMode=p.Route.MapMode,Zone=p.Route.Zone};}
        // A closing copy of A records no terrain between the last waypoint and A.
        public static RouteDocument BagSale(QuickRoutePlan p,QuickVendorSettings service,FarmObservation start)
        {
            service.RequireRoute();
            if(!p.MapMatches(start))throw new InvalidOperationException("售卖路线地图不一致。");
            var r=Empty(p);var origin=service.Points[0];
            Add(r,new Waypoint{X=start.X,Y=start.Y,Tolerance=.0004});
            if(NavigationMath.Distance(start.X-origin.X,start.Y-origin.Y,p.Calibration.AxisScale)>origin.Tolerance){
                var trail=p.Clone();trail.IgnoreClosure=true;
                double sx,sy,ax,ay;int se,ae;
                trail.Project(start.X,start.Y,out sx,out sy,out se);
                trail.Project(origin.X,origin.Y,out ax,out ay,out ae);
                var farm=p.Route.Points;
                bool reverse=se>ae||se==ae&&((ax-sx)*(farm[se].X-farm[se-1].X)+(ay-sy)*(farm[se].Y-farm[se-1].Y))<0;
                if(reverse&&!p.Route.AllowReverse)throw new InvalidOperationException("巡航路线不允许反向通行，无法沿录制路段接入售卖起点。");
                Add(r,new Waypoint{X=sx,Y=sy,Tolerance=.0004});
                if(reverse){for(int i=se-1;i>=ae;i--)Add(r,farm[i]);}
                else {for(int i=se;i<ae;i++)Add(r,farm[i]);}
                Add(r,new Waypoint{X=ax,Y=ay,Tolerance=.0004});
            }
            foreach(var point in service.Points)Add(r,point);
            if(r.Points.Count>4999)throw new InvalidOperationException("巡航接入加NPC路线超过4999点，请缩短路线。");
            return r;
        }
        public static RouteDocument FromCurrentPosition(QuickRoutePlan p,QuickVendorSettings service,FarmObservation f)
        {
            service.RequireRoute();
            if(!p.MapMatches(f))throw new InvalidOperationException("修理路线地图不一致。");
            var trail=p.Clone();trail.IgnoreClosure=true;
            double x,y;int edge;
            trail.Project(f.X,f.Y,out x,out y,out edge);
            double scale=p.Calibration.AxisScale;
            double distance=NavigationMath.Distance(f.X-x,f.Y-y,scale);
            var road=QuickRouteVariants.Service(p,service);
            if(road.Points.Count>1){
                trail.Route=road;trail.IgnoreClosure=false;
                trail.Project(f.X,f.Y,out x,out y,out edge);
                double gap=NavigationMath.Distance(f.X-x,f.Y-y,scale);
                if(gap<=.0015||gap<=distance){
                    var result=Empty(p);
                    Add(result,new Waypoint{X=f.X,Y=f.Y,Tolerance=.0004});
                    Add(result,new Waypoint{X=x,Y=y,Tolerance=.0004});
                    for(int i=edge;i<road.Points.Count;i++)Add(result,road.Points[i]);
                    return result;
                }
            }
            return BagSale(p,service,f);
        }
        public static RouteDocument Outbound(QuickRoutePlan p,QuickVendorSettings service,FarmObservation start,bool resume=true)
        {
            service.RequireRoute();if(!p.MapMatches(start))throw new InvalidOperationException("NPC路线地图不一致。");
            var r=Empty(p);Add(r,new Waypoint{X=start.X,Y=start.Y,Tolerance=.0004});
            if(resume&&NavigationMath.Distance(start.X-service.X,start.Y-service.Y,p.Calibration.AxisScale)<=.0015)return r;
            double nearbyDistance;int nearby=NearbyServicePoint(p,service,start,out nearbyDistance);
            if(resume&&nearby>0&&(nearbyDistance<=.0015||!p.Contains(start.X,start.Y)&&nearbyDistance<p.DistanceToRoute(start.X,start.Y))){for(int i=nearby;i<service.Points.Count;i++)Add(r,service.Points[i]);return r;}
            var a=service.Points[0];
            if(p.DistanceToRoute(a.X,a.Y)>p.CorridorWidth||p.DistanceToRoute(start.X,start.Y)>p.CombatRadius){foreach(var point in service.Points)Add(r,point);return r;}
            double sx,sy,ax,ay;int se,ae;p.Project(start.X,start.Y,out sx,out sy,out se);p.Project(a.X,a.Y,out ax,out ay,out ae);
            Add(r,new Waypoint{X=sx,Y=sy,Tolerance=.0004});
            var farm=p.Route.Points;var lengths=new double[farm.Count];for(int i=1;i<farm.Count;i++)lengths[i]=lengths[i-1]+NavigationMath.Distance(farm[i].X-farm[i-1].X,farm[i].Y-farm[i-1].Y,p.Calibration.AxisScale);
            double from=lengths[se-1]+NavigationMath.Distance(sx-farm[se-1].X,sy-farm[se-1].Y,p.Calibration.AxisScale),to=lengths[ae-1]+NavigationMath.Distance(ax-farm[ae-1].X,ay-farm[ae-1].Y,p.Calibration.AxisScale),total=lengths[lengths.Length-1];
            if(to<from-1e-8)to+=total;
            for(int lap=0;lap<2;lap++)for(int i=1;i<farm.Count;i++){double at=lengths[i]+lap*total;if(at>from+1e-8&&at<to-1e-8)Add(r,new Waypoint{X=farm[i].X,Y=farm[i].Y,Tolerance=.0004});}
            Add(r,new Waypoint{X=ax,Y=ay,Tolerance=.0004});foreach(var point in service.Points)Add(r,point);
            if(r.Points.Count>4999)throw new InvalidOperationException("巡航接入加NPC路线超过4999点，请缩短路线。");return r;
        }
        public static RouteDocument Return(QuickRoutePlan p,RouteDocument outbound,FarmObservation current)
        {var r=Empty(p);Add(r,new Waypoint{X=current.X,Y=current.Y,Tolerance=.0004});for(int i=outbound.Points.Count-1;i>=0;i--)Add(r,outbound.Points[i]);return r;}
        public static RouteDocument TripReturn(QuickRoutePlan p,QuickVendorSettings service,RouteDocument outbound,FarmObservation current)
        {
            var first=service.Points[0];
            foreach(var point in outbound.Points)if(Math.Abs(point.X-first.X)<1e-8&&Math.Abs(point.Y-first.Y)<1e-8)return Return(p,outbound,current);
            var full=Empty(p);foreach(var point in service.Points)Add(full,point);
            return Return(p,full,current);
        }
        public static Navigator RejoinMerchant(QuickRoutePlan p,RouteDocument path,FarmObservation current)
        {
            double best=double.PositiveInfinity,s=p.Calibration.AxisScale;
            int next=0;Waypoint join=null;
            for(int i=1;i<path.Points.Count;i++){
                var a=path.Points[i-1];var b=path.Points[i];
                double dx=(b.X-a.X)*s,dy=b.Y-a.Y;
                double t=Math.Max(0,Math.Min(1,((current.X-a.X)*s*dx+(current.Y-a.Y)*dy)/Math.Max(1e-12,dx*dx+dy*dy)));
                double x=a.X+t*(b.X-a.X),y=a.Y+t*dy;
                double d=NavigationMath.Distance(current.X-x,current.Y-y,s);
                if(d<best){best=d;next=i;join=new Waypoint{X=x,Y=y,Tolerance=.0004};}
            }
            var r=Empty(p);if(join!=null)Add(r,join);
            for(int i=next;i<path.Points.Count;i++)Add(r,path.Points[i]);
            return Navigate(p,r,current,0,true);
        }
        public static Navigator Navigate(QuickRoutePlan p,RouteDocument path,FarmObservation current,int next=0,bool unlimited=false)
        {var r=Empty(p);Add(r,new Waypoint{X=current.X,Y=current.Y,Tolerance=.0004});for(int i=next;i<path.Points.Count;i++)Add(r,path.Points[i]);r=StraightSegments(p,r);if(r.Points.Count<2)return null;return new Navigator(r,p.Calibration,false,false,0,NavigationPurpose.VendorReturn,unlimited?long.MaxValue:120000){ForwardPulseLimit=3000,SmoothService=true};}
        public static RouteDocument StraightSegments(QuickRoutePlan p,RouteDocument path)
        {
            var r=Empty(p);if(path.Points.Count==0)return r;Add(r,path.Points[0]);int first=0;
            while(first<path.Points.Count-1)
            {
                int last=first+1;var a=path.Points[first];
                for(int candidate=last+1;candidate<path.Points.Count;candidate++)
                {
                    var b=path.Points[candidate];double dx=(b.X-a.X)*p.Calibration.AxisScale,dy=b.Y-a.Y,length=dx*dx+dy*dy;
                    if(length<1e-12||length>.000576)break;bool straight=true;double previous=0;
                    for(int j=first+1;j<candidate;j++){var w=path.Points[j];double x=(w.X-a.X)*p.Calibration.AxisScale,y=w.Y-a.Y,t=(x*dx+y*dy)/length;if(t<previous||t>1||Math.Abs(x*dy-y*dx)/Math.Sqrt(length)>.00005){straight=false;break;}previous=t;}
                    if(!straight)break;last=candidate;
                }
                Add(r,path.Points[last]);first=last;
            }
            return r;
        }
    }
}
