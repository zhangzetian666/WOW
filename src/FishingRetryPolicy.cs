using System;
namespace WoWProbe
{
    public sealed class FishingExplicitStopException:OperationCanceledException
    {public FishingExplicitStopException(string reason):base(reason){}}
    public static class FishingRetryPolicy
    {
        public static string BlockReason(Exception error,bool stopped,bool inputFault,bool pendingDestroy)
        {
            if(stopped)return "主动停止或重新开始请求";
            if(error is FishingExplicitStopException)return error.Message;
            string message=error==null?"":error.Message;
            if(message.IndexOf("emergency",StringComparison.OrdinalIgnoreCase)>=0||message.IndexOf("F12",StringComparison.OrdinalIgnoreCase)>=0)return "F12急停";
            if(inputFault)return "按键释放或输入失败，需手动核对";
            if(pendingDestroy)return "上次物品处理（摧毁或邮寄）结果待核对，禁止自动重放";
            return null;
        }
    }
}
