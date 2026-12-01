using System;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;
using WoWProbe;

class FishingPerceptionTests
{
    static int passed,failed;
    static void Test(string name,Action action){try{action();passed++;Console.WriteLine("PASS "+name);}catch(Exception ex){failed++;Console.WriteLine("FAIL "+name+": "+ex.Message);}}
    static void Assert(bool value,string why){if(!value)throw new Exception(why);}
    static void Reject(Action action){bool rejected=false;try{action();}catch(ArgumentException){rejected=true;}catch(FormatException){rejected=true;}Assert(rejected,"expected invalid input rejection");}
    static string Root(){return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".."));}
    static string Assets(){return Path.Combine(Root(),"assets","fishing");}
    static float[] Tone(int rate,double gain){var a=new float[(int)(rate*.3)];for(int i=0;i<a.Length;i++){double t=i/(double)rate;int f=t<.1?1000:t<.2?2000:3500;a[i]=(float)(gain*Math.Sin(2*Math.PI*f*t));}return a;}
    static void Feed(FishingSoundDetector d,float[] samples,int rate,int chunk,long offset=0){for(int i=0;i<samples.Length;i+=chunk){int n=Math.Min(chunk,samples.Length-i);var block=new float[n];Array.Copy(samples,i,block,0,n);d.Push(block,rate,offset+(long)Math.Round((i+n)*1000.0/rate));}}
    static void Synthetic(Action<FishingSoundDetector> test){string dir=Path.Combine(Path.GetTempPath(),"wowprobe-fishing-perception-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);try{File.Copy(Path.Combine(Root(),"tests","fixtures","fishing-synthetic-template.json"),Path.Combine(dir,"sound-templates.json"));test(new FishingSoundDetector(dir));}finally{string full=Path.GetFullPath(dir),parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);Guid id;if(Path.GetDirectoryName(full)!=parent||!Path.GetFileName(full).StartsWith("wowprobe-fishing-perception-",StringComparison.Ordinal)||!Guid.TryParseExact(Path.GetFileName(full).Substring("wowprobe-fishing-perception-".Length),"N",out id))throw new Exception("Unsafe temporary cleanup target");Directory.Delete(full,true);}}
    static Bitmap TextImage(bool bottom,bool rectangle,int width=1280,int height=720){var b=new Bitmap(width,height);using(var g=Graphics.FromImage(b)){g.Clear(Color.Black);if(rectangle)g.FillRectangle(Brushes.DarkRed,width*.474f,height*.125f,width*.052f,height*.016f);else using(var reference=new Bitmap(Path.Combine(Assets(),"bag-text-reference.png"))){int w=(int)Math.Round(56*width/1176.0),h=(int)Math.Round(8*height/664.0);for(int y=0;y<h;y++)for(int x=0;x<w;x++)if(reference.GetPixel(x*reference.Width/w,y*reference.Height/h).R>127)b.SetPixel((width-w)/2+x,(int)(height*(bottom?.8:.125))+y,Color.FromArgb(110,20,25));}}return b;}
    static int Main(string[] args)
    {
        if(args.Length==7&&args[0]=="--audio-study")return AudioStudy(args);
        if(args.Length==3&&args[0]=="--replay"){try{return Replay(args[1],args[2]);}catch(Exception ex){Console.WriteLine("FISHING_REPLAY_FAILED "+ex.Message);return 1;}}
        Test("audio startup waits through asynchronous activation without a recorder",delegate{
            long now=0;int reports=0;FishingAudioStartup.Wait(()=>now>=2000,()=>now>=2200?now:-1,()=>"",()=>now,ms=>now+=ms,()=>{},_=>reports++);
            Assert(now==2200&&reports==2,"did not await first silent-capable packet");
        });
        Test("audio startup reports native failure instead of a visual region error",delegate{
            long now=0;bool caught=false;try{FishingAudioStartup.Wait(()=>false,()=>-1,()=>now>=100?"device unavailable":"",()=>now,ms=>now+=ms,()=>{},_=>{});}
            catch(InvalidOperationException e){caught=e.Message.Contains("device unavailable");}Assert(caught&&now==100,"native failure lost");
        });
        Test("audio startup times out stale packets and can be cancelled",delegate{
            long now=0;bool caught=false;try{FishingAudioStartup.Wait(()=>true,()=>-1,()=>"",()=>now,ms=>now+=ms,()=>{},_=>{});}
            catch(InvalidOperationException e){caught=e.Message.Contains("12秒");}Assert(caught&&now==12000,"no-packet deadline missing");
            caught=false;try{FishingAudioStartup.Wait(()=>false,()=>-1,()=>"",()=>now,ms=>now+=ms,()=>{throw new OperationCanceledException();},_=>{});}catch(OperationCanceledException){caught=true;}
            Assert(caught,"stop ignored while initializing");
        });
        Test("diagnostic recording writes playable float WAV and correlated event offsets",delegate{
            string dir=Path.Combine(Path.GetTempPath(),"wow-audio-test-"+Guid.NewGuid().ToString("N"));string path;
            try{using(var r=new FishingAudioRecording(dir,1000,42,null,2)){
                path=r.WavePath;Assert(!File.Exists(path),"recorded without samples");
                r.Push(new[]{.5f,-.5f,Single.NaN,Single.PositiveInfinity},16000,1001,false);r.Mark(1002,"cast");
            }
            using(var b=new BinaryReader(File.OpenRead(path))){Assert(new string(b.ReadChars(4))=="RIFF","header");Assert(b.ReadInt32()==52,"riff size");b.BaseStream.Position=24;Assert(b.ReadInt32()==16000,"rate");b.BaseStream.Position=40;Assert(b.ReadInt32()==16,"data size");Assert(b.ReadSingle()==.5f&&b.ReadSingle()==-.5f&&b.ReadSingle()==0&&b.ReadSingle()==0,"samples");}
            Assert(File.ReadAllText(Path.ChangeExtension(path,"tsv")).Contains("1002\t4\tcast"),"event clock missing");
            }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        });
        Test("diagnostic recording caps duration and preserves discontinuity markers",delegate{
            string dir=Path.Combine(Path.GetTempPath(),"wow-audio-test-"+Guid.NewGuid().ToString("N"));
            try{using(var r=new FishingAudioRecording(dir,0,42,null,1)){
                r.Push(new float[16000],16000,1000,false);Assert(!r.Active,"duration not capped");
                r.Push(new float[16000],16000,2000,false);Assert(new FileInfo(r.WavePath).Length==64044,"extra audio saved");
            }
            using(var r=new FishingAudioRecording(dir,0,42,null,1)){
                r.Push(new float[160],16000,10,false);r.Push(new float[0],16000,20,true);r.Dispose();
                Assert(File.ReadAllText(Path.ChangeExtension(r.WavePath,"tsv")).Contains("DISCONTINUITY"),"gap missing");
            }}finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        });
        Test("diagnostic rate changes stop recording without breaking capture",delegate{
            string dir=Path.Combine(Path.GetTempPath(),"wow-audio-test-"+Guid.NewGuid().ToString("N"));
            try{using(var r=new FishingAudioRecording(dir,0,42,null,1)){
                r.Push(new float[160],16000,10,false);r.Push(new float[480],48000,20,false);
                Assert(!r.Active,"rate change not stopped");Assert(new FileInfo(r.WavePath).Length==684,"partial WAV not finalized");
            }}finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        });
        Test("diagnostic float audio preserves quiet samples and refuses full directory",delegate{
            string dir=Path.Combine(Path.GetTempPath(),"wow-audio-test-"+Guid.NewGuid().ToString("N"));
            try{using(var r=new FishingAudioRecording(dir,0,42,null,1)){
                r.Push(new[]{.000001f},16000,1,false);r.Dispose();using(var b=new BinaryReader(File.OpenRead(r.WavePath))){b.BaseStream.Position=44;Assert(b.ReadSingle()==.000001f,"quiet sample quantized away");}
            }
            using(var f=File.Create(Path.Combine(dir,"quota.bin")))f.SetLength(76L*1024*1024);
            bool rejected=false;try{using(var r=new FishingAudioRecording(dir,0,42,null,1)){} }catch(IOException){rejected=true;}
            Assert(rejected,"full recording directory accepted");
            }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        });
        Test("diagnostic recording deadline stops even without audio packets",delegate{
            string dir=Path.Combine(Path.GetTempPath(),"wow-audio-test-"+Guid.NewGuid().ToString("N"));
            try{using(var r=new FishingAudioRecording(dir,0,42,null,1)){
                var limit=System.Diagnostics.Stopwatch.StartNew();while(r.Active&&limit.ElapsedMilliseconds<3000)System.Threading.Thread.Sleep(20);
                Assert(!r.Active,"silent capture never stopped");Assert(!File.Exists(r.WavePath),"fabricated audio");
            }}finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        });
        Test("assisted bite requires fresh same-cast sound and tracked dip",delegate{
            var a=new FishingSoundSnapshot{CandidateAtMs=3000,CandidateConfidence=.70};
            Assert(FishingBiteAssist.Matches(a,3100,"浮标下沉",1000,3100,true,true),"valid pair rejected");
            Assert(!FishingBiteAssist.Matches(a,3901,"浮标下沉",1000,3901,true,true),"stale audio accepted");
            Assert(!FishingBiteAssist.Matches(a,3100,"局部水花",1000,3100,true,true),"reflection accepted");
            Assert(!FishingBiteAssist.Matches(a,3100,"浮标下沉",2800,3100,true,true),"old cast accepted");
            Assert(!FishingBiteAssist.Matches(a,3100,"浮标下沉",1000,3100,false,true),"stale stream accepted");
            Assert(!FishingBiteAssist.Matches(a,3100,"浮标下沉",1000,3100,true,false),"untracked bobber accepted");
            a.CandidateConfidence=.699;
            Assert(!FishingBiteAssist.Matches(a,3100,"浮标下沉",1000,3100,true,true),"weak audio accepted");
        });
        Test("manual audio threshold overrides asset and survives profile persistence",delegate{
            var d=new FishingSoundDetector(Assets(),.6900);Assert(d.BiteThreshold==.69,"override missing");
            var p=new FishingClientSettings{AudioThreshold=.7134};Assert(p.Clone().AudioThreshold==.7134,"precision lost");
            p.AudioThreshold=Double.NaN;Reject(()=>p.Validate(false));Reject(()=>new FishingSoundDetector(Assets(),.4999));
            Reject(()=>new FishingSoundDetector(Assets(),Double.NaN));
        });
        Test("fixed reference assets load without a native input or audio device",delegate{var d=new FishingSoundDetector(Assets());Assert(d.Snapshot().LastBiteAtMs==-1,"new detector retained a bite");new FishingBagTextDetector(Assets());});
        Test("a short reference event survives arbitrary audio chunk boundaries",delegate{Synthetic(d=>{Feed(d,Tone(16000,.3),16000,137);Assert(d.Snapshot().LastBiteAtMs>=0&&d.Snapshot().BiteConfidence>=.74,"tone event was not recognized");});});
        Test("audio gain and 48kHz resampling preserve the event",delegate{Synthetic(d=>{Feed(d,Tone(48000,.12),48000,503);Assert(d.Snapshot().LastBiteAtMs>=0,"resampled quiet event was not recognized");});});
        Test("same sound fingerprint survives a 10000-fold gain range including below the old volume gate",delegate{foreach(int rate in new[]{16000,48000}){double reference=-1;foreach(double gain in new[]{.3,.03,.003,.0003,.00003})Synthetic(d=>{Feed(d,Tone(rate,gain),rate,137);var s=d.Snapshot();Assert(s.LastBiteAtMs>=0,"quiet fingerprint was rejected at gain "+gain);if(reference<0)reference=s.PeakBiteScore;Assert(Math.Abs(s.PeakBiteScore-reference)<.001,"volume changed fingerprint similarity");});}});
        Test("very quiet unrelated noise does not become a bite after removing the loudness gate",delegate{var d=new FishingSoundDetector(Assets());var random=new Random(41);var a=new float[16000*6];for(int i=0;i<a.Length;i++)a[i]=(float)((random.NextDouble()*2-1)*.00003);Feed(d,a,16000,503);Assert(d.Snapshot().LastBiteAtMs<0,"quiet noise produced a bite");});
        Test("numerical near-silence remains excluded",delegate{Synthetic(d=>{Feed(d,Tone(16000,1e-9),16000,137);Assert(d.Snapshot().LastBiteAtMs<0,"numerical silence became a bite");});});
        Test("single short event survives playback sample-phase offsets without a ten-second clip",delegate{foreach(int offset in new[]{1,39,79,119,159})Synthetic(d=>{var tone=Tone(16000,.12);var a=new float[tone.Length+offset];Array.Copy(tone,0,a,offset,tone.Length);Feed(d,a,16000,137);Assert(d.Snapshot().LastBiteAtMs>=0,"phase-offset short event was lost");});});
        Test("similarity-only honors threshold without the removed spectral-shape veto",delegate{var d=new FishingSoundDetector(Assets());var random=new Random(71);var a=new float[16000*12];for(int i=0;i<a.Length;i++){double envelope=.06+.04*Math.Sin(i*2*Math.PI/16000);a[i]=(float)((random.NextDouble()*2-1)*envelope);}Feed(d,a,16000,503);var state=d.Snapshot();Assert(state.PeakBiteScore>=d.BiteThreshold&&state.LastBiteAtMs>=0,"similarity threshold was overridden by a hidden shape veto");d.BeginCast();state=d.Snapshot();Assert(state.PeakBiteScore==0&&state.LastBiteAtMs==-1,"old candidate leaked into next cast");});
        Test("silence and a stationary sine do not become a bite",delegate{var d=new FishingSoundDetector(Assets());Feed(d,new float[32000],16000,480);var a=new float[32000];for(int i=0;i<a.Length;i++)a[i]=(float)(.3*Math.Sin(2*Math.PI*1000*i/16000));Feed(d,a,16000,480,2000);Assert(d.Snapshot().LastBiteAtMs==-1&&d.Snapshot().LastBagVoiceAtMs==-1,"negative audio produced an event");});
        Test("one-second debounce merges nearby peaks and permits a later new event",delegate{Synthetic(d=>{var a=new float[27200];var tone=Tone(16000,.3);Array.Copy(tone,0,a,0,tone.Length);Array.Copy(tone,0,a,8000,tone.Length);Array.Copy(tone,0,a,19200,tone.Length);long previous=-1;int events=0;for(int i=0;i<a.Length;i+=160){var block=new float[Math.Min(160,a.Length-i)];Array.Copy(a,i,block,0,block.Length);d.Push(block,16000,(i+block.Length)/16);long current=d.Snapshot().LastBiteAtMs;if(current!=previous){events++;previous=current;}}Assert(events==2,"nearby peaks became duplicate or missing events");});});
        Test("uncorrelated wide-band noise does not match reference sounds",delegate{var d=new FishingSoundDetector(Assets());var random=new Random(19);var a=new float[48000];for(int i=0;i<a.Length;i++)a[i]=(float)((random.NextDouble()*2-1)*.3);Feed(d,a,16000,137);Assert(d.Snapshot().LastBiteAtMs==-1&&d.Snapshot().LastBagVoiceAtMs==-1,"noise produced a reference event");});
        Test("nonfinite audio and unsupported rates are rejected",delegate{var d=new FishingSoundDetector(Assets());Reject(()=>d.Push(new[]{Single.NaN},16000,1));Reject(()=>d.Push(new float[10],1,1));Reject(()=>d.Push(new float[10],16000,-1));});
        Test("reset and a discontinuity cannot retain an old bite",delegate{Synthetic(d=>{Feed(d,Tone(16000,.3),16000,320);Assert(d.Snapshot().LastBiteAtMs>=0,"setup event missing");d.Reset();Assert(d.Snapshot().LastBiteAtMs==-1,"reset retained an event");Feed(d,Tone(16000,.3),16000,320);d.Push(new float[320],16000,5000);Assert(d.Snapshot().LastBiteAtMs==-1,"gap retained an event");});});
        Test("new cast clears old candidates and peak without breaking stream clock",delegate{Synthetic(d=>{
            Feed(d,Tone(16000,.3),16000,137);Assert(d.Snapshot().PeakBiteScore>0,"missing setup");
            d.BeginCast();var s=d.Snapshot();Assert(s.LastBiteAtMs<0&&s.CandidateAtMs<0&&s.PeakBiteScore==0,"old cast survived");
            Feed(d,Tone(16000,.3),16000,137,300);Assert(d.Snapshot().LastBiteAtMs>=280&&d.Snapshot().LastBiteAtMs<=600,"new cast clock lost: "+d.Snapshot().LastBiteAtMs);
        });});
        Test("snapshot copies cannot mutate detector state",delegate{var d=new FishingSoundDetector(Assets());var s=d.Snapshot();s.LastBiteAtMs=99;Assert(d.Snapshot().LastBiteAtMs==-1,"snapshot leaked state");});
        Test("specific top-centre glyph shape matches at both supported scales",delegate{var d=new FishingBagTextDetector(Assets());foreach(int width in new[]{1280,1920})using(var b=TextImage(false,false,width,width*9/16))Assert(d.Score(b)>.8,"reference text shape was missed");});
        Test("the same glyphs in chat and arbitrary red bars are rejected",delegate{var d=new FishingBagTextDetector(Assets());using(var b=TextImage(true,false))Assert(d.Score(b)<.5,"chat was treated as top error text");using(var b=TextImage(false,true))Assert(d.Score(b)<.8,"arbitrary red rectangle was accepted");});
        Test("empty images and missing assets fail explicitly",delegate{var d=new FishingBagTextDetector(Assets());using(var b=new Bitmap(1280,720))Assert(d.Score(b)==0,"blank image had text");Reject(()=>d.Score(null));try{new FishingSoundDetector(Path.Combine(Assets(),"missing"));throw new Exception("missing assets were accepted");}catch(IOException){} });
        Console.WriteLine("Fishing perception tests: "+passed+" passed, "+failed+" failed. No native audio or input.");return failed==0?0:1;
    }
    static int AudioStudy(string[] args)
    {
        var detector=new FishingSoundDetector(args[1],Double.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture));
        int rate=Int32.Parse(args[3]);double gain=Double.Parse(args[5],System.Globalization.CultureInfo.InvariantCulture);
        byte[] bytes=File.ReadAllBytes(args[2]);if(bytes.Length%4!=0)throw new FormatException("Expected float32 PCM");
        var events=new List<object>();long last=-1;double peak=0;int total=bytes.Length/4;
        for(int i=0;i<total;i+=137){var block=new float[Math.Min(137,total-i)];for(int j=0;j<block.Length;j++)block[j]=(float)(BitConverter.ToSingle(bytes,(i+j)*4)*gain);
            long now=(long)Math.Round((i+block.Length)*1000.0/rate);detector.Push(block,rate,now);var s=detector.Snapshot();peak=Math.Max(peak,s.PeakBiteScore);
            if(s.LastBiteAtMs!=last){events.Add(new{at_ms=s.LastBiteAtMs,detected_ms=now,score=s.BiteConfidence});last=s.LastBiteAtMs;}
        }
        var result=new{kind="offline_detector_replay_no_input",rate=rate,gain=gain,peak=peak,events=events};
        File.WriteAllText(args[6],new JavaScriptSerializer().Serialize(result),new UTF8Encoding(false));Console.WriteLine(new JavaScriptSerializer().Serialize(result));return 0;
    }
    static int Replay(string directory,string report)
    {
        var audio=new List<object>();foreach(string name in new[]{"splash","bag"})
        {
            var d=new FishingSoundDetector(Assets());float[] samples=Wave(Path.Combine(directory,name+".wav"));var bites=new List<object>();var voices=new List<object>();long lastBite=-1,lastVoice=-1;
            for(int i=0;i<samples.Length;i+=137){var block=new float[Math.Min(137,samples.Length-i)];Array.Copy(samples,i,block,0,block.Length);d.Push(block,16000,(long)Math.Round((i+block.Length)/16.0));var s=d.Snapshot();if(s.LastBiteAtMs!=lastBite){bites.Add(new{at_ms=s.LastBiteAtMs,confidence=s.BiteConfidence,detected_at_ms=(i+block.Length)/16});lastBite=s.LastBiteAtMs;}if(s.LastBagVoiceAtMs!=lastVoice){voices.Add(new{at_ms=s.LastBagVoiceAtMs,confidence=s.BagVoiceConfidence,detected_at_ms=(i+block.Length)/16});lastVoice=s.LastBagVoiceAtMs;}}
            audio.Add(new{reference=name,samples=samples.Length,rate=16000,bites=bites,bag_voice=voices});
        }
        double earliestText=-1;int falseText=0;var images=new List<object>();var text=new FishingBagTextDetector(Assets());foreach(string name in new[]{"splash","bag"})
        {string folder=Path.Combine(directory,name+"-frames");string[] files=Directory.GetFiles(folder,"*.png");Array.Sort(files,StringComparer.Ordinal);for(int i=0;i<files.Length;i++)using(var source=new Bitmap(files[i])){var crop=new Rectangle(52,22,1176,664);using(var client=source.Clone(crop,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){double score=text.Score(client);if(score>=.8){if(name=="splash")falseText++;else if(earliestText<0)earliestText=i*200+100;}images.Add(new{reference=name,frame=i,time_ms=i*200+100,score=score});}}}
        var result=new{kind="reference_replay_not_live_accuracy",game_validation="pending",audio=audio,text=images};string json=new JavaScriptSerializer().Serialize(result);File.WriteAllText(report,json,new UTF8Encoding(false));Console.WriteLine(json);Assert(earliestText>=0&&earliestText<=500,"visible early bag text was not recognized in time for audio fusion");Assert(falseText==0,"splash frames falsely matched bag text");return 0;
    }
    static float[] Wave(string path)
    {
        using(var stream=new BinaryReader(File.OpenRead(path))){Assert(new string(stream.ReadChars(4))=="RIFF","invalid WAV");stream.ReadUInt32();Assert(new string(stream.ReadChars(4))=="WAVE","invalid WAV format");int format=0,channels=0,rate=0,bits=0;while(stream.BaseStream.Position+8<=stream.BaseStream.Length){string id=new string(stream.ReadChars(4));uint bytes=stream.ReadUInt32();long end=stream.BaseStream.Position+bytes;if(end>stream.BaseStream.Length||bytes>16*1024*1024)throw new Exception("invalid WAV chunk");if(id=="fmt "){format=stream.ReadUInt16();channels=stream.ReadUInt16();rate=stream.ReadInt32();stream.ReadInt32();stream.ReadUInt16();bits=stream.ReadUInt16();}else if(id=="data"){Assert(format==1&&channels==1&&rate==16000&&bits==16,"WAV replay expects 16k mono PCM16");var a=new float[bytes/2];for(int i=0;i<a.Length;i++)a[i]=stream.ReadInt16()/32768f;return a;}stream.BaseStream.Position=end+(bytes%2);}}throw new Exception("WAV data not found");
    }
}
