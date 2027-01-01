using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class AdjustmentRendererTests
    {
        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Adjustments: "+reason);
        }

        static BitmapSource Image(int w,int h,byte[] pixels)
        {
            int c=pixels.Length/(w*h);
            var source=BitmapSource.Create(w,h,120,120,c==4?PixelFormats.Bgra32:PixelFormats.Bgr24,null,pixels,w*c);
            source.Freeze();
            return source;
        }

        static byte[] Pixels(BitmapSource source,Adjustments edits)
        {
            var output=AdjustmentRenderer.Apply(source,edits);
            Require(output.IsFrozen && output.PixelWidth==source.PixelWidth && output.PixelHeight==source.PixelHeight &&
                output.Format==source.Format && output.DpiX==120 && output.DpiY==120,"invalid output layout");
            int stride=output.PixelWidth*(output.Format.BitsPerPixel/8);
            var bytes=new byte[stride*output.PixelHeight];
            output.CopyPixels(bytes,stride,0);
            return bytes;
        }

        static void Model()
        {
            var e=new Adjustments();
            Require(e.IsEmpty && !e.ChangesPixels && e.Serialize()=="" && e.Same(Adjustments.Parse("")),"neutral draft");
            e["Focus"]=39; e["Detail"]=68; e["PointHue"]=128; e["GradeHue0"]=60;
            Require(!e.IsEmpty && !e.ChangesPixels,"inactive settings should not recompress a photograph");
            foreach(string key in Adjustments.Keys)
            {
                e[key]=Adjustments.Default(key);
                Require(!e.Changed(key),"did not clear "+key);
                e[key]=Adjustments.Max(key)*.913;
            }
            e.Curves[3]=new[]{new Point(0,20),new Point(128,175),new Point(250,47),new Point(255,230)};
            var copy=e.Copy();
            Require(e.Same(copy) && e.Same(Adjustments.Parse(e.Serialize())),"round trip");
            copy.Curves[3][0].Y=11; copy["Exposure"]=0;
            Require(e.Curves[3][0].Y==20 && e.Changed("Exposure") && !e.Same(copy),"shallow copy");
            for(int i=1;i<e.Curves[3].Length;i++)
            {
                var a=e.Curves[3][i-1]; var b=e.Curves[3][i];
                for(double x=a.X;x<=b.X;x+=.5)
                {
                    double y=Adjustments.CurveValue(e.Curves[3],x);
                    Require(y>=Math.Min(a.Y,b.Y) && y<=Math.Max(a.Y,b.Y),"curve overshoot");
                }
            }
            foreach(var bad in new[]{"Unknown=1","Exposure=1|Exposure=2","Blacks=NaN","Radius=3.01",
                "Grain=-1","Blur=Infinity","curve0=0:0,255:255","Curve0=0:10,112:10,111:20,255:255",
                "Curve0=0:0,0:15,255:255","Curve1=1:0,255:255","Curve3=0:0,255:256","Curve4=0:0,255:255"})
            {
                try { Adjustments.Parse(bad); }
                catch(InvalidDataException) { continue; }
                throw new Exception("Invalid adjustment accepted: "+bad);
            }
        }

        static void Colour()
        {
            var src=Image(3,1,new byte[]{128,128,128, 0,0,255, 255,0,0});
            var e=new Adjustments();
            Require(AdjustmentRenderer.Apply(src,e)==src && AdjustmentRenderer.Apply(src,null)==src,"identity");
            e["Exposure"]=1;
            var p=Pixels(src,e);
            Require(Math.Abs(p[0]-176)<=1 && p[0]==p[1] && p[1]==p[2],"linear exposure");
            e["Exposure"]=0; e["Saturation"]=-100;
            p=Pixels(src,e);
            Require(p[3]==p[4] && p[4]==p[5] && p[6]==p[7] && p[7]==p[8] && p[3]>p[6],"monochrome luma");
            e["Saturation"]=0; e["Hue0"]=100;
            p=Pixels(src,e);
            Require(p[4]>=127 && p[5]==255 && p[6]==255 && p[7]==0 && p[8]==0,"red mixer affected blue");
            e["Hue0"]=0;
            e.Curves[0]=new[]{new Point(0,0),new Point(128,160),new Point(255,255)};
            e.Curves[1]=new[]{new Point(0,10),new Point(160,105),new Point(255,240)};
            p=Pixels(src,e);
            Require(p[0]==160 && p[1]==160 && p[2]==105 && p[5]==240 && p[8]==10,"master and red curves");
        }

        static void TonalRegions()
        {
            var ramp=Image(256,1,Enumerable.Range(0,768).Select(i=>(byte)(i/3)).ToArray());
            var e=new Adjustments();
            Require(e["ParametricShadowSplit"]==25 && e["ParametricMidtoneSplit"]==50 &&
                e["ParametricHighlightSplit"]==75,"parametric defaults");
            e["ParametricShadowSplit"]=100; e["ParametricMidtoneSplit"]=0;
            e["ParametricHighlightSplit"]=0; e["GradeHue3"]=45;
            Require(!e.IsEmpty && !e.ChangesPixels && AdjustmentRenderer.Apply(ramp,e)==ramp,"inactive splits or global hue");
            e["ParametricShadows"]=100; e["ParametricDarks"]=-100;
            e["ParametricLights"]=100; e["ParametricHighlights"]=-100;
            var p=Pixels(ramp,e);
            Require(p[0]==0 && p[765]==255 && e["ParametricShadowSplit"]==100,"crossed splits changed inputs");
            for(int i=3;i<p.Length;i+=3) Require(p[i]>=p[i-3],"tonal reversal at crossed splits");
            e=new Adjustments();
            e["ParametricDarks"]=60; e["ParametricLights"]=-60;
            p=Pixels(ramp,e);
            Require(p[96*3]>96 && p[160*3]<160,"parametric dark and light directions");
            e=new Adjustments();
            e["GradeLum3"]=10; e["GradeLum0"]=10;
            p=Pixels(ramp,e);
            Require(p[6*3]==22 && p[230*3]==238,"global grading did not stack with shadows");
        }

        static void AllControls()
        {
            var data=new byte[43*145*3];
            new Random(341).NextBytes(data);
            var src=Image(43,145,data);
            foreach(string key in Adjustments.Keys)
            {
                var e=new Adjustments();
                if(key=="Radius" || key=="Detail" || key=="Masking") e["Sharpen"]=100;
                if(key=="Focus") e["Blur"]=100;
                if(key=="PointHue" || key=="PointRange") e["PointShift"]=60;
                if(key=="Blending" || key=="Balance") e["GradeSat0"]=80;
                if(key.StartsWith("GradeHue",StringComparison.Ordinal)) e["GradeSat"+key.Last()]=80;
                if(key.EndsWith("Split",StringComparison.Ordinal))
                {
                    e["ParametricDarks"]=70;
                    e["ParametricLights"]=-70;
                }
                var before=Pixels(src,e);
                e[key]=Adjustments.Max(key)*.83;
                Require(!before.SequenceEqual(Pixels(src,e)),"no effect from "+key);
            }
            var combined=new Adjustments();
            foreach(string key in Adjustments.Keys) combined[key]=Adjustments.Max(key)*.7;
            var first=Task.Run(()=>Pixels(src,combined)).Result;
            Require(first.SequenceEqual(Pixels(src,combined)),"unstable render or grain");
            Require(data.SequenceEqual(Pixels(src,new Adjustments())),"input was modified");
        }

        static void Alpha()
        {
            var data=new byte[151*129*4];
            for(int i=0;i<data.Length;i+=4)
            {
                // Hide red among translucent blue samples, including across worker bands.
                data[i+3]=(byte)(i%11==0?0:1+i%255);
                data[i+(data[i+3]==0?2:0)]=255;
            }
            var src=Image(151,129,data);
            var e=new Adjustments();
            e["Blur"]=100; e["LuminanceNoise"]=75; e["Clarity"]=-65;
            var p=Pixels(src,e);
            for(int i=0;i<p.Length;i+=4)
                Require(p[i+3]==data[i+3] && (p[i+3]==0 || (p[i]==255 && p[i+1]==0 && p[i+2]==0)),"alpha bleed");
            e["Distortion"]=-70;
            p=Pixels(src,e);
            for(int i=0;i<p.Length;i+=4)
                Require(p[i+3]==0 || (p[i]==255 && p[i+2]==0),"radial alpha bleed");
            var single=Image(1,1,new byte[]{21,22,23,127});
            Require(Pixels(single,e).SequenceEqual(new byte[]{21,22,23,127}),"single pixel");
        }

        internal static void Run()
        {
            Model(); Colour(); TonalRegions(); AllControls(); Alpha();
            Console.WriteLine("Adjustments OK: snapshots, validation, tone curves, every slider, deterministic rendering and alpha.");
        }
    }
}
