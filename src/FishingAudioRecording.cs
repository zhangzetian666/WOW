using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Globalization;

namespace WoWProbe
{
    // Explicitly requested, bounded diagnostics. Never starts with normal fishing.
    public sealed class FishingAudioRecording : IDisposable
    {
        readonly object gate = new object();
        readonly long started, duration;
        readonly Action<string> notice;
        BinaryWriter wave;
        StreamWriter events;
        Timer timer;
        int rate;
        long samples, eventBytes;
        bool finished;
        public string WavePath { get; private set; }
        public bool Active { get { lock(gate) return !finished; } }

        public FishingAudioRecording(string directory, long now, uint processId, Action<string> notice, int seconds = 60)
        {
            if(seconds < 1 || seconds > 60) throw new ArgumentOutOfRangeException("seconds");
            this.notice = notice; started = now; duration = seconds * 1000L;
            Directory.CreateDirectory(directory);
            long bytes = 0;
            foreach(string path in Directory.GetFiles(directory)) bytes += new FileInfo(path).Length;
            if(bytes > 75L * 1024 * 1024) throw new IOException("诊断录音目录已超过75MB，请先整理已有录音再录制。");
            WavePath = Path.Combine(directory, "wow-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0,8) + ".wav");
            try {
                events = new StreamWriter(Path.ChangeExtension(WavePath,"tsv"),false,new UTF8Encoding(false));
                events.AutoFlush = true;
                events.WriteLine("runtime_ms\twav_sample_end\tevent");
                Mark(now,"START utc="+DateTime.UtcNow.ToString("o")+" pid="+processId+" max_seconds="+seconds+" mono float32; packet timestamps map gaps; no audio before first packet");
                timer = new Timer(_=>Finish("达到录音时限"),null,seconds*1000,Timeout.Infinite);
            } catch { if(events!=null)events.Dispose(); throw; }
        }
        public void Mark(long now, string text)
        {
            lock(gate) {
                if(finished || events==null || eventBytes>=1024*1024) return;
                try {
                    string line=now.ToString(CultureInfo.InvariantCulture)+"\t"+samples+"\t"+(text??"").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
                    events.WriteLine(line); eventBytes+=Encoding.UTF8.GetByteCount(line)+2;
                } catch(Exception e) { Finish("记录失败："+e.Message); }
            }
        }
        public void Push(float[] data,int sampleRate,long end,bool discontinuity)
        {
            lock(gate) {
                if(finished)return;
                try {
                    if(discontinuity) {Mark(end,"DISCONTINUITY");return;}
                    if(sampleRate<8000||sampleRate>192000)throw new IOException("不支持的录音采样率");
                    if(rate!=0&&rate!=sampleRate)throw new IOException("录音中采样率变化，已保留前段");
                    if(end<started)return;
                    if(wave==null) {
                        rate=sampleRate;wave=new BinaryWriter(new FileStream(WavePath,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
                        Header(0);Mark(end,"FORMAT rate="+rate+" channels=1 float32");
                    }
                    long begin=end-(long)Math.Round(data.Length*1000.0/rate);
                    int from=(int)Math.Min(data.Length,Math.Max(0,(started-begin)*rate/1000));
                    int to=(int)Math.Min(data.Length,Math.Max(0,(started+duration-begin)*rate/1000));
                    long limit=Math.Min(rate*duration/1000,24L*1024*1024/4);
                    to=(int)Math.Min(to,from+Math.Max(0,limit-samples));
                    for(int i=from;i<to;i++) {
                        float value=data[i];if(Single.IsNaN(value)||Single.IsInfinity(value))value=0;
                        wave.Write(value);samples++;
                    }
                    Mark(end,"PACKET source_samples="+data.Length+" saved="+Math.Max(0,to-from));
                    if(end>=started+duration||samples>=limit)Finish("达到录音时限或容量上限");
                } catch(Exception e) {Finish("录音失败："+e.Message);}
            }
        }
        void Header(int size)
        {
            wave.Write(Encoding.ASCII.GetBytes("RIFF"));wave.Write(36+size);wave.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            wave.Write(16);wave.Write((short)3);wave.Write((short)1);wave.Write(rate);wave.Write(rate*4);wave.Write((short)4);wave.Write((short)32);
            wave.Write(Encoding.ASCII.GetBytes("data"));wave.Write(size);
        }
        void Finish(string reason)
        {
            lock(gate) {
                if(finished)return;finished=true;
                if(timer!=null)timer.Dispose();
                try {if(wave!=null){wave.Seek(0,SeekOrigin.Begin);Header((int)(samples*4));}}
                catch(Exception e){reason+="；WAV收尾失败："+e.Message;}
                finally {try{if(wave!=null)wave.Dispose();}catch{} }
                try {if(events!=null){events.WriteLine("END\t"+samples+"\t"+reason);events.Dispose();}}catch{}
                try{if(notice!=null)notice("诊断录音结束："+reason+"；"+(samples>0?WavePath:"未收到音频样本，未生成有效录音"));}catch{}
            }
        }
        public void Dispose(){Finish("手动结束或钓鱼任务退出");}
    }
}
