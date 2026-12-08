using System;
using System.IO;
namespace WoWProbe
{
    public sealed partial class FishingClientRuntime
    {
        FishingMailCheckpoint mail;Navigator mailNavigation;bool mailBlocked,mailFinishingReturn;int mailDetours;
        string MailPath{get{return Path.Combine(directory,"fishing-mail-checkpoint.json");}}
        void ReduceMailRoute()
        {
            if(mail.RouteReduced)return;int before=mail.Route.Points.Count;var reduced=FishingMailRouteReduction.Reduce(mail.Route,settings.Fishing.Calibration.AxisScale);
            mail.Index=mail.Phase=="Mail"?0:reduced.MapProgress(mail.Index,before,mail.Phase=="Back");mail.Route=reduced.Route;mail.RouteReduced=true;mail.Save(MailPath);
            Report("邮箱路线精简："+before+" → "+mail.Route.Points.Count+"点；保留转角、端点及后续行进进度。");
        }
        void ResumeMail()
        {
            if(!File.Exists(MailPath))return;mail=FishingMailCheckpoint.Load(MailPath);mail.Settings.Validate(true,settings.Fishing.Calibration);point=mail.ReturnPoint;travel=null;
            ReduceMailRoute();Report("恢复邮箱任务："+mail.Phase+"，后续路点"+(mail.Index+1)+"。");
        }
        void StartMail()
        {CancelSession("游戏反馈包满，开始邮箱路线。");bagPeek.Clear();activity.BagClosed(clock.ElapsedMilliseconds);mail=FishingMailCheckpoint.Create(settings.Mail,point);mail.Save(MailPath);ReduceMailRoute();mailNavigation=null;travel=null;}
        void TickMail(OperationObservation o,long now)
        {
            if(o.Farm.Casting||o.Farm.Channeling||o.Farm.InCombat){Report("邮箱任务等待脱战及读条结束。");return;}
            if(mail.Phase=="Mail")
            {
                double delta=NavigationMath.Normalize(mail.Settings.Facing-o.Farm.Facing);
                if(Math.Abs(delta)>.06){host.Idle(host.Timing.Draw(settings.Mail.PressDelay));host.Pulse(delta*settings.Fishing.Calibration.FacingSign>0?settings.Fishing.Movement.TurnRight:settings.Fishing.Movement.TurnLeft,FishingMailMotion.TurnHold(delta,settings.Fishing.Calibration.TurnRadiansPerSecond),null,current=>Math.Abs(NavigationMath.Normalize(mail.Settings.Facing-current.Facing))<=.06);return;}
                host.MailItems(mail.Settings,directory);bagFailure.Handled();mail.Phase="Back";mail.Index=0;mail.Save(MailPath);mailNavigation=null;return;
            }
            if(mailNavigation==null)mailNavigation=new Navigator(mail.Route,settings.Fishing.Calibration,mail.Phase=="Back",false,mail.Index,NavigationPurpose.VendorReturn,Int64.MaxValue){ForwardPulseLimit=3000,PassThroughWaypoints=true};
            if(mailBlocked){mailBlocked=false;if(++mailDetours>3)throw new InvalidOperationException("邮箱路线连续受阻，保留当前位置与后续路点，请检查障碍。");Report("邮箱路线坐标持续不变，后退并调整方向，重新接近当前路点。");host.Pulse(settings.Fishing.Movement.Backward,300);host.Pulse(mailDetours%2==1?settings.Fishing.Movement.TurnLeft:settings.Fishing.Movement.TurnRight,250);host.Pulse(mailDetours%2==1?settings.Fishing.Movement.StrafeLeft:settings.Fishing.Movement.StrafeRight,350);return;}
            var f=o.Farm;var command=mailNavigation.Step(new NavigationSample{Fresh=f.Fresh,KnownCore=f.KnownCore,ReadFailures=f.ReadFailures,Sequence=f.Sequence,MapId=f.MapId,MapMode=f.MapMode,Zone=f.Zone,X=f.X,Y=f.Y,Facing=f.Facing,Dead=f.PlayerDead,Ghost=f.PlayerGhost,Combat=f.InCombat},now);
            if(mail.Index!=mailNavigation.TargetIndex){mail.Index=mailNavigation.TargetIndex;mail.Save(MailPath);}
            if(command.Action==NavigationAction.Stop)throw new InvalidOperationException("邮箱路线："+command.Reason);
            if(command.Action==NavigationAction.Completed)
            {
                if(mail.Phase=="Go"){mail.Phase="Mail";mail.Index=0;mail.Save(MailPath);mailNavigation=null;Report("到达邮箱路线终点，核对朝向后打开邮箱。");}
                else{point=mail.ReturnPoint;mail=null;mailNavigation=null;mailFinishingReturn=true;File.Delete(MailPath);BeginTravel(f,picker.Segment);Report("邮箱原路返回完成，回到原钓点并恢复面水朝向后续钓。");}return;
            }
            if(command.Action==NavigationAction.Forward)
            {
                var probe=new FishingMailMotion();probe.Stuck(f,now,settings.Fishing.Calibration.AxisScale);
                Report("邮箱"+(mail.Phase=="Go"?"去程":"返程")+"：连续前进，路点"+(mailNavigation.TargetIndex+1)+"；途中核对坐标、转弯及障碍。");
                int hold=host.Timing.Draw(settings.Mail.CruiseHold),delay=host.Timing.Draw(settings.Mail.PressDelay);
                Report("邮箱前进计划：按住="+(hold/1000.0).ToString("F3")+"秒，按下前等待="+(delay/1000.0).ToString("F3")+"秒；遇转弯/到点/受阻提前释放。");host.Idle(delay);
                host.MailCruise(settings.Fishing.Movement.Forward,hold,current=>{
                    var c=mailNavigation.Step(new NavigationSample{Fresh=current.Fresh,KnownCore=current.KnownCore,ReadFailures=current.ReadFailures,Sequence=current.Sequence,MapId=current.MapId,MapMode=current.MapMode,Zone=current.Zone,X=current.X,Y=current.Y,Facing=current.Facing,Dead=current.PlayerDead,Ghost=current.PlayerGhost,Combat=current.InCombat},clock.ElapsedMilliseconds);
                    if(c.Action==NavigationAction.Jump||c.Action==NavigationAction.StrafeLeft)mailBlocked=true;
                    if(c.Action!=NavigationAction.Forward&&c.Action!=NavigationAction.None)return true;
                    if(probe.Stuck(current,clock.ElapsedMilliseconds,settings.Fishing.Calibration.AxisScale)){mailBlocked=true;return true;}
                    if(mailNavigation.Completed)return true;
                    var target=mailNavigation.WorkingRoute.Points[mailNavigation.TargetIndex];
                    // Stop at the final mailbox/fishing end; ordinary recorded points are passed without key-up.
                    return FishingMailMotion.NeedsTurn(current,target,settings.Fishing.Calibration)||mailNavigation.TargetIndex==mailNavigation.WorkingRoute.Points.Count-1&&NavigationMath.Distance(current.X-target.X,current.Y-target.Y,settings.Fishing.Calibration.AxisScale)<=target.Tolerance;
                });
                if(mail.Index!=mailNavigation.TargetIndex){mail.Index=mailNavigation.TargetIndex;mail.Save(MailPath);mailDetours=0;}
            }
            else if(command.Action!=NavigationAction.None){Report("邮箱路线："+command.Reason);host.Pulse(settings.Fishing.Movement.For(command.Action),command.HoldMilliseconds,x=>!x.Farm.Casting&&!x.Farm.Channeling);}
        }
    }
}
