// Manual native isolation check. Plays bounded synthetic tones, never splash
// recordings, and saves neither screenshots nor audio. Not in default tests.
using System;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Threading;
using WoWProbe;
class FishingProcessAudioProbe
{
    static MemoryStream Tone(double hz){var m=new MemoryStream();var w=new BinaryWriter(m);int rate=48000,n=rate*2;w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));w.Write(36+n*2);w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write(System.Text.Encoding.ASCII.GetBytes("data"));w.Write(n*2);for(int i=0;i<n;i++)w.Write((short)(Math.Sin(2*Math.PI*hz*i/rate)*3000));m.Position=0;return m;}
    sealed class Measure{public long N;public double Power,C1,S1,C2,S2;public void Add(float[] a,int rate){foreach(float v in a){double t=N++/(double)rate;Power+=v*v;C1+=v*Math.Cos(2*Math.PI*660*t);S1+=v*Math.Sin(2*Math.PI*660*t);C2+=v*Math.Cos(2*Math.PI*1540*t);S2+=v*Math.Sin(2*Math.PI*1540*t);}}public double A1{get{return 2*Math.Sqrt(C1*C1+S1*S1)/Math.Max(1,N);}}public double A2{get{return 2*Math.Sqrt(C2*C2+S2*S2)/Math.Max(1,N);}}public double Rms{get{return Math.Sqrt(Power/Math.Max(1,N));}}}
    static int Main(string[] args){
        if(args.Length==1&&args[0]=="--tone"){using(var stream=Tone(660))using(var p=new SoundPlayer(stream)){p.PlayLooping();Thread.Sleep(14000);p.Stop();}return 0;}
        var start=new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,"--tone"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        using(var child=Process.Start(start)){try{
            var clock=Stopwatch.StartNew();var process=new Measure();var endpoint=new Measure();
            using(var scoped=new WindowsFishingAudioCapture((a,r,t,b)=>{if(!b)process.Add(a,r);},()=>clock.ElapsedMilliseconds,(uint)child.Id))
            using(var mixed=new WindowsFishingAudioCapture((a,r,t,b)=>{if(!b)endpoint.Add(a,r);},()=>clock.ElapsedMilliseconds)){
                scoped.Start();mixed.Start();Thread.Sleep(2000);
                using(var stream=Tone(1540))using(var p=new SoundPlayer(stream)){p.PlayLooping();Thread.Sleep(6000);p.Stop();}
                string beforeExit=scoped.Error;child.Kill();child.WaitForExit();Thread.Sleep(1500);bool exitDetected=scoped.Error.Contains("进程已退出")&&!scoped.Running;
                scoped.Stop();mixed.Stop();Console.WriteLine("SCOPED pid="+child.Id+" samples="+process.N+" target660="+process.A1.ToString("F6")+" unrelated1540="+process.A2.ToString("F6")+" rms="+process.Rms.ToString("F6")+" initialError="+beforeExit+" exitDetected="+exitDetected);
                Console.WriteLine("SYSTEM samples="+endpoint.N+" target660="+endpoint.A1.ToString("F6")+" unrelated1540="+endpoint.A2.ToString("F6")+" rms="+endpoint.Rms.ToString("F6")+" error="+mixed.Error);
                bool ok=beforeExit.Length==0&&exitDetected&&mixed.Error.Length==0&&process.A1>.003&&endpoint.A2>.005&&process.A2<endpoint.A2*.05;Console.WriteLine(ok?"PROCESS_ISOLATION_OK":"PROCESS_ISOLATION_FAILED");return ok?0:1;
            }
        }finally{if(!child.HasExited){child.Kill();child.WaitForExit();}}}
    }
}
