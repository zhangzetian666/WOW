using System;
using System.IO;
namespace WoWProbe
{
    public sealed partial class FishingClientRuntime
    {
        FishingMailCheckpoint mail;Navigator mailNavigation;int mailDetourPhase,mailNavigationWait=60;double mailDetourFacing;
        string MailPath{get{return Path.Combine(directory,"fishing-mail-checkpoint.json");}}
        void PrepareMailRoute(){if(mail.RecoveryNavigation)return;FishingMailRecoveryRoute.Prepare(mail,settings.Fishing.Calibration);mail.Save(MailPath);Report("邮箱已切换跑尸导航：逐点确认、按距离计算按键；取消自定义长按和随机间隔。");}
        void ResumeMail(){if(!File.Exists(MailPath))return;mail=FishingMailCheckpoint.Load(MailPath);if(FishingMailRecoveryRoute.Changed(mail,settings.Mail)){File.Copy(MailPath,MailPath+".previous-route",true);mail=FishingMailCheckpoint.Create(settings.Mail,point);mail.Save(MailPath);Report("邮箱录制路线已更换：旧断点已备份，改从新路线第1点开始。");}FishingMailRecoveryRoute.RefreshDelivery(mail,settings.Mail);mail.Save(MailPath);Report("邮箱本轮设置：收件人="+mail.Settings.Recipient+"；指定物品="+mail.Settings.Items.Replace("\r"," ").Replace("\n","、"));mail.Settings.Validate(true,settings.Fishing.Calibration);point=mail.ReturnPoint;travel=null;PrepareMailRoute();Report("恢复邮箱任务："+mail.Phase+"，后续路点"+(mail.Index+1)+"；目标坐标以当前录制路线为准。");}
        void StartMail(){CancelSession("游戏反馈包满，开始邮箱路线。");bagPeek.Clear();activity.BagClosed(clock.ElapsedMilliseconds);mail=FishingMailCheckpoint.Create(settings.Mail,point);PrepareMailRoute();mailNavigation=null;travel=null;}
        void MailMove(ushort key,int hold){host.RecordedRoutePulse(key,hold);mailNavigationWait=80;}
        void TickMail(OperationObservation o,long now)
        {
            mailNavigationWait=60;var f=o.Farm;if(f.Casting||f.Channeling||f.InCombat)return;
            if(mail.Phase=="Mail"){
                var facing=FishingArrivalFacing.Next(f,new FishingPoint{Facing=mail.Settings.Facing},settings.Fishing.Calibration,settings.Fishing.Movement);
                if(facing.Action!=FishingAction.None){MailMove(facing.Key,facing.HoldMilliseconds);return;}
                host.MailItems(mail.Settings,directory);bagFailure.Handled();mail.Phase="Back";mail.Index=0;mail.Save(MailPath);mailNavigation=null;return;
            }
            if(mailNavigation==null){mailNavigation=QuickServicePaths.RecordedNavigator(mail.Route,settings.Fishing.Calibration,mail.Phase=="Back",mail.Index,NavigationPurpose.VendorReturn);mailNavigation.AdaptForwardSpeed=true;mailNavigation.ForwardPulseLimit=600;}
            // Match QuickRecovery: back, turn, verify heading, short forward.
            if(mailDetourPhase!=0){if(mailDetourPhase==1)mailDetourFacing=f.Facing;else if(!MouseLookInput.TurnObserved(mailDetourFacing,f.Facing))throw new InvalidOperationException("邮箱脱困未确认朝向变化，保留路线进度。");MailMove(mailDetourPhase==1?settings.Fishing.Movement.TurnRight:settings.Fishing.Movement.Forward,350);mailDetourPhase=mailDetourPhase==1?2:0;return;}
            var c=mailNavigation.Step(new NavigationSample{Fresh=f.Fresh,KnownCore=f.KnownCore,ReadFailures=f.ReadFailures,Sequence=f.Sequence,MapId=f.MapId,MapMode=f.MapMode,Zone=f.Zone,X=f.X,Y=f.Y,Facing=f.Facing,Dead=f.PlayerDead,Ghost=f.PlayerGhost,Combat=f.InCombat},now);
            if(mail.Index!=mailNavigation.TargetIndex){mail.Index=mailNavigation.TargetIndex;mail.Save(MailPath);}
            if(c.Action==NavigationAction.Stop)throw new InvalidOperationException("邮箱路线："+c.Reason);
            if(c.Action==NavigationAction.Completed){if(mail.Phase=="Go"){mail.Phase="Mail";mail.Index=0;mail.Save(MailPath);mailNavigation=null;}else{RouteFiles.Save(ReturnBaitPath,"8");point=mail.ReturnPoint;mail=null;mailNavigation=null;File.Delete(MailPath);BeginTravel(f,picker.Segment);}return;}
            if(c.Action==NavigationAction.Jump||c.Action==NavigationAction.StrafeLeft){mailDetourPhase=1;Report("邮箱受阻：按跑尸规则后退、转向后试走。");MailMove(settings.Fishing.Movement.Backward,250);return;}
            if(c.Action!=NavigationAction.None){Report("邮箱"+(mail.Phase=="Go"?"去程":"返程")+"：路点"+(c.TargetIndex+1)+"，"+c.Reason);MailMove(settings.Fishing.Movement.For(c.Action),c.HoldMilliseconds);}
        }
    }
    public static class FishingMailRecoveryRoute
    {
        public static void RefreshDelivery(FishingMailCheckpoint cp,FishingMailSettings current){cp.Settings.Items=current.Items;cp.Settings.Recipient=current.Recipient;cp.Settings.HoverRegion=current.HoverRegion;cp.Settings.InteractKey=current.InteractKey;}
        public static bool Changed(FishingMailCheckpoint cp,FishingMailSettings current){return current.Route!=null&&cp.Settings.Route.Fingerprint()!=current.Route.Fingerprint();}
        public static void Prepare(FishingMailCheckpoint cp,NavigationCalibration cal)
        {
            var original=cp.Settings.Route;bool complete=cp.Index>=cp.Route.Points.Count;int sourceIndex=0;
            if(!complete&&cp.Phase!="Mail"){
                var target=cp.Route.Points[cp.Phase=="Back"?cp.Route.Points.Count-1-cp.Index:cp.Index];double best=Double.MaxValue;
                for(int i=0;i<original.Points.Count;i++){var p=original.Points[i];double d=NavigationMath.Distance(target.X-p.X,target.Y-p.Y,cal.AxisScale);if(d<best){best=d;sourceIndex=i;}}
            }
            var route=QuickServicePaths.StraightSegments(new QuickRoutePlan{Route=original,Calibration=cal},original);var mapping=new System.Collections.Generic.List<int>();int at=0;
            foreach(var p in route.Points){while(at<original.Points.Count-1&&(Math.Abs(original.Points[at].X-p.X)>1e-10||Math.Abs(original.Points[at].Y-p.Y)>1e-10))at++;mapping.Add(at);}
            var reduced=new FishingMailReducedRoute{Route=route,OriginalIndices=mapping};cp.Index=cp.Phase=="Mail"?0:complete?route.Points.Count:reduced.MapProgress(cp.Phase=="Back"?original.Points.Count-1-sourceIndex:sourceIndex,original.Points.Count,cp.Phase=="Back");cp.Route=route;cp.RecoveryNavigation=true;
        }
    }
}
