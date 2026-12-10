using System;
using System.Collections.Generic;
using System.Drawing;
namespace WoWProbe
{
    public static class FishingAddonButtonVision
    {
        static bool Red(Color c){return c.R>45&&c.G<c.R*.55&&c.B<c.R*.55;}
        static bool Yellow(Color c){return c.R>80&&c.G>65&&c.G>c.R*.5&&c.B<c.G*.8;}
        static bool[] Glyph(Bitmap b,Rectangle r)
        {
            int left=r.Right,top=r.Bottom,right=-1,bottom=-1;
            for(int y=r.Top+2;y<r.Bottom-2;y++)for(int x=r.Left+3;x<r.Right-3;x++)if(Yellow(b.GetPixel(x,y))){left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
            if(right-left<6||bottom-top<4)return null;var mask=new bool[48*24];
            for(int y=0;y<24;y++)for(int x=0;x<48;x++)mask[y*48+x]=Yellow(b.GetPixel(left+Math.Min(right-left,(int)((x+.5)*(right-left+1)/48)),top+Math.Min(bottom-top,(int)((y+.5)*(bottom-top+1)/24))));return mask;
        }
        public static double Similarity(Bitmap a,Rectangle ar,Bitmap b,Rectangle br)
        {var x=Glyph(a,ar);var y=Glyph(b,br);if(x==null||y==null)return 0;double best=0;for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){int aa=0,bb=0,ab=0;for(int j=1;j<23;j++)for(int i=1;i<47;i++){bool p=x[j*48+i],q=y[(j+dy)*48+i+dx];if(p)aa++;if(q)bb++;if(p&&q)ab++;}if(aa>0&&bb>0)best=Math.Max(best,ab/Math.Sqrt((double)aa*bb));}return best;}
        public static QuickScreenText Find(Bitmap image,Bitmap template,Rectangle search,out double confidence)
        {
            string variant=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"assets","fishing","addon-ignore-button-20261210.png");if(!System.IO.File.Exists(variant))variant="assets/fishing/addon-ignore-button-20261210.png";
            using(var alternate=System.IO.File.Exists(variant)?new Bitmap(variant):null){
            confidence=0;search.Intersect(new Rectangle(0,0,image.Width,image.Height));int width=search.Width,height=search.Height;if(width<1||height<1)return null;
            var red=new bool[width*height];for(int y=0;y<height;y++)for(int x=0;x<width;x++)red[y*width+x]=Red(image.GetPixel(search.X+x,search.Y+y));
            QuickScreenText found=null;var queue=new Queue<int>();
            for(int p=0;p<red.Length;p++)if(red[p]){red[p]=false;queue.Enqueue(p);int l=width,t=height,r=0,b=0,count=0;while(queue.Count>0){int n=queue.Dequeue(),x=n%width,y=n/width;count++;l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);b=Math.Max(b,y);foreach(int k in new[]{x>0?n-1:-1,x+1<width?n+1:-1,y>0?n-width:-1,y+1<height?n+width:-1})if(k>=0&&red[k]){red[k]=false;queue.Enqueue(k);}}
                int w=r-l+1,h=b-t+1;if(w<40||w>600||h<9||h>100||w<2*h||w>16*h||count<w*h*.25)continue;
                var rect=Rectangle.Intersect(new Rectangle(search.X+l-2,search.Y+t-2,w+4,h+4),new Rectangle(0,0,image.Width,image.Height));double score=Similarity(image,rect,template,new Rectangle(0,0,template.Width,template.Height));
                if(alternate!=null)score=Math.Max(score,Similarity(image,rect,alternate,new Rectangle(0,0,alternate.Width,alternate.Height)));
                confidence=Math.Max(confidence,score);if(score<.70)continue;if(found!=null)return null;confidence=score;found=new QuickScreenText{Text="忽略",X=rect.X,Y=rect.Y,Width=rect.Width,Height=rect.Height};
            }return found;}
        }
    }
}
