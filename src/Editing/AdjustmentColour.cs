using System;
using System.Threading.Tasks;
using System.Windows;

namespace RawDesk
{
    internal static partial class AdjustmentRenderer
    {
        sealed class Colour
        {
            readonly byte[] red=new byte[256],green=new byte[256],blue=new byte[256];
            readonly double[] gradeR=new double[256],gradeG=new double[256],gradeB=new double[256];
            readonly double[] hue=new double[360],sat=new double[360],lum=new double[360];
            readonly double[] matrix=new double[9];
            readonly double saturation,vibrance;
            readonly bool calibrate,mix,grade,neutral;

            internal Colour(Adjustments e)
            {
                saturation=e["Saturation"]*.01;
                vibrance=e["Vibrance"]*.01;
                double temperature=e["Temperature"]*.006,tint=e["Tint"]*.003;
                var regions=e.ParametricCurve();
                Tone(red,e,1,temperature+tint,regions);
                Tone(green,e,2,-tint,regions);
                Tone(blue,e,3,-temperature+tint,regions);
                calibrate=Primary(e,"Red",0) | Primary(e,"Green",1) | Primary(e,"Blue",2);
                mix=Mixer(e);
                grade=Grading(e);
                neutral=!calibrate && !mix && !grade && saturation==0 && vibrance==0;
            }

            // Fold white balance, linear-light EV, tonal regions and master
            // and channel curves into one table for each input channel.
            static void Tone(byte[] table,Adjustments e,int channel,double balance,Point[] regions)
            {
                double contrast=e["Contrast"]*.009,shadows=e["Shadows"]*.01,highlights=e["Highlights"]*.01;
                double whites=e["Whites"]*.01,blacks=e["Blacks"]*.01,dehaze=e["Dehaze"]*.01;
                double exposure=Math.Pow(2,e["Exposure"]),gain=Math.Pow(2,balance);
                for(int i=0;i<256;i++)
                {
                    double x=i/255.0;
                    double linear=x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);
                    linear*=exposure;
                    x=Unit(gain*(linear<=.0031308?12.92*linear:1.055*Math.Pow(linear,1/2.4)-.055));
                    x+=contrast*x*(1-x)*(2*x-1);
                    double lo=1-x;
                    x+=x*lo*1.35*(lo*lo*shadows+x*x*highlights)
                        +.25*(lo*lo*lo*blacks+x*x*x*whites);
                    // Estimate the veiling component as diffuse white light.
                    x=Unit((x-.35*dehaze)/(1-.35*dehaze));
                    double level=regions==null?x*255:Adjustments.CurveValue(regions,x*255);
                    double master=Adjustments.CurveValue(e.Curves[0],level);
                    table[i]=Byte(Adjustments.CurveValue(e.Curves[channel],master));
                }
            }

            // RGB at full chroma and the specified hue in degrees.
            static void Wheel(double angle,out double r,out double g,out double b)
            {
                double h=(angle+360)%360/60;
                r=Unit(Math.Abs(h-3)-1);
                g=Unit(2-Math.Abs(h-2));
                b=Unit(2-Math.Abs(h-4));
            }

            // Each column describes how one primary moves. Apply the matrix
            // only to chroma so equal RGB components stay neutral.
            bool Primary(Adjustments e,string name,int column)
            {
                double h=e[name+"Hue"],s=e[name+"Saturation"];
                if(h==0 && s==0) return false;
                double r,g,b;
                Wheel(column*120+h*.3,out r,out g,out b);
                double mean=.213*r+.715*g+.072*b;
                matrix[column]=r+(r-mean)*s*.01-(column==0?1:0);
                matrix[3+column]=g+(g-mean)*s*.01-(column==1?1:0);
                matrix[6+column]=b+(b-mean)*s*.01-(column==2?1:0);
                return true;
            }

            bool Mixer(Adjustments e)
            {
                if(!e.Changed("PointShift") && !e.Changed("PointSat") && !e.Changed("PointLum"))
                {
                    bool any=false;
                    for(int i=0;i<8;i++) any|=e.Changed("Hue"+i) || e.Changed("Sat"+i) || e.Changed("Lum"+i);
                    if(!any) return false;
                }
                // Smooth interpolation between adjacent swatches across the
                // red seam. A sampled colour contributes a separate soft mask.
                int[] stops={0,30,60,120,180,240,270,300,360};
                for(int i=0;i<8;i++)
                {
                    int next=(i+1)%8;
                    double h1=e["Hue"+i],h2=e["Hue"+next],s1=e["Sat"+i],s2=e["Sat"+next];
                    double l1=e["Lum"+i],l2=e["Lum"+next];
                    for(int h=stops[i];h<stops[i+1];h++)
                    {
                        double t=Smooth((double)(h-stops[i])/(stops[i+1]-stops[i]));
                        double d=Math.Abs(h-e["PointHue"]);
                        double weight=1-Smooth(Math.Min(d,360-d)/(.6*e["PointRange"]));
                        hue[h]=.3*(h1+(h2-h1)*t)+.6*weight*e["PointShift"];
                        sat[h]=.01*(s1+(s2-s1)*t+weight*e["PointSat"]);
                        lum[h]=.005*(l1+(l2-l1)*t+weight*e["PointLum"]);
                    }
                }
                return true;
            }

