using System;
using System.Collections.Generic;

namespace WoWProbe
{
    public enum QuickAction { None, Scan, Turn, Face, Skill, Loot, Skin, CorpseSelect, Food, Drink, BackOff, DetourTurn, DetourForward, Patrol, Defensive, Reacquire, Stop, RouteProbe, ReturnToRoute, CounterTurn, CounterStep, CorpseApproach, InterruptSkin, Vanish, StealthEnter, StealthExit, StealthHold, RangedStop, HunterAspect, HunterRevivePet, HunterSummonPet }
    public sealed class QuickCommand
    {
        public bool CorrectReach,PetApproach;public bool PatrolScan;public bool AttackHostile;public bool MeleeConfirmed;public bool RangedSkill;public bool AllowApproach;public bool InputStarted;
        public bool Counterattack,RequireLootable,HunterSkill,HunterDefense,HunterPetMelee,CloseFallback,Riposte;public int HealthAtIssue;
        public bool UsePetReviveChat,PriorityPetRecovery,FixedPostDeath,EarlyPet;public bool CastFailuresKnown;public uint CastFailuresAtIssue;
        public QuickAction Action; public ushort Key; public uint Token;public HashSet<uint> IgnoredTargets; public string Reason,SelectName;public int Hold;public bool Report,MouseTurn,RouteMovement,PauseForward,CombatRecovery;public QuickRouteFollower RouteContext;
    }

