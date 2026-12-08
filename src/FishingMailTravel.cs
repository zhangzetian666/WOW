using System;
using System.IO;
namespace WoWProbe
{
    public sealed partial class FishingClientRuntime
    {
        FishingMailCheckpoint mail;Navigator mailNavigation;
        string MailPath{get{return Path.Combine(directory,"fishing-mail-checkpoint.json");}}
        void ResumeMail()
        {
            if(!File.Exists(MailPath))return;mail=FishingMailCheckpoint.Load(MailPath);mail.Settings.Validate(true,settings.Fishing.Calibration);point=mail.ReturnPoint;travel=null;
            Report("恢复邮箱任务："+mail.Phase+"，后续路点"+(mail.Index+1)+"。");
        }
        void StartMail()
        {CancelSession("游戏反馈包满，开始邮箱路线。");bagPeek.Clear();activity.BagClosed(clock.ElapsedMilliseconds);mail=FishingMailCheckpoint.Create(settings.Mail,point);mail.Save(MailPath);mailNavigation=null;travel=null;}
        void TickMail(OperationObservation o,long now)
        {
            if(o.Farm.Casting||o.Farm.Channeling||o.Farm.InCombat){Report("邮箱任务等待脱战及读条结束。");return;}
            if(mail.Phase=="Mail")
            {
                double delta=NavigationMath.Normalize(mail.Settings.Facing-o.Farm.Facing);
                if(Math.Abs(delta)>.06){host.Pulse(delta*settings.Fishing.Calibration.FacingSign>0?settings.Fishing.Movement.TurnRight:settings.Fishing.Movement.TurnLeft,Math.Min(250,FishingTravelPolicy.FacingHold(delta,settings.Fishing.Calibration.TurnRadiansPerSecond)),null);return;}
                host.MailItems(mail.Settings,directory);bagFailure.Handled();mail.Phase="Back";mail.Index=0;mail.Save(MailPath);mailNavigation=null;return;
            }
            if(mailNavigation==null)mailNavigation=new Navigator(mail.Route,settings.Fishing.Calibration,mail.Phase=="Back",false,mail.Index,NavigationPurpose.VendorReturn,Int64.MaxValue){ForwardPulseLimit=1500};
            var f=o.Farm;var command=mailNavigation.Step(new NavigationSample{Fresh=f.Fresh,KnownCore=f.KnownCore,ReadFailures=f.ReadFailures,Sequence=f.Sequence,MapId=f.MapId,MapMode=f.MapMode,Zone=f.Zone,X=f.X,Y=f.Y,Facing=f.Facing,Dead=f.PlayerDead,Ghost=f.PlayerGhost,Combat=f.InCombat},now);
            if(mail.Index!=mailNavigation.TargetIndex){mail.Index=mailNavigation.TargetIndex;mail.Save(MailPath);}
            if(command.Action==NavigationAction.Stop)throw new InvalidOperationException("邮箱路线："+command.Reason);
            if(command.Action==NavigationAction.Completed)
            {
                if(mail.Phase=="Go"){mail.Phase="Mail";mail.Index=0;mail.Save(MailPath);mailNavigation=null;Report("到达邮箱路线终点，核对朝向后打开邮箱。");}
                else{point=mail.ReturnPoint;mail=null;mailNavigation=null;File.Delete(MailPath);BeginTravel(f,picker.Segment);Report("邮箱原路返回完成，回到原钓点并恢复面水朝向后续钓。");}return;
            }
            if(command.Action!=NavigationAction.None){Report("邮箱"+(mail.Phase=="Go"?"去程":"返程")+"：路点"+(command.TargetIndex+1)+"，"+command.Reason);host.Pulse(settings.Fishing.Movement.For(command.Action),command.HoldMilliseconds,x=>!x.Farm.Casting&&!x.Farm.Channeling);}
        }
    }
}
