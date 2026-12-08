using System;
namespace WoWProbe
{
    public sealed class FishingMailMotion
    {
        public static int TurnHold(double radians,double rate)
        {return NavigationMath.Pulse(Math.Abs(radians)/Math.Max(.1,rate)*1000,20,500);}
        double x,y;long progressed;int sequence;bool started;
        public bool Stuck(FarmObservation f,long now,double scale)
        {
            if(!started){started=true;x=f.X;y=f.Y;sequence=f.Sequence;progressed=now;return false;}
            if(f.Sequence==sequence)return false;sequence=f.Sequence;
            if(NavigationMath.Distance(f.X-x,f.Y-y,scale)>=.0001){x=f.X;y=f.Y;progressed=now;}
            return now-progressed>=1500;
        }
        public static bool NeedsTurn(FarmObservation f,Waypoint target,NavigationCalibration cal)
        {
            double angle=Math.Atan2((target.X-f.X)*cal.AxisScale,-(target.Y-f.Y));
            return Math.Abs(NavigationMath.Normalize(angle-NavigationMath.Normalize(cal.FacingSign*f.Facing+cal.FacingOffset)))>.18;
        }
    }
}
