using System;

namespace RawDesk
{
    internal static class CropGeometryTests
    {
        static void Assert(bool ok,string reason)
        {
            if(!ok) throw new Exception("Crop geometry: "+reason);
        }
        static void Close(double got,double wanted,string reason)
        {
            Assert(Math.Abs(got-wanted)<1e-6,reason+" got "+got+", expected "+wanted);
        }
        static void CheckCorners(Crop c,double w,double h)
        {
            Assert(CropGeometry.Contains(c,w,h),"rejected its own result");
            Assert(c.Width>0 && c.Height>0 && c.Left>=0 && c.Top>=0 && c.Left+c.Width<=1 && c.Top+c.Height<=1,
                "outside unit canvas");
            double a=-c.Angle*Math.PI/180;
            foreach(double x in new[]{c.Left,c.Left+c.Width})
            foreach(double y in new[]{c.Top,c.Top+c.Height})
            {
                double dx=(x-.5)*w,dy=(y-.5)*h;
                double u=dx*Math.Cos(a)-dy*Math.Sin(a),v=dx*Math.Sin(a)+dy*Math.Cos(a);
                Assert(Math.Abs(u)<=w*.5+1e-6 && Math.Abs(v)<=h*.5+1e-6,"corner outside rotated image");
            }
        }
        static void CheckAnchor(Crop before,Crop after,double w,double h,int hx,int hy,bool centered)
        {
            double u=centered?.5:(1-hx)*.5,v=centered?.5:(1-hy)*.5;
            Close((before.Left+u*before.Width)*w,(after.Left+u*after.Width)*w,"X anchor");
            Close((before.Top+v*before.Height)*h,(after.Top+v*after.Height)*h,"Y anchor");
        }
        static void Basic()
        {
            var c=new Crop();
            CropGeometry.Fit(c,600,400,0);
            Assert(c.IsEmpty,"identity fit");
            CropGeometry.Fit(c,600,400,1);
            Close(c.Left,1.0/6,"square left"); Close(c.Width,2.0/3,"square width"); Close(c.Height,1,"square height");
            CropGeometry.Move(c,600,400,900,-80);
            Close(c.Left,1.0/3,"slide along top edge"); Close(c.Top,0,"clamp Y");
            c=new Crop { Left=.25,Top=.25,Width=.5,Height=.5 };
            CropGeometry.Move(c,600,400,31,-12);
            Close(c.Left*600,181,"move X"); Close(c.Top*400,88,"move Y");
            CropGeometry.Resize(c,600,400,-1,1,-10,17,0,false);
            Close(c.Left*600,171,"left handle"); Close(c.Width*600,310,"width"); Close(c.Height*400,217,"height");
            CropGeometry.Resize(c,600,400,1,-1,-900,900,0,false);
            Close(c.Width*600,12,"minimum width"); Close(c.Height*400,12,"minimum height");
            c=new Crop {Left=.25,Top=.25,Width=.5,Height=.5};
            CropGeometry.Resize(c,600,400,1,0,45,77,1.5,true);
            Close(c.Width*600,390,"centered width"); Close(c.Height*400,260,"centered height");
            Close(c.Left*600,105,"centered left"); Close(c.Top*400,70,"centered top");
            CropGeometry.Resize(c,600,400,0,-1,60,9999,1.5,false);
            Close(c.Height*400,12,"locked minimum height"); Close(c.Width*600,18,"locked minimum width");
            Close((c.Top+c.Height)*400,330,"bottom edge remained fixed");
            c=new Crop { Angle=45 };
            Assert(!CropGeometry.Contains(c,500,500),"full frame has unexposed corners");
            CropGeometry.Fit(c,500,500,0);
            CheckCorners(c,500,500);
            Close(c.Width,Math.Sqrt(.5),"largest inscribed square");
            Close(c.Height,c.Width,"square stays square");
            c=new Crop { Left=.4,Top=.4,Width=.2,Height=.2,Angle=45 };
            CropGeometry.Move(c,500,500,900,900);
            Close(c.Left+c.Width,.5+Math.Sqrt(.5)/2,"diagonal boundary");
            Close(c.Top,c.Left,"diagonal movement"); CheckCorners(c,500,500);
            c=new Crop { Left=.58,Top=.18,Width=.4,Height=.6,Angle=22 };
            var before=c.Copy();
            CropGeometry.Fit(c,700,400,1.5);
            CheckAnchor(before,c,700,400,0,0,true); CheckCorners(c,700,400);
            Close(c.Width*700/(c.Height*400),1.5,"fit ratio");
            c=new Crop { Left=.01,Top=.01,Width=.07,Height=.05,Angle=-45 };
            CropGeometry.Fit(c,400,700,0);
            CheckCorners(c,400,700);
            Close(c.Width,.07,"shift invalid centre rather than collapsing"); Close(c.Height,.05,"retain height");
            c=new Crop { Angle=-37, Turns=1,FlipX=true,FlipY=true };
            CropGeometry.Fit(c,8,7,0);
            CropGeometry.Resize(c,8,7,1,1,-500,-500,1,true);
            CheckCorners(c,8,7);
            // A nearly parallel edge at the bottom of a narrow preview must
            // still stop the right corner halfway across the screen.
            c=new Crop { Angle=-1e-7,Left=3e-9,Top=.97,Width=.2,Height=.03 };
            CropGeometry.Resize(c,85,265,1,1,1300,3100,0,false);
            CheckCorners(c,85,265);
            Assert(Math.Abs(c.Left+c.Width-.5)<.00001,"almost parallel boundary");
            Assert(!CropGeometry.Contains(null,12,12) && !CropGeometry.Contains(new Crop(),0,1) &&
                !CropGeometry.Contains(new Crop{Top=double.NaN},600,400) &&
                !CropGeometry.Contains(new Crop{Width=0},600,400) &&
                !CropGeometry.Contains(new Crop{Angle=46},600,400) &&
                !CropGeometry.Contains(new Crop{Left=-.01},600,400),"invalid geometry accepted");
        }

