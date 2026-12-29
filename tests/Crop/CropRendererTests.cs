using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class CropRendererTests
    {
        static void Require(bool ok,string reason)
        {
            if(!ok) throw new Exception("Crop: "+reason);
        }

        static BitmapSource Grid(int w,int h)
        {
            var bytes=new byte[w*h*3];
            for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
            {
                int i=(y*w+x)*3;
                bytes[i]=(byte)(32+x); bytes[i+1]=(byte)(32+y); bytes[i+2]=193;
            }
            var source=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr24,null,bytes,w*3);
            source.Freeze();
            return source;
        }

        static byte[] Pixels(BitmapSource image)
        {
            if(image.Format!=PixelFormats.Bgr24) image=new FormatConvertedBitmap(image,PixelFormats.Bgr24,null,0);
            var bytes=new byte[image.PixelWidth*image.PixelHeight*3];
            image.CopyPixels(bytes,image.PixelWidth*3,0);
            return bytes;
        }

        static void Transforms()
        {
            var source=Grid(96,64);
            Require(CropRenderer.Apply(source,null)==source && CropRenderer.Apply(source,new Crop())==source,"empty crop");
            for(int t=0;t<4;t++)
            for(int f=0;f<4;f++)
            {
                var crop=new Crop { Turns=t,FlipX=(f&1)!=0,FlipY=(f&2)!=0,Left=.25,Top=.125,Width=.5,Height=.625 };
                int w=t%2==0?96:64,h=t%2==0?64:96;
                var image=CropRenderer.Apply(source,crop);
                Require(image.IsFrozen && image.PixelWidth==w/2 && image.PixelHeight==h*5/8,"turn dimensions");
                var bytes=Pixels(image);
                for(int y=0;y<image.PixelHeight;y++)
                for(int x=0;x<image.PixelWidth;x++)
                {
                    int u=x+w/4,v=y+h/8;
                    if(crop.FlipX) u=w-1-u;
                    if(crop.FlipY) v=h-1-v;
                    int sx=t==0?u:t==1?v:t==2?95-u:95-v;
                    int sy=t==0?v:t==1?63-u:t==2?63-v:u;
                    int i=(y*image.PixelWidth+x)*3;
                    Require(bytes[i]==32+sx && bytes[i+1]==32+sy && bytes[i+2]==193,"turn/flip order or crop offset");
                }
            }
            var corner=CropRenderer.Apply(source,new Crop{Left=.999,Top=.999,Width=.001,Height=.001});
            Require(corner.PixelWidth==1 && corner.PixelHeight==1 && Pixels(corner)[0]==127,"one-pixel crop at edge");
        }

        static void Angles()
        {
            var source=Grid(128,128);
            foreach(double angle in new[]{-45.0,-13.5,13.5,45.0})
            {
                double rad=angle*Math.PI/180;
                double side=1/(Math.Cos(rad)+Math.Abs(Math.Sin(rad)));
                var crop=new Crop { Angle=angle,Left=(1-side)/2,Top=(1-side)/2,Width=side,Height=side };
                var result=Task.Run(()=>CropRenderer.Apply(source,crop)).Result;
                int n=(int)Math.Round(side*128);
                Require(result.IsFrozen && result.PixelWidth==n && result.PixelHeight==n,"straightening dimensions");
                var bytes=Pixels(result);
                for(int y=0;y<n;y++)
                for(int x=0;x<n;x++)
                {
                    int i=(y*n+x)*3;
                    double dx=x-(n-1)*.5,dy=y-(n-1)*.5;
                    double sx=95.5+Math.Cos(rad)*dx+Math.Sin(rad)*dy;
                    double sy=95.5-Math.Sin(rad)*dx+Math.Cos(rad)*dy;
                    Require(bytes[i+2]==193 && Math.Abs(bytes[i]-sx)<1 && Math.Abs(bytes[i+1]-sy)<1,
                        "wrong straightening angle or black border");
                }
            }
            // After a clockwise turn and a vertical flip, screen coordinates are
            // (63-y,95-x). Rotate around the full image centre, not the crop centre.
            var mixed=CropRenderer.Apply(Grid(96,64),new Crop {
                Turns=1,FlipY=true,Angle=30,Left=.25,Top=.375,Width=.25,Height=.25 });
            var sample=Pixels(mixed);
            int p=(9*16+3)*3;
            Require(mixed.PixelWidth==16 && mixed.PixelHeight==24 &&
                sample[p]==75 && sample[p+1]==76 && sample[p+2]==193,"off-centre straightening after flip and turn");
        }

        static void Jpeg()
        {
            byte[] data=PreviewTests.Jpeg(6);
            Require(CropRenderer.Jpeg(data,null)==data && CropRenderer.Jpeg(data,new Crop())==data,"empty JPEG changed");
            var plain=CropRenderer.Jpeg(PreviewTests.Jpeg(0),new Crop { Width=.5 });
            using(var input=new MemoryStream(plain))
            {
                var frame=new JpegBitmapDecoder(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
                Require(frame.PixelWidth==48 && Preview.Orientation(frame)==1,"crop without input EXIF");
            }
            var src=new JpegBitmapDecoder(new MemoryStream(data),BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
            var profiles=new ReadOnlyCollection<ColorContext>(new[]{new ColorContext(PixelFormats.Bgr24)});
            var encoder=new JpegBitmapEncoder { QualityLevel=97 };
            var thumb=new TransformedBitmap(src,new ScaleTransform(.25,.25));
            encoder.Frames.Add(BitmapFrame.Create(src,thumb,(BitmapMetadata)src.Metadata,profiles));
            using(var output=new MemoryStream()) { encoder.Save(output); data=output.ToArray(); }
            var original=new JpegBitmapDecoder(new MemoryStream(data),BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
            Require(original.Thumbnail!=null && Preview.Orientation(original)==6,"test JPEG orientation and thumbnail");

            var crop=new Crop { Turns=1,FlipX=true,Left=.5,Width=.5 };
            var encoded=Task.Run(()=>CropRenderer.Jpeg(data,crop)).Result;
            using(var input=new MemoryStream(encoded))
            {
                var frame=new JpegBitmapDecoder(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
                Require(frame.PixelWidth==48 && frame.PixelHeight==64 && Preview.Orientation(frame)==1,"EXIF order");
                Require(frame.Thumbnail==null && frame.ColorContexts!=null && frame.ColorContexts.Count==1,"thumbnail or ICC");
                var meta=(BitmapMetadata)frame.Metadata;
                const string ifd="/app1/ifd/",exif=ifd+"exif/";
                Require((string)meta.GetQuery(ifd+"{ushort=272}")=="X-T30 II" &&
                    (ushort)meta.GetQuery(exif+"{ushort=34855}")==160 &&
                    Convert.ToInt32(meta.GetQuery(exif+"{ushort=40962}"))==48 &&
                    Convert.ToInt32(meta.GetQuery(exif+"{ushort=40963}"))==64,"EXIF dimensions or shooting data");
                var bytes=Pixels(frame);
                Require(Math.Abs(bytes[(16*48+24)*3]-230)<5 && Math.Abs(bytes[(48*48+24)*3]-90)<5,
                    "EXIF must precede crop, turns and flips");
            }
        }

        internal static void Check()
        {
            Transforms(); Angles(); Jpeg();
            Console.WriteLine("Crop renderer OK: turns, flips, angles, edge sampling, original bytes, JPEG orientation, EXIF, ICC, thumbnail.");
        }
    }
}