    // Native target interaction; do not infer character bearing from camera space.
    // A target selection or interaction binding alone does not prove movement.
    public sealed class QuickCombat
    {
        readonly uint map; readonly int mode; readonly string zone;
        readonly QuickRouteFollower route;
        readonly double x,y; readonly int interval; readonly int intervalMax;
        // Production draws each skill interval uniformly from [interval,intervalMax];
        // single-value construction (all legacy tests) keeps the old fixed cadence.
        int NextSkillInterval(){return intervalMax>interval?QuickRandom.Between(interval,intervalMax):interval;}
        internal int ProbeSkillInterval{get{return NextSkillInterval();}}
        uint token,deathBase,lastKilled,creditBase,lockedName; int opening, sequence=-1, deadFrames, scans,corpseReselections,unconfirmedLosses;
        readonly Dictionary<uint,long> skippedTargets=new Dictionary<uint,long>();
        readonly HashSet<uint> inspectedCorpses=new HashSet<uint>();
        string lockedTargetName;
        string openingKeys,loopKeys;readonly QuickSkillRows skillRows;int loopIndex;
        bool openingPending;uint openingCast;int sliceRecovery;uint sliceCast;char retryFinisher;
        bool meleeConfirmed;uint meleeBaseline;
        bool rangedMoving;long nextRangedReport;uint rangedTarget;
        int contactHealth=255;
        bool returnMotionStarted;
        long lastDefenseScan=-10000;
        bool riposteLatched,ripostePending;long riposteAt;uint riposteSuccess,riposteFailure;
        public void RiposteInputCompleted(FarmObservation o,long now)
        {riposteLatched=ripostePending=true;riposteAt=now;riposteSuccess=o.CastSuccess;riposteFailure=o.CastFailed;}
        static bool RiposteReady(FarmObservation o)
        {const int bit=128;return o!=null&&o.InCombat&&o.PowerType==3&&GrindRecoveryPolicy.CanAttack(o)&&o.CastingKnown&&!o.Casting&&!o.Channeling&&(o.KnownActionsMask&o.ReadyActionsMask&o.UsableActionsMask&bit)!=0&&(o.ActionRangeKnownMask&o.ActionsInRangeMask&bit)!=0;}
        readonly int restBelow;readonly ushort drinkKey;
        readonly bool permitFullBags;bool attackHostile;QuickRoutePlan servicePlan;
        public void BeginPatrol(){initialRest=false;}
        public void UseServiceCombat(QuickRoutePlan plan,bool requireRecovery=false)
        {
            servicePlan=plan;attackHostile=plan.AttackHostile;
            // A new roadside target continues the trip, not a new session.
            initialRest=requireRecovery;
        }
        readonly bool hunterMode;readonly QuickHunterState hunterState;
        bool hunterDefending,hunterPetMelee,hunterAnnounced,rangedDefenseNeeded;int hunterIndex,lastHealth=255;
        bool HunterUsingMelee {get{return hunterDefending||hunterPetMelee;}}
        long assistWait=-1,petCheck;uint petApproachToken;double petHeading;bool petFacing;
        static bool PetGap(FarmObservation o)
        {
            if(!AttackingOwnPet(o)||!GrindRecoveryPolicy.CanAttack(o)||o.TargetClaimKnown&&o.TargetClaimedByOther||
                CloseContact(o)||HunterSecondInReach(o)||(o.ActionRangeKnownMask&2)==0||(o.RangedActionsMask&2)!=0)return false;
            int ranged=o.RangedActionsMask&o.ActionRangeKnownMask;
            return ranged!=0&&(ranged&o.ActionsInRangeMask)==0;
        }
        bool closeFallback;long contactUntil;
        static bool Reached(FarmObservation o){return CloseContact(o)||HunterSecondInReach(o);}
        static bool ValidCloseTarget(FarmObservation o){return o.TargetToken!=0&&GrindRecoveryPolicy.CanAttack(o)&&!o.TargetIsPlayer&&!Contested(o)&&!(o.TargetClaimKnown&&o.TargetClaimedByOther);}
        uint correctionToken;long correctUntil,nextReachCheck;bool closeSeen;
        static bool CanCorrectReach(FarmObservation o)
        {
            return GrindRecoveryPolicy.CanAttack(o)&&!o.TargetIsPlayer&&!(o.TargetClaimKnown&&o.TargetClaimedByOther)
                &&(AttackingOwnPet(o)||o.InCombat&&o.TargetVictimKnown&&o.TargetTargetsPlayer);
        }
        QuickCommand ClosePetGap(FarmObservation o,long now,bool correction=false)
        {
            if(petApproachToken!=token){petApproachToken=token;petCheck=0;petFacing=false;}
            if(now<petCheck)return Cmd(QuickAction.None,"复核宠物目标距离。",0);
            petCheck=now+500;
            bool known=o.TargetPositionKnown&&NavigationMath.InRange(o.TargetX,0,1)&&NavigationMath.InRange(o.TargetY,0,1)
                &&(o.TargetX!=o.X||o.TargetY!=o.Y);
            if(known&&route!=null&&!route.Plan.WithinCombatArea(o.TargetX,o.TargetY))return Cmd(QuickAction.None,"宠物目标在追怪范围外，不继续前进。",0);
            var cal=route==null?new NavigationCalibration{TurnRadiansPerSecond=5.85}:route.Plan.Calibration;
            double delta=known?NavigationMath.Normalize(Math.Atan2((o.TargetX-o.X)*cal.AxisScale,o.Y-o.TargetY)-cal.FacingSign*o.Facing-cal.FacingOffset):0;
            QuickCommand c;
            if(known&&Math.Abs(delta)>.35){
                c=Cmd(QuickAction.CounterTurn,"宝宝受袭：先转向目标。",(ushort)(delta>0?39:37));
                c.Hold=Math.Max(40,Math.Min(300,(int)(Math.Abs(delta)*1000/cal.TurnRadiansPerSecond)));
            }else if(!o.FacingError&&(known||petFacing&&(correction||Math.Abs(NavigationMath.Normalize(o.Facing-petHeading))>.04))){
                c=Cmd(QuickAction.CounterStep,"宝宝受袭：远近技能均不在射程，短步靠近再核对。",QuickMovement.Forward);
                c.Hold=correction?180:240;petFacing=false;
                if(correction){correctUntil=0;c.Reason="猎人近战距离复核：朝目标短步靠近，随后恢复1、2。";}
            }else{
                if(deferredCorpses.Count>0)return Cmd(QuickAction.None,"暂存尸体期间等待可核实的目标方位，不按F。",0);
                petHeading=o.Facing;petFacing=true;petCheck=now+900;
                c=Cmd(QuickAction.Face,"宝宝受袭：核实存活目标，交互接近。",70);c.AllowApproach=true;
            }
            c.CloseFallback=closeFallback;c.CorrectReach=correction;c.PetApproach=c.Report=true;rangedMoving=true;return c;
        }
        bool hunterRetry;
        bool hunterIssued,hunterIssuedDefense,hunterRangeBlocked,hunterErrorSeen;
        int hunterIssuedOpening,hunterIssuedLoop,hunterIssuedIndex;long hunterIssuedAt;uint hunterIssuedToken;
        double hunterBlockedX,hunterBlockedY;
        bool hunterIssuedFailuresKnown;uint hunterIssuedFailures;
        public bool HunterRecoveryPending {get{return hunterMode&&hunterState.AspectPending||hunterState.Pet.Required;}}
        public void HunterInputCompleted(QuickCommand command)
        {
            if(command.FixedPostDeath){hunterState.Pet.InputCompleted(command,last);if(command.Action==QuickAction.HunterAspect){hunterState.AspectInputCompleted();initialRest=resting=false;}return;}
            if(command.Action==QuickAction.HunterRevivePet||command.Action==QuickAction.HunterSummonPet){hunterState.Pet.InputCompleted(command,last);return;}
            if(command.Action==QuickAction.HunterAspect){hunterState.AspectInputCompleted();return;}
            if(!command.HunterSkill||command.Token!=token)return;
            assistWait=-1;
            if(hunterIssuedDefense!=command.HunterDefense||hunterIssuedOpening!=opening||hunterIssuedLoop!=loopIndex||hunterIssuedIndex!=hunterIndex)hunterRetry=false;
            hunterIssued=true;hunterIssuedDefense=command.HunterDefense;hunterIssuedOpening=opening;hunterIssuedLoop=loopIndex;hunterIssuedIndex=hunterIndex;hunterIssuedAt=last;hunterIssuedToken=token;
            hunterIssuedFailuresKnown=command.CastFailuresKnown;hunterIssuedFailures=command.CastFailuresAtIssue;
            if(command.HunterDefense)hunterIndex++;
            else if(opening<openingKeys.Length)opening++;else loopIndex++;
        }
        public void RestInputCompleted(long now,bool ateFood=false){if(resting&&ateFood&&!foodStealth&&foodStealthAllowed)enterStealthPending=true;}
        public bool IsStealthRecovery {get{return foodStealth||vanishHolding;}}
        public bool IsResting {get{return resting;}}
        public bool IsMoving {get{return moving;}}
        public bool HasActiveWork {get{return token!=0||resting||vanishHolding||HunterRecoveryPending;}}
        public static ushort ConfiguredKey(string text){string v=(text??"").Trim();return v.Length==0?(ushort)0:v=="="?(ushort)187:v=="-"?(ushort)189:QuickCombatHotkeys.Key(v,"回蓝快捷键");}
        public static string CleanKeys(string keys,bool allowEmpty)
        {if(keys==null)throw new FormatException("技能序列不能为空值。");var b=new System.Text.StringBuilder();foreach(char c in keys){if(Char.IsWhiteSpace(c))continue;if(!(c>='0'&&c<='9')&&c!='-'&&c!='=')throw new FormatException("技能序列只支持0–9、-、=键，可用空格分隔。");b.Append(c);}if(b.Length>64||!allowEmpty&&b.Length==0)throw new FormatException("循环技能须为1至64个按键，开场可以留空。");return b.ToString();}
        sealed class DeferredCorpse {public uint Token;public QuickCorpse Corpse;public int Loots,Skins;}
        readonly Stack<DeferredCorpse> deferredCorpses=new Stack<DeferredCorpse>();
        long last=-1, nextSkill, nextFace, nextScan, started, lootUntil;
        bool manaRest,healthRest;
        bool stopped, looted,initialRest=true,resting,food,drink,reacquired;
        bool foodStealth,foodStealthAllowed,enterStealthPending,vanishHolding;
        uint turnUnit,turnHits,turnSuccess,turnFailures;
        long nextCorrection,lastFacingTurn;
        int facingAttempts;
        bool facingPending,turnCastKnown,turnHitsKnown,facingCleared;
        QuickCommand CorrectCounterFacing(FarmObservation o,long now)
        {
            if(turnUnit!=token){turnUnit=token;facingPending=false;facingAttempts=0;nextCorrection=0;}
            if(facingPending){
                if(!o.FacingError)facingCleared=true;
                bool hit=turnHitsKnown&&o.MeleeEventsKnown&&o.MeleeHitToken==token&&o.MeleeHits!=turnHits;
                bool cast=turnCastKnown&&o.CastEventsKnown&&o.CastSuccess!=turnSuccess;
                if(hit||cast){
                    facingAttempts=0;facingPending=false;nextCorrection=now+650;
                    return null;
                }
                if(now-lastFacingTurn>6000){facingAttempts=0;facingPending=false;}
            }
            // A repeated UI error can refresh the 650 ms signal between observations.
            bool freshFailure=turnCastKnown&&o.CastEventsKnown&&o.CastFailed!=turnFailures;
            if(now<nextCorrection||o.Casting||o.Channeling||!NavigationMath.Finite(o.Facing))return null;
            var cal=route==null?new NavigationCalibration{TurnRadiansPerSecond=5.85}:route.Plan.Calibration;
            bool known=o.TargetPositionKnown&&NavigationMath.InRange(o.TargetX,0,1)&&NavigationMath.InRange(o.TargetY,0,1)
                &&NavigationMath.Distance(o.TargetX-o.X,o.TargetY-o.Y,cal.AxisScale)>.0001;
            double delta=known?NavigationMath.Normalize(Math.Atan2((o.TargetX-o.X)*cal.AxisScale,o.Y-o.TargetY)
                -cal.FacingSign*o.Facing-cal.FacingOffset):0;
            if(!o.FacingError&&deferredCorpses.Count==0)return null;
            if(!(HunterUsingMelee&&Reached(o))&&known&&Math.Abs(delta)<.3&&o.RangeErrorActive&&!o.FacingError&&(!o.RangeKnown||!o.TargetInRange)
                &&route!=null&&route.Plan.WithinCombatArea(o.TargetX,o.TargetY)){
                var move=Cmd(QuickAction.CounterStep,"反击：方向已对准，距离不足，短步接近。",QuickMovement.Forward);
                move.Hold=160;move.Report=true;nextCorrection=now+800;return move;
            }
            if(!known||Math.Abs(delta)<.55){
                if(!o.FacingError)return null;
                if(facingPending&&!facingCleared&&!freshFailure&&now-lastFacingTurn<1200)return null;
                // Probe in one direction twice, then sweep past the initial heading.
                int phase=facingAttempts%8;
                delta=phase<2||phase>=6?1.25:-1.25;
            }
            facingPending=true;facingCleared=false;lastFacingTurn=now;
            if(o.FacingError)facingAttempts++;
            turnHitsKnown=o.MeleeEventsKnown;turnHits=o.MeleeHits;
            turnCastKnown=o.CastEventsKnown;turnSuccess=o.CastSuccess;turnFailures=o.CastFailed;
            var turn=Cmd(QuickAction.CounterTurn,known?"反击：按攻击者方位调整朝向。":"反击：收到朝向错误，方向键分段转向。",(ushort)(delta>0?39:37));
            turn.Hold=Math.Max(40,Math.Min(300,(int)(Math.Abs(delta)*1000/cal.TurnRadiansPerSecond)));
            if(o.FacingError)turn.Reason+=" 第"+facingAttempts+"次校正，向"+(turn.Key==39?"右":"左")+"转。";
            turn.Report=true;nextCorrection=now+turn.Hold+450;return turn;
        }
        static bool Attacker(FarmObservation o)
        {return o.InCombat&&(o.TargetVictimKnown&&o.TargetTargetsPlayer||AttackingOwnPet(o)&&!(o.TargetClaimKnown&&o.TargetClaimedByOther))&&GrindRecoveryPolicy.CanAttack(o);}
        QuickCommand SelectAttacker(long now)
        {
            if(now-lastDefenseScan<300)return Cmd(QuickAction.None,"等待Tab切换反馈。",0);
            lastDefenseScan=now;
            var scan=Cmd(QuickAction.Scan,"尸体交互中断，按Tab核验攻击者。",9);
            scan.Report=true;return scan;
        }
        uint forbiddenToken,scanCorpse;long skipScanUntil;
        int corpseScans;
        bool patrolMotionDue;
        bool urgentDefenseScan;long nextCorpseCancel;uint vanishFailedBase;bool vanishLatched;long vanishAt=-1,vanishSafeAt=-1;
        // 正常打怪循环中意外满血潜行的兜底：vanish/food 与兜底共用按Q冷却，
        // 防止插件延迟反馈潜行解除时重复按Q反而重新潜行。
        long lastStealthExitAt=-1;
        // 行走/跑步判定：插件没有速度字段，用连续有效帧的位置位移推断；500ms窗口内位移超过0.0002视为移动中。
        double moveAnchorX,moveAnchorY;long moveAnchorAt=-1;bool moving;
        long restStarted,nextRestReport,missingCombatTarget=-1,missingTarget=-1,nextDefensive;bool naturalRecovery;
        long foodProgressAt,drinkProgressAt;int restHealth,restPower,foodRetries,drinkRetries;
        double progressX,progressY; uint progressCasts; long progressAt;
        int escapes,escapePhase;
        bool escapeCombat;int combatEscapes;long combatCastAt;uint combatCasts;
        double escapeFacing;long turnDeadline;
        bool patrolPending,searchTurning;double patrolX,patrolY,searchFacing;int blockedWalks,searchEscapes;long searchDeadline,patrolCheckAt;
        readonly bool skinning,rangedCombat;QuickCorpse corpse;int creditedLoots,creditedSkins;
        public int Loots {get;private set;}public int Skins {get;private set;}
        public int Kills { get; private set; }
        public QuickCombat(FarmObservation initial,int interval):this(initial,interval,false){}
        public QuickCombat(FarmObservation initial,int interval,bool skinning):this(initial,interval,skinning,null){}
        public QuickCombat(FarmObservation initial,int interval,bool skinning,QuickRouteFollower route)
            :this(initial,interval,skinning,route,"242223","2"){}
        public QuickCombat(FarmObservation initial,int interval,bool skinning,QuickRouteFollower route,string openingKeys,string loopKeys,int restBelow=80,ushort drinkKey=0,bool permitFullBags=false,string[] skillRows=null,bool rangedCombat=false,bool hunterMode=false,QuickHunterState hunterState=null,int intervalMax=0)
        {
            if(initial==null||!initial.Fresh||!initial.KnownCore)throw new InvalidOperationException("需要连续有效的插件数据。");
            if(interval<100||interval>5000)throw new ArgumentOutOfRangeException("interval");
            if(intervalMax<0||intervalMax>5000||intervalMax>0&&intervalMax<interval)throw new ArgumentOutOfRangeException("intervalMax");
            this.intervalMax=intervalMax<=0?interval:intervalMax;
            this.skillRows=skillRows==null?null:new QuickSkillRows(skillRows);this.openingKeys=CleanKeys(openingKeys,true);this.loopKeys=CleanKeys(loopKeys,false);
            this.rangedCombat=rangedCombat;this.permitFullBags=permitFullBags;this.attackHostile=route!=null&&route.Plan.AttackHostile;
            this.hunterMode=hunterMode||route!=null&&route.Plan.HunterMode;this.hunterState=hunterState??new QuickHunterState();this.hunterState.Observe(initial);lastHealth=initial.Health;
            if(restBelow<30||restBelow>95)throw new ArgumentOutOfRangeException("restBelow");if(drinkKey!=0&&!((drinkKey>=48&&drinkKey<=57)||(drinkKey>=65&&drinkKey<=90)||(drinkKey>=112&&drinkKey<=122)||drinkKey==187||drinkKey==189))throw new ArgumentException("Invalid drink key.");this.restBelow=restBelow;this.drinkKey=drinkKey;
            map=initial.MapId;mode=initial.MapMode;zone=initial.Zone;x=initial.X;y=initial.Y;this.interval=interval;this.skinning=skinning;this.route=route;
        }
        QuickCommand Cmd(QuickAction a,string r,ushort k)
        {return new QuickCommand{Counterattack=deferredCorpses.Count>0&&a==QuickAction.Skill,Report=skillRows!=null&&r.StartsWith("锁定怪物："),AttackHostile=attackHostile,Action=a,Reason=r,Key=k,Token=token,RouteContext=route,CombatRecovery=escapeCombat&&(a==QuickAction.BackOff||a==QuickAction.DetourTurn||a==QuickAction.DetourForward)};}
        QuickCommand Stop(string reason){stopped=true;return Cmd(QuickAction.Stop,reason,0);}
        void TrackMovement(FarmObservation o,long now)
        {
            if(moveAnchorAt<0){moveAnchorX=o.X;moveAnchorY=o.Y;moveAnchorAt=now;moving=false;return;}
            if(now-moveAnchorAt<500)return;
            double dx=o.X-moveAnchorX,dy=o.Y-moveAnchorY;
            moving=Math.Sqrt(dx*dx+dy*dy)>=0.0002;
            moveAnchorX=o.X;moveAnchorY=o.Y;moveAnchorAt=now;
        }
        public QuickCommand Step(FarmObservation o,long now)
        {
            if(stopped)return Cmd(QuickAction.Stop,"运行已停止。",0);
            if(now<0||now<last)return Stop("运行时钟异常。");last=now;
            if(o==null||!o.Fresh||!o.KnownCore||o.ReadFailures!=0){hunterState.Pet.ObservationLost();return Stop("插件状态失效，停止输入。");}
            hunterState.Observe(o);
            if(o.PlayerDead||o.PlayerGhost)return Stop("角色死亡或处于灵魂状态。");
            if(o.ChatOpenKnown&&o.ChatOpen)return Stop("聊天输入框打开，停止战斗按键。");
            if(o.BagFull&&!o.InCombat&&!permitFullBags&&!HunterRecoveryPending)return Stop("背包已满。");
            if(o.Health<0||o.Health>100)return Stop("生命值不可读，不能确认恢复完成。");
            if(!MapIdentity.Matches(o.MapId,o.MapMode,o.Zone,map,mode,zone))return Stop("地图发生变化。");
            if(hunterState.Pet.PetFirst&&hunterState.Pet.PostDeathRequired&&hunterState.Pet.InputLocked){var hold=hunterState.Pet.WaitForRevive(o,now);if(hold!=null)return hold;} if(hunterState.Pet.EarlySummon&&!o.InCombat||hunterState.Pet.PriorityRequired&&(!o.InCombat||hunterState.Pet.Waiting)||hunterState.Pet.PostDeathStarted)
            {
                if(!o.CastingKnown)return Stop("施法状态不可读。");
                if(sequence==o.Sequence)return Cmd(QuickAction.None,"等待新一帧宠物状态。",0);sequence=o.Sequence;
                // Pause patrol/combat timers as well as inputs while reviving, including in combat.
                started=progressAt=combatCastAt=now;resting=foodStealth=enterStealthPending=false;initialRest=true;
                if(hunterState.Pet.PriorityRequired&&!hunterState.Pet.Waiting&&(o.Casting||o.Channeling)&&o.PetStateKnown&&o.PetDead)
                    return new QuickCommand{Action=QuickAction.InterruptSkin,Key=27,PriorityPetRecovery=true,Reason="宝宝死亡：中断其他读条，优先复活宠物。"};
                return hunterState.Pet.Step(o,now);
            }
            if(route!=null)
            {
                route.TickNearbySearch(o,now,token==0&&!resting);route.ObserveCombat(o);
                if(!route.CanOperate(o))
                {
                    if(route.TryRejoin(o))return AbandonChase(now,"追怪越过范围边界，放弃当前目标并前往最近巡航点继续。");
                    return Stop("角色超出巡航及追怪范围，当前状态无法确认返回路线。");
                }
            }
            else if(Double.IsNaN(o.X)||Double.IsNaN(o.Y)||Math.Abs(o.X-x)>0.04||Math.Abs(o.Y-y)>0.04)return Stop("离开启动位置四坐标点范围，停止追击。");
            if(token!=0&&!looted&&!o.InCombat&&now-started>=45000)return route!=null?AbandonChase(now,"45秒仍未进入战斗，放弃当前目标并继续巡航。"):Stop("单怪45秒未确认击杀，停止并检查朝向、距离和伤害。");
            if(resting&&o.FoodCount==0)naturalRecovery=true;
            if(resting&&healthRest&&o.Health<100&&!naturalRecovery&&!foodStealth&&!o.InCombat&&now-restStarted>=60000)return Stop("60秒内血量未恢复满，检查食物绑定。");
            if(sequence==o.Sequence)return Cmd(QuickAction.None,"等待新一帧状态。",0);sequence=o.Sequence;
            TrackMovement(o,now);
            // A ranged pull can set player combat before the mob acquires its victim.
            // Do not cancel that pull with Tab unless actual player damage calls for defense.
            if(!o.InCombat)rangedDefenseNeeded=false;
            else if(rangedCombat&&HealthDropped(o,lastHealth))rangedDefenseNeeded=true;
            if(hunterMode)
            {
                if(!o.InCombat){hunterDefending=false;if(!hunterPetMelee){hunterAnnounced=false;hunterIndex=0;}}
                else if(!hunterDefending&&(HealthDropped(o,lastHealth)||o.TooClose&&o.TargetTargetsPlayer&&CanCorrectReach(o)))
                {hunterDefending=true;hunterRangeBlocked=false;hunterIndex=0;openingPending=false;sliceRecovery=0;nextSkill=now;nextFace=now+1500;escapePhase=0;escapeCombat=false;}
            }
            lastHealth=o.Health;
            if(!RiposteReady(o))riposteLatched=false;
            if(ripostePending)
            {
                // A priority cast must not count as completion of a pending opening/finisher.
                if(o.CastEventsKnown&&(o.CastSuccess!=riposteSuccess||o.CastFailed!=riposteFailure)||now-riposteAt>=1500||!o.InCombat)
                {if(openingPending)openingCast=o.CastSuccess;if(sliceRecovery!=0)sliceCast=o.CastSuccess;ripostePending=false;}
            }
            if(correctionToken!=o.TargetToken){correctionToken=o.TargetToken;closeFallback=false;contactUntil=0;correctUntil=nextReachCheck=0;closeSeen=false;}
            if(!o.TooClose)closeSeen=false;
            if(!ValidCloseTarget(o))closeFallback=false;
            else if(o.TooClose&&(hunterMode||rangedCombat))closeFallback=true;
            else if(!Reached(o)&&(o.RangedActionsMask&o.ActionRangeKnownMask&o.ActionsInRangeMask)!=0)closeFallback=false;
            bool petMelee=closeFallback||(hunterMode||rangedCombat)&&PetMeleeNeeded(o);
            if(petMelee!=hunterPetMelee)
            {assistWait=-1;hunterPetMelee=petMelee;hunterRetry=hunterAnnounced=hunterIssued=hunterRangeBlocked=false;hunterIndex=0;nextSkill=nextFace=now;}
            if(!o.CastingKnown)return Stop("施法状态不可读。");
            if(o.Health>=30&&vanishAt<0)vanishLatched=false;
            if(vanishAt>=0)
            {
                if(!o.InCombat)
                {
                    token=0;looted=false;corpse=null;resting=false;initialRest=true;
                    if(!vanishHolding){vanishHolding=true;return Cmd(QuickAction.StealthHold,"消失脱战后保持潜行，原地等待满血，不吃喝。",0);}
                    if(o.Health<100)return Cmd(QuickAction.None,"等待恢复条件满足，暂不执行尸体动作。",0);
                    vanishAt=vanishSafeAt=-1;vanishHolding=false;lastStealthExitAt=now;return Cmd(QuickAction.StealthExit,"血量100%，按Q退出潜行继续打怪。",81);
                }
                else if(vanishHolding){vanishHolding=false;vanishAt=vanishSafeAt=-1;}
                else if(now-vanishAt<300&&(!o.CastEventsKnown||o.CastFailed==vanishFailedBase)){vanishSafeAt=-1;return Cmd(QuickAction.None,"短暂核验消失是否脱战，保留普通攻击。",0);}
                else if(now-vanishAt<6000){vanishSafeAt=-1;}
                else {vanishAt=vanishSafeAt=-1;}
            }
            if(!hunterMode&&!rangedCombat&&!vanishLatched&&o.InCombat&&o.Health>0&&o.Health<15&&o.PowerType==3&&(route==null?servicePlan==null||servicePlan.UseRogueVanish:route.Plan.UseRogueVanish))
            {vanishLatched=true;vanishFailedBase=o.CastFailed;vanishAt=now;vanishSafeAt=-1;return Cmd(QuickAction.Vanish,"血量低于15%，优先按6尝试消失。",54);}
            bool petThreat=(hunterMode||rangedCombat)&&o.PetUnderAttack&&!o.PetDead;
            bool helpPet=(hunterMode||rangedCombat)&&AttackingOwnPet(o)&&CanCorrectReach(o);
            if(helpPet&&token!=0&&token!=o.TargetToken&&!looted&&!HasDeathEvidence(o,token)){
                token=0;missingTarget=-1;nextScan=now;
            }
            if(token==0&&!o.Casting&&!o.Channeling&&(petThreat||helpPet)){
                resting=initialRest=false;
                if(!helpPet&&!(o.TargetTargetsPlayer&&GrindRecoveryPolicy.CanAttack(o))){
                    if(now<nextScan)return Cmd(QuickAction.None,"等待宝宝攻击者的目标反馈。",0);
                    nextScan=now+400;
                    return Cmd(QuickAction.Scan,"宝宝受袭，按Tab寻找并核验攻击宝宝的怪物。",9);
                }
            }
            if(route!=null&&route.Plan.Forbidden(o)&&!o.TargetDead&&!looted){
                if(token!=0){token=0;missingTarget=-1;hunterIssued=false;route.Resume();}
                urgentDefenseScan=false;
                if(forbiddenToken!=o.TargetToken){
                    forbiddenToken=o.TargetToken;skipScanUntil=now+3000;nextScan=skipScanUntil;
                }
                if(o.InCombat){
                    resting=foodStealth=enterStealthPending=false;initialRest=true;
                    if(o.Casting||o.Channeling)return Cmd(QuickAction.InterruptSkin,"禁止攻击目标，取消当前施法。",27);
                    if(now>=skipScanUntil){
                        skipScanUntil=nextScan=now+3000;
                        return Cmd(QuickAction.Scan,"继续巡航，检查是否有其他攻击者。",9);
                    }
                    var pass=route.Step(o,now);
                    pass.PauseForward=true;
                    if(pass.Action==QuickAction.Patrol)pass.Hold=Math.Min(pass.Hold,300);
                    pass.Reason="跳过禁止攻击目标 "+o.TargetName+"，"+pass.Reason;
                    return pass;
                }
            }else forbiddenToken=0;
            if(urgentDefenseScan)
            {
                if(o.InCombat&&(o.Casting||o.Channeling))
                {
                    if(now<nextCorpseCancel)return Cmd(QuickAction.None,"等待剥皮取消反馈，暂不切换目标。",0);
                    nextCorpseCancel=now+300;
                    return Cmd(QuickAction.InterruptSkin,"仍在剥皮读条，重试取消后再反击。",27);
                }
                urgentDefenseScan=false;
                if(o.InCombat&&!Attacker(o))return SelectAttacker(now);
            }
            bool counter=o.InCombat&&deferredCorpses.Count>0;
            bool lockedDead=token!=0&&(HasDeathEvidence(o,token)||o.TargetExists&&o.TargetIdentityKnown&&o.TargetToken==token&&o.TargetDeadKnown&&o.TargetDead);
            if(deferredCorpses.Count>0&&!looted&&!lockedDead&&(!o.InCombat||Attacker(o)&&token!=o.TargetToken))
            {token=0;missingTarget=-1;}
            if(counter&&!looted&&!lockedDead&&!Attacker(o))
            {
                token=0;missingTarget=-1;
                return SelectAttacker(now);
            }
            if(o.InCombat&&token!=0&&!looted&&!lockedDead&&!o.TargetExists){if(route!=null)route.Interrupt(o);token=0;nextScan=Math.Min(nextScan,now);}
            if(o.InCombat&&(!hunterMode||hunterDefending)&&(!rangedCombat||rangedDefenseNeeded)&&!looted&&!lockedDead&&o.TargetExists&&o.TargetDeadKnown&&!o.TargetDead&&o.TargetVictimKnown&&!o.TargetTargetsPlayer&&!AttackingOwnPet(o))
            {
                if(route!=null)route.Interrupt(o);token=0;resting=false;initialRest=true;
                if(now-lastDefenseScan<300)return Cmd(QuickAction.None,"已受攻击，等待切换到攻击本人的怪物。",0);
                lastDefenseScan=now;nextScan=now+300;return Cmd(QuickAction.Scan,"受到攻击：停止原行程，优先切换并核验攻击者。",9);
            }
            if(token==0)
            {
                bool mana=o.PowerType==0;
                var recoveryPlan=route==null?servicePlan:route.Plan;
                bool lowMana=recoveryPlan!=null&&recoveryPlan.LowMana(o);
                bool lowHealth=o.Health<(HunterRecoveryPending||initialRest?100:restBelow);
                int goal=recoveryPlan==null?100:recoveryPlan.ManaResumePercent;
                if(!resting&&!o.InCombat&&!helpPet&&(lowHealth||lowMana))
                {manaRest=lowMana;healthRest=lowHealth;resting=true;foodStealthAllowed=!hunterMode&&!rangedCombat&&o.PowerType==3&&(route==null?servicePlan==null||servicePlan.UseRogueVanish:route.Plan.UseRogueVanish);naturalRecovery=o.FoodCount==0;nextRestReport=now;restStarted=now;food=drink=false;foodProgressAt=drinkProgressAt=now;restHealth=o.Health;restPower=o.Power;foodRetries=drinkRetries=0;if(route!=null)route.Interrupt(o);}
                if(resting&&o.InCombat){foodStealth=enterStealthPending=false;resting=false;initialRest=true;food=drink=false;if(o.Casting||o.Channeling)return Cmd(QuickAction.InterruptSkin,"吃喝期间受到攻击，停止恢复施法并优先反击。",27);}
                if(resting)
                {
                    manaRest|=lowMana;healthRest|=lowHealth;
                    bool needMana=manaRest&&!(mana&&o.Power>=goal&&o.Power<=100);
                    if((!healthRest||o.Health==100)&&!needMana){resting=initialRest=enterStealthPending=false;if(route!=null)route.BeginNearbySearch(o,now);if(foodStealth){foodStealth=false;lastStealthExitAt=now;return Cmd(QuickAction.StealthExit,"满血后按Q退出潜行。",81);}var complete=Cmd(QuickAction.None,manaRest?"蓝量已恢复至"+o.Power+"%，继续循环。":"血量已满，结束吃喝。",0);complete.Report=true;return complete;}
                    if(enterStealthPending){enterStealthPending=false;foodStealth=true;return Cmd(QuickAction.StealthEnter,"进食后按Q潜行，保持恢复。",81);}
                    if(healthRest&&o.Health<100&&!naturalRecovery&&!foodStealth&&now-restStarted>=60000)return Stop("60秒内血量未恢复满，检查食物绑定。");
                    if(o.Health>restHealth)foodProgressAt=now;restHealth=o.Health;
                    if(mana&&o.Power>restPower)drinkProgressAt=now;restPower=o.Power;
                    if(healthRest&&o.FoodCount!=0&&o.Health<100&&(!food||now-foodProgressAt>=10000&&foodRetries<3))
                    {bool retry=food;food=true;foodProgressAt=now;if(retry)foodRetries++;return Cmd(QuickAction.Food,retry?"吃食物后10秒未见回血，自动重试食物键，无需手动补按。":"血量低于恢复要求，自动按=吃食物。",0xBB);}
                    if(mana&&drinkKey!=0&&o.Power>=0&&o.Power<100&&(!manaRest||needMana)&&!(drinkKey==187&&food&&now-foodProgressAt<10000)&&(!drink||now-drinkProgressAt>=10000&&drinkRetries<3))
                    {bool retry=drink;drink=true;drinkProgressAt=now;if(retry)drinkRetries++;return Cmd(QuickAction.Drink,retry?"恢复期间法力未增长，重试饮水键。":manaRest?"低蓝恢复，按回蓝键等待法力达到"+goal+"%。":"按配置键饮水，等待满血。",drinkKey);}
                    var waiting=Cmd(QuickAction.None,"恢复中，生命"+o.Health+"%"+(mana?"，法力"+(o.Power>=0&&o.Power<=100?o.Power+"%":"暂不可读")+(needMana?"，等待蓝量达到"+goal+"%。":"，等待满血。"):"，等待恢复。"),0);
                    if((naturalRecovery||mana)&&now>=nextRestReport){waiting.Report=true;nextRestReport=now+30000;}return waiting;
                }
                initialRest=false;
            }
            // 正常循环打怪中的兜底：满血却意外处于潜行、且正在行走/跑步时按一次Q脱潜，继续打怪。
            // 与消失脱战(vanishAt)、进食潜行(foodStealth)这两条脚本主动潜行恢复流程区分：
            // 它们各自在前面处理并已返回；这里只处理非脚本主动、脱战、满血、正在移动、无低耐久装备的潜行。
            // 修理行程中本引擎不会被调用，低耐久装备另行排除，避免干扰返修NPC流程。
            if(moving&&o.StealthKnown&&o.Stealthed&&!o.InCombat&&o.Health==100&&!resting&&!foodStealth&&!vanishHolding&&vanishAt<0
                &&!QuickVendorCheckpoint.NeedsRepair(o)
                &&(lastStealthExitAt<0||now-lastStealthExitAt>=3000))
            {
                lastStealthExitAt=now;
                return Cmd(QuickAction.StealthExit,"满血且处于潜行状态并在行走或跑步中，按Q脱离潜行继续循环打怪。",81);
            }
            if(HunterUsingMelee&&(o.Casting||o.Channeling))return Cmd(QuickAction.InterruptSkin,"猎人近战：中断未完成远程读条，改为1、2循环。",27);
            if((o.Casting||o.Channeling)&&!(o.InCombat&&looted&&corpse!=null))return Cmd(QuickAction.None,"等待当前施法。",0);
            if(hunterState.Pet.Required&&!o.InCombat&&o.Health==100){var petCommand=hunterState.Pet.Step(o,now);petCommand.RouteContext=route;return petCommand;}
            if(hunterMode&&hunterState.AspectPending&&!o.InCombat&&o.Health==100)
                return Cmd(QuickAction.HunterAspect,"猎人复活恢复满血：按8尝试雄鹰守护。",56);
            if(token==0&&!o.InCombat&&deferredCorpses.Count>0)
            {var pending=deferredCorpses.Pop();token=pending.Token;corpse=pending.Corpse;creditedLoots=pending.Loots;creditedSkins=pending.Skins;looted=true;corpse.Resume(o,now);return AdvanceCorpse(o,now);}
            if(token==0&&CanInspectCorpse(o)&&o.TargetExists&&o.TargetIdentityKnown&&o.TargetToken!=0&&!o.TargetIsPlayer&&o.TargetDeadKnown&&o.TargetDead&&(o.LootKnown&&o.Lootable||skinning&&o.SkinKnown&&o.Skinnable)&&!inspectedCorpses.Contains(o.TargetToken)&&(route==null||route.TargetAllowed(o)))
            {if(route!=null)route.Interrupt(o);token=o.TargetToken;inspectedCorpses.Add(token);looted=true;started=now;corpse=new QuickCorpse(token,skinning,o,now,true,o.TargetName,route!=null?route.Plan.SkinWithInteract:servicePlan!=null&&servicePlan.SkinWithInteract,route!=null?route.Plan.NoChatCombat:servicePlan!=null&&servicePlan.NoChatCombat,route!=null?route.Plan.LastTargetKey:servicePlan!=null?servicePlan.LastTargetKey:"F8");creditedLoots=creditedSkins=0;return AdvanceCorpse(o,now);}
            if(token!=0)
            {
                if(looted&&corpse!=null)return AdvanceCorpse(o,now);
                if(HasDeathEvidence(o,token))return ConfirmDeath(o,now);
                if(o.TargetExists&&o.TargetIdentityKnown&&o.TargetToken==token&&o.TargetDeadKnown&&o.TargetDead)return ConfirmDeath(o,now);
                if(route!=null&&!o.InCombat&&o.TargetToken==token&&Contested(o))return AbandonChase(now,"目标已被其他人占有或正在战斗，跳过并继续寻怪。");
                bool chaseStalled=now-progressAt>=12000&&(o.X-progressX)*(o.X-progressX)+(o.Y-progressY)*(o.Y-progressY)<.00000009;
                if(route!=null&&!o.InCombat&&(!route.TargetAllowed(o)||chaseStalled||route.PursuitDistance(o)>route.Plan.CombatRadius-.001))return AbandonChase(now,chaseStalled?"接近持续无位移，放弃当前目标并继续巡航。":"到达配置的追怪范围边界，返回巡航路线。");
                if(route!=null&&o.InCombat&&!route.TargetAllowed(o))return Stop("战斗目标已离开配置的追怪范围，停止继续追击。");
                if(!o.TargetExists||!o.TargetIdentityKnown||o.TargetToken!=token)
                {
                    if(o.InCombat&&o.TargetExists&&o.TargetDeadKnown&&o.TargetDead)
                    {token=0;missingTarget=-1;nextScan=now+300;return Cmd(QuickAction.Scan,"战斗中切到了其他尸体，立即重新选择攻击者，不计击杀。",9);}
                    if(!o.InCombat&&o.TargetExists&&o.TargetIdentityKnown&&o.TargetToken==lastKilled&&o.TargetDeadKnown&&o.TargetDead&&o.CastSuccess==progressCasts&&corpseReselections<3)
                    {token=0;corpseReselections++;nextScan=now+400;return Cmd(QuickAction.None,"交互切回刚确认的尸体，重新选怪；不增加击杀。",0);}
                    if(missingTarget<0)missingTarget=now;
                    if(!o.TargetExists&&!reacquired){reacquired=true;return Cmd(QuickAction.Reacquire,"目标消失：重选上一目标核实死亡，不推定击杀。",0);}
                    if(now-missingTarget<2500)return Cmd(QuickAction.None,"目标变化，暂停输入等待死亡事件；不推定击杀。",0);
                    unconfirmedLosses++;
                    if(route!=null&&!o.InCombat)return AbandonChase(now,"目标丢失且未确认击杀，返回原路段继续寻怪。");
                    token=0;nextScan=now;return Cmd(QuickAction.None,"目标丢失未计击杀，重新核验附近怪物。",0);
                }
                missingTarget=-1;
                if(o.TargetIsPlayer||!o.AttackabilityKnown||!o.TargetDeadKnown)return Stop("怪物身份或死亡状态不可验证。");
                if(o.TargetDead)
                {
                    return ConfirmDeath(o,now);
                }
                deadFrames=0;
                if(!o.TargetCanAttack)return Stop("目标不再可攻击。");

                if((counter&&!hunterMode&&!rangedCombat||HunterUsingMelee&&(counter||o.FacingError||facingPending&&turnUnit==token))&&Attacker(o)){
                    var correction=CorrectCounterFacing(o,now);if(correction!=null)return correction;
                }
                if(sliceRecovery==1&&o.CastEventsKnown&&o.CastSuccess!=sliceCast)sliceRecovery=0;
                if(openingPending&&o.CastEventsKnown&&o.CastSuccess!=openingCast){opening++;openingPending=false;}
                if(!hunterMode&&!rangedCombat&&!ripostePending&&!riposteLatched&&RiposteReady(o))
                {var riposte=Cmd(QuickAction.Defensive,"还击可用：优先按0，随后继续原技能循环。",48);riposte.Riposte=true;return riposte;}
                if(ripostePending)return Cmd(QuickAction.None,"等待还击施放反馈，保留原技能循环位置。",0);
                if(hunterMode||hunterPetMelee)return HunterCombat(o,now);
                if(!rangedCombat&&o.InCombat&&o.PowerType==3&&o.Health<45&&now>=nextDefensive)
                {nextDefensive=now+120000;return Cmd(QuickAction.Defensive,"血量低于45%，尝试9闪避；继续当前战斗。",57);}
                if(o.MeleeEventsKnown&&o.MeleeHitToken==token&&o.MeleeHits!=meleeBaseline)meleeConfirmed=true;
                if(meleeConfirmed&&escapeCombat){escapePhase=0;escapeCombat=false;combatEscapes=0;}
                // Some clients register combat-log events without delivering them.
                // This is a separate defensive contact fallback, not a claimed player swing.
                if(!counter&&!meleeConfirmed&&o.InCombat&&o.TargetVictimKnown&&o.TargetTargetsPlayer&&o.Health<contactHealth&&o.Health<=100&&contactHealth<=100)
                {meleeConfirmed=true;combatCastAt=now;escapePhase=0;escapeCombat=false;combatEscapes=0;var contact=Cmd(QuickAction.None,"普攻事件未返回；当前怪物正在攻击本人且已观察到实际掉血，启用技能设置中的按键。",0);contact.Report=true;return contact;}
                if(o.CastEventsKnown&&o.CastSuccess!=combatCasts){combatCasts=o.CastSuccess;combatCastAt=now;combatEscapes=0;}
                int configuredMask=0;foreach(char configured in openingKeys+loopKeys)configuredMask|=ActionBit(configured);
                if(configuredMask!=0&&(o.KnownActionsMask&configuredMask)==configuredMask&&(o.ReadyActionsMask&o.UsableActionsMask&configuredMask)==0)combatCastAt=now;
                if(escapePhase!=0)
                {
                    if(o.InCombat&&!escapeCombat||!o.InCombat&&escapeCombat){escapePhase=0;escapeCombat=false;progressAt=now;}
                    else if(escapePhase==1){escapePhase=2;escapeFacing=o.Facing;turnDeadline=now+3000;return Cmd(QuickAction.DetourTurn,"脱困：按住鼠标右键横拖，改变角色方向。",(ushort)(escapes%2==1?39:37));}
                    else
                    {
                        if(!MouseLookInput.TurnObserved(escapeFacing,o.Facing))
                            return now<turnDeadline?Cmd(QuickAction.None,"等待确认角色实际转向，暂不前进。",0):Stop("右键转向后未观察到角色朝向变化，停止前进。");
                        escapePhase=0;progressAt=now;nextFace=now+500;var forward=Cmd(QuickAction.DetourForward,"脱困：已确认转向，沿新方向短距离移动，再重新面向目标。",QuickMovement.Forward);escapeCombat=false;return forward;
                    }
                }
                // The configured rogue loop needs energy. Waiting for a resource
                // is not evidence of a blocked approach or a wrong facing.
                if(!counter&&!rangedCombat&&!meleeConfirmed&&o.InCombat&&o.CastEventsKnown&&now-combatCastAt>=3500&&(o.PowerType!=3||o.Power>100||o.Power>=45))
                {
                    if(combatEscapes>=3){combatEscapes=0;combatCastAt=now+10000;}
                    else{combatEscapes++;combatCastAt=now;escapeCombat=true;escapePhase=1;return Cmd(QuickAction.BackOff,"战斗中持续无成功施法：后退换向并试走，绕开遮挡后重新面向攻击者。",83);}
                }
                double moved=(o.X-progressX)*(o.X-progressX)+(o.Y-progressY)*(o.Y-progressY);
                if(moved>=0.00000009||o.CastEventsKnown&&o.CastSuccess!=progressCasts)
                {progressX=o.X;progressY=o.Y;progressCasts=o.CastSuccess;progressAt=now;}
                if(!rangedCombat&&!o.InCombat&&now-progressAt>=4500)
                {
                    if(!o.TargetPositionKnown)return route!=null?AbandonChase(now,"交互后没有实际接近，返回已录路线继续寻找近处目标。"):Stop("交互后没有实际接近，请核对本角色移动设置。");
                    if(escapes>=2)return route!=null?AbandonChase(now,"两次脱困仍未接近目标，返回路线寻找下一只。"):Stop("连续两次换向仍无法接近怪物，停止以免持续顶住障碍。");
                    escapes++;escapePhase=1;progressAt=now;return Cmd(QuickAction.BackOff,"位置持续不变且未进入战斗：取消直走，后退后换向。",83);
                }
                if(!o.InCombat&&now-started>=45000)return Stop("单怪45秒未确认击杀，停止并检查朝向、距离和伤害。");
                if(rangedTarget!=token){rangedTarget=token;rangedMoving=false;nextRangedReport=0;}
                int rangedBit=rangedCombat?FirstRangedAction(o):0;
                bool rangedReady=rangedBit!=0&&(o.ActionRangeKnownMask&o.ActionsInRangeMask&rangedBit)!=0;
                bool closeContact=meleeConfirmed||CloseContact(o);
                bool approach=rangedCombat&&rangedBit!=0&&!rangedReady&&!closeContact;
                if(approach&&!rangedMoving)nextFace=now;
                if(rangedMoving&&!approach){rangedMoving=false;nextFace=long.MaxValue;return Cmd(QuickAction.RangedStop,"已进入技能距离，停止接近后攻击。",0);}
                if(deferredCorpses.Count==0&&!hunterPetMelee&&now>=nextFace)
                {nextFace=rangedCombat&&!approach?long.MaxValue:now+1500;var face=Cmd(QuickAction.Face,rangedCombat?(approach?"远程目标尚未进入有效射程，尝试F交互并核对实际位移。":"远程：F校正朝向，停稳后执行可用技能。"):meleeConfirmed?"已接触目标，F校正近战朝向。":"F：与当前目标交互，核对实际朝向和接近情况。",0x46);face.MeleeConfirmed=meleeConfirmed;face.AllowApproach=approach;rangedMoving=approach;return face;}
                if(approach&&(o.ActionRangeKnownMask&rangedBit)!=0)return Cmd(QuickAction.None,"继续接近远程目标，等待进入有效射程。",0);
                if(o.MeleeEventsKnown&&o.MeleeHitToken==token&&o.MeleeHits!=meleeBaseline)meleeConfirmed=true;
                if(!counter&&!rangedCombat&&!meleeConfirmed&&(o.MeleeEventsKnown||!o.RangeKnown||!o.TargetInRange))return Cmd(QuickAction.None,"保持普通攻击并接近，等待本角色首次普攻击中当前怪物后开始技能。",0);
                if(now>=nextSkill)
                {
                    nextSkill=now+NextSkillInterval();
                    if(rangedCombat)
                    {
                        int attempts=openingKeys.Length+loopKeys.Length;
                        while(attempts-->0)
                        {
                            bool inOpening=opening<openingKeys.Length;char candidate=inOpening?openingKeys[opening]:loopKeys[(loopIndex++)%loopKeys.Length];
                            ushort candidateKey=(ushort)(candidate=='='?187:candidate=='-'?189:candidate);
                            if(!RangedKeyAllowed(candidateKey,o,meleeConfirmed)){if(inOpening){opening++;openingPending=false;}continue;}
                            if(inOpening){openingPending=o.CastEventsKnown;openingCast=o.CastSuccess;if(!o.CastEventsKnown)opening++;}
                            var rangedCommand=Cmd(QuickAction.Skill,"远程技能键 "+candidate+"：射程、可用状态及自动射击状态核验后尝试。",candidateKey);rangedCommand.RangedSkill=true;rangedCommand.MeleeConfirmed=meleeConfirmed;return rangedCommand;
                        }
                        var wait=Cmd(QuickAction.None,"当前技能行没有需要再次按下的可用技能：保持已开启的自动射击；不可用时检查弹药、装备或技能条件。",0);if(now>=nextRangedReport){wait.Report=true;nextRangedReport=now+5000;}return wait;
                    }
                    char digit;
                    // One builder and one retry per configured finisher, even without feedback.
                    bool retrying=sliceRecovery==2;
                    bool rebuilding=sliceRecovery==1;
                    if(rebuilding){digit='2';sliceRecovery=2;openingPending=false;}
                    else if(retrying)
                    {
                        digit=retryFinisher;sliceRecovery=0;
                        if(opening<openingKeys.Length)opening++;
                    }
                    else if(opening<openingKeys.Length){digit=openingKeys[opening];if(o.CastEventsKnown){openingPending=true;openingCast=o.CastSuccess;}else opening++;}
                    else digit=loopKeys[(loopIndex++)%loopKeys.Length];
                    if(!retrying&&!rangedCombat&&(digit=='4'||digit=='5')&&o.CastEventsKnown){retryFinisher=digit;sliceRecovery=1;sliceCast=o.CastSuccess;}
                    ushort key=(ushort)(digit=='='?187:digit=='-'?189:digit);
                    var skill=Cmd(QuickAction.Skill,rebuilding?(retryFinisher=='5'?"破甲未确认成功，只补一次2，下次重试5。":"切割未确认成功，只补一次2，下次重试4。"):retrying?"最后重试技能键 "+digit+"，随后继续原循环。":"尝试技能键 "+(char)key+"，不冒充施法成功。",key);skill.MeleeConfirmed=meleeConfirmed;skill.RangedSkill=rangedCombat;return skill;
                }
                return Cmd(QuickAction.None,"等待下一拍技能。",0);
            }
            if(ShouldAcquire(o,now))
            {patrolMotionDue=false;corpseScans=0;returnMotionStarted=false;if(route!=null)route.Interrupt(o);token=o.TargetToken;turnUnit=0;facingPending=false;assistWait=-1;hunterRetry=hunterRangeBlocked=hunterIssued=false;hunterErrorSeen=o.RangeErrorActive;if(skillRows!=null){skillRows.Choose();this.openingKeys="";this.loopKeys=skillRows.Keys;}lockedTargetName=o.TargetName;deathBase=o.TargetDeaths;creditBase=o.KillCredits;lockedName=o.NameHashKnown?o.TargetNameHash:0;missingTarget=missingCombatTarget=-1;reacquired=false;meleeConfirmed=false;contactHealth=o.Health;meleeBaseline=o.MeleeHits;openingPending=false;sliceRecovery=0;opening=loopIndex=deadFrames=escapes=escapePhase=combatEscapes=0;escapeCombat=false;combatCastAt=now;combatCasts=o.CastSuccess;patrolPending=searchTurning=false;blockedWalks=searchEscapes=0;looted=false;started=nextFace=nextSkill=progressAt=now;progressX=o.X;progressY=o.Y;progressCasts=o.CastSuccess;scans=0;return Cmd(QuickAction.None,"锁定怪物："+o.TargetName+(skillRows==null?"":"；随机技能行"+(skillRows.Selected+1)+"="+skillRows.Keys),0);}
            if(route!=null&&!o.InCombat)
            {
                bool scanReturn=returnMotionStarted&&route.ScanOnReturn(o);
                returnMotionStarted=route.Returning&&!route.SearchingNearby;
                if(!patrolMotionDue&&(route.SearchingNearby||!route.Returning||scanReturn)&&now>=nextScan&&now>=skipScanUntil){
                    // Give steering a frame between TAB requests even when telemetry is slow.
                    nextScan=now+280;patrolMotionDue=true;
                    if(o.TargetExists&&o.TargetDeadKnown&&o.TargetDead&&o.TargetIdentityKnown){
                        corpseScans=scanCorpse==o.TargetToken?corpseScans+1:1;scanCorpse=o.TargetToken;
                    }else corpseScans=0;
                    var scan=Cmd(QuickAction.Scan,"移动中扫描附近怪物；附近无目标再前往巡航点。",9);
                    if(corpseScans>=4&&corpseScans%4==0)scan.Reason="巡航连续"+corpseScans+"次扫描仍选中同一尸体："+o.TargetName+"，继续移动并按TAB寻找活怪。";
                    scan.PatrolScan=true;scan.IgnoredTargets=new HashSet<uint>();
                    foreach(var skip in skippedTargets)if(now<skip.Value)scan.IgnoredTargets.Add(skip.Key);
                    return scan;
                }
                patrolMotionDue=false;var movement=route.Step(o,now);if(route.Plan.Forbidden(o))movement.Reason="跳过禁止攻击目标 "+o.TargetName+"，"+movement.Reason;movement.AttackHostile=attackHostile;movement.IgnoredTargets=new HashSet<uint>();foreach(var skip in skippedTargets)if(now<skip.Value)movement.IgnoredTargets.Add(skip.Key);return movement;
            }
            if(servicePlan!=null&&!o.InCombat)return Cmd(QuickAction.None,"等待继续商人路线。",0);
            if(!o.InCombat&&searchTurning)
            {
                if(!MouseLookInput.TurnObserved(searchFacing,o.Facing))return now<searchDeadline?Cmd(QuickAction.None,"等待寻怪脱困转向确认，不前进。",0):Stop("寻怪脱困未确认实际转向，停止。");
                searchTurning=false;blockedWalks=0;
            }
            if(!o.InCombat&&patrolPending&&now>=patrolCheckAt)
            {
                patrolPending=false;double moved=(o.X-patrolX)*(o.X-patrolX)+(o.Y-patrolY)*(o.Y-patrolY);
                if(moved>=.00000009){blockedWalks=searchEscapes=0;}
                else if(++blockedWalks>=2)
                {
                    if(++searchEscapes>2)return Stop("寻怪前进持续受阻，停止检查障碍。");
                    searchTurning=true;searchFacing=o.Facing;searchDeadline=now+3000;
                    var turn=Cmd(QuickAction.Turn,"寻怪两次前进无位移：右键换向脱困，不按固定次数转圈。",(ushort)(searchEscapes%2==1?39:37));turn.MouseTurn=true;return turn;
                }
            }
            if(o.InCombat)
            {
                if(missingCombatTarget<0)missingCombatTarget=now;
                if(now-missingCombatTarget>=6000)return Stop("受到攻击后6秒仍未取得可验证的怪物目标。");
                nextScan=Math.Min(nextScan,now+200);
            }
            else missingCombatTarget=-1;
            if(now<nextScan)return Cmd(QuickAction.None,"等待附近目标扫描。",0);
            nextScan=now+1500;
            if(++scans>80)return Stop("附近巡航扫描两分钟仍未发现怪物，停止。");
            if(!o.InCombat&&(Math.Abs(o.X-x)>.025||Math.Abs(o.Y-y)>.025))
            {
                double desired=Math.Atan2(-(x-o.X)*1.5,-(y-o.Y));double delta=NavigationMath.Normalize(desired-o.Facing);
                if(Math.Abs(delta)>.15){var turn=Cmd(QuickAction.Turn,"附近巡航：转向启动位置附近。",(ushort)(delta>0?37:39));turn.Hold=Math.Max(40,Math.Min(260,(int)(Math.Abs(delta)/5.85*1000)));return turn;}
                var back=Cmd(QuickAction.Patrol,"持续巡航：行进中返回中心区域。",QuickMovement.Forward);back.Hold=800;patrolPending=true;patrolCheckAt=now+800;patrolX=o.X;patrolY=o.Y;return back;
            }
            if(!o.InCombat&&scans%2==0){nextScan=now+300;var walk=Cmd(QuickAction.Patrol,"持续前进并扫描；发现怪物后接近攻击。",QuickMovement.Forward);walk.Hold=1000;patrolPending=true;patrolCheckAt=now+1000;patrolX=o.X;patrolY=o.Y;return walk;}
            return Cmd(QuickAction.Scan,"Tab：扫描附近怪物。",9);
        }
        public bool HasDeathEvidence(FarmObservation o,uint expected)
        {return expected!=0&&expected==token&&o!=null&&o.Fresh&&(o.DeathEventsKnown&&o.DeathToken==expected&&o.TargetDeaths!=deathBase||o.KillCreditsKnown&&lockedName!=0&&o.KillCreditNameHash==lockedName&&o.KillCredits!=creditBase);}
        static bool HealthDropped(FarmObservation o,int previous)
        {return o.InCombat&&previous>=0&&previous<=100&&o.Health>=0&&o.Health<=100&&o.Health<previous;}
        QuickCommand HunterCombat(FarmObservation o,long now)
        {
            bool retryFailed=hunterRetry&&hunterIssued&&hunterIssuedDefense&&hunterIssuedFailuresKnown&&o.CastEventsKnown
                &&o.CastFailed!=hunterIssuedFailures&&hunterIssuedToken==token&&now-hunterIssuedAt<=2500;
            if(o.MeleeEventsKnown&&o.MeleeHitToken==token&&o.MeleeHits!=meleeBaseline){meleeBaseline=o.MeleeHits;contactUntil=now+1500;}
            bool reached=Reached(o)||now<contactUntil;
            bool hold=HunterUsingMelee&&reached;
            if(reached){
                correctUntil=0;petFacing=false;petApproachToken=0;
                if(hold)hunterRangeBlocked=false;
                if(hold&&rangedMoving){rangedMoving=false;return Cmd(QuickAction.RangedStop,"近战已够到当前目标，停止接近。",0);}
            }
            if(!reached&&(CanCorrectReach(o)||closeFallback)&&!o.Casting&&!o.Channeling){
                if(now>=nextReachCheck&&(o.TooClose&&!closeSeen||retryFailed||closeFallback&&(o.ActionRangeKnownMask&2)!=0)){
                    closeSeen=o.TooClose;correctUntil=now+2300;nextReachCheck=now+3000;
                    petFacing=false;petCheck=0;hunterIssued=hunterRetry=hunterRangeBlocked=false;
                }
                if(now<correctUntil)return ClosePetGap(o,now,true);
            }
            if(!o.RangeErrorActive)hunterErrorSeen=false;
            if(!hold&&o.RangeErrorActive&&!hunterErrorSeen)
            {
                hunterErrorSeen=true;
                if(hunterIssued&&hunterIssuedToken==token&&now-hunterIssuedAt<=2500&&HunterUsingMelee==hunterIssuedDefense)
                {
                    opening=hunterIssuedOpening;loopIndex=hunterIssuedLoop;hunterIndex=hunterIssuedIndex;
                    hunterRangeBlocked=true;hunterBlockedX=o.X;hunterBlockedY=o.Y;nextFace=now;nextSkill=now;
                    hunterIssued=false;
                }
            }
            if(hunterIssued&&hunterIssuedFailuresKnown&&o.CastEventsKnown&&o.CastFailed!=hunterIssuedFailures&&hunterIssuedToken==token&&now-hunterIssuedAt<=2500&&HunterUsingMelee==hunterIssuedDefense)
            {
                if(hunterRetry){hunterIssued=hunterRetry=false;var skip=Cmd(QuickAction.None,"猎人技能重试仍失败，继续下一格。",0);skip.Report=true;return skip;}
                hunterRetry=true;opening=hunterIssuedOpening;loopIndex=hunterIssuedLoop;hunterIndex=hunterIssuedIndex;hunterIssued=false;nextSkill=now+500;
                var failed=Cmd(QuickAction.None,"猎人技能施放失败：保留刚才的按键，等待冷却和射程后重试，不跳过后续技能。",0);failed.Report=true;return failed;
            }
            if(HunterUsingMelee&&!hunterAnnounced)
            {hunterAnnounced=true;nextFace=hunterPetMelee?now:now+1500;var note=Cmd(QuickAction.None,hunterPetMelee?"目标距离过近，切换1、2近战。":"猎人检测到战斗中生命下降：放弃本轮剩余技能行，改为1、2循环，脱战后新怪恢复技能设置。",0);note.Report=true;return note;}
            char digit=HunterUsingMelee?"12"[hunterIndex%2]:opening<openingKeys.Length?openingKeys[opening]:loopKeys[loopIndex%loopKeys.Length];
            ushort key=(ushort)(digit=='='?187:digit=='-'?189:digit);int bit=ActionBit(key);
            bool rangeKnown=bit!=0&&(o.ActionRangeKnownMask&bit)!=0;
            if(hunterRangeBlocked&&!o.RangeErrorActive&&rangeKnown&&(o.ActionsInRangeMask&bit)!=0&&
                (o.X-hunterBlockedX)*(o.X-hunterBlockedX)+(o.Y-hunterBlockedY)*(o.Y-hunterBlockedY)>1e-8)hunterRangeBlocked=false;
            bool support=AttackingOwnPet(o)&&GrindRecoveryPolicy.CanAttack(o)&&!(o.TargetClaimKnown&&o.TargetClaimedByOther);
            bool gap=!reached&&support&&PetGap(o);
            if(gap){
                bool alternative=false;
                foreach(char slot in (opening<openingKeys.Length?openingKeys.Substring(opening):"")+loopKeys){
                    if(slot<'3'||slot>'7')continue;
                    if((o.ActionRangeKnownMask&o.ActionsInRangeMask&ActionBit(slot))!=0&&RangedKeyAllowed(slot,o,true)){alternative=true;break;}
                }
                if(!alternative||HunterUsingMelee)return ClosePetGap(o,now);
            }
            petApproachToken=0;
            bool unavailable=hunterRangeBlocked||!RangedKeyAllowed(key,o,true)||(!rangeKnown&&!HunterUsingMelee&&"563".IndexOf(digit)>=0);
            bool blockedSkill=!HunterUsingMelee&&rangeKnown&&(o.ActionsInRangeMask&bit)!=0&&(o.KnownActionsMask&bit)!=0&&
                (o.ReadyActionsMask&o.UsableActionsMask&bit)==0&&!hunterRangeBlocked&&!o.RangeErrorActive;
            if(blockedSkill)nextFace=now+500;
            if((!support&&!blockedSkill)||!unavailable||now<nextSkill)assistWait=-1;
            else if(assistWait<0)assistWait=now;
            else if(now-assistWait>=2000){
                assistWait=now;
                if(HunterUsingMelee){
                    ushort other=(ushort)(key==49?50:49);
                    if(RangedKeyAllowed(other,o,true)&&(o.ActionRangeKnownMask&o.ActionsInRangeMask&ActionBit(other))!=0){
                        hunterIndex++;hunterIssued=hunterRetry=hunterRangeBlocked=false;nextSkill=now;
                        var change=Cmd(QuickAction.None,"宝宝受袭：近战技能等待两秒，改用射程内的"+(char)other+"。",0);change.Report=true;return change;
                    }
                }else{
                    string row=opening<openingKeys.Length?openingKeys.Substring(opening)+loopKeys:loopKeys;
                    for(int offset=1;offset<row.Length;offset++){
                        char alt=opening<openingKeys.Length?row[offset]:row[(loopIndex+offset)%row.Length];
                        if((o.ActionRangeKnownMask&o.ActionsInRangeMask&ActionBit(alt))==0||!RangedKeyAllowed(alt,o,true))continue;
                        int skip=Math.Min(offset,Math.Max(0,openingKeys.Length-opening));opening+=skip;loopIndex+=offset-skip;
                        hunterIssued=hunterRetry=hunterRangeBlocked=false;nextSkill=now;
                        var change=Cmd(QuickAction.None,"猎人技能"+digit+"等待两秒，切换到技能行中射程内的"+alt+"。",0);change.Report=true;return change;
                    }
                }
                var pending=Cmd(QuickAction.None,"猎人复核后仍无可确认的替代技能，继续检查射程。",0);pending.Report=true;return pending;
            }
            if(!hunterRangeBlocked&&!HunterUsingMelee&&(digit=='5'||digit=='6'||digit=='3')&&!rangeKnown)
            {var wait=Cmd(QuickAction.None,"猎人技能"+digit+"射程暂不可读，等待插件刷新；未推进技能顺序。",0);if(now>=nextRangedReport){wait.Report=true;nextRangedReport=now+5000;}return wait;}
            bool approach=!hold&&(hunterRangeBlocked||rangeKnown&&(o.ActionsInRangeMask&bit)==0);
            if(approach&&!rangedMoving)nextFace=now;
            if(rangedMoving&&!approach){rangedMoving=false;return Cmd(QuickAction.RangedStop,"猎人当前技能已进入射程，停止接近再施放。",0);}
            if(!hold&&deferredCorpses.Count==0&&!hunterPetMelee&&now>=nextFace)
            {nextFace=now+1500;rangedMoving=approach;var face=Cmd(QuickAction.Face,approach?(hunterRangeBlocked?"收到游戏距离太远反馈，停止重复施法：":"")+"猎人技能"+digit+"距离不足，先F接近目标，保留当前技能等待进入射程。":"猎人：校正目标朝向后继续技能。",70);face.AllowApproach=approach;return face;}
            if(approach)return Cmd(QuickAction.None,"等待进入当前猎人技能的射程。",0);
            if(now<nextSkill)return Cmd(QuickAction.None,"等待猎人技能间隔。",0);
            if((o.RepeatKnownMask&o.RepeatingMask&bit)!=0)
            {if(HunterUsingMelee)hunterIndex++;else if(opening<openingKeys.Length)opening++;else loopIndex++;nextSkill=now+NextSkillInterval();return Cmd(QuickAction.None,"当前自动射击已开启，保留效果并继续下一按键。",0);}
            if(!RangedKeyAllowed(key,o,true))
            {var wait=Cmd(QuickAction.None,"猎人技能"+digit+"冷却中或暂不可用：等待就绪，保留当前技能顺序。",0);if(now>=nextRangedReport){wait.Report=true;nextRangedReport=now+3000;}return wait;}
            nextSkill=now+NextSkillInterval();var skill=Cmd(QuickAction.Skill,"猎人"+(HunterUsingMelee?"近战循环":"技能顺序")+"：按"+digit+"。",key);
            skill.CloseFallback=closeFallback;skill.HunterSkill=true;skill.HunterDefense=HunterUsingMelee;skill.HunterPetMelee=hunterPetMelee&&!hunterDefending;skill.HealthAtIssue=o.Health;skill.CastFailuresKnown=o.CastEventsKnown;skill.CastFailuresAtIssue=o.CastFailed;return skill;
        }
        static int ActionBit(ushort key){return key>=49&&key<=55?1<<(key-49):0;}
        int FirstRangedAction(FarmObservation o){foreach(char key in openingKeys+loopKeys){int bit=ActionBit(key);if((o.RangedActionsMask&bit)!=0)return bit;}return 0;}
        static bool CloseContact(FarmObservation o){return (o.MeleeActionsMask&o.ActionRangeKnownMask&o.ActionsInRangeMask)!=0;}
        static bool AttackingOwnPet(FarmObservation o){return o!=null&&o.TargetPetVictimKnown&&o.TargetTargetsPet&&o.TargetCombatKnown&&o.TargetInCombat;}
        static bool PetMeleeNeeded(FarmObservation o){return AttackingOwnPet(o)&&GrindRecoveryPolicy.CanAttack(o)&&!(o.TargetClaimKnown&&o.TargetClaimedByOther)&&(o.TooClose||(CloseContact(o)||HunterSecondInReach(o))&&(o.RangedActionsMask&o.ActionRangeKnownMask&~o.ActionsInRangeMask)!=0);}
        static bool HunterSecondInReach(FarmObservation o)
        {
            // Hunter defense uses slots 1 and 2 even when only auto-attack is classified as melee.
            return (o.RangedActionsMask&2)==0&&(o.ActionRangeKnownMask&o.ActionsInRangeMask&2)!=0;
        }
        static bool RangedKeyAllowed(ushort key,FarmObservation o,bool contact,bool inputStarted=false)
        {
            int bit=ActionBit(key);if(bit==0)return true;
            if((o.ActionRangeKnownMask&bit)!=0&&(o.ActionsInRangeMask&bit)==0)return false;
            if(!inputStarted&&(o.RepeatKnownMask&o.RepeatingMask&bit)!=0)return false;
            if((o.MeleeActionsMask&bit)!=0&&!contact&&!CloseContact(o))return false;
            return inputStarted||(o.KnownActionsMask&bit)==0||(o.UsableActionsMask&o.ReadyActionsMask&bit)!=0;
        }
        bool CanAcquire(FarmObservation o){return CanAcquire(o,attackHostile);}
        public static bool CanAcquire(FarmObservation o,bool includeHostile)
        {return GrindRecoveryPolicy.CanAttack(o)&&(o.InCombat&&(!o.TargetVictimKnown||o.TargetTargetsPlayer)||AttackingOwnPet(o)&&!(o.TargetClaimKnown&&o.TargetClaimedByOther)||(o.TargetReaction==4||includeHostile&&o.TargetReaction>=1&&o.TargetReaction<=3)&&!Contested(o));}
        public static bool Contested(FarmObservation o){return o!=null&&!(o.InCombat&&(!o.TargetVictimKnown||o.TargetTargetsPlayer))&&(o.TargetClaimKnown&&o.TargetClaimedByOther||o.TargetCombatKnown&&o.TargetInCombat&&(!o.TargetVictimKnown||!o.TargetTargetsPlayer)&&!AttackingOwnPet(o));}
        public bool ShouldAcquire(FarmObservation o,long now)
        {long until;return (servicePlan==null||!servicePlan.Forbidden(o))&&(route==null||!route.Plan.Forbidden(o))&&CanAcquire(o)&&(o.InCombat||!skippedTargets.TryGetValue(o.TargetToken,out until)||now>=until)&&(route==null||route.MayAcquire(o)||(hunterMode||rangedCombat)&&AttackingOwnPet(o)&&route.TargetAllowed(o));}
        public bool CanInspectCorpse(FarmObservation o)
        {return token==0&&!resting&&o!=null&&!o.InCombat&&!o.BagFull&&o.Health>=80&&(route==null||!route.Returning&&route.OnRoute(o));}
        QuickCommand AbandonChase(long now,string reason)
        {
            var expired=new List<uint>();foreach(var skip in skippedTargets)if(now>=skip.Value)expired.Add(skip.Key);foreach(uint key in expired)skippedTargets.Remove(key);
            if(token!=0)skippedTargets[token]=now+30000;
            if(skippedTargets.Count>64){uint oldest=0;long until=long.MaxValue;foreach(var skip in skippedTargets)if(skip.Value<until){oldest=skip.Key;until=skip.Value;}skippedTargets.Remove(oldest);}
            token=0;corpse=null;looted=false;escapePhase=0;escapeCombat=false;missingTarget=-1;nextScan=now;route.Resume();return Cmd(QuickAction.ReturnToRoute,reason,0);
        }
        QuickCommand ConfirmDeath(FarmObservation o,long now)
        {
            if(++deadFrames<2)return Cmd(QuickAction.None,"确认第二帧死亡证据。",0);
            if(!looted)
            {
                Kills++;lastKilled=token;corpseReselections=unconfirmedLosses=0;looted=true;lootUntil=now+1600;
                if(servicePlan!=null&&o.BagFull){token=0;looted=false;corpse=null;deadFrames=0;return Cmd(QuickAction.None,"背包已满，跳过拾取剥皮，继续前往商人。",0);}
                corpse=new QuickCorpse(token,skinning,o,now,false,lockedTargetName,route!=null?route.Plan.SkinWithInteract:servicePlan!=null&&servicePlan.SkinWithInteract,route!=null?route.Plan.NoChatCombat:servicePlan!=null&&servicePlan.NoChatCombat,route!=null?route.Plan.LastTargetKey:servicePlan!=null?servicePlan.LastTargetKey:"F8");creditedLoots=creditedSkins=0;
            }
            return AdvanceCorpse(o,now);
        }
        QuickCommand AdvanceCorpse(FarmObservation o,long now)
        {
            var c=corpse.Step(o,now,deferredCorpses.Count>0);Loots+=corpse.Loots-creditedLoots;Skins+=corpse.Skins-creditedSkins;creditedLoots=corpse.Loots;creditedSkins=corpse.Skins;
            if(corpse.Interrupted)
            {
                if(deferredCorpses.Count>=8)return Stop("待处理尸体超过8具，停止检查持续攻击来源。");
                deferredCorpses.Push(new DeferredCorpse{Token=token,Corpse=corpse,Loots=creditedLoots,Skins=creditedSkins});
                token=0;corpse=null;looted=false;nextScan=now;urgentDefenseScan=true;nextCorpseCancel=now+300;c.Report=true;
                if(!(o.Casting||o.Channeling)){urgentDefenseScan=false;if(!Attacker(o))return SelectAttacker(now);c.Action=QuickAction.None;c.Key=0;c.Reason="放弃本次拾取剥皮，优先处理攻击者；脱战后重新核验未完成尸体。";}
                if(o.Casting||o.Channeling){c.Action=QuickAction.InterruptSkin;c.Key=27;c.Reason="剥皮期间受到攻击：取消本次施法，先处理攻击者。";}
            }
            else if(corpse.Done){inspectedCorpses.Add(token);token=0;corpse=null;nextScan=now;if(route!=null)route.BeginNearbySearch(o,now);}
            c.RouteContext=route;return c;
        }
        public static bool HostilePlayerSelected(FarmObservation o)
        {
            return o!=null&&o.Fresh&&o.KnownCore&&o.ReadFailures==0&&!o.PlayerDead&&!o.PlayerGhost&&
                o.TargetExists&&o.TargetIdentityKnown&&o.TargetToken!=0&&o.AttackabilityKnown&&o.TargetIsPlayer&&
                o.TargetCanAttack&&o.TargetDeadKnown&&!o.TargetDead;
        }
        public static bool Matches(QuickCommand c,FarmObservation o)
        {return Matches(c,o,false);}
        public static bool MatchesChatCommand(QuickCommand c,FarmObservation o)
        {return c!=null&&(c.Action==QuickAction.CorpseSelect||c.Action==QuickAction.Reacquire||c.Action==QuickAction.Scan||c.Action==QuickAction.ReturnToRoute||c.Action==QuickAction.HunterRevivePet&&c.UsePetReviveChat)&&o!=null&&o.ChatOpenKnown&&Matches(c,o,true);}
        static bool Matches(QuickCommand c,FarmObservation o,bool ownedChat)
        {
            if(o==null||!o.Fresh||!o.KnownCore||o.ReadFailures!=0||o.PlayerDead||o.PlayerGhost)return false;
            if(o.PetTargetsPlayer)return false;
            if((c.Action==QuickAction.Face||c.Action==QuickAction.Skill||c.Action==QuickAction.CounterStep||c.Action==QuickAction.CounterTurn||c.Counterattack)
                &&(!GrindRecoveryPolicy.CanAttack(o)||c.Token!=o.TargetToken))return false;
            if(c.RouteContext!=null&&!c.RouteContext.CanOperate(o))return false;
            bool forbidden=c.RouteContext!=null&&c.RouteContext.Plan.Forbidden(o)&&!o.TargetDead;
            if(forbidden&&(c.Action==QuickAction.Skill||c.Action==QuickAction.Face||c.Action==QuickAction.Defensive||
                c.Action==QuickAction.CounterTurn||c.Action==QuickAction.CounterStep||c.Action==QuickAction.RouteProbe||c.Counterattack))return false;
            if(!ownedChat&&o.ChatOpenKnown&&o.ChatOpen)return false;
            if(c.FixedPostDeath)return o.Health>0&&o.Health<=100&&o.CastingKnown&&(c.InputStarted||!o.Casting&&!o.Channeling)&&(c.Action==QuickAction.HunterSummonPet?!o.InCombat&&(c.EarlyPet||o.Health==100):c.Action==QuickAction.HunterRevivePet||c.Action==QuickAction.HunterAspect);
            if(c.Action==QuickAction.HunterRevivePet||c.Action==QuickAction.HunterSummonPet)return (!o.InCombat||c.InputStarted)&&o.Health>0&&o.Health<=100&&o.CastingKnown&&(c.InputStarted||!o.Casting&&!o.Channeling&&o.PetStateKnown&&(c.Action==QuickAction.HunterRevivePet?(o.PetDead||c.PriorityPetRecovery&&!o.PetExists):!o.PetDead));
            if(c.Action==QuickAction.HunterAspect)return !o.InCombat&&o.Health==100&&o.CastingKnown&&!o.Casting&&!o.Channeling;
            if(c.HunterSkill)
            {
                if(o.RangeErrorActive&&!c.HunterDefense&&!c.InputStarted)return false;
                if(!c.HunterDefense&&o.TooClose&&!c.InputStarted)return false;
                if(c.HunterPetMelee&&!(c.CloseFallback?ValidCloseTarget(o):PetMeleeNeeded(o)))return false;
                if(c.HunterDefense&&!c.HunterPetMelee&&!o.InCombat)return false;
                if(!c.HunterDefense&&HealthDropped(o,c.HealthAtIssue))return false;
                if(!RangedKeyAllowed(c.Key,o,true,c.InputStarted))return false;
            }
            if(c.Action==QuickAction.StealthEnter||c.Action==QuickAction.StealthHold)return !o.InCombat;
            if(c.Action==QuickAction.StealthExit)return !o.InCombat&&o.Health==100;
            if(c.Action==QuickAction.Vanish)return o.InCombat&&o.Health>0&&o.Health<15&&o.PowerType==3;
            if(c.PetApproach){
                if(Reached(o)||o.TargetToken!=c.Token||(c.CorrectReach?!(CanCorrectReach(o)||c.CloseFallback&&ValidCloseTarget(o)):!PetGap(o))||o.Casting||o.Channeling||o.TargetIsPlayer)return false;
                if(c.RouteContext!=null&&o.TargetPositionKnown&&!c.RouteContext.Plan.WithinCombatArea(o.TargetX,o.TargetY))return false;
                return c.Action==QuickAction.CounterTurn||c.Action==QuickAction.Face||c.Action==QuickAction.CounterStep&&!o.FacingError;
            }
            if(c.Action==QuickAction.CounterStep)return Attacker(o)&&o.TargetToken==c.Token&&o.TargetPositionKnown&&!o.FacingError&&!o.Casting&&!o.Channeling;
            if(c.Action==QuickAction.CounterTurn)return Attacker(o)&&o.TargetToken==c.Token&&!o.Casting&&!o.Channeling;
            if(c.Counterattack&&!Attacker(o))return false;
            if(c.Action==QuickAction.Skill&&!c.Counterattack&&!c.HunterSkill&&!c.RangedSkill&&!c.MeleeConfirmed&&(!o.RangeKnown||!o.TargetInRange))return false;
            if(c.Action==QuickAction.Skill&&c.RangedSkill&&!RangedKeyAllowed(c.Key,o,c.MeleeConfirmed,c.InputStarted))return false;
            if(!o.InCombat&&Contested(o)&&(c.Action==QuickAction.Face||c.Action==QuickAction.Skill||c.Action==QuickAction.RouteProbe))return false;
            if(c.Action==QuickAction.InterruptSkin)return (c.PriorityPetRecovery?o.PetStateKnown&&o.PetDead&&o.CastingKnown:o.InCombat)&&(o.Casting||o.Channeling);
            if(c.RouteMovement)return forbidden?(!o.InCombat||c.PauseForward&&!o.Casting&&!o.Channeling):!o.InCombat&&!(CanAcquire(o,c.AttackHostile)&&c.RouteContext.MayAcquire(o)&&(c.IgnoredTargets==null||!c.IgnoredTargets.Contains(o.TargetToken)));
            if(c.Action==QuickAction.ReturnToRoute)return c.RouteContext!=null&&c.RouteContext.Returning&&!o.InCombat;
            if(c.Action==QuickAction.RouteProbe)return c.RouteContext!=null&&!c.RouteContext.Returning&&!o.InCombat&&CanAcquire(o,c.AttackHostile)&&o.TargetToken==c.Token&&!o.TargetPositionKnown;
            if(c.RouteContext!=null&&(c.Action==QuickAction.Face||c.Action==QuickAction.Skill)&&!c.RouteContext.TargetAllowed(o))return false;
            if(c.Action==QuickAction.Scan)return !c.PatrolScan||c.InputStarted||(!o.InCombat&&
                !(!forbidden&&CanAcquire(o,c.AttackHostile)&&c.RouteContext.MayAcquire(o)&&!c.IgnoredTargets.Contains(o.TargetToken)));
            if(c.Action==QuickAction.CorpseSelect)return !o.InCombat;
            if(c.Action==QuickAction.Reacquire)return !o.TargetExists||o.TargetIdentityKnown&&o.TargetToken==c.Token&&!o.TargetIsPlayer;
            if(!ownedChat&&o.ChatOpenKnown&&o.ChatOpen)return false;
            if(c.Action==QuickAction.Patrol)return !o.InCombat&&!CanAcquire(o,c.AttackHostile);
            if(c.Action==QuickAction.Turn)return !o.InCombat&&!CanAcquire(o,c.AttackHostile);
            if(c.Action==QuickAction.Food||c.Action==QuickAction.Drink)return !o.InCombat;
            if(!o.TargetExists||!o.TargetIdentityKnown||c.Token==0||o.TargetToken!=c.Token||o.TargetIsPlayer||!o.AttackabilityKnown||!o.TargetDeadKnown)return false;
            if(c.Riposte)return c.InputStarted?o.InCombat&&!o.TargetDead&&o.TargetCanAttack:RiposteReady(o);
            if(c.Action==QuickAction.CorpseApproach)return o.TargetDead&&!o.InCombat&&(o.LootKnown&&o.Lootable||o.SkinKnown&&o.Skinnable);
            if(c.Action==QuickAction.BackOff||c.Action==QuickAction.DetourTurn||c.Action==QuickAction.DetourForward)return (c.CombatRecovery?o.InCombat:!o.InCombat)&&!o.TargetDead&&o.TargetCanAttack;
            if(c.Action==QuickAction.Skin)return o.TargetDead&&!o.InCombat&&o.SkinKnown&&o.Skinnable&&(c.Key==70?o.InteractBindingKnown&&o.InteractBindingCorrect:o.SkinBindingKnown&&o.SkinBindingCorrect);
            return c.Action==QuickAction.Loot?o.TargetDead&&!o.InCombat&&(!c.RequireLootable||o.LootKnown&&o.Lootable):!o.TargetDead&&o.TargetCanAttack;
        }
    }
}