        static void DragCases()
        {
            var random=new Random(876);
            foreach(double angle in new[]{-45,-34.2,-.01,0,.01,24.5,45})
            foreach(double ratio in new[]{0.0,1.0,1.5,9.0/16,2.39})
            foreach(bool centered in new[]{false,true})
            for(int hx=-1;hx<=1;hx++)
            for(int hy=-1;hy<=1;hy++)
            {
                if(hx==0 && hy==0) continue;
                double w=random.Next(300,2200),h=random.Next(300,1800);
                var c=new Crop { Angle=angle,Turns=random.Next(0,4),FlipX=true,FlipY=centered };
                CropGeometry.Fit(c,w,h,ratio);
                CheckCorners(c,w,h);
                for(int trial=0;trial<8;trial++)
                {
                    var start=c.Copy();
                    CropGeometry.Move(c,w,h,w*(random.NextDouble()*4-2),h*(random.NextDouble()*4-2));
                    Assert(c.Width==start.Width && c.Height==start.Height,"move resized the crop");
                    CheckCorners(c,w,h);
                    start=c.Copy();
                    CropGeometry.Resize(c,w,h,hx,hy,w*(random.NextDouble()*4-2),h*(random.NextDouble()*4-2),ratio,centered);
                    CheckCorners(c,w,h); CheckAnchor(start,c,w,h,hx,hy,centered);
                    Assert(c.Width*w>=12-1e-6 && c.Height*h>=12-1e-6,"minimum size under rotation");
                    if(ratio>0) Close(c.Width*w/(c.Height*h),ratio,"locked aspect");
                    else
                    {
                        if(hx==0) Close(c.Width,start.Width,"vertical handle changed width");
                        if(hy==0) Close(c.Height,start.Height,"horizontal handle changed height");
                    }
                    Assert(c.Turns==start.Turns && c.FlipX && c.FlipY==centered && c.Angle==angle,"metadata changed");
                }
            }
        }

        internal static void Check()
        {
            Basic(); DragCases();
            var source=new Crop { Left=.125,Top=.125,Width=.5,Height=.75,Angle=5,FlipX=true,Aspect="1:1" };
            var portrait=new PhotoInfo { PreviewWidth=400,PreviewHeight=600 };
            var pasted=Shell.CropForTarget(source,portrait);
            CheckCorners(pasted,400,600);
            Close(pasted.Width*400,pasted.Height*600,"pasted square in portrait");
            Assert(pasted.FlipX && pasted.Angle==5 && source.Height==.75,"paste changed source or orientation");
            source.Turns=1;
            pasted=Shell.CropForTarget(source,portrait);
            Assert(pasted.Turns==1 && pasted.Height==source.Height && pasted.Left==source.Left &&
                pasted.Top==source.Top && pasted.Width==source.Width,"same-aspect paste moved the crop");
            Console.WriteLine("Crop geometry OK: fit, movement, eight handles, locked aspect, anchors, rotated bounds.");
        }
    }
}
