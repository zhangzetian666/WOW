using System;
using System.Drawing;
namespace WoWProbe {
 public sealed class LootMeter {
    long last=-1, value=-1, report=-1;
    bool running;
    public long ActiveMs, Copper, Missing;
    public static long Decode(Bitmap b,int cell) {
        if(cell<=0||b.Width<100*cell||b.Height<18*cell)return -1;
        long n=0;
        for(int i=0;i<64;i++){
            Color c=b.GetPixel((68+i%32)*cell+cell/2,(16+i/32)*cell+cell/2);
            if(c.G>40||c.R+c.B<210||Math.Abs(c.R-c.B)<180)return -1;
            if(c.R>c.B)n|=1L<<i;
        }
        int sum=0;
        for(int i=0;i<7;i++)sum=(sum*31+(int)((n>>(8*i))&255))%251;
        return ((n>>48)&255)==173&&((n>>56)&255)==sum?n&0xffffffffffffL:-1;
    }
    public void Resume(){running=false;value=report=-1;} public void Tick(long now,bool active,long frame,Action<string> write){
        if(active&&running){
            ActiveMs+=now-last;
            if(frame>=0&&value>=0){
                Copper+=Math.Max(0,(frame&0xffffffffL)-(value&0xffffffffL));
                Missing+=Math.Max(0,(frame>>32)-(value>>32));
            }
        }
        last=now;running=active;
        if(!active||frame>=0)value=frame;
        if(now<report)return;
        report=now+1000;
        write("拾取估值 "+(Copper/10000.0).ToString("F4")+"金  "+
            (ActiveMs>0?(Copper*360.0/ActiveMs).ToString("F2"):"--")+"金/小时  巡航"+ActiveMs/1000+"秒"+
            (frame<0?"  等待价格插件":"  缺价或仅商价 "+Missing+"件"));
    }
 }
}

