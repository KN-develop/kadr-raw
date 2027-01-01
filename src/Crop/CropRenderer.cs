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

        internal static BitmapSource Orthogonal(BitmapSource source,Crop crop)
        {
            if(crop==null) return source;
            if(crop.Turns<0 || crop.Turns>=4)
                throw new InvalidDataException(L.T("Проверьте границы и угол кадрирования."));
            return Preview.Oriented(source,Orientations[crop.Turns,(crop.FlipX?1:0)+(crop.FlipY?2:0)]);
        }

        internal static BitmapSource Warp(BitmapSource oriented,Perspective p)
        {
            return Apply(oriented,new Crop { Perspective=p });
        }

        static bool NeedsRendering(Crop crop,bool includeEdits=true)
        {
            if(crop==null) return false;
            if(!(crop.Perspective!=null && crop.Perspective.Valid && crop.Turns>=0 && crop.Turns<4 && Math.Abs(crop.Angle)<=45 &&
                crop.Width>0 && crop.Height>0 && crop.Left>=-1e-8 && crop.Top>=-1e-8 &&
                crop.Left+crop.Width<=1+1e-8 && crop.Top+crop.Height<=1+1e-8))
                throw new InvalidDataException(L.T("Проверьте границы и угол кадрирования."));
            // Saved guides or a changed Constrain preference alone should
            // never trigger a full-resolution decode and JPEG recompression.
            return crop.HasFraming || !crop.Perspective.IsIdentity || (includeEdits && crop.Edits.ChangesPixels);
        }

        // All previews, thumbnails and files share this order. A vignette or
        // focus radius is relative to the final frame, not the original sensor.
        internal static BitmapSource Apply(BitmapSource source,Crop crop)
        {
            var image=ApplyGeometry(source,crop);
            return crop!=null && crop.Edits.ChangesPixels?AdjustmentRenderer.Apply(image,crop.Edits):image;
        }

        // The input is already oriented. Crop coordinates refer to the unexpanded
        // canvas AFTER the quarter turns, in both preview and full-size export.
        internal static BitmapSource ApplyGeometry(BitmapSource source,Crop crop)
        {
            if(!NeedsRendering(crop,false)) return source;
            var image=Orthogonal(source,crop);
            int w=image.PixelWidth,h=image.PixelHeight;
            int width=Math.Max(1,Round(crop.Width*w)),height=Math.Max(1,Round(crop.Height*h));
            if(crop.Angle!=0 || !crop.Perspective.IsIdentity) return Resample(image,crop,width,height);
            if(width==w && height==h) return image;
            int left=Math.Min(w-width,Round(crop.Left*w)),top=Math.Min(h-height,Round(crop.Top*h));
            var result=new CroppedBitmap(image,new Int32Rect(left,top,width,height));
            result.Freeze();
            return result;
        }

        internal static bool HasAlpha(BitmapSource image)
        {
            var f=image.Format;
            if(f==PixelFormats.Bgra32 || f==PixelFormats.Pbgra32 || f==PixelFormats.Rgba64 ||
                f==PixelFormats.Prgba64 || f==PixelFormats.Rgba128Float || f==PixelFormats.Prgba128Float) return true;
            if(image.Palette!=null)
                foreach(var color in image.Palette.Colors) if(color.A!=255) return true;
            return false;
        }

        static BitmapSource Resample(BitmapSource image,Crop crop,int width,int height)
        {
            double angle=crop.Angle*Math.PI/180, cos=Math.Cos(angle),sin=Math.Sin(angle);
            int w=image.PixelWidth,h=image.PixelHeight;
            // Undo straightening and perspective in a single interpolation.
            double dx=(crop.Left+crop.Width/2-.5)*w,dy=(crop.Top+crop.Height/2-.5)*h;
            double cx=(w-1)*.5+cos*dx+sin*dy,cy=(h-1)*.5-sin*dx+cos*dy;
            double rx=(cos*width+Math.Abs(sin)*height)*.5,ry=(Math.Abs(sin)*width+cos*height)*.5;
            int left=0,top=0,right=w-1,bottom=h-1;
            PerspectiveMap map=null;
            if(crop.Perspective.IsIdentity)
            {
                // For pure rotation only read the rectangle touched by the crop.
                left=Math.Max(0,(int)Math.Floor(cx-rx)); top=Math.Max(0,(int)Math.Floor(cy-ry));
                right=Math.Min(w-1,(int)Math.Ceiling(cx+rx)); bottom=Math.Min(h-1,(int)Math.Ceiling(cy+ry));
            }
            else
            {
                // A valid crop fits in the same canvas as the editor. Also
                // cover sample centres if a rotated rectangle extends beyond it.
                double halo=(cos+Math.Abs(sin))*.5;
                map=new PerspectiveMap(crop.Perspective,w,h,
                    Math.Abs(cx-(w-1)*.5)+rx-halo,Math.Abs(cy-(h-1)*.5)+ry-halo);
            }
            if(left>right || top>bottom) throw new InvalidDataException(L.T("Рамка находится вне кадра."));
            // Interpolate premultiplied channels so invisible RGB values in a
            // transparent pixel cannot bleed into a neighbouring visible edge.
            int channels=HasAlpha(image)?4:3;
            var format=channels==4?PixelFormats.Pbgra32:PixelFormats.Bgr24;
            int cols=right-left+1,rows=bottom-top+1,stride=checked(cols*channels);
            var input=new byte[checked(stride*rows)];
            var output=new byte[checked(width*height*channels)];
            if(image.Format!=format) image=new FormatConvertedBitmap(image,format,null,0);
            image.CopyPixels(new Int32Rect(left,top,cols,rows),input,stride,0);
            double x0=cx-left-cos*(width-1)*.5-sin*(height-1)*.5;
            double y0=cy-top+sin*(width-1)*.5-cos*(height-1)*.5;
            Parallel.For(0,height,y=>
            {
                double sx=x0+y*sin,sy=y0+y*cos;
                int dst=y*width*channels;
                for(int x=0;x<width;x++,sx+=cos,sy-=sin)
                {
                    double px=sx,py=sy;
                    if(map!=null && !map.Sample(sx,sy,out px,out py))
                    {
                        for(int c=0;c<channels;c++) output[dst++]=255;
                        continue;
                    }
                    // Clamp the interpolation halo, never extend the image
                    // over empty areas outside the mapped photograph.
                    double u=Math.Min(cols-1,Math.Max(0,px)),v=Math.Min(rows-1,Math.Max(0,py));
                    int ix=(int)u,iy=(int)v;
                    int fx=(int)((u-ix)*256+.5),fy=(int)((v-iy)*256+.5);
                    int a=iy*stride+ix*channels,b=ix+1<cols?a+channels:a,step=iy+1<rows?stride:0;
                    for(int c=0;c<channels;c++,a++,b++)
                    {
                        int upper=input[a]*(256-fx)+input[b]*fx;
                        int lower=input[a+step]*(256-fx)+input[b+step]*fx;
                        output[dst++]=(byte)((upper*(256-fy)+lower*fy+32768)>>16);
                    }
                }
            });
            var result=BitmapSource.Create(width,height,image.DpiX,image.DpiY,format,null,output,width*channels);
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
            if(!NeedsRendering(crop)) return data;
            using(var input=new MemoryStream(data,false))
            using(var output=new MemoryStream())
            {
                var frame=new JpegBitmapDecoder(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad).Frames[0];
                var result=Apply(Preview.Oriented(frame,Preview.Orientation(frame)),crop);
                BitmapMetadata metadata;
                try { metadata=Metadata(frame,result); }
                catch(Exception e) { if(!InvalidMetadata(e)) throw; metadata=Metadata(null,result); }
                ReadOnlyCollection<ColorContext> profiles=null;
                try
                {
                    if(frame.Format==result.Format || (frame.Format!=PixelFormats.Gray8 && frame.Format!=PixelFormats.Cmyk32))
                        profiles=frame.ColorContexts;
                }
                catch(Exception e) { if(!InvalidMetadata(e)) throw; }
                var encoder=new JpegBitmapEncoder { QualityLevel=97 };
                encoder.Frames.Add(BitmapFrame.Create(result,null,metadata,profiles));
                encoder.Save(output);
                return output.ToArray();
            }
        }
    }
}
