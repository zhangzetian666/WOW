using System;
namespace WoWProbe
{
    // A recovered optional stream starts a fresh baseline, without replaying old events.
    public sealed class FishingSocialGate
    {
        public bool Available{get;private set;}
        public bool Observe(FishingSocialObservation info,FishingWhisperPolicy replies)
        {
            bool wasAvailable=Available;Available=info!=null&&info.Known;
            if(Available&&!wasAvailable)replies.Discard(info.WhisperCount);
            return Available;
        }
    }
    public sealed class FishingSocialUnavailableException:InvalidOperationException
    {
        public FishingSocialUnavailableException():base("私信反馈暂不可读，本次自动回复已暂缓，继续钓鱼及普通说话。"){}
        public static bool Caused(Exception error){for(var current=error;current!=null;current=current.InnerException)if(current is FishingSocialUnavailableException)return true;return false;}
    }
}
