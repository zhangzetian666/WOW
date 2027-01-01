using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    public sealed class QuickRoutePlan
    {
        internal bool IgnoreClosure;
        public int SchemaVersion=1;
        public RouteDocument Route=new RouteDocument();
        public NavigationCalibration Calibration=new NavigationCalibration();
        public double CorridorWidth=.005;
        public double CombatRadius=.02;
        public string OpeningKeys="242223",LoopKeys="2";
        public int SkillIntervalMs=750;public int SkillIntervalMaxMs=0;
        // Timed logout/rest/relogin: random online and offline ranges in hours (fishing-script design).
        // 0 means legacy: online 2 hours plus a pooled extra, offline 13/15/18 minutes.
        public double OnlineHoursMin=2,OnlineHoursMax=4,OfflineHoursMin=.2167,OfflineHoursMax=.30;
        // Clock-range random exit: pick one local time in [From,To] once per start.
        public bool ClockExitEnabled;public string ClockExitFrom="08:20",ClockExitTo="08:30";
        // Effective upper bound: 0 means "same as lower bound" (legacy fixed interval).
        internal int SkillIntervalMaxEffective{get{return SkillIntervalMaxMs<=0?SkillIntervalMs:SkillIntervalMaxMs;}}
        public string[] SkillRows;public bool OrderedPatrol;public bool RandomRoutes,TimedBreaks;public bool StayOfflineAfterLogout=true;public double RouteVariation=.0006;public int RandomRouteSeed=20261123;
        public bool PetFirst;public bool RevivePetAfterDeath;public bool RevivePetWithCommand;public string RevivePetKey="Q",SummonPetKey="E";
        public bool MaintainTrueshot;public string TrueshotKey="";public bool HunterMode;public bool UseRogueVanish=true;public bool RangedCombat;public bool AttackHostile;public string ForbiddenTargets="";public bool NoChatCombat=true;public bool SkinningEnabled;public bool SkinWithInteract;public string StartAttackKey="1",LastTargetKey="F8",StopAttackKey="F9";
        public int ManaBelowPercent=0,ManaResumePercent=80;
        public bool LowMana(FarmObservation o){return ManaBelowPercent>0&&o.PowerType==0&&o.Power>=0&&o.Power<ManaBelowPercent;}
        public int RestBelowPercent=80;public string DrinkKey="";
        public QuickVendorSettings Vendor=new QuickVendorSettings();
        public QuickVendorSettings Repair=new QuickVendorSettings();
        public bool Forbidden(FarmObservation o)
        {
            if(o==null||!o.TargetExists||o.TargetIsPlayer||String.IsNullOrWhiteSpace(ForbiddenTargets))return false;
            // A combat flag alone does not identify this mob as the attacker.
            bool attacksPlayer=o.InCombat&&o.TargetVictimKnown&&o.TargetTargetsPlayer;
            bool attacksPet=o.TargetCombatKnown&&o.TargetInCombat&&o.TargetPetVictimKnown&&o.TargetTargetsPet
                &&!(o.TargetClaimKnown&&o.TargetClaimedByOther);
            if((attacksPlayer||attacksPet)&&GrindRecoveryPolicy.CanAttack(o))return false;
            string name=(o.TargetName??"").Trim();
            foreach(string item in ForbiddenTargets.Split(new[]{'，',',',';','；','、','\r','\n'},StringSplitOptions.RemoveEmptyEntries))
                if(!String.IsNullOrWhiteSpace(item)&&(String.Equals(item.Trim(),name,StringComparison.OrdinalIgnoreCase)
                    ||o.NameHashKnown&&o.TargetNameHash!=0&&TargetCatalog.HashName(item.Trim())==o.TargetNameHash))return true;
            return false;
        }
        public void ValidateSkills(){if(MaintainTrueshot)QuickCombatHotkeys.Key(TrueshotKey,"强击光环");if(RevivePetAfterDeath){if(!RevivePetWithCommand)QuickCombatHotkeys.Key(RevivePetKey,"复活宠物");QuickCombatHotkeys.Key(SummonPetKey,"召唤宠物");}if(SkillRows!=null)new QuickSkillRows(SkillRows);if(!NavigationMath.InRange(RouteVariation,.0001,.002))throw new FormatException("随机路线偏移须为0.01至0.20坐标点。");if(NoChatCombat){var a=QuickCombatHotkeys.Key(StartAttackKey,"开始攻击");var b=QuickCombatHotkeys.Key(LastTargetKey,"选上一个目标");var c=QuickCombatHotkeys.Key(StopAttackKey,"停止攻击");if(a==b||a==c||b==c)throw new FormatException("开始攻击、上一个目标和停止攻击快捷键不能相同。");}QuickCombat.CleanKeys(OpeningKeys,true);QuickCombat.CleanKeys(LoopKeys,false);if(ManaBelowPercent<0||ManaBelowPercent>99||ManaResumePercent<=ManaBelowPercent||ManaResumePercent>100)throw new FormatException("蓝量恢复目标需高于触发值且不超过100%。");
            if(QuickCombat.ConfiguredKey(DrinkKey)==0&&ManaBelowPercent>0)throw new FormatException("请在恢复设置填写回蓝快捷键。");if(RestBelowPercent<30||RestBelowPercent>95)throw new FormatException("吃喝触发阈值须为30–95%。");if(SkillIntervalMs<100||SkillIntervalMs>5000)throw new FormatException("技能间隔下限须为0.10至5.00秒。");if(SkillIntervalMaxMs<0)throw new FormatException("技能间隔上限无效。");if(SkillIntervalMaxMs>0&&(SkillIntervalMaxMs<100||SkillIntervalMaxMs>5000))throw new FormatException("技能间隔上限须为0.10至5.00秒。");if(SkillIntervalMaxEffective<SkillIntervalMs)throw new FormatException("技能间隔上限不得小于下限。");ValidateBreakAndExit();}
        public void ValidateBreakAndExit()
        {
            foreach(double value in new[]{OnlineHoursMin,OnlineHoursMax,OfflineHoursMin,OfflineHoursMax})if(!Double.IsNaN(value)&&!Double.IsInfinity(value)&&value<0)throw new FormatException("定时休息时长不能为负。");
            if(OnlineHoursMin>0||OnlineHoursMax>0){if(!NavigationMath.InRange(OnlineHoursMin,.01,24)||!NavigationMath.InRange(OnlineHoursMax,OnlineHoursMin,24))throw new FormatException("在线时长范围须为0.01至24小时，上限不小于下限。");}
            if(OfflineHoursMin>0||OfflineHoursMax>0){if(!NavigationMath.InRange(OfflineHoursMin,.01,24)||!NavigationMath.InRange(OfflineHoursMax,OfflineHoursMin,24))throw new FormatException("离线时长范围须为0.01至24小时，上限不小于下限。");}
            if(ClockExitEnabled){int from,to;if(!QuickClockExit.TryParse(ClockExitFrom,out from)||!QuickClockExit.TryParse(ClockExitTo,out to))throw new FormatException("定时退出时间须为24小时制HH:mm，例如08:20（也支持8 20）。");if(from==to)throw new FormatException("定时退出的起止时间不能相同。");}
        }
        public void Validate(bool live)
        {
            if(SchemaVersion!=1||Route==null||Calibration==null)throw new FormatException("无效的巡航方案。");
            Route.Validate();Calibration.Validate();
            if(Vendor==null)throw new FormatException("商人设置无效。");Vendor.Validate();
            if(Repair==null)throw new FormatException("修理NPC设置无效。");Repair.Validate();
            if(live){if(Vendor.Enabled)Vendor.RequireRoute();if(Repair.Enabled)Repair.RequireRoute();}
            ValidateSkills();
            if(Route.RouteType!="farm"||!Route.Loop)throw new FormatException("请选择打怪用途的闭合循环路线。");
            if(!NavigationMath.InRange(CorridorWidth,.0005,.02))throw new FormatException("路线偏离范围必须为0.05至2个坐标点。");
            if(!NavigationMath.InRange(CombatRadius,CorridorWidth,.05))throw new FormatException("追怪范围必须不小于巡航偏离范围，且最多5个坐标点。");
            NavigationMath.Prepare(Route,Calibration,false,true,0);
            var first=Route.Points[0];var last=Route.Points[Route.Points.Count-1];
            if(Math.Abs(first.X-last.X)>1e-8||Math.Abs(first.Y-last.Y)>1e-8)throw new FormatException("最后一个点必须回到起点，例如A→B→C→D→A。可点击“闭合到起点”。");
            for(int i=0;i<Route.Points.Count;i++)
            {if(i>0&&NavigationMath.Distance(Route.Points[i].X-Route.Points[i-1].X,Route.Points[i].Y-Route.Points[i-1].Y,Calibration.AxisScale)<1e-8)throw new FormatException("相邻路点不能重复。");if(Route.Points[i].Tolerance>CorridorWidth/2)throw new FormatException("路点到达误差须小于路线偏离范围的一半。");if(Route.Points[i].WaitMilliseconds!=0||Route.Points[i].Action=="interact")throw new FormatException("打怪巡航路点不支持等待或商人交互动作。");}
            if(live&&!Calibration.Confirmed)throw new InvalidOperationException("请先核对本机地图与移动参数。");
        }
        public QuickRoutePlan Clone(){return new QuickRoutePlan{UseSecondCorpse=UseSecondCorpse,SecondCorpseRoute=SecondCorpseRoute==null?null:SecondCorpseRoute.Clone(),CorpseRoute=CorpseRoute==null?null:CorpseRoute.Clone(),SkillRows=SkillRows==null?null:(string[])SkillRows.Clone(),OrderedPatrol=OrderedPatrol,RandomRoutes=RandomRoutes,TimedBreaks=TimedBreaks,StayOfflineAfterLogout=StayOfflineAfterLogout,RouteVariation=RouteVariation,RandomRouteSeed=RandomRouteSeed,SchemaVersion=SchemaVersion,MaintainTrueshot=MaintainTrueshot,TrueshotKey=TrueshotKey,HunterMode=HunterMode,PetFirst=PetFirst,RevivePetAfterDeath=RevivePetAfterDeath,RevivePetWithCommand=RevivePetWithCommand,RevivePetKey=RevivePetKey,SummonPetKey=SummonPetKey,UseRogueVanish=UseRogueVanish,RangedCombat=RangedCombat,AttackHostile=AttackHostile,ForbiddenTargets=ForbiddenTargets,NoChatCombat=NoChatCombat,SkinningEnabled=SkinningEnabled,SkinWithInteract=SkinWithInteract,StartAttackKey=StartAttackKey,LastTargetKey=LastTargetKey,StopAttackKey=StopAttackKey,Route=Route.Clone(),Calibration=Calibration.Clone(),CorridorWidth=CorridorWidth,CombatRadius=CombatRadius,OpeningKeys=OpeningKeys,LoopKeys=LoopKeys,SkillIntervalMs=SkillIntervalMs,SkillIntervalMaxMs=SkillIntervalMaxMs,OnlineHoursMin=OnlineHoursMin,OnlineHoursMax=OnlineHoursMax,OfflineHoursMin=OfflineHoursMin,OfflineHoursMax=OfflineHoursMax,ClockExitEnabled=ClockExitEnabled,ClockExitFrom=ClockExitFrom,ClockExitTo=ClockExitTo,ManaBelowPercent=ManaBelowPercent,ManaResumePercent=ManaResumePercent,RestBelowPercent=RestBelowPercent,DrinkKey=DrinkKey,Vendor=Vendor.Clone(),Repair=Repair.Clone()};}
        public bool MapMatches(FarmObservation o){return o!=null&&MapIdentity.Matches(o.MapId,o.MapMode,o.Zone,Route.MapId,Route.MapMode,Route.Zone);}
        public double DistanceToRoute(double x,double y)
        {double px,py;int end;Project(x,y,out px,out py,out end);return NavigationMath.Distance(x-px,y-py,Calibration.AxisScale);}
        public bool Contains(double x,double y)
        {return NavigationMath.InRange(x,0,1)&&NavigationMath.InRange(y,0,1)&&DistanceToRoute(x,y)<=CorridorWidth;}
        public bool WithinCombatArea(double x,double y)
        {return NavigationMath.InRange(x,0,1)&&NavigationMath.InRange(y,0,1)&&DistanceToRoute(x,y)<=CombatRadius;}
        public void ProjectSegment(double x,double y,int end,out double px,out double py)
        {
            var a=Route.Points[end-1];var b=Route.Points[end];double s=Calibration.AxisScale,dx=(b.X-a.X)*s,dy=b.Y-a.Y,d=dx*dx+dy*dy;
            double t=d<=1e-20?0:Math.Max(0,Math.Min(1,((x-a.X)*s*dx+(y-a.Y)*dy)/d));px=a.X+(b.X-a.X)*t;py=a.Y+(b.Y-a.Y)*t;
        }
        public void Project(double x,double y,out double px,out double py,out int end)
        {
            px=py=Double.NaN;end=1;double best=Double.PositiveInfinity,scale=Calibration.AxisScale;
            for(int i=1;i<Route.Points.Count-(IgnoreClosure?1:0);i++)
            {
                var a=Route.Points[i-1];var b=Route.Points[i];double dx=(b.X-a.X)*scale,dy=b.Y-a.Y,d=dx*dx+dy*dy;
                double t=d<=1e-20?0:Math.Max(0,Math.Min(1,((x-a.X)*scale*dx+(y-a.Y)*dy)/d));
                double xx=a.X+(b.X-a.X)*t,yy=a.Y+(b.Y-a.Y)*t,dist=NavigationMath.Distance(x-xx,y-yy,scale);
                if(dist<best){best=dist;px=xx;py=yy;end=i;}
            }
        }
        public RouteDocument CorpseRoute,SecondCorpseRoute; public bool UseSecondCorpse;
        void ValidateCorpse()
        {
            if(UseSecondCorpse&&SecondCorpseRoute==null)throw new FormatException("请先录制第二条跑尸路线或取消勾选。");
            if(SecondCorpseRoute!=null){
                var second=SecondCorpseRoute;second.Validate();
                if(second.RouteType!="corpse_run"||!MapIdentity.Matches(second.MapId,second.MapMode,second.Zone,Route.MapId,Route.MapMode,Route.Zone))
                    throw new FormatException("第二条跑尸路线与巡航地图不匹配。");
            }
            if(CorpseRoute==null)return;
            var c=CorpseRoute;c.Validate();
            if(c.RouteType!="corpse_run"||!MapIdentity.Matches(c.MapId,c.MapMode,c.Zone,Route.MapId,Route.MapMode,Route.Zone))
                throw new FormatException("跑尸路线与巡航地图不匹配，请核对方案。");
        }
        public static int SavePortable(string path,QuickRoutePlan plan,string corpsePath)
        {
            var copy=plan.Clone();
            if(File.Exists(corpsePath))copy.CorpseRoute=RouteStore.Load(corpsePath);
            Save(path,copy);
            return copy.CorpseRoute==null?0:copy.CorpseRoute.Points.Count;
        }
        public static void Save(string path,QuickRoutePlan plan)
        {plan.Validate(false);plan.ValidateCorpse();var p=plan.Clone();p.Calibration.Confirmed=false;RouteFiles.Save(path,new JavaScriptSerializer().Serialize(p));}
        public static QuickRoutePlan Load(string path)
        {return Load(path,false);}
        public static void SaveRecording(string path,QuickRoutePlan plan)
        {ValidateRecording(plan);var copy=plan.Clone();copy.Calibration.Confirmed=false;RouteFiles.Save(path,new JavaScriptSerializer().Serialize(copy));}
        public static QuickRoutePlan LoadRecording(string path){return Load(path,true);}
        public static QuickRoutePlan Import(string path)
        {
            var root=RouteJson.Object(RouteFiles.Load(path));
            if(root.ContainsKey("Route"))return Load(path,true);
            if(!root.ContainsKey("schema_version"))throw new FormatException("不支持的JSON：请选择打怪路线、巡航方案或录点草稿。");
            var r=RouteStore.Load(path);if(r.RouteType!="farm")throw new FormatException("请选择打怪路线；跑尸和商人路线不能作为巡航路线导入。");
            r.Loop=true;foreach(var w in r.Points){w.Tolerance=.001;w.WaitMilliseconds=0;w.Action="wait";}
            var a=r.Points[0];var z=r.Points[r.Points.Count-1];if(a.X!=z.X||a.Y!=z.Y){if(r.Points.Count>=4999)throw new FormatException("路线点过多，无法补上闭合起点。");r.Points.Add(a.Clone());}
            var p=new QuickRoutePlan{RandomRoutes=true,TimedBreaks=true,Route=r,Calibration=new NavigationCalibration{MapId=r.MapId,MapMode=r.MapMode,Zone=r.Zone,AxisScale=1.5,TurnRadiansPerSecond=5.85,ForwardUnitsPerSecond=.008}};p.Validate(false);return p;
        }
        static void ValidateRecording(QuickRoutePlan p)
        {
            if(p==null||p.SchemaVersion!=1||p.Route==null||p.Calibration==null||p.Route.Points==null||p.Route.Points.Count>4999)throw new FormatException("录点草稿无效。");
            p.Calibration.Validate();RouteChecks.Label(p.Route.RouteId,"route_id");RouteChecks.Label(p.Route.Name,"name");RouteChecks.Binding(p.Route.MapId,p.Route.MapMode,p.Route.Zone);
            p.ValidateSkills();
            if(p.Vendor==null)throw new FormatException("商人设置无效。");p.Vendor.Validate();
            if(p.Repair==null)throw new FormatException("修理NPC设置无效。");p.Repair.Validate();
            if(!NavigationMath.InRange(p.CombatRadius,p.CorridorWidth,.05))throw new FormatException("录点草稿追怪范围无效。");
            if(p.Route.SchemaVersion!=1||p.Route.RouteType!="farm"||!p.Route.Loop||p.Route.MapId!=p.Calibration.MapId||p.Route.MapMode!=p.Calibration.MapMode||p.Route.Zone!=p.Calibration.Zone||!NavigationMath.InRange(p.CorridorWidth,.0005,.02))throw new FormatException("录点草稿地图或范围无效。");
            for(int i=0;i<p.Route.Points.Count;i++)
            {var w=p.Route.Points[i];if(w==null||!NavigationMath.InRange(w.X,0,1)||!NavigationMath.InRange(w.Y,0,1)||!NavigationMath.InRange(w.Tolerance,.0001,.02)||w.Tolerance>p.CorridorWidth/2||w.WaitMilliseconds!=0||w.Action!="wait")throw new FormatException("录点草稿坐标无效。");if(i>0&&w.X==p.Route.Points[i-1].X&&w.Y==p.Route.Points[i-1].Y)throw new FormatException("请移动到下一个位置后再保存巡航点。");}
        }
        static QuickRoutePlan Load(string path,bool recording)
        {
            var root=RouteJson.Object(RouteFiles.Load(path));RouteJson.Keys(root,"SchemaVersion,Route,Calibration,CorridorWidth,CombatRadius,OpeningKeys,LoopKeys,SkillIntervalMs,SkillIntervalMaxMs,OnlineHoursMin,OnlineHoursMax,OfflineHoursMin,OfflineHoursMax,ClockExitEnabled,ClockExitFrom,ClockExitTo,RestBelowPercent,ManaBelowPercent,ManaResumePercent,DrinkKey,CorpseRoute,SecondCorpseRoute,UseSecondCorpse,Vendor,Repair,MaintainTrueshot,TrueshotKey,HunterMode,PetFirst,RevivePetAfterDeath,RevivePetWithCommand,RevivePetKey,SummonPetKey,UseRogueVanish,RangedCombat,AttackHostile,ForbiddenTargets,NoChatCombat,SkinningEnabled,SkinWithInteract,StartAttackKey,LastTargetKey,StopAttackKey,SkillRows,OrderedPatrol,RandomRoutes,TimedBreaks,StayOfflineAfterLogout,RouteVariation,RandomRouteSeed","CombatRadius,OpeningKeys,LoopKeys,SkillIntervalMs,SkillIntervalMaxMs,OnlineHoursMin,OnlineHoursMax,OfflineHoursMin,OfflineHoursMax,ClockExitEnabled,ClockExitFrom,ClockExitTo,RestBelowPercent,ManaBelowPercent,ManaResumePercent,DrinkKey,CorpseRoute,SecondCorpseRoute,UseSecondCorpse,Vendor,Repair,MaintainTrueshot,TrueshotKey,HunterMode,PetFirst,RevivePetAfterDeath,RevivePetWithCommand,RevivePetKey,SummonPetKey,UseRogueVanish,RangedCombat,AttackHostile,ForbiddenTargets,NoChatCombat,SkinningEnabled,SkinWithInteract,StartAttackKey,LastTargetKey,StopAttackKey,SkillRows,OrderedPatrol,RandomRoutes,TimedBreaks,StayOfflineAfterLogout,RouteVariation,RandomRouteSeed");
            foreach(string field in new[]{"Vendor","Repair"})if(root.ContainsKey(field)){var s=RouteJson.Object(root[field]);RouteJson.Keys(s,"Enabled,X,Y,Name,Points,RouteComplete","Points,RouteComplete");if(s.ContainsKey("Points")){var ps=s["Points"] as System.Collections.Generic.List<object>;if(ps==null)throw new FormatException("NPC路线列表无效。");foreach(var point in ps)RouteJson.Keys(RouteJson.Object(point),"X,Y,Tolerance,WaitMilliseconds,Action",null);}}
            var r=RouteJson.Object(root["Route"]);RouteJson.Keys(r,"SchemaVersion,RouteId,Name,RouteType,Zone,MapId,MapMode,AllowReverse,Loop,Points",null);
            var c=RouteJson.Object(root["Calibration"]);RouteJson.Keys(c,"AxisScale,FacingSign,FacingOffset,TurnRadiansPerSecond,ForwardUnitsPerSecond,Confirmed,MapId,MapMode,Zone",null);
            var points=r["Points"] as System.Collections.Generic.List<object>;if(points==null)throw new FormatException("缺少路点列表。");foreach(var point in points)RouteJson.Keys(RouteJson.Object(point),"X,Y,Tolerance,WaitMilliseconds,Action",null);
            var plan=new JavaScriptSerializer().Deserialize<QuickRoutePlan>(File.ReadAllText(path,Encoding.UTF8));
            if(plan==null)throw new FormatException("巡航方案为空。");if(!root.ContainsKey("SkinWithInteract"))plan.SkinWithInteract=false;if(!root.ContainsKey("RandomRoutes"))plan.RandomRoutes=true;if(!root.ContainsKey("TimedBreaks"))plan.TimedBreaks=true;if(recording)ValidateRecording(plan);else plan.Validate(false);plan.ValidateCorpse();plan.Calibration.Confirmed=false;return plan;
        }
    }

    public sealed class QuickRouteFollower
    {
        public QuickRoutePlan Plan {get;private set;}
        public int ChosenRoute {get{return 0;}}public int RouteRevision {get;private set;}
        public int TargetIndex {get;private set;}public int Laps {get;private set;}
        readonly QuickShuffleBag waypointBag;
        public double TargetX {get;private set;}
        public double TargetY {get;private set;}
        public int Hop {get;private set;}
        int Count {get{return Plan.Route.Points.Count-1;}}
        int previous=-1,blocked=-1;
        long blockedUntil;
        bool retreating;
        double Edge(int i)
        {
            var a=Plan.Route.Points[i];var b=Plan.Route.Points[i+1];
            return NavigationMath.Distance(b.X-a.X,b.Y-a.Y,Plan.Calibration.AxisScale);
        }
        double Cost(int from,int goal,int direction)
        {
            double distance=0;
            if(direction<0&&!Plan.Route.AllowReverse)return double.PositiveInfinity;
            for(int i=from;i!=goal;i=(i+direction+Count)%Count){
                int edge=direction>0?i:(i+Count-1)%Count;
                if((edge==Count-1&&Plan.IgnoreClosure)||((edge==blocked||Count==2&&blocked>=0)&&last<blockedUntil))
                    return double.PositiveInfinity;
                distance+=Edge(edge);
            }
            return distance;
        }
        void Aim(int node)
        {
            Hop=node;var w=Plan.Route.Points[node];TargetX=w.X;TargetY=w.Y;
        }
        void SetTarget(int index)
        {
            TargetIndex=index;previous=-1;retreating=false;Aim(index%Count);
        }
        void NextHop(int from)
        {
            int goal=TargetIndex%Count;
            double forward=Cost(from,goal,1),reverse=Cost(from,goal,-1);
            if(double.IsInfinity(Math.Min(forward,reverse))){
                // The blocked edge splits an open trail. Keep patrolling the reachable side.
                double best=0;
                for(int i=0;i<Count;i++){
                    double d=Math.Min(Cost(from,i,1),Cost(from,i,-1));
                    if(!double.IsInfinity(d)&&d>best){best=d;goal=i;}
                }
                if(best==0){retreating=true;Aim(from);return;}
                TargetIndex=goal==0?Count:goal;
                forward=Cost(from,goal,1);reverse=Cost(from,goal,-1);
            }
            previous=from;
            Aim((from+(forward<=reverse?1:-1)+Count)%Count);
        }
        int draws;
        bool correcting,farLeg;
        void AdvanceTarget(FarmObservation o)
        {
            if(Plan.OrderedPatrol){
                int arrived=Hop;
                if(arrived==0){Laps++;RouteRevision++;}
                SetTarget(arrived+1);
                previous=arrived;
                return;
            }
            int refills=waypointBag.Refills;
            farLeg=++draws%3==0;
            int next=waypointBag.Next(i=>{
                var p=Plan.Route.Points[i];
                return NavigationMath.Distance(p.X-o.X,p.Y-o.Y,Plan.Calibration.AxisScale);
            },farLeg);
            if(waypointBag.Refills>refills){Laps++;RouteRevision++;}
            TargetIndex=next;if(next%Count!=Hop)NextHop(Hop);
        }
        public bool Returning {get;private set;}
        public bool Joining {get;private set;}
        public bool SearchingNearby {get;private set;}
        bool resumePatrol,legActive;
        double legX,legY;
        bool InTransit(FarmObservation o)
        {
            if(!legActive||Returning||suspended||o.InCombat)return false;
            double s=Plan.Calibration.AxisScale,dx=(TargetX-legX)*s,dy=TargetY-legY;
            double x=(o.X-legX)*s,y=o.Y-legY;
            double t=Math.Max(0,Math.Min(1,(x*dx+y*dy)/Math.Max(1e-12,dx*dx+dy*dy)));
            return Math.Sqrt((x-t*dx)*(x-t*dx)+(y-t*dy)*(y-t*dy))<=Plan.CorridorWidth;
        }
        double nearbyX,nearbyY;long nearbyUntil=-1;
        RouteDocument serviceReturn;int serviceReturnIndex;
        public bool ReturningFromService {get{return serviceReturn!=null;}}
        double returnX,returnY,progressX,progressY,defenseRadius;long last=-1,progressAt=-1,targetAt=-1;int sequence=-1;bool suspended;
        int escapePhase,escapeAttempts;double escapeFacing;long escapeDeadline;
        public QuickRouteFollower(QuickRoutePlan plan,FarmObservation start,bool directPatrol=false)
        {
            plan.Validate(true);Plan=plan.Clone();RouteRevision=1;
            double longest=0;
            for(int i=0;i<Count-1;i++)longest=Math.Max(longest,Edge(i));
            Plan.IgnoreClosure=!Plan.OrderedPatrol&&Count>2&&Edge(Count-1)>1.5*longest;
            // Interior waypoints are indices 1..Count-1 (the last equals the closed start).
            // 最近走过的 3 个路点不参与随机挑选，避免在刚去过的点之间原地打转。
            waypointBag=new QuickShuffleBag(1,Plan.Route.Points.Count-1,3);
            if(start==null||!start.Fresh||!start.KnownCore||start.ReadFailures!=0||!Plan.MapMatches(start))throw new InvalidOperationException("角色地图状态与路线不匹配。");
            nearbyX=start.X;nearbyY=start.Y;SearchingNearby=true;
            if(start.PlayerDead||start.PlayerGhost){returnX=Plan.Route.Points[0].X;returnY=Plan.Route.Points[0].Y;SetTarget(1);Returning=true;return;}
            if(!NavigationMath.InRange(start.X,0,1)||!NavigationMath.InRange(start.Y,0,1))throw new InvalidOperationException("当前角色位置不可读。");
            serviceReturn=directPatrol?null:QuickServicePaths.StartReturn(Plan,start);
            if(serviceReturn!=null){serviceReturnIndex=1;returnX=serviceReturn.Points[1].X;returnY=serviceReturn.Points[1].Y;TargetIndex=1;Returning=Joining=true;SearchingNearby=false;return;}
            if(!Plan.Contains(start.X,start.Y))
            {
                int nearest=0;double distance=Double.PositiveInfinity;
                for(int i=0;i<Plan.Route.Points.Count-1;i++){var w=Plan.Route.Points[i];double d=NavigationMath.Distance(start.X-w.X,start.Y-w.Y,Plan.Calibration.AxisScale);if(d<distance){distance=d;nearest=i;}}
                returnX=Plan.Route.Points[nearest].X;returnY=Plan.Route.Points[nearest].Y;TargetIndex=nearest+1;Returning=Joining=true;return;
            }
            int end;Plan.Project(start.X,start.Y,out returnX,out returnY,out end);
            TargetIndex=end;Returning=NavigationMath.Distance(start.X-returnX,start.Y-returnY,Plan.Calibration.AxisScale)>Tolerance;
            SetTarget(TargetIndex);
        }
        double Tolerance {get{return Math.Min(.001,Plan.CorridorWidth/3);}}
        public bool OnRoute(FarmObservation o){return o!=null&&Plan.MapMatches(o)&&Plan.Contains(o.X,o.Y);}
        bool InNearbyArea(FarmObservation o){return o!=null&&Plan.MapMatches(o)&&NavigationMath.InRange(o.X,0,1)&&NavigationMath.InRange(o.Y,0,1)&&NavigationMath.Distance(o.X-nearbyX,o.Y-nearbyY,Plan.Calibration.AxisScale)<=Plan.CombatRadius;}
        public double PursuitDistance(FarmObservation o){double d=Plan.DistanceToRoute(o.X,o.Y);return SearchingNearby||suspended?Math.Min(d,NavigationMath.Distance(o.X-nearbyX,o.Y-nearbyY,Plan.Calibration.AxisScale)):d;}
        public void FinishService(FarmObservation o,long now)
        {
            // Discard the approach inferred at startup, including when a saved NPC trip took precedence.
            serviceReturn=null;serviceReturnIndex=0;legActive=false;escapeAttempts=0;
            JoinNearest(o);BeginNearbySearch(o,now);
        }
        public void BeginNearbySearch(FarmObservation o,long now){if(ReturningFromService)return;resumePatrol=!Joining;nearbyX=o.X;nearbyY=o.Y;SearchingNearby=true;nearbyUntil=now+2500;}
        public void TickNearbySearch(FarmObservation o,long now,bool idle)
        {
            if(ReturningFromService)return;
            if(idle&&!o.InCombat&&!CanOperate(o)&&Plan.MapMatches(o)&&NavigationMath.InRange(o.X,0,1)&&NavigationMath.InRange(o.Y,0,1))RecoverLeg(o);
            if(!SearchingNearby||!idle||o.InCombat)return;
            if(nearbyUntil<0)nearbyUntil=now+2500;
            if(now<nearbyUntil)return;
            SearchingNearby=false;
            if((resumePatrol||legActive)&&(OnRoute(o)||InTransit(o))&&!Joining&&(!legActive||!suspended)){resumePatrol=false;legActive=true;legX=o.X;legY=o.Y;suspended=Returning=false;progressAt=targetAt=-1;return;}
            RecoverLeg(o);
        }
        void RecoverLeg(FarmObservation o)
        {
            if(!legActive||Joining||ReturningFromService){if(!Joining)JoinNearest(o);return;}
            double s=Plan.Calibration.AxisScale,dx=(TargetX-legX)*s,dy=TargetY-legY;
            double t=Math.Max(0,Math.Min(1,((o.X-legX)*s*dx+(o.Y-legY)*dy)/Math.Max(1e-12,dx*dx+dy*dy)));
            returnX=legX+t*(TargetX-legX);returnY=legY+t*dy;
            correcting=Joining=Returning=true;suspended=false;escapePhase=0;progressAt=-1;
        }
        void JoinNearest(FarmObservation o)
        {
            int nearest=0;double distance=Double.PositiveInfinity;
            for(int i=0;i<Plan.Route.Points.Count-1;i++){var w=Plan.Route.Points[i];double d=NavigationMath.Distance(o.X-w.X,o.Y-w.Y,Plan.Calibration.AxisScale);if(d<distance){distance=d;nearest=i;}}
            returnX=Plan.Route.Points[nearest].X;returnY=Plan.Route.Points[nearest].Y;TargetIndex=nearest+1;Returning=Joining=true;suspended=false;progressAt=targetAt=-1;escapePhase=0;
        }
        public bool TryRejoin(FarmObservation o)
        {
            if(o==null||!o.Fresh||!o.KnownCore||o.ReadFailures!=0||o.PlayerDead||o.PlayerGhost||o.InCombat||!Plan.MapMatches(o)||!NavigationMath.InRange(o.X,0,1)||!NavigationMath.InRange(o.Y,0,1)||!NavigationMath.Finite(o.Facing)||ReturningFromService)return false;
            SearchingNearby=false;
            resumePatrol=false;RecoverLeg(o);return true;
        }
        public bool InCombatArea(FarmObservation o){return o!=null&&Plan.MapMatches(o)&&Plan.WithinCombatArea(o.X,o.Y);}
        public void ObserveCombat(FarmObservation o)
        {if(o!=null&&o.InCombat&&Plan.MapMatches(o)&&NavigationMath.InRange(o.X,0,1)&&NavigationMath.InRange(o.Y,0,1)){double d=Plan.DistanceToRoute(o.X,o.Y);if(d<=.1)defenseRadius=Math.Max(defenseRadius,d+.002);}}
        public bool CanOperate(FarmObservation o)
        {return o!=null&&Plan.MapMatches(o)&&NavigationMath.InRange(o.X,0,1)&&NavigationMath.InRange(o.Y,0,1)&&(Joining||InTransit(o)||InNearbyArea(o)&&(SearchingNearby||suspended)||o.InCombat&&Plan.DistanceToRoute(o.X,o.Y)<=.1||InCombatArea(o)&&(OnRoute(o)||Returning||suspended)|| (Returning||suspended)&&Plan.DistanceToRoute(o.X,o.Y)<=defenseRadius);}
        public bool TargetAllowed(FarmObservation o)
        {return o!=null&&Plan.MapMatches(o)&&(o.InCombat&&CanOperate(o)||(InCombatArea(o)||InNearbyArea(o)&&(SearchingNearby||suspended))&&(!o.TargetPositionKnown||Plan.WithinCombatArea(o.TargetX,o.TargetY)||NavigationMath.Distance(o.TargetX-nearbyX,o.TargetY-nearbyY,Plan.Calibration.AxisScale)<=Plan.CombatRadius));}
        public bool ScanOnReturn(FarmObservation o)
        {
            return Returning&&!ReturningFromService&&!suspended&&!correcting
                &&InCombatArea(o)&&Plan.DistanceToRoute(o.X,o.Y)<Plan.CombatRadius-.001
                &&NavigationMath.Distance(o.X-returnX,o.Y-returnY,Plan.Calibration.AxisScale)>Tolerance;
        }
        public bool MayAcquire(FarmObservation o)
        {return TargetAllowed(o)&&(o.InCombat||!ReturningFromService&&(SearchingNearby||(OnRoute(o)||InTransit(o))&&!Returning&&!suspended||ScanOnReturn(o)&&(!o.TargetPositionKnown||Plan.WithinCombatArea(o.TargetX,o.TargetY))));}
        public void Interrupt(FarmObservation o)
        {
            escapePhase=0;if(!suspended){if(!Returning){
                if(previous>=0)Plan.ProjectSegment(o.X,o.Y,((previous+1)%Count==Hop?previous:Hop)+1,out returnX,out returnY);
                else {int end;Plan.Project(o.X,o.Y,out returnX,out returnY,out end);}
            }suspended=true;}
        }
        public void Resume(){if(suspended){Returning=true;suspended=false;progressAt=targetAt=-1;}}
        public QuickCommand Step(FarmObservation o,long now)
        {
            if(now<0||now<last)return C(QuickAction.Stop,"路线时钟异常。",0,0);last=now;
            if(!o.Fresh||!o.KnownCore||o.ReadFailures!=0||!Plan.MapMatches(o)||!NavigationMath.Finite(o.Facing))return C(QuickAction.Stop,"路线位置或地图状态不可验证。",0,0);
            if(!CanOperate(o))return C(QuickAction.Stop,"角色超出巡航或追怪返回范围，已停止。",0,0);
            if(sequence==o.Sequence)return C(QuickAction.None,"等待路线位置更新。",0,0);sequence=o.Sequence;
            if(suspended)Resume();
            if(!legActive&&!Returning){if(NavigationMath.Distance(o.X-Plan.Route.Points[TargetIndex-1].X,o.Y-Plan.Route.Points[TargetIndex-1].Y,Plan.Calibration.AxisScale)<=Tolerance)previous=TargetIndex-1;legActive=true;legX=o.X;legY=o.Y;}
            if(targetAt<0)targetAt=now;if(now-targetAt>120000)return C(QuickAction.Stop,"两分钟未到达下一个路点，请检查路线与移动标定。",0,0);
            if(progressAt<0){progressAt=now;progressX=o.X;progressY=o.Y;}
            if(NavigationMath.Distance(o.X-progressX,o.Y-progressY,Plan.Calibration.AxisScale)>.0002){progressAt=now;progressX=o.X;progressY=o.Y;}
            if(escapePhase==1){escapePhase=2;escapeFacing=o.Facing;escapeDeadline=now+3000;var mouse=C(QuickAction.DetourTurn,"巡航脱困：按住鼠标右键换视角及角色方向。",(ushort)(escapeAttempts%2==1?39:37),0);mouse.MouseTurn=true;return mouse;}
            if(escapePhase==2){if(!MouseLookInput.TurnObserved(escapeFacing,o.Facing))return now<escapeDeadline?C(QuickAction.None,"等待确认实际转向后再试走。",0,0):C(QuickAction.Stop,"脱困没有观察到角色转向，停止检查右键控制。",0,0);escapePhase=0;progressAt=now;return C(QuickAction.DetourForward,"巡航脱困：已确认换方向，短距离试走后继续原路线。",QuickMovement.Forward,650);}
            if(now-progressAt>2500){if(++escapeAttempts>3&&previous>=0&&Plan.Route.AllowReverse&&!Returning&&!retreating){
                    blocked=(previous+1)%Count==Hop?previous:Hop;
                    blockedUntil=now+180000;retreating=true;Aim(previous);
                    progressAt=targetAt=now;escapeAttempts=0;
                    return C(QuickAction.None,"路段受阻，退回路点"+(previous+1)+"，三分钟内避开该路段。",0,0);
                }
                if(escapeAttempts>3)return C(QuickAction.Stop,"三次换向仍受阻，停止检查障碍或增加绕行路点。",0,0);escapePhase=1;progressAt=now;return C(QuickAction.BackOff,"前进无实际位移：先后退，再右键换方向绕开障碍。",83,250);}
            double tx=Returning?returnX:TargetX,ty=Returning?returnY:TargetY;
            double tolerance=ReturningFromService?serviceReturn.Points[serviceReturnIndex].Tolerance:Returning?Tolerance:Math.Max(Plan.Route.Points[Hop].Tolerance,.0004);
            if(NavigationMath.Distance(tx-o.X,ty-o.Y,Plan.Calibration.AxisScale)<=tolerance)
            {
                progressAt=targetAt=now;escapeAttempts=0;
                if(ReturningFromService)
                {
                    serviceReturnIndex++;
                    if(serviceReturnIndex<serviceReturn.Points.Count){returnX=serviceReturn.Points[serviceReturnIndex].X;returnY=serviceReturn.Points[serviceReturnIndex].Y;return C(QuickAction.None,"沿录制NPC路线逆序返回打怪区域。",0,0);}
                    serviceReturn=null;JoinNearest(o);
                    return C(QuickAction.None,"已沿NPC路线返回起点，接入打怪巡航。",0,0);
                }
                if(!Returning&&!retreating&&Hop==TargetIndex%Count)waypointBag.NoteRecent(TargetIndex);
                else if(Joining&&!correcting)waypointBag.NoteRecent(TargetIndex==1?Plan.Route.Points.Count-1:TargetIndex-1);
                if(Returning){bool entering=Joining&&!correcting;Returning=Joining=false;defenseRadius=0;if(entering){
                    int entry=TargetIndex-1;
                    if(TargetIndex==Count&&Plan.IgnoreClosure)SetTarget(Count-1);
                    else {SetTarget(TargetIndex);previous=entry;}
                }correcting=false;}
                else if(retreating){
                    retreating=false;NextHop(Hop);
                    if(retreating)return C(QuickAction.None,"受阻路段暂无替代路线，等待冷却后重试。",0,0);
                }
                else if(Hop!=TargetIndex%Count)NextHop(Hop);
                else AdvanceTarget(o);
                legActive=true;legX=o.X;legY=o.Y;
                tx=TargetX;ty=TargetY;
            }
            var calibration=Plan.Calibration;
            double bearing=Math.Atan2((tx-o.X)*calibration.AxisScale,-(ty-o.Y));
            double facing=NavigationMath.Normalize(calibration.FacingSign*o.Facing+calibration.FacingOffset),delta=NavigationMath.Normalize(bearing-facing);
            string label=(ReturningFromService?"沿录制NPC路线原路返回":correcting?"纠偏后继续路点"+(TargetIndex+1):Joining?"前往最近巡航点接入路线":Returning?"返回打怪前的路线位置":(Plan.OrderedPatrol?"顺序":farLeg?"远区":"近区")+"巡航目标"+(TargetIndex%Count+1)+"，当前经过路点"+(Hop+1))+"，已完成"+Laps+"圈。";
            if(Math.Abs(delta)>.12){var turn=C(QuickAction.Turn,label,(ushort)(delta>0?39:37),Math.Max(40,Math.Min(120,(int)(Math.Abs(delta)/calibration.TurnRadiansPerSecond*1000))));turn.PauseForward=ReturningFromService||Math.Abs(delta)>.7||NavigationMath.Distance(tx-o.X,ty-o.Y,calibration.AxisScale)<.003&&Math.Abs(delta)>.2;return turn;}
            if(ReturningFromService){var forward=C(QuickAction.Patrol,label,QuickMovement.Forward,Math.Max(60,Math.Min(3000,(int)((NavigationMath.Distance(tx-o.X,ty-o.Y,calibration.AxisScale)-tolerance*.5)/calibration.ForwardUnitsPerSecond*1000))));forward.PauseForward=true;return forward;}
            return C(QuickAction.Patrol,label,QuickMovement.Forward,1000);
        }
        QuickCommand C(QuickAction a,string text,ushort key,int hold){return new QuickCommand{Action=a,Reason=text,Key=key,Hold=hold,RouteMovement=true,RouteContext=this};}
    }
}
