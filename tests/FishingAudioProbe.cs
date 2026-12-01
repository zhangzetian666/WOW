using System;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Threading;
using WoWProbe;
class FishingAudioProbe
{
    static void Main(string[] args){if(args.Length==3&&args[2]=="--gain-sweep"){foreach(double gain in new[]{1.0,.1,.01,.001}){Console.WriteLine("OFFLINE_GAIN="+gain);if(Offline(args,gain)!=4)throw new Exception("Expected four reference splashes at each gain.");}return;}Offline(args);var raw=new System.Collections.Generic.List<float>();var clock=Stopwatch.StartNew();long count=0;double square=0,peak=0,best=0;int hits=0,breaks=0,sampleRate=0;long last=-1;var detector=new FishingSoundDetector(args[1]);
        using(var capture=new WindowsFishingAudioCapture((samples,rate,end,broken)=>{sampleRate=rate;if(args.Length>2)raw.AddRange(samples);if(broken){breaks++;detector.Reset();return;}foreach(float f in samples){count++;square+=f*f;peak=Math.Max(peak,Math.Abs(f));}detector.Push(samples,rate,end);var s=detector.Snapshot();best=Math.Max(best,s.PeakBiteScore);if(s.LastBiteAtMs>=0&&s.LastBiteAtMs!=last){last=s.LastBiteAtMs;hits++;Console.WriteLine("MATCH at="+end+" confidence="+s.BiteConfidence.ToString("F3"));}},()=>clock.ElapsedMilliseconds)){
            capture.Start();Thread.Sleep(1500);Console.WriteLine("BASELINE running="+capture.Running+" samples="+count+" peak="+peak+" error="+capture.Error);count=0;square=peak=0;
            using(var player=new SoundPlayer(args[0]))player.PlaySync();Thread.Sleep(500);capture.Stop();Console.WriteLine("PLAYBACK samples="+count+" rms="+Math.Sqrt(square/Math.Max(1,count))+" peak="+peak+" matches="+hits+" best="+best+" breaks="+breaks+" rate="+sampleRate+" error="+capture.Error);
            if(args.Length>2)using(var w=new BinaryWriter(File.Create(args[2])))foreach(float f in raw)w.Write(f);
        }
    }
    static int Offline(string[] args,double gain=1){var d=new FishingSoundDetector(args[1]);using(var r=new BinaryReader(File.OpenRead(args[0]))){r.BaseStream.Position=12;while(r.BaseStream.Position+8<=r.BaseStream.Length){string id=new string(r.ReadChars(4));int size=r.ReadInt32();if(id=="data"){long last=-1;int hits=0;for(int i=0;i<size/2;i+=160){var b=new float[Math.Min(160,size/2-i)];for(int j=0;j<b.Length;j++)b[j]=(float)(r.ReadInt16()/32768.0*gain);d.Push(b,16000,(i+b.Length)/16);var s=d.Snapshot();if(s.LastBiteAtMs>=0&&s.LastBiteAtMs!=last){hits++;last=s.LastBiteAtMs;Console.WriteLine("OFFLINE_MATCH at="+last+" score="+s.BiteConfidence);}}Console.WriteLine("OFFLINE hits="+hits+" best="+d.Snapshot().PeakBiteScore);return hits;}r.BaseStream.Position+=size+(size%2);}}throw new FormatException("No PCM data found.");}
}
