using System;

namespace WoWProbe
{
    public static class FishingAudioStartup
    {
        // WASAPI activation is asynchronous. Silent packets also prove readiness;
        // optional file recording must never participate in this decision.
        public static void Wait(Func<bool> running,Func<long> packetAt,Func<string> error,
            Func<long> clock,Action<int> idle,Action cancelled,Action<string> report)
        {
            long start=clock();
            report("正在初始化游戏声音采集，等待首个音频包；无需开启诊断录音。");
            while(true)
            {
                cancelled();long now=clock();string failure=error();
                if(!String.IsNullOrEmpty(failure))throw new InvalidOperationException("游戏声音采集初始化失败："+failure+"；与诊断录音、图像观察区域无关。");
                long packet=packetAt();
                if(running()&&packet>=0&&packet<=now&&now-packet<1000){report("游戏声音采集已就绪；诊断录音可独立开启或关闭。");return;}
                if(now<start||now-start>=12000)throw new InvalidOperationException("游戏声音采集12秒内未就绪或没有新音频包，请检查游戏进程和音频输出；不需要开启诊断录音或框选图像。");
                idle(50);
            }
        }
    }
}
