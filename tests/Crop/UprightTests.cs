using System;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class UprightTests
    {
        static void Check(bool ok,string detail) { if(!ok) throw new Exception("Upright: "+detail); }
        static void Close(double value,double expected,double tolerance,string detail)
        {
            Check(Math.Abs(value-expected)<tolerance,detail+" expected "+expected+", got "+value);
        }
        static double Across(Perspective p,double u,double v,bool vertical)
        {
            double x=2*u-1,y=2*v-1;
            return (vertical?x+p.A*y:y+p.B*x)/(1+p.P*x+p.Q*y);
        }
        static void Guided()
        {
            var lines=new[] { new GuideLine(.2,.1,.07,.9,true),new GuideLine(.91,.9,.72,.1,true),
                new GuideLine(.1,.14,.9,.24,false),new GuideLine(.9,.86,.1,.82,false) };
            foreach(var guides in new[] { lines,new[]{lines[0],lines[1]},new[]{lines[2],lines[3]},
                new[]{lines[1],lines[2]},new[]{lines[0],lines[1],lines[2]},new[]{lines[0],lines[2],lines[3]} })
            {
                var p=new Perspective { Mode=PerspectiveMode.Guided,Lines=guides,Scale=119,Rotate=3 };
                Check(Upright.Guided(guides,1500,1000,p) && p.Valid,"Failed valid guides");
                Check(p.Scale==119 && p.Rotate==3 && p.Lines==guides && p.Mode==PerspectiveMode.Guided,
                    "Changed manual controls");
                foreach(var g in guides)
                    Close(Across(p,g.X1,g.Y1,g.Vertical),Across(p,g.X2,g.Y2,g.Vertical),1e-8,"Guide not aligned");
            }
            var unchanged=new Perspective { A=.05,B=-.08,P=.03,Q=.2 };
            foreach(var bad in new[] { new[]{lines[0]},new[]{lines[1],lines[1]},
                new[]{lines[0],lines[1],lines[0]},new[]{lines[0],new GuideLine(.2,.5,.5,.5,true)},
                new[]{lines[0],new GuideLine(.2,double.NaN,.6,.8,true)},
                new[]{new GuideLine(.1,0,.9,1,true),new GuideLine(.9,0,.1,1,true)} })
                Check(!Upright.Guided(bad,1600,900,unchanged),"Accepted unstable guides");
            Check(unchanged.A==.05 && unchanged.B==-.08 && unchanged.P==.03 && unchanged.Q==.2,
                "Failed fit changed the existing correction");
        }

        static BitmapSource Pixels(int width,int height,Func<double,double,byte> value)
        {
            var bytes=new byte[width*height];
            for(int y=0;y<height;y++)
            for(int x=0;x<width;x++)
                bytes[y*width+x]=value((2*x+1.0)/width-1,(2*y+1.0)/height-1);
            return BitmapSource.Create(width,height,96,96,PixelFormats.Gray8,null,bytes,width);
        }

        // A facade with converging pillars, storeys, sensor noise and a
        // foreground diagonal that disagrees with the main line families.
        static BitmapSource Facade(int width,int height)
        {
            var noise=new Random(19);
            return Pixels(width,height,(x,y)=>
            {
                int shade=180+noise.Next(-8,9);
                for(int i=-2;i<=2;i++)
                {
                    double c=i*.33;
                    if((Math.Abs(y)<.83 && Math.Abs(x-c-(-.045+.16*c)*y)<.009) ||
                        (Math.Abs(x)<.87 && Math.Abs(y-c-(.09-.1*c)*x)<.009)) shade-=72;
                }
                if(Math.Abs(y-.49*x-.19)<.012) shade=50;
                return (byte)shade;
            });
        }

        static void Automatic()
        {
            var p=new Perspective();
            var facade=Facade(1200,800);
            foreach(var source in new[]{facade,Facade(360,510)})
            {
                Check(Upright.Detect(source,PerspectiveMode.Full,p) && p.Valid,"No facade fit");
                Close(p.A,.045,.009,"Vertical tilt");
                Close(p.B,-.09,.009,"Horizontal tilt");
                Close(p.Q-p.A*p.P,.16,.015,"Vertical convergence");
                Close(p.P-p.B*p.Q,-.1,.015,"Horizontal convergence");
            }
            Check(Upright.Detect(facade,PerspectiveMode.Vertical,p),"No vertical fit");
            Close(p.Q-p.A*p.P,.16,.015,"Vertical-only convergence");
            Close(p.P-p.B*p.Q,0,1e-9,"Vertical mode changed horizontal convergence");
            var color=new FormatConvertedBitmap(facade,PixelFormats.Bgr24,null,0);
            color.Freeze();
            Check(Task.Run(()=>Upright.Detect(color,PerspectiveMode.Auto,p)).Result,"No balanced fit on worker");
            Check(p.Q>.05 && p.Q<.16 && p.P<-.03 && p.P>-.13,"Unbalanced correction");
            var pillars=Pixels(500,350,(x,y)=>(byte)(Math.Abs(x-.08*y)<.6*(1+.19*y)?120:50));
            Check(Upright.Detect(pillars,PerspectiveMode.Vertical,p),"No isolated verticals");
            Close(p.A,-.08,.005,"Pillar tilt");
            Close(p.B,.08/.49,.008,"Implied rotation from verticals");
            Close(p.Q-p.A*p.P,.19,.01,"Pillar convergence");
            var skyline=Pixels(500,350,(x,y)=>(byte)(y>.18*x+.3?30:170));
            Check(Upright.Detect(skyline,PerspectiveMode.Level,p),"No horizon");
            Close(p.B,-.18,.006,"Horizon tilt");
            Close(p.A,.18*.7*.7,.006,"Roll correction did not account for aspect");
            Check(p.P==0 && p.Q==0,"Level introduced perspective");
            var old=p.B;
            var random=new Random(4);
            Check(!Upright.Detect(skyline,PerspectiveMode.Vertical,p) &&
                !Upright.Detect(Pixels(300,200,(x,y)=>120),PerspectiveMode.Full,p) &&
                !Upright.Detect(Pixels(500,300,(x,y)=>(byte)random.Next(256)),PerspectiveMode.Auto,p) &&
                !Upright.Detect(Pixels(360,270,(x,y)=>(byte)(Math.Abs(x)<.08 && y<0?220:210)),PerspectiveMode.Level,p)
                && p.B==old,"Spurious structure or changed target after failed detection");
        }

        internal static void Run()
        {
            Guided();
            Automatic();
            Console.WriteLine("Upright OK: guided, facade, horizon, balanced correction and unstructured images.");
        }
    }
}