            bool Grading(Adjustments e)
            {
                bool enabled=false;
                double blend=.08+.0042*e["Blending"],balance=.003*e["Balance"];
                for(int zone=0;zone<4;zone++)
                {
                    double s=e["GradeSat"+zone],l=e["GradeLum"+zone]*.8;
                    if(s==0 && l==0) continue;
                    enabled=true;
                    double r,g,b;
                    Wheel(e["GradeHue"+zone],out r,out g,out b);
                    double mean=.213*r+.715*g+.072*b;
                    for(int i=0;i<256;i++)
                    {
                        double x=i/255.0+balance;
                        double low=1-Smooth(.5+(x-.3)/(2*blend));
                        double high=Smooth(.5+(x-.7)/(2*blend));
                        double weight=zone==3?1:zone==0?low:zone==2?high:1-low-high;
                        gradeR[i]+=weight*(l+s*(r-mean));
                        gradeG[i]+=weight*(l+s*(g-mean));
                        gradeB[i]+=weight*(l+s*(b-mean));
                    }
                }
                if(e.Changed("ShadowTint"))
                {
                    enabled=true;
                    for(int i=0;i<256;i++)
                    {
                        double delta=.35*e["ShadowTint"]*(1-Smooth(i/160.0));
                        gradeR[i]+=delta; gradeG[i]-=delta; gradeB[i]+=delta;
                    }
                }
                return enabled;
            }

            void Mix(ref double r,ref double g,ref double b)
            {
                double hi=Math.Max(r,Math.Max(g,b)),lo=Math.Min(r,Math.Min(g,b)),chroma=hi-lo;
                if(chroma<.001) return;
                double h=60*(hi==r?(g-b)/chroma:hi==g?2+(b-r)/chroma:4+(r-g)/chroma);
                if(h<0) h+=360;
                int angle=(int)(h+.5)%360;
                if(hue[angle]==0 && sat[angle]==0 && lum[angle]==0) return;
                double l=(hi+lo)*.5;
                double s=chroma/(255-Math.Abs(2*l-255));
                l=255*Unit((l+lum[angle]*chroma)/255);
                chroma=(255-Math.Abs(2*l-255))*Unit(s*(1+sat[angle]));
                Wheel(h+hue[angle],out r,out g,out b);
                r=l+(r-.5)*chroma; g=l+(g-.5)*chroma; b=l+(b-.5)*chroma;
            }

            internal void Apply(byte[] pixels,int w,int h,int channels)
            {
                if(neutral)
                {
                    bool identity=true;
                    for(int i=0;i<256;i++) if(red[i]!=i || green[i]!=i || blue[i]!=i) { identity=false; break; }
                    if(identity) return;
                }
                Parallel.For(0,h,y=>
                {
                    int end=(y+1)*w*channels;
                    for(int i=y*w*channels;i<end;i+=channels)
                    {
                        if(neutral)
                        {
                            pixels[i]=blue[pixels[i]]; pixels[i+1]=green[pixels[i+1]]; pixels[i+2]=red[pixels[i+2]];
                            continue;
                        }
                        double r=red[pixels[i+2]],g=green[pixels[i+1]],b=blue[pixels[i]];
                        if(calibrate)
                        {
                            double lo=Math.Min(r,Math.Min(g,b)),cr=r-lo,cg=g-lo,cb=b-lo;
                            r=Byte(r+matrix[0]*cr+matrix[1]*cg+matrix[2]*cb);
                            g=Byte(g+matrix[3]*cr+matrix[4]*cg+matrix[5]*cb);
                            b=Byte(b+matrix[6]*cr+matrix[7]*cg+matrix[8]*cb);
                        }
                        if(mix) Mix(ref r,ref g,ref b);
                        double l=.213*r+.715*g+.072*b;
                        if(saturation!=0 || vibrance!=0)
                        {
                            double range=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
                            double scale=(1+saturation)*(1+vibrance*(1-range/255));
                            r=l+(r-l)*scale; g=l+(g-l)*scale; b=l+(b-l)*scale;
                        }
                        if(grade)
                        {
                            int level=Byte(l);
                            r+=gradeR[level]; g+=gradeG[level]; b+=gradeB[level];
                        }
                        pixels[i]=Byte(b); pixels[i+1]=Byte(g); pixels[i+2]=Byte(r);
                    }
                });
            }
        }
    }
}
