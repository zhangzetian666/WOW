using System;
using System.Collections.Generic;
namespace WoWProbe
{
    public sealed class FishingMailReducedRoute
    {
        public RouteDocument Route;public List<int> OriginalIndices;
        public int MapProgress(int index,int originalCount,bool reverse)
        {
            if(index>=originalCount)return Route.Points.Count;
            if(!reverse){for(int i=0;i<OriginalIndices.Count;i++)if(OriginalIndices[i]>=index)return i;}
            else{int original=originalCount-1-index;for(int i=OriginalIndices.Count-1;i>=0;i--)if(OriginalIndices[i]<=original)return OriginalIndices.Count-1-i;}
            return Route.Points.Count;
        }
    }
    public static class FishingMailRouteReduction
    {
        public static FishingMailReducedRoute Reduce(RouteDocument original,double scale)
        {
            original.Validate();var kept=new List<int>();var protectedPoint=new bool[original.Points.Count];
            for(int i=0;i<original.Points.Count;i++)kept.Add(i);
            for(int i=1;i<original.Points.Count-1;i++){
                var a=original.Points[i-1];var b=original.Points[i];var c=original.Points[i+1];
                double x=(b.X-a.X)*scale,y=b.Y-a.Y,u=(c.X-b.X)*scale,v=c.Y-b.Y;
                protectedPoint[i]=b.WaitMilliseconds>0||b.Action!="wait"&&b.Action!="scan"||Math.Abs(Math.Atan2(x*v-y*u,x*u+y*v))>.25;
            }
            int remaining=original.Points.Count/3;
            while(remaining>0){bool removed=false;
                for(int k=1;k<kept.Count-1&&remaining>0;k+=2){int i=kept[k];if(protectedPoint[i])continue;var a=original.Points[kept[k-1]];var c=original.Points[kept[k+1]];
                    double dx=(c.X-a.X)*scale,dy=c.Y-a.Y,length=dx*dx+dy*dy;if(length<1e-12||length>.03*.03)continue;
                    bool fits=true;for(int j=kept[k-1]+1;j<kept[k+1];j++){var b=original.Points[j];double x=(b.X-a.X)*scale,y=b.Y-a.Y,t=(x*dx+y*dy)/length;
                        if(t<0||t>1||Math.Abs(x*dy-y*dx)/Math.Sqrt(length)>.00025){fits=false;break;}}
                    if(!fits)continue;kept.RemoveAt(k);remaining--;removed=true;
                }
                if(!removed)break;
            }
            var route=original.Clone();route.Points.Clear();foreach(int i in kept)route.Points.Add(original.Points[i].Clone());route.Validate();return new FishingMailReducedRoute{Route=route,OriginalIndices=kept};
        }
    }
}
