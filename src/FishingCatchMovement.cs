using System;
namespace WoWProbe
{
    // Counts only confirmed catches, not casts, key presses, or empty reels.
    public sealed class FishingCatchMovement
    {
        readonly FishingClientSettings settings;readonly Func<int,int> random;readonly Func<long> clock;
        int phase,jumps;long nextAt;public int Progress{get;private set;}public int Threshold{get;private set;}
        public bool Active{get;private set;}public long NextDue{get;private set;}public bool Due{get{return settings.CatchMovementEnabled&&!Active&&(settings.MoveOnTimer?clock()>=NextDue:Progress>=Threshold);}}
        public int JumpCount{get{return jumps;}}
        public long LandingDeadline{get;private set;}
        public FishingCatchMovement(FishingClientSettings settings,Func<int,int> random=null,Func<long> clock=null){this.settings=settings.Clone();this.random=random??QuickRandom.Next;var timer=System.Diagnostics.Stopwatch.StartNew();this.clock=clock??(()=>timer.ElapsedMilliseconds);Draw();}
        void Draw(){Threshold=settings.MoveCatchMin+random(settings.MoveCatchMax-settings.MoveCatchMin+1);NextDue=checked(clock()+settings.MoveMinutes.DrawMilliseconds(60000,random));}
        public void ConfirmCatches(int count){if(count<0)throw new ArgumentOutOfRangeException("count");if(settings.CatchMovementEnabled)Progress=checked(Progress+count);}
        public void Start(long now){if(!Due)throw new InvalidOperationException("尚未达到活动触发条件。");Active=true;phase=0;nextAt=now;LandingDeadline=now+5000;
            int min=settings.MoveOnTimer?settings.TimerJumpMin:settings.MoveJumpMin;
            int max=settings.MoveOnTimer?settings.TimerJumpMax:settings.MoveJumpMax;
            jumps=min==max?min:min+random(max-min+1);
        }
        public ushort Key(long now){return !Active||now<nextAt?(ushort)0:phase==0?(ushort)65:phase==1?(ushort)68:phase<2+jumps?(ushort)32:(ushort)0;}
        public int Hold(ushort key){return checked((int)(key==32?settings.JumpHoldRange:settings.MoveHoldRange).DrawMilliseconds(1000,random));}
        public void Sent(long now){phase++;nextAt=now+(phase<=2?250:1400);LandingDeadline=now+5000;}
        public bool Finished(long now){return Active&&phase>=2+jumps&&now>=nextAt;}
        public void Complete(){Active=false;Progress=0;Draw();}
        public static string BlockReason(OperationObservation o,FishingEnvironment e,long age)
        {
            if(!FishingDiagnosticJournal.Valid(o))return "角色状态未知";
            var f=o.Farm;if(f.PlayerDead||f.PlayerGhost||f.InCombat)return "角色正在战斗、死亡或幽魂状态";
            if(!f.ChatOpenKnown||f.ChatOpen||f.Casting||f.Channeling||!o.LootWindowKnown||o.LootWindowOpen)return "聊天、读条或拾取尚未结束";
            if(e==null||!e.Available||age<0||age>2000||!e.SwimmingKnown||!e.SubmergedKnown||!e.FallingKnown)return "水中/下落状态未知，请重载配套插件";
            if(e.Swimming||e.Submerged||e.Falling||e.BreathActive)return "检测到游泳、潜水、下落或呼吸条";
            if(!e.BindingsKnown||!e.BindingsCorrect)return "未确认A=向左平移、D=向右平移";
            return null;
        }
    }
}
