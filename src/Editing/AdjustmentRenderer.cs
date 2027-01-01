using System;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    // Both the display and the encoder run this pipeline on the oriented,
    // cropped photograph. All WPF access stays on the calling thread.
    internal static partial class AdjustmentRenderer
    {
        static byte Byte(double value)
        {
            return value<=0?(byte)0:value>=255?(byte)255:(byte)(value+.5);
        }

        static double Unit(double value) { return value<0?0:value>1?1:value; }
        static double Smooth(double value)
        {
            double t=Unit(value);
            return t*t*(3-2*t);
        }

        internal static BitmapSource Apply(BitmapSource source,Adjustments edits)
        {
            if(source==null || edits==null || !edits.ChangesPixels) return source;
            int w=source.PixelWidth,h=source.PixelHeight,channels=CropRenderer.HasAlpha(source)?4:3;
            var format=channels==4?PixelFormats.Bgra32:PixelFormats.Bgr24;
            if(source.Format!=format) source=new FormatConvertedBitmap(source,format,null,0);
            int stride=checked(w*channels);
            var pixels=new byte[checked(stride*h)];
            source.CopyPixels(pixels,stride,0);

            var filters=new Filters(w,h,channels,pixels);
            filters.Optics(edits);
            new Colour(edits).Apply(filters.Pixels,w,h,channels);
            filters.Detail(edits);
            filters.Blur(edits);
            if(edits.Changed("Vignette") || edits.Changed("Grain"))
                Finish(filters.Pixels,w,h,channels,edits["Vignette"]*.01,edits["Grain"]*.01);

            var output=BitmapSource.Create(w,h,source.DpiX,source.DpiY,format,null,filters.Pixels,stride);
            output.Freeze();
            return output;
        }

        static void Finish(byte[] pixels,int w,int h,int channels,double vignette,double grain)
        {
            // Repeatable monochrome grain. A separate seed per row keeps the
            // pattern independent of worker scheduling and subsequent redraws.
            Parallel.For(0,h,y=>
            {
                uint seed=unchecked(2654435761u*(uint)(y+1));
                double dy=(2.0*y+1-h)/h;
                for(int x=0,i=y*w*channels;x<w;x++,i+=channels)
                {
                    double dx=(2.0*x+1-w)/w;
                    double falloff=(dx*dx+dy*dy)*.5;
                    double v=vignette*falloff*falloff,scale=1-Math.Abs(v),bias=v>0?255*v:0;
                    if(grain!=0)
                    {
                        seed^=seed<<13; seed^=seed>>17; seed^=seed<<5;
                        bias+=grain*((int)(seed&255)+(int)(seed>>24)-255)*.25;
                    }
                    pixels[i]=Byte(pixels[i]*scale+bias);
                    pixels[i+1]=Byte(pixels[i+1]*scale+bias);
                    pixels[i+2]=Byte(pixels[i+2]*scale+bias);
                }
            });
        }
    }
}
