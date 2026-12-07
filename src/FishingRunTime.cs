using System;
using System.IO;
using System.Web.Script.Serialization;
namespace WoWProbe
{
    public sealed class FishingRunTimeState {public int Version=1;public long ElapsedMilliseconds;}
    // A monotonic stopwatch excludes stopped time and computer downtime after a restart.
    public sealed class FishingRunTime
    {
        readonly Action<string,string> persist;readonly Func<long> clock;readonly string path;long saved,started;public bool Counting{get;private set;}
        public FishingRunTime(string path,Func<long> clock,Action<string,string> persist=null){this.persist=persist??RouteFiles.Save;this.path=path;this.clock=clock;if(File.Exists(path)){var s=new JavaScriptSerializer().Deserialize<FishingRunTimeState>(File.ReadAllText(path));if(s==null||s.Version!=1||s.ElapsedMilliseconds<0||s.ElapsedMilliseconds>3153600000000L)throw new FormatException("累计时长文件无效，未覆盖原文件。");saved=s.ElapsedMilliseconds;}}
        public long Milliseconds{get{return checked(saved+(Counting?Math.Max(0,clock()-started):0));}}
        public string Display{get{long seconds=Milliseconds/1000;return (seconds/3600).ToString("D2")+":"+(seconds/60%60).ToString("D2")+":"+(seconds%60).ToString("D2");}}
        public void Start(){if(Counting)return;started=clock();Counting=true;try{Save();}catch{Counting=false;throw;}}
        public void Stop(){if(Counting){saved=Milliseconds;Counting=false;}Save();}
        public void Clear(){saved=0;Counting=false;started=clock();Save();}
        public void Save(){if(path!=null)persist(path,new JavaScriptSerializer().Serialize(new FishingRunTimeState{ElapsedMilliseconds=Milliseconds}));}
    }
}
