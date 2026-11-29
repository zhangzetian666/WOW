using System;
namespace WoWProbe
{
    public interface IFishingWorldHost:IFishingLoginHost
    {OperationObservation Read();void RefreshWorld();}
    public static class FishingConnectionRecovery
    {
        // Missing pixels alone are not evidence of disconnection. Input is allowed only
        // after recognizing a login/character screen or the explicitly supported addon popup.
        public static bool TryResume(IFishingWorldHost host,FishingActivityClock schedule,Func<long> now,Func<bool> cancelled,Action<string> log,bool autoReturn,int idleSeconds,out OperationObservation online)
        {
            online=null;host.CheckCancelled();if(host.InputFaulted||!host.Foreground||!host.ModifiersReleased)return false;
            var frame=host.ReadLoginFrame();if(frame.World||!FishingLoginScreen.OfflineScreen(frame.Lines)&&FishingLoginScreen.AddonIgnore(frame.Lines)==null)return false;
            if(schedule.Phase=="Online")schedule.Phase="Login";
            log("已识别断线/登录界面，转入连接恢复；不再仅重试游戏内插件色块。");host.ForgetPanels();
            new FishingLoginRunner(host,schedule,now,cancelled,log,autoReturn,idleSeconds).Run();host.CheckCancelled();if(cancelled())throw new OperationCanceledException();
            host.RefreshWorld();online=host.Read();return true;
        }
        public static OperationObservation ReadInitial(IFishingWorldHost host,FishingActivityClock schedule,Func<long> now,Func<bool> cancelled,Action<string> log,bool autoReturn,int idleSeconds)
        {
            try{var o=host.Read();if(o!=null&&o.Fresh&&o.Farm!=null&&o.Farm.Fresh&&o.Farm.KnownCore&&o.Farm.ReadFailures==0)return o;throw new InvalidOperationException("启动时游戏内状态暂不可读。");}
            catch(InvalidOperationException){OperationObservation online;if(host.InputFaulted||cancelled()||!TryResume(host,schedule,now,cancelled,log,autoReturn,idleSeconds,out online))throw;return online;}
        }
    }
}
