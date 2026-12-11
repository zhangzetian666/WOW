using System;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    public sealed class FishingFlightSettings
    {
        public bool Enabled;
        public string Outbound="奥伯丁，黑海岸",Inbound="月光林地";
        public RouteDocument HomeRoute;
        public NavigationCalibration HomeCalibration,MailCalibration;
        public FishingRegion HomeNpc,MailNpc;
        public double HomeFacing,MailFacing;
        public void Validate(FishingMailSettings mail)
        {
            if(!Enabled)return;
            if(HomeRoute==null||HomeCalibration==null||MailCalibration==null||mail.Route==null)throw new FormatException("请录制钓点至飞行NPC路线、目的地飞行点至邮箱路线。");
            HomeRoute.Validate();mail.Route.Validate();HomeCalibration.Validate();MailCalibration.Validate();
            if(!Matches(HomeRoute,HomeCalibration)||!Matches(mail.Route,MailCalibration))throw new FormatException("飞行两端路线与各自地图标定不匹配。");
            if(HomeRoute.MapId==mail.Route.MapId)throw new FormatException("飞行邮寄需要两个不同地图。");
            if(HomeNpc==null||!HomeNpc.Valid||MailNpc==null||!MailNpc.Valid)throw new FormatException("请打开两端飞行地图并保存NPC点击位置。");
            if(String.IsNullOrWhiteSpace(Outbound)||String.IsNullOrWhiteSpace(Inbound))throw new FormatException("请填写去程、回程航点完整名称。");
            var delivery=new FishingMailSettings{Enabled=true,Recipient=mail.Recipient,Items=mail.Items,InteractKey=mail.InteractKey,Route=mail.Route,Facing=mail.Facing};delivery.Validate(true,MailCalibration);
            if(!NavigationMath.InRange(HomeFacing,0,Math.PI*2)||!NavigationMath.InRange(MailFacing,0,Math.PI*2))throw new FormatException("飞行NPC朝向无效。");
        }
        static bool Matches(RouteDocument r,NavigationCalibration c){return MapIdentity.Matches(r.MapId,r.MapMode,r.Zone,c.MapId,c.MapMode,c.Zone);}
    }
    public sealed class FishingFlightFrame
    {
        public static uint NameHash(string name){return TargetCatalog.HashName((name??"").Replace("，",",").Replace(" ","").Replace("\t","").Replace("\r","").Replace("\n","").Replace("\v","").Replace("\f",""));}
        public int Sequence,State,Count,Page;public bool Open,Reachable;public uint Name,Hover;public Rectangle Node;public double NpcX,NpcY;
        static int W(byte[] b,int i){return b[i]+256*b[i+1];}static uint U(byte[] b,int i){return (uint)W(b,i)|((uint)W(b,i+2)<<16);}
        public static FishingFlightFrame Decode(byte[] b,Size size)
        {
            if(b==null||b.Length!=128||b[0]!=87||b[1]!=84||b[2]!=49||b[3]!=1)throw new InvalidOperationException("飞行反馈未加载，请更新配套插件后 /reload。");
            int a=0,c=0;for(int i=0;i<126;i++){a=(a+b[i])%255;c=(c+a)%255;}if(a!=b[126]||c!=b[127]||b[6]>2)throw new InvalidOperationException("飞行反馈校验失败。");
            return new FishingFlightFrame{Sequence=W(b,4),State=b[6],Open=b[7]==1,Count=W(b,8),Page=W(b,10),Name=U(b,12),Hover=U(b,18),Reachable=b[16]==1,NpcX=W(b,24)/65535.0,NpcY=W(b,26)/65535.0,Node=b[17]==1?new Rectangle((int)(W(b,28)*size.Width/65535.0),(int)(W(b,30)*size.Height/65535.0),(int)(W(b,32)*size.Width/65535.0),(int)(W(b,34)*size.Height/65535.0)):Rectangle.Empty};
        }
        public FishingRegion NpcRegion(){if(!Open||NpcX<=0||NpcY<=0)throw new InvalidOperationException("请用鼠标点击飞行管理员打开航线图，再保存。");return new FishingRegion{X=Math.Max(0,Math.Min(.985,NpcX-.0075)),Y=Math.Max(0,Math.Min(.985,NpcY-.0075)),Width=.015,Height=.015};}
    }
    public static partial class GrindCli
    {
        internal static FishingFlightFrame FishingFlight()
        {
            if(!located)throw new InvalidOperationException("尚未定位插件反馈。");
            var area=new Rectangle(firstCenter.X-cell/2,firstCenter.Y-cell/2+56*cell,32*cell,12*cell);
            if(!client.Contains(area))throw new InvalidOperationException("飞行反馈面板超出游戏窗口。");
            using(var bitmap=Native.Capture(area))return FishingFlightFrame.Decode(PixelCodec.Decode(bitmap,cell/2,cell/2,cell),Native.ClientBounds(target).Size);
        }
    }
    public interface IFishingFlightHost
    {
        bool Foreground{get;} bool ModifiersReleased{get;}
        void CheckCancelled(); bool TryReturnFocus(bool enabled,int seconds); void Idle(int ms);
        OperationObservation Read(); FishingFlightFrame FlightRead(); void MenuKey(ushort key);
        void FlightMove(ushort key,int hold,NavigationCalibration calibration);
        void FlightNpc(FishingRegion region,NavigationCalibration calibration);
        void FlightClick(Rectangle rect,NavigationCalibration calibration,uint name);
        void MailItems(FishingMailSettings settings,string directory);
    }
    public sealed partial class FishingNativeHost:IFishingFlightHost
    {
        public FishingFlightFrame FlightRead(){Destination();return GrindCli.FishingFlight();}
        public void FlightMove(ushort key,int hold,NavigationCalibration calibration)
        {Destination();TimedPulse(Guard(o=>!o.Farm.Casting&&!o.Farm.Channeling&&FlightRead().State==1,false,calibration),key,hold);}
        public void FlightNpc(FishingRegion r,NavigationCalibration cal)
        {
            var b=Native.ClientBounds(Window);FlightClick(new Rectangle((int)(r.X*b.Width),(int)(r.Y*b.Height),(int)(r.Width*b.Width),(int)(r.Height*b.Height)),cal,0);
        }
        public void FlightClick(Rectangle r,NavigationCalibration cal,uint name)
        {
            Destination();var o=Read();var f=o.Farm;var flight=FlightRead();
            if(!o.Fresh||!f.KnownCore||!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,cal.MapId,cal.MapMode,cal.Zone)||f.InCombat||f.PlayerDead||f.PlayerGhost||f.ChatOpen||flight.State!=1||!o.CursorKnown||!o.CursorEmpty)throw new InvalidOperationException("飞行点击条件改变，未点击。");
            var bounds=Native.ClientBounds(Window);if(r.Width<2||r.Height<2||!new Rectangle(Point.Empty,bounds.Size).Contains(r))throw new InvalidOperationException("未读到航点按钮位置，未盲点。");
            Native.MoveMouse(new Point(bounds.X+r.X+r.Width/2,bounds.Y+r.Y+r.Height/2));
            if(name!=0){long end=clock()+Math.Max(5000,flight.Count*700);bool matched=false;while(clock()<end){var v=FlightRead();if(v.Open&&v.Reachable&&v.Name==name&&v.Hover==name&&v.Node==r){matched=true;break;}Idle(80);}if(!matched)throw new InvalidOperationException("航点悬停名称未核对成功，未点击。");}
            Destination();var current=Read();if(!current.Fresh||!current.Farm.KnownCore||current.Farm.PlayerDead||current.Farm.PlayerGhost||current.Farm.InCombat||current.Farm.ChatOpen||!current.CursorKnown||!current.CursorEmpty||FlightRead().State!=1||!MapIdentity.Matches(current.Farm.MapId,current.Farm.MapMode,current.Farm.Zone,cal.MapId,cal.MapMode,cal.Zone))throw new InvalidOperationException("点击前角色状态改变，未点击航点。");if(bounds!=Native.ClientBounds(Window)||Backend.IsKeyAlreadyDown(1)||Backend.IsKeyAlreadyDown(2))throw new InvalidOperationException("窗口或鼠标状态变化，未点击。");
            int hold=Timing.Tap();Backend.Plan(1,hold);try{Mouse(false,false);WaitMenuHold(hold);}finally{Mouse(false,true);}Idle(150);
        }
    }
    public sealed class FishingFlightCheckpoint
    {
        public string Phase="GoHome",Fingerprint;public int Index;public bool Clicked,SeenFlying;public FishingPoint ReturnPoint;
        public void Save(string path){RouteFiles.Save(path,new JavaScriptSerializer().Serialize(this));}
        public static FishingFlightCheckpoint Load(string path){var c=new JavaScriptSerializer().Deserialize<FishingFlightCheckpoint>(File.ReadAllText(path));if(c==null||c.ReturnPoint==null||c.Index<0||Array.IndexOf(new[]{"GoHome","Outbound","GoMail","Mail","BackNpc","Inbound","BackHome","Done"},c.Phase)<0)throw new FormatException("飞行邮寄任务断点无效。");return c;}
    }
    public sealed class FishingFlightRunner
    {
        readonly IFishingFlightHost host;readonly FishingClientSettings settings;readonly Action<string> report;readonly string path,directory;readonly Func<long> clock;
        FishingFlightCheckpoint cp;Navigator nav;long lastStatus=-100000,lastSequenceAt;int lastSequence=-1;long landedAt=-1,clickAt=-1;int detour;double detourFacing;
        public FishingFlightRunner(IFishingFlightHost host,FishingClientSettings settings,string directory,Action<string> report,Func<long> clock){this.host=host;this.settings=settings;this.directory=directory;this.report=report;this.clock=clock;path=Path.Combine(directory,"fishing-flight-checkpoint.json");}
        public static string Fingerprint(FishingClientSettings s){return s.Flight.HomeRoute.Fingerprint()+"|"+s.Mail.Route.Fingerprint()+"|"+s.Flight.Outbound+"|"+s.Flight.Inbound;}
        void Advance(string phase){cp.Phase=phase;cp.Index=0;cp.Clicked=cp.SeenFlying=false;cp.Save(path);nav=null;landedAt=clickAt=-1;report("飞行邮寄阶段："+phase);}
        public FishingPoint Run(FishingPoint returnPoint,bool freshTest=false)
        {
            settings.Flight.Validate(settings.Mail);
            if(freshTest){
                var state=host.FlightRead();var o=host.Read();var f=o.Farm;
                if(state.State!=1||!o.Fresh||!f.Fresh||!f.KnownCore||f.PlayerDead||f.PlayerGhost||f.InCombat)throw new InvalidOperationException("重新测试需确认角色已落地、存活且脱战；旧断点保留。");
                var h=settings.Flight.HomeCalibration;var m=settings.Flight.MailCalibration;
                if(!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,h.MapId,h.MapMode,h.Zone)&&!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,m.MapId,m.MapMode,m.Zone))throw new InvalidOperationException("当前不在飞行邮寄两端地图，旧断点保留。");
                if(File.Exists(path))File.Copy(path,path+".before-manual-test",true);
                report("立即测试：按最新保存路线建立新任务；旧路线进度归档，邮箱未发送附件仍核对处理。");
            }
            bool resume=!freshTest&&File.Exists(path);cp=resume?FishingFlightCheckpoint.Load(path):new FishingFlightCheckpoint{ReturnPoint=returnPoint,Fingerprint=Fingerprint(settings)};
            if(!resume){var f=host.Read().Farm;var c=settings.Flight.MailCalibration;if(MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,c.MapId,c.MapMode,c.Zone)){cp.Phase="GoMail";report("当前已在邮寄地图，本轮先去邮箱，再飞回钓鱼地图。");}}
            if(cp.Fingerprint!=Fingerprint(settings))throw new InvalidOperationException("飞行邮寄任务路线已改变，请先恢复原路线完成任务；旧断点保留。");cp.Save(path);
            while(cp.Phase!="Done"){
                host.CheckCancelled();if(!host.Foreground){host.TryReturnFocus(settings.AutoRetry&&settings.ReturnFocusWhenIdle,settings.RetrySeconds);host.Idle(200);continue;}if(!host.ModifiersReleased){host.Idle(100);continue;}
                var t=host.FlightRead();if(t.Sequence!=lastSequence){lastSequence=t.Sequence;lastSequenceAt=clock();}else if(clock()-lastSequenceAt>2500)throw new InvalidOperationException("飞行反馈过期，保留当前任务等待重试。");
                if(t.State==0)throw new InvalidOperationException("飞行状态未知，保留任务，禁止移动或重复起飞。");
                bool flightPhase=cp.Phase=="Outbound"||cp.Phase=="Inbound";
                if(t.State==2){if(!flightPhase)throw new InvalidOperationException("当前正在飞行但任务处于地面阶段，保留任务等待核对。");if(!cp.SeenFlying){cp.SeenFlying=true;cp.Save(path);report("已确认起飞；等待落地，期间不发送地面按键。");}landedAt=-1;if(clock()-lastStatus>30000){report("飞行邮寄：仍在航线上，等待实际落地。");lastStatus=clock();}host.Idle(200);continue;}
                var o=host.Read();var f=o.Farm;if(!o.Fresh||!f.Fresh||!f.KnownCore||f.ReadFailures!=0||f.PlayerDead||f.PlayerGhost||f.InCombat||f.ChatOpen)throw new InvalidOperationException("飞行邮寄等待有效、存活、脱战且聊天关闭的角色状态。");
                if(flightPhase){Flight(t,f);host.Idle(100);continue;}
                bool home=cp.Phase=="GoHome"||cp.Phase=="BackHome";var cal=home?settings.Flight.HomeCalibration:settings.Flight.MailCalibration;
                if(!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,cal.MapId,cal.MapMode,cal.Zone))throw new InvalidOperationException("当前地图与飞行邮寄地面阶段不匹配，未跨图移动。");
                if(cp.Phase=="Mail"){if(Align(f,settings.Mail.Facing,cal))continue;host.MailItems(settings.Mail,directory);Advance("BackNpc");continue;}
                var route=home?settings.Flight.HomeRoute:settings.Mail.Route;bool reverse=cp.Phase=="BackHome"||cp.Phase=="BackNpc";
                if(nav==null){nav=QuickServicePaths.RecordedNavigator(route,cal,reverse,cp.Index,NavigationPurpose.VendorReturn);nav.AdaptForwardSpeed=true;nav.ForwardPulseLimit=3000;}
                if(t.Open){host.MenuKey(27);host.Idle(100);continue;}
                if(detour!=0){if(detour==1){detourFacing=f.Facing;Move(settings.Fishing.Movement.TurnRight,350,cal);detour=2;}else{if(!MouseLookInput.TurnObserved(detourFacing,f.Facing))throw new InvalidOperationException("飞行路线脱困未确认朝向变化。");Move(settings.Fishing.Movement.Forward,350,cal);detour=0;}continue;}
                var c=nav.Step(new NavigationSample{Fresh=f.Fresh,KnownCore=f.KnownCore,ReadFailures=f.ReadFailures,Sequence=f.Sequence,MapId=f.MapId,MapMode=f.MapMode,Zone=f.Zone,X=f.X,Y=f.Y,Facing=f.Facing},clock());
                if(cp.Index!=nav.TargetIndex){cp.Index=nav.TargetIndex;cp.Save(path);}
                if(c.Action==NavigationAction.Stop)throw new InvalidOperationException("飞行邮寄路线："+c.Reason);
                if(c.Action==NavigationAction.Completed){Advance(cp.Phase=="GoHome"?"Outbound":cp.Phase=="GoMail"?"Mail":cp.Phase=="BackNpc"?"Inbound":"Done");continue;}
                if(c.Action==NavigationAction.Jump||c.Action==NavigationAction.StrafeLeft){Move(settings.Fishing.Movement.Backward,250,cal);detour=1;continue;}
                if(c.Action!=NavigationAction.None){report("飞行邮寄 "+cp.Phase+" 路点"+(c.TargetIndex+1)+"："+c.Reason);Move(settings.Fishing.Movement.For(c.Action),c.HoldMilliseconds,cal);}else host.Idle(40+QuickRandom.Next(41));
            }
            RouteFiles.Save(Path.Combine(directory,"fishing-mail-return-bait.pending"),"8");File.Delete(path);report("飞行邮寄往返完成，返回保存的钓点继续钓鱼。");return cp.ReturnPoint;
        }
        void Move(ushort key,int hold,NavigationCalibration cal){int low=Math.Max(1,(int)(hold*.9));int varied=low+QuickRandom.Next(Math.Max(1,hold-low+1));host.FlightMove(key,varied,cal);host.Idle(40+QuickRandom.Next(61));}
        bool Align(FarmObservation f,double facing,NavigationCalibration cal){var c=FishingArrivalFacing.Next(f,new FishingPoint{Facing=facing},cal,settings.Fishing.Movement);if(c.Action==FishingAction.None)return false;Move(c.Key,c.HoldMilliseconds,cal);return true;}
        void Flight(FishingFlightFrame t,FarmObservation f)
        {
            bool outbound=cp.Phase=="Outbound";var source=outbound?settings.Flight.HomeCalibration:settings.Flight.MailCalibration;var destination=outbound?settings.Flight.MailCalibration:settings.Flight.HomeCalibration;
            if(MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,destination.MapId,destination.MapMode,destination.Zone)){
                if(!cp.Clicked&&!cp.SeenFlying)throw new InvalidOperationException("未记录起飞且地图已改变，保留任务等待核对。");
                var route=outbound?settings.Mail.Route:settings.Flight.HomeRoute;var p=route.Points[outbound?0:route.Points.Count-1];
                if(NavigationMath.Distance(f.X-p.X,f.Y-p.Y,destination.AxisScale)>.015)throw new InvalidOperationException("落地点距离录制路线入口过远，请补录连接路段。");
                if(landedAt<0)landedAt=clock();if(clock()-landedAt>=1500)Advance(outbound?"GoMail":"BackHome");return;
            }
            landedAt=-1;if(!MapIdentity.Matches(f.MapId,f.MapMode,f.Zone,source.MapId,source.MapMode,source.Zone))throw new InvalidOperationException("飞行结束但未到预期地图，保留任务不移动。");
            if(cp.Clicked){if(clickAt<0)clickAt=clock();if(clock()-clickAt<15000)return;if(t.Open&&!cp.SeenFlying){cp.Clicked=false;cp.Save(path);clickAt=-1;report("尚未起飞且航线图仍打开，重新核对航点。");}else throw new InvalidOperationException("起飞结果未确认，保留任务，不重复点击航点。");return;}
            if(!t.Open){if(Align(f,outbound?settings.Flight.HomeFacing:settings.Flight.MailFacing,source))return;host.FlightNpc(outbound?settings.Flight.HomeNpc:settings.Flight.MailNpc,source);host.Idle(700);return;}
            string name=outbound?settings.Flight.Outbound:settings.Flight.Inbound;uint hash=FishingFlightFrame.NameHash(name);
            if(t.Name!=hash){if(clock()-lastStatus>10000){report("等待航线分页反馈中的目的地："+name+"；当前"+t.Page+"/"+t.Count);lastStatus=clock();}return;}if(!t.Reachable)throw new InvalidOperationException("航点尚不可达："+name);
            cp.Clicked=true;cp.Save(path);clickAt=clock();host.FlightClick(t.Node,source,hash);report("已核对航点并发送点击："+name+"；等待实际起飞。");
        }
    }
}
