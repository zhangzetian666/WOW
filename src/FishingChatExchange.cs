using System;
using System.Text.RegularExpressions;
namespace WoWProbe
{
    public sealed class FishingChatActions
    {
        public Action<ushort> Open;
        public Func<bool> LocalSay;
        public Action<string> Type;
        public Action Submit,Cancel;
    }
    public static class FishingChatExchange
    {
        // Ordinary messages are Enter/text/Enter. No channel command or addon is
        // needed to type; the visible/observed editor still has to be local Say.
        public static bool Send(string message,bool whisper,bool command,FishingChatActions actions)
        {
            if(String.IsNullOrWhiteSpace(message)||message.Length>160)throw new FormatException("聊天文本为空或过长。");
            foreach(char c in message)if(Char.IsControl(c))throw new FormatException("聊天文本不能包含换行或控制字符。");
            if(!command&&message.TrimStart().StartsWith("/"))throw new FormatException("交流话术不能是聊天命令。");
            bool sent=false;
            try{
                actions.Open(whisper?(ushort)82:(ushort)13);
                if(!whisper&&!command&&!actions.LocalSay())return false;
                actions.Type(message);
                if(!whisper&&!command&&!actions.LocalSay())return false;
                actions.Submit();sent=true;return true;
            }finally{if(!sent)actions.Cancel();}
        }
    }
    public static class FishingChatText
    {
        // Chat history includes the speaker's name. Only an active editor prefix
        // at the start of a line is accepted, and core feedback must say it is open.
        static readonly Regex say=new Regex(@"^(?:\[)?(?:说|说话|普通说话|Say)(?:\])?[:：]",RegexOptions.IgnoreCase);
        public static QuickScreenText SayEditor(QuickScreenText[] lines)
        {
            QuickScreenText found=null;
            foreach(var line in lines??new QuickScreenText[0]){
                if(line==null||line.Width<=0||line.Height<=0)continue;
                string text=Regex.Replace(line.Text??"",@"\s","");
                if(!say.IsMatch(text))continue;if(found!=null)return null;found=line;
            }
            return found;
        }
        public static bool SameEditor(QuickScreenText first,QuickScreenText next)
        {return first!=null&&next!=null&&Math.Abs(first.X-next.X)<=8&&Math.Abs(first.Y-next.Y)<=8;}
    }
    public sealed class FishingLapChatGate
    {
        public int HandledLap{get;private set;}
        public bool Due(bool enabled,int lap){return enabled&&lap>HandledLap;}
        public void Handled(int lap){HandledLap=Math.Max(HandledLap,lap);}
    }
    public sealed class FishingChatDeferredException:InvalidOperationException
    {
        public FishingChatDeferredException(string message):base(message){}
        public static bool Caused(Exception error){for(var current=error;current!=null;current=current.InnerException)if(current is FishingChatDeferredException)return true;return false;}
    }
}
