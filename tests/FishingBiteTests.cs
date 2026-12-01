using System;
using System.Drawing;
using WoWProbe;
class FishingBiteTests
{
    static int passed,failed;
    static void Check(bool value){if(!value)throw new Exception("Unexpected bite behavior");}
    static void Test(string name,Action action){try{action();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.Message);}}
    static void Paint(Bitmap b,int x,int y){using(var g=Graphics.FromImage(b)){g.Clear(Color.FromArgb(40,70,100));g.FillRectangle(Brushes.Red,x,y,5,8);}}
    static int Main()
    {
        Test("audio primary blocks visual fallback even when no audio bite exists",()=>{var s=new FishingClientSettings();Check(s.AudioPrimary&&!s.VisualCanReel);s.UseAudio=false;Check(s.VisualCanReel);s.UseAudio=true;s.AudioPrimary=false;Check(s.VisualCanReel);s.UseVisual=false;Check(!s.VisualCanReel);});
        Test("legacy profile inherits its original global threshold for all quadrants",()=>{var s=new FishingClientSettings{SplashSensitivity=4.9};var c=s.Clone();for(int i=0;i<4;i++)Check(c.QuadrantSensitivity(i)==4.9);Check(!c.QuadrantThresholds);});
        Test("independent quadrant thresholds survive profile clone",()=>{var s=new FishingClientSettings{QuadrantThresholds=true,SplashQuadrants=new[]{2.0,3.0,6.0,8.0},AudioPrimary=false};var c=s.Clone();Check(c.QuadrantThresholds&&!c.AudioPrimary);for(int i=0;i<4;i++)Check(c.QuadrantSensitivity(i)==s.QuadrantSensitivity(i));c.SplashQuadrants[0]=9;Check(s.SplashQuadrants[0]==2);});
        Test("invalid quadrant counts and nonfinite thresholds are rejected",()=>{foreach(var values in new[]{new[]{2.0,3.0},new[]{2.0,3.0,4.0,Double.NaN}}){bool rejected=false;try{new FishingSplashDetector(3.5,values);}catch(ArgumentException){rejected=true;}Check(rejected);}});
        Test("all four ROI quadrants select their own threshold after bobber lock",()=>{for(int q=0;q<4;q++){var d=new FishingSplashDetector(3.5,new[]{2.0,3.0,6.0,8.0});using(var b=new Bitmap(192,192)){Paint(b,35+(q%2)*100,35+(q/2)*100);for(int i=0;i<10;i++)d.Push(b,new FishingRegion{Width=1,Height=1},i*200,0,true);Check(d.TrackingBobber&&d.ActiveQuadrant==q&&d.ActiveSensitivity==new[]{2.0,3.0,6.0,8.0}[q]);d.Reset();Check(d.ActiveQuadrant==-1);}}});
        Test("same dip triggers low quadrant threshold but not high quadrant threshold",()=>{foreach(double threshold in new[]{2.0,10.0}){var d=new FishingSplashDetector(3.5,new[]{threshold,3.0,3.0,3.0});using(var b=new Bitmap(192,192)){Paint(b,35,35);for(int i=0;i<10;i++)d.Push(b,new FishingRegion{Width=1,Height=1},i*200,0,true);Paint(b,35,41);d.Push(b,new FishingRegion{Width=1,Height=1},2000,0,true);d.Push(b,new FishingRegion{Width=1,Height=1},2200,0,true);Check((d.LastBiteAtMs>=0)==(threshold==2));}}});
        Test("untracked water reflections cannot reel in quadrant mode",()=>{var d=new FishingSplashDetector(3.5,new[]{1.5,1.5,1.5,1.5});using(var b=new Bitmap(192,192)){using(var g=Graphics.FromImage(b))g.Clear(Color.DarkBlue);for(int i=0;i<10;i++)d.Push(b,new FishingRegion{Width=1,Height=1},i*200,0,true);for(int i=0;i<8;i++){using(var g=Graphics.FromImage(b)){g.Clear(Color.DarkBlue);g.FillRectangle(Brushes.White,40+i*3,40,12,12);}d.Push(b,new FishingRegion{Width=1,Height=1},2000+i*200,0,true);}Check(d.LastBiteAtMs<0&&!d.TrackingBobber);}});
        Test("visual splash in a different quadrant does not fire for a locked bobber",()=>{var d=new FishingSplashDetector(3.5,new[]{2.0,2.0,2.0,2.0});using(var b=new Bitmap(192,192)){Paint(b,35,35);for(int i=0;i<10;i++)d.Push(b,new FishingRegion{Width=1,Height=1},i*200,0,true);for(int i=0;i<8;i++){Paint(b,35,35);using(var g=Graphics.FromImage(b))g.FillRectangle(Brushes.White,140+i,140,12,12);d.Push(b,new FishingRegion{Width=1,Height=1},2000+i*200,0,true);}Check(d.LastBiteAtMs<0&&d.ActiveQuadrant==0);}});
        Test("uncorroborated weak audio cannot reel but later matching dip can",()=>{
            var f=new FishingBiteFusion();var a=new FishingSoundSnapshot{LastBiteAtMs=3000,BiteConfidence=.731,CandidateAtMs=3100,CandidateConfidence=.731};
            f.Observe(0,3100,a,true,true,true,-1,0,"",true);Check(f.BiteAt<0);
            f.Observe(0,3200,a,true,true,true,3150,.9,"浮标下沉",true);Check(f.BiteAt==3150);
            f.Observe(0,4200,null,false,true,true,-1,0,"",false);Check(f.BiteAt==3150);
            f.Observe(4300,4400,a,true,true,true,3150,.9,"浮标下沉",true);Check(f.BiteAt<0);
        });
        Test("strong fresh audio fallback and audio only mode remain available",()=>{
            var f=new FishingBiteFusion();var a=new FishingSoundSnapshot{LastBiteAtMs=3000,BiteConfidence=.81,StrongBiteAtMs=3000,StrongBiteConfidence=.81};
            f.Observe(0,3100,a,true,true,true,-1,0,"",false);Check(f.BiteAt==3000);
            f.Reset(0);a.BiteConfidence=.725;f.Observe(0,3100,a,true,true,false,-1,0,"",false);Check(f.BiteAt==3000);
        });
        Test("unconfirmed first visual event cannot suppress a later true dip",()=>{
            var d=new FishingSplashDetector(3.5);var r=new FishingRegion{Width=1,Height=1};
            using(var b=new Bitmap(192,192)){
                Paint(b,35,35);for(int i=0;i<20;i++)d.Push(b,r,i*100,0,true);
                Paint(b,35,43);d.Push(b,r,2000,0,true);d.Push(b,r,2100,0,true);long first=d.LastBiteAtMs;Check(first>=0);
                Paint(b,35,35);for(int i=22;i<42;i++)d.Push(b,r,i*100,0,true);
                Paint(b,35,44);d.Push(b,r,4200,0,true);d.Push(b,r,4300,0,true);Check(d.LastBiteAtMs>first);
            }
        });
        Test("slow bobber drift is not a sudden bite",()=>{
            var d=new FishingSplashDetector(4.8);var r=new FishingRegion{Width=1,Height=1};
            using(var b=new Bitmap(192,192)){
                for(int i=0;i<80;i++){Paint(b,35,35+i/4);d.Push(b,r,i*100,0,true);}
                Check(d.LastBiteAtMs<0);
            }
        });
        Test("weak event debounce cannot hide a later strong match in same second",()=>{
            var a=new FishingSoundSnapshot();FishingSoundDetector.RecordBite(a,.721,3000,.72);
            FishingSoundDetector.RecordBite(a,.825,3150,.72);
            Check(a.BiteConfidence==.721&&a.StrongBiteAtMs==3150);
            var f=new FishingBiteFusion();f.Observe(0,3200,a,true,true,true,-1,0,"",false);Check(f.BiteAt==3150);
            f.Reset(0);f.Observe(0,4200,a,true,true,true,-1,0,"",false);Check(f.BiteAt<0);
            f.Observe(0,3200,a,false,true,true,-1,0,"",false);Check(f.BiteAt<0);
        });
        Console.WriteLine("Fishing bite tests: "+passed+" passed, "+failed+" failed. No native game input.");return failed==0?0:1;
    }
}
