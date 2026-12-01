using System;
using System.Globalization;
namespace WoWProbe
{
    // Final approach uses the recorded death point, not the much larger revive radius.
    public sealed class CorpseArrival
    {
        public const double CoordinateTolerance=2.0/65534;
        public const double FacingTolerance=.06;
        readonly NavigationCalibration calibration;readonly double x,y,deathFacing;
        long stableSince=-1,last=-1,lastCall=-1;int sequence=-1,stableFrames,pendingHold,blockedMs;
        double stableX,stableY,pendingX,pendingY,speed;bool pending;
        public CorpseArrival(NavigationCalibration calibration,double x,double y,double deathFacing=Double.NaN)
        {this.calibration=calibration.Clone();this.x=x;this.y=y;this.deathFacing=deathFacing;speed=calibration.ForwardUnitsPerSecond;}
        public static bool FacingAt(double current,double target){return NavigationMath.InRange(current,0,Math.PI*2)&&NavigationMath.InRange(target,0,Math.PI*2)&&Math.Abs(NavigationMath.Normalize(target-current))<=FacingTolerance;}
        public static QuickRecoveryCommand TurnTo(FarmObservation f,double target,NavigationCalibration calibration,bool alive)
        {double delta=NavigationMath.Normalize(calibration.FacingSign*(target-f.Facing));return new QuickRecoveryCommand{Action=QuickRecoveryAction.Key,Key=(ushort)(delta>0?39:37),Hold=NavigationMath.Pulse(Math.Abs(delta)/calibration.TurnRadiansPerSecond*1000,5,200),PreciseMovement=true,FacingOnly=true,AfterResurrection=alive,DeathFacing=target,Reason=String.Format(CultureInfo.InvariantCulture,"{0}恢复死亡朝向：当前{1:F4} → 死亡时{2:F4}弧度。",alive?"复活后":"死亡点停稳前",f.Facing,target)};}
        public static bool At(FarmObservation f,double x,double y)
        {return f!=null&&NavigationMath.InRange(f.X,0,1)&&NavigationMath.InRange(f.Y,0,1)&&NavigationMath.InRange(x,0,1)&&NavigationMath.InRange(y,0,1)&&Math.Abs(f.X-x)<=CoordinateTolerance&&Math.Abs(f.Y-y)<=CoordinateTolerance;}
        public string Evidence(FarmObservation f)
        {return String.Format(CultureInfo.InvariantCulture,"死亡点({0:F5}, {1:F5})，当前位置({2:F5}, {3:F5})，坐标差({4:F5}, {5:F5})",x*100,y*100,f.X*100,f.Y*100,(f.X-x)*100,(f.Y-y)*100);}
        QuickRecoveryCommand C(QuickRecoveryAction action,string reason,ushort key=0,int hold=0)
        {return new QuickRecoveryCommand{Action=action,Reason=reason,Key=key,Hold=hold,PreciseMovement=action==QuickRecoveryAction.Key,DeathX=x,DeathY=y};}
        public void ObserveInput(QuickRecoveryCommand command,int actualHold)
        {if(pending&&command.PreciseMovement&&command.Key==QuickMovement.Forward){if(actualHold<=0)pending=false;else pendingHold=actualHold;}}
        // null means three fresh, stationary samples over at least 500 ms agreed.
        public QuickRecoveryCommand Step(FarmObservation f,long now)
        {
            if(f==null||!f.Fresh||!f.KnownCore||f.ReadFailures!=0||!f.PlayerGhost||f.InCombat||!NavigationMath.InRange(f.X,0,1)||!NavigationMath.InRange(f.Y,0,1)||!NavigationMath.Finite(f.Facing))
                return C(QuickRecoveryAction.Stop,"死亡点精细定位状态不可读，暂不复活。");
            if(now<0||now<lastCall)return C(QuickRecoveryAction.Stop,"死亡点定位时钟异常。");lastCall=now;
            if(sequence==f.Sequence)return C(QuickRecoveryAction.None,"等待新的死亡点位置采样。");sequence=f.Sequence;
            if(last>=0&&now-last>600){stableSince=-1;stableFrames=0;if(now-last>3000)pending=false;}
            last=now;
            if(pending){double moved=NavigationMath.Distance(f.X-pendingX,f.Y-pendingY,calibration.AxisScale);pending=false;
                if(moved>=1.0/65534){blockedMs=0;double measured=moved*1000/Math.Max(1,pendingHold);if(NavigationMath.InRange(measured,NavigationCalibration.MinimumForwardSpeed,NavigationCalibration.MaximumForwardSpeed))speed=measured;}
                else blockedMs+=pendingHold;}
            if(At(f,x,y)){
                if(!Double.IsNaN(deathFacing)&&!FacingAt(f.Facing,deathFacing)){stableSince=-1;stableFrames=0;return TurnTo(f,deathFacing,calibration,false);}
                if(stableSince<0||Math.Abs(f.X-stableX)>1.0/65534||Math.Abs(f.Y-stableY)>1.0/65534){stableSince=now;stableFrames=0;stableX=f.X;stableY=f.Y;}
                stableFrames++;if(stableFrames>=3&&now-stableSince>=500)return null;
                return C(QuickRecoveryAction.None,"已到死亡坐标，停止移动并连续确认停稳；"+Evidence(f));
            }
            stableSince=-1;stableFrames=0;
            if(blockedMs>=2000)return C(QuickRecoveryAction.Stop,"死亡点最后接近受阻；保留死亡点重试，不提前点击复活。"+Evidence(f));
            double dx=(x-f.X)*calibration.AxisScale,dy=y-f.Y,distance=Math.Sqrt(dx*dx+dy*dy);
            double bearing=Math.Atan2(dx,-dy),facing=NavigationMath.Normalize(calibration.FacingSign*f.Facing+calibration.FacingOffset),delta=NavigationMath.Normalize(bearing-facing);
            if(Math.Abs(delta)>.06)return C(QuickRecoveryAction.Key,"死亡点精细转向；"+Evidence(f),(ushort)(delta>0?39:37),NavigationMath.Pulse(Math.Abs(delta)/calibration.TurnRadiansPerSecond*1000,5,200));
            int hold=NavigationMath.Pulse(distance/speed*1000*.65,5,250);pending=true;pendingX=f.X;pendingY=f.Y;pendingHold=hold;
            return C(QuickRecoveryAction.Key,"靠近死亡坐标，复活按钮出现也继续定位；"+Evidence(f),QuickMovement.Forward,hold);
        }
    }
}
