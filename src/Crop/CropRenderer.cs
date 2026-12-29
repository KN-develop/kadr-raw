using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class CropRenderer
    {
        // EXIF transforms indexed by clockwise quarter turns, then screen flips (X=1, Y=2).
        static readonly int[,] Orientations = {
            {1,2,4,3}, {6,5,7,8}, {3,4,2,1}, {8,7,5,6}
        };

        static int Round(double value)
        {
            return (int)Math.Round(value,MidpointRounding.AwayFromZero);
        }

        // The input is already oriented. Crop coordinates refer to the unexpanded
        // canvas AFTER the quarter turns, in both preview and full-size export.
        internal static BitmapSource Apply(BitmapSource source,Crop crop)
        {
            if(crop==null || crop.IsEmpty) return source;
            if(!(crop.Turns>=0 && crop.Turns<4 && Math.Abs(crop.Angle)<=45 &&
                crop.Width>0 && crop.Height>0 && crop.Left>=-1e-8 && crop.Top>=-1e-8 &&
                crop.Left+crop.Width<=1+1e-8 && crop.Top+crop.Height<=1+1e-8))
                throw new InvalidDataException(L.T("Проверьте границы и угол кадрирования."));

            var image=Preview.Oriented(source,Orientations[crop.Turns,(crop.FlipX?1:0)+(crop.FlipY?2:0)]);
            int w=image.PixelWidth,h=image.PixelHeight;
            int width=Math.Max(1,Round(crop.Width*w)),height=Math.Max(1,Round(crop.Height*h));
            if(crop.Angle!=0) return Straighten(image,crop,width,height);
            if(width==w && height==h) return image;
            int left=Math.Min(w-width,Round(crop.Left*w)),top=Math.Min(h-height,Round(crop.Top*h));
            var result=new CroppedBitmap(image,new Int32Rect(left,top,width,height));
            result.Freeze();
            return result;
        }

        static BitmapSource Straighten(BitmapSource image,Crop crop,int width,int height)
        {
            double angle=crop.Angle*Math.PI/180, cos=Math.Cos(angle),sin=Math.Sin(angle);
            int w=image.PixelWidth,h=image.PixelHeight;
            // Inverse mapping in pixel-centre coordinates. Only read the source
            // rectangle touched by the crop, including its interpolation halo.
            double dx=(crop.Left+crop.Width/2-.5)*w,dy=(crop.Top+crop.Height/2-.5)*h;
            double cx=(w-1)*.5+cos*dx+sin*dy,cy=(h-1)*.5-sin*dx+cos*dy;
            double rx=(cos*width+Math.Abs(sin)*height)*.5,ry=(Math.Abs(sin)*width+cos*height)*.5;
            int left=Math.Max(0,(int)Math.Floor(cx-rx)),top=Math.Max(0,(int)Math.Floor(cy-ry));
            int right=Math.Min(w-1,(int)Math.Ceiling(cx+rx)),bottom=Math.Min(h-1,(int)Math.Ceiling(cy+ry));
            if(left>right || top>bottom) throw new InvalidDataException(L.T("Рамка находится вне кадра."));
            int cols=right-left+1,rows=bottom-top+1,stride=checked(cols*3);
            var input=new byte[checked(stride*rows)];
            var output=new byte[checked(width*height*3)];
            if(image.Format!=PixelFormats.Bgr24) image=new FormatConvertedBitmap(image,PixelFormats.Bgr24,null,0);
            image.CopyPixels(new Int32Rect(left,top,cols,rows),input,stride,0);
            double x0=cx-left-cos*(width-1)*.5-sin*(height-1)*.5;
            double y0=cy-top+sin*(width-1)*.5-cos*(height-1)*.5;
            Parallel.For(0,height,y=>
            {
                double sx=x0+y*sin,sy=y0+y*cos;
                int dst=y*width*3;
                for(int x=0;x<width;x++,sx+=cos,sy-=sin)
                {
                    // Clamp both samples at an edge instead of blending with black.
                    double u=Math.Min(cols-1,Math.Max(0,sx)),v=Math.Min(rows-1,Math.Max(0,sy));
                    int ix=(int)u,iy=(int)v;
                    int fx=(int)((u-ix)*256+.5),fy=(int)((v-iy)*256+.5);
                    int a=iy*stride+ix*3,b=ix+1<cols?a+3:a,step=iy+1<rows?stride:0;
                    for(int c=0;c<3;c++,a++,b++)
                    {
                        int upper=input[a]*(256-fx)+input[b]*fx;
                        int lower=input[a+step]*(256-fx)+input[b+step]*fx;
                        output[dst++]=(byte)((upper*(256-fy)+lower*fy+32768)>>16);
                    }
                }
            });
            var result=BitmapSource.Create(width,height,image.DpiX,image.DpiY,PixelFormats.Bgr24,null,output,width*3);
            result.Freeze();
            return result;
        }

        static BitmapMetadata Metadata(BitmapFrame frame,BitmapSource result)
        {
            const string ifd="/app1/ifd/";
            var metadata=new BitmapMetadata("jpg");
            if(frame!=null)
            {
                // Copy only IFD0 and its children. Cloning the whole JPEG would
                // also copy the old thumbnail in IFD1 and the quantization tables.
                var original=frame.Metadata as BitmapMetadata;
                var root=original==null?null:original.Clone().GetQuery("/app1/ifd");
                if(root!=null) metadata.SetQuery("/app1/ifd",root);
            }
            metadata.SetQuery(ifd+"{ushort=274}",(ushort)1);
            if(metadata.ContainsQuery(ifd+"{ushort=256}")) metadata.SetQuery(ifd+"{ushort=256}",(uint)result.PixelWidth);
            if(metadata.ContainsQuery(ifd+"{ushort=257}")) metadata.SetQuery(ifd+"{ushort=257}",(uint)result.PixelHeight);
            metadata.SetQuery(ifd+"exif/{ushort=40962}",(uint)result.PixelWidth);
            metadata.SetQuery(ifd+"exif/{ushort=40963}",(uint)result.PixelHeight);
            return metadata;
        }

        static bool InvalidMetadata(Exception e)
        {
            return e is NotSupportedException || e is ArgumentException || e is InvalidOperationException || e is InvalidCastException ||
                e is System.Runtime.InteropServices.COMException || e is FormatException || e is IOException;
        }

        internal static byte[] Jpeg(byte[] data,Crop crop)
        {
            if(crop==null || crop.IsEmpty) return data;
            using(var input=new MemoryStream(data,false))
            using(var output=new MemoryStream())
            {
                var frame=new JpegBitmapDecoder(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad).Frames[0];
                var result=Apply(Preview.Oriented(frame,Preview.Orientation(frame)),crop);
                BitmapMetadata metadata;
                try { metadata=Metadata(frame,result); }
                catch(Exception e) { if(!InvalidMetadata(e)) throw; metadata=Metadata(null,result); }
                ReadOnlyCollection<ColorContext> profiles=null;
                try { profiles=frame.ColorContexts; }
                catch(Exception e) { if(!InvalidMetadata(e)) throw; }
                var encoder=new JpegBitmapEncoder { QualityLevel=97 };
                encoder.Frames.Add(BitmapFrame.Create(result,null,metadata,profiles));
                encoder.Save(output);
                return output.ToArray();
            }
        }
    }
}
