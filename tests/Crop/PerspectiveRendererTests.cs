using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class PerspectiveRendererTests
    {
        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Perspective renderer: "+reason);
        }

        // Blue and green encode the source coordinates. Red distinguishes
        // real samples, including the edges, from white or black padding.
        static BitmapSource Grid(int w,int h)
        {
            var bytes=new byte[w*h*3];
            for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
            {
                int i=(y*w+x)*3;
                bytes[i]=(byte)(x+16); bytes[i+1]=(byte)(y+16); bytes[i+2]=180;
            }
            var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr24,null,bytes,w*3);
            image.Freeze();
            return image;
        }

        static byte[] Pixels(BitmapSource image)
        {
            if(image.Format!=PixelFormats.Bgr24) image=new FormatConvertedBitmap(image,PixelFormats.Bgr24,null,0);
            var bytes=new byte[image.PixelWidth*image.PixelHeight*3];
            image.CopyPixels(bytes,image.PixelWidth*3,0);
            return bytes;
        }

        static void Mapping()
        {
            var p=new Perspective { A=.12,B=-.08,P=.15,Q=-.20,Constrain=false };
            Point uv=new Point(.66,.34),actual,back;
            double x=2*uv.X-1,y=2*uv.Y-1,d=1+p.P*x+p.Q*y;
            var expected=new Point(.5+.5*(x+p.A*y)/d,.5+.5*(y+p.B*x)/d);
            var map=new PerspectiveMap(p,180,120);
            Require(map.Forward(uv,out actual) && (actual-expected).Length<1e-10,"fitted homography");
            Require(map.Inverse(actual,out back) && (back-uv).Length<1e-10,"inverse homography");
            map=new PerspectiveMap(new Perspective { Rotate=10,Constrain=false },180,120);
            double angle=10*Math.PI/180;
            expected=new Point(.5+.25*Math.Cos(angle),.5+.375*Math.Sin(angle));
            Require(map.Forward(new Point(.75,.5),out actual) && (actual-expected).Length<1e-10,
                "rotation must be clockwise in physical pixels");
            map=new PerspectiveMap(new Perspective { Projection=100,Constrain=false },180,120);
            Require(map.Forward(new Point(.9,.5),out actual) && actual.X<.89 && actual.X>.5 &&
                map.Inverse(actual,out back) && Math.Abs(back.X-.9)<1e-10,"wide-angle edge compression");

            p.Rotate=-8; p.Aspect=27; p.OffsetX=-18; p.OffsetY=14; p.Constrain=true;
            p.Projection=78; p.Horizontal=-65; p.Vertical=80;
            map=new PerspectiveMap(p,180,120);
            var full=new PerspectiveMap(p,6240,4160);
            p.Turn(true);
            var turned=new PerspectiveMap(p,120,180);
            p.Mirror(true);
            var flipped=new PerspectiveMap(p,120,180);
            for(int j=0;j<=8;j++)
            for(int i=0;i<=8;i++)
            {
                var point=new Point(i/8.0,j/8.0);
                Require(map.Inverse(point,out back),"constrained guide outside image");
                Require(full.Forward(back,out actual) && (actual-point).Length<1e-9,
                    "guide moved between preview and full resolution");
                Require(turned.Forward(new Point(1-back.Y,back.X),out actual) &&
                    (actual-new Point(1-point.Y,point.X)).Length<1e-9,"guide moved after a quarter turn");
                Require(flipped.Forward(new Point(back.Y,back.X),out actual) &&
                    (actual-new Point(point.Y,point.X)).Length<1e-9,"guide moved after flip");
            }
        }

        static void Borders()
        {
            var source=Grid(160,100);
            Require(CropRenderer.Warp(source,new Perspective())==source,"identity should bypass sampling");
            var p=new Perspective { Scale=50,OffsetX=25,OffsetY=-10,Constrain=false };
            var image=CropRenderer.Warp(source,p);
            Require(image.IsFrozen && image.PixelWidth==160 && image.PixelHeight==100,"canvas dimensions");
            byte[] data=Pixels(image);
            for(int y=0;y<100;y++)
            for(int x=0;x<160;x++)
            {
                int i=(160*y+x)*3;
                if(x>=60 && x<140 && y>=20 && y<70)
                    Require(data[i+2]==180 && Math.Abs(data[i]-(16.5+2*(x-60)))<1 &&
                        Math.Abs(data[i+1]-(16.5+2*(y-20)))<1,"scale and translation");
                else Require(data[i]==255 && data[i+1]==255 && data[i+2]==255,"empty space must be white");
            }
            Point ignored;
            Require(!new PerspectiveMap(p,160,100).Inverse(new Point(.1,.1),out ignored),"guide in white margin");
            foreach(int sign in new[]{-1,1})
            foreach(double projection in new[]{0.0,100.0})
            {
                p=new Perspective { A=2*sign,B=.42*sign,P=.5,Q=-.38,Rotate=10*sign,Vertical=-100,
                    Horizontal=100*sign,Aspect=-100*sign,Scale=50,OffsetX=100*sign,OffsetY=-100,
                    Projection=projection,Constrain=true };
                data=Pixels(CropRenderer.Warp(source,p));
                for(int i=2;i<data.Length;i+=3) Require(data[i]==180,"constrained empty edge");
            }
            try { CropRenderer.Warp(source,new Perspective { Scale=double.NaN }); }
            catch(InvalidDataException) { return; }
            throw new Exception("Perspective renderer accepted invalid geometry");
        }

        static void Composite()
        {
            var source=Grid(180,120);
            var p=new Perspective { Vertical=40,Horizontal=-15,A=-.09,B=.04,Aspect=22,Projection=56,Rotate=4 };
            var crop=new Crop { Perspective=p,Turns=1,FlipX=true,Angle=12,Left=.2,Top=.3,Width=.5,Height=.4 };
            var oriented=CropRenderer.Orthogonal(source,crop);
            Require(oriented.PixelWidth==120 && oriented.PixelHeight==180 && Pixels(oriented)[0]==16,
                "orientation must not apply perspective or crop");
            var result=CropRenderer.Apply(source,crop);
            Require(result.PixelWidth==60 && result.PixelHeight==72 && result.IsFrozen,"final crop dimensions");
            var pixels=Pixels(result);
            double rad=crop.Angle*Math.PI/180;
            var map=new PerspectiveMap(p,120,180);
            for(int j=0;j<72;j+=7)
            for(int i=0;i<60;i+=7)
            {
                double dx=24+i+.5-60,dy=54+j+.5-90;
                var screen=new Point(.5+(dx*Math.Cos(rad)+dy*Math.Sin(rad))/120,
                    .5+(-dx*Math.Sin(rad)+dy*Math.Cos(rad))/180);
                Point raw;
                Require(map.Inverse(screen,out raw),"unexpected blank area");
                // A clockwise quarter-turn followed by FlipX transposes the grid.
                int offset=(j*60+i)*3;
                Require(Math.Abs(pixels[offset]-(raw.Y*180+15.5))<.51 &&
                    Math.Abs(pixels[offset+1]-(raw.X*120+15.5))<.51,"composition order or extra resampling");
            }
            var original=PreviewTests.Jpeg(6);
            Require(CropRenderer.Jpeg(original,new Crop { Perspective=new Perspective { Constrain=false } })==original,
                "changing only the edge preference re-encoded the camera JPEG");
            var jpeg=CropRenderer.Jpeg(original,new Crop {
                Perspective=new Perspective { Scale=50,Constrain=false } });
            using(var stream=new MemoryStream(jpeg))
            {
                var frame=new JpegBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
                var bytes=Pixels(frame);
                Require(Preview.Orientation(frame)==1 && frame.PixelWidth==64 && frame.PixelHeight==96 &&
                    bytes[0]>=250 && bytes[(36*64+25)*3]<200,"JPEG EXIF order or white margin");
            }
        }

        internal static void Run()
        {
            Mapping(); Borders(); Composite();
            Console.WriteLine("Perspective renderer OK: projection, guides, constrained edges, margins, rotation, crop and EXIF.");
        }
    }
}
