using System;
using System.Collections.Generic;
using System.Globalization;
namespace WoWProbe
{
    public sealed class FishingKeyTiming
    {
        readonly FishingClientSettings settings;readonly Func<int,int> random;
        public FishingKeyTiming(FishingClientSettings settings,Func<int,int> random=null){this.settings=settings.Clone();this.random=random??QuickRandom.Next;}
        public int Draw(FishingRange range){return checked((int)range.DrawMilliseconds(1000,random));}
        public int Tap(){return Draw(settings.KeyHoldRange);}
        public bool MovementKey(ushort key){var m=settings.Fishing.Movement;return key==m.Forward||key==m.Backward||key==m.TurnLeft||key==m.TurnRight||key==m.StrafeLeft||key==m.StrafeRight||key==m.Jump;}
        public int Navigation(int milliseconds,int cap=5000){int low=Math.Max(20,(int)Math.Floor(milliseconds*.9)),high=Math.Min(cap,Math.Max(low+1,(int)Math.Ceiling(milliseconds*1.1)));low=Math.Min(low,high);return low+random(high-low+1);}
        public int ForKey(ushort key,int suggested){return MovementKey(key)?Navigation(suggested):Tap();}
        public int PreciseNavigation(int milliseconds){int low=Math.Max(5,(int)Math.Floor(milliseconds*.9)),high=Math.Min(250,Math.Max(low,(int)Math.Ceiling(milliseconds*1.1)));return low+random(high-low+1);}
        public int ForFishing(FishingCommand command){
            if(command.Purpose==FishingPurpose.Cast && command.Key==0x31)
                return Draw(new FishingRange(.12,.35));
            return command.Purpose==FishingPurpose.RestoreFacing?Navigation(command.HoldMilliseconds,250):command.Purpose==FishingPurpose.Travel?Math.Max(60,Navigation(command.HoldMilliseconds,250)):Tap();}
        public static string Name(ushort key){return key==32?"Space":key==13?"Enter":key==27?"Esc":key==9?"Tab":key>=48&&key<=90?((char)key).ToString():"VK"+key;}
    }
    // Records successful down/up and elapsed hold separately from the randomized plan.
    public sealed class FishingAuditedInput:IInputBackend
    {
        readonly IInputBackend inner;readonly Func<long> clock;readonly Action<string> log;
        readonly Dictionary<ushort,long> down=new Dictionary<ushort,long>();readonly Dictionary<ushort,int> expected=new Dictionary<ushort,int>();
        public int LastHoldMilliseconds{get;private set;}
        public FishingAuditedInput(IInputBackend inner,Func<long> clock,Action<string> log){this.inner=inner;this.clock=clock;this.log=log;}
        public void Plan(ushort key,int milliseconds){expected[key]=milliseconds;}
        public bool IsTargetForeground(){return inner.IsTargetForeground();}public bool IsEmergencyPressed(){return inner.IsEmergencyPressed();}public bool IsKeyAlreadyDown(ushort key){return inner.IsKeyAlreadyDown(key);}
        public void KeyDown(ushort key){inner.KeyDown(key);Pressed(key);}
        public void KeyUp(ushort key){inner.KeyUp(key);Released(key);}
        public void Pressed(ushort key){down[key]=clock();int ms;log("按键按下："+FishingKeyTiming.Name(key)+" 计划按住="+(expected.TryGetValue(key,out ms)?(ms/1000.0).ToString("0.000",CultureInfo.InvariantCulture):"未知")+"秒。");}
        public void Released(ushort key){long at;if(down.TryGetValue(key,out at)){LastHoldMilliseconds=(int)Math.Min(Int32.MaxValue,Math.Max(0,clock()-at));down.Remove(key);expected.Remove(key);log("按键松开："+FishingKeyTiming.Name(key)+" 实际按住="+(LastHoldMilliseconds/1000.0).ToString("0.000",CultureInfo.InvariantCulture)+"秒（中断时可能提前释放）。");}}
    }
}
