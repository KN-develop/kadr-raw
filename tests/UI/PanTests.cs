using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal static class PanTests
    {
        // The first RAF is a 96 × 64 four-tone image with EXIF horizontal flip.
        // A small viewport gives us large overflow at 100% on any display DPI.
        internal static void Check(Shell shell)
        {
            var stage=shell.Q<Grid>("Stage");
            var picture=shell.Q<Image>("Picture");
            var badge=shell.Q<Border>("Badge");
            badge.Visibility=Visibility.Collapsed;
            stage.HorizontalAlignment=HorizontalAlignment.Left;
            stage.VerticalAlignment=VerticalAlignment.Top;
            stage.Width=Math.Floor(picture.Width/3);
            stage.Height=Math.Floor(picture.Height/3);
            stage.UpdateLayout();
            Pixel(shell,stage,1,1,90);
            Pixel(shell,stage,-1,1,20);
            Pixel(shell,stage,-1,-1,160);
            Pixel(shell,stage,1,-1,230);
            stage.Width=stage.Height=double.NaN;
            stage.HorizontalAlignment=HorizontalAlignment.Stretch;
            stage.VerticalAlignment=VerticalAlignment.Stretch;
            badge.Visibility=Visibility.Visible;
            stage.UpdateLayout();
        }

        static void Pixel(Shell shell,Grid stage,int x,int y,int expected)
        {
            shell.Pan(x*1000,y*1000);
            stage.UpdateLayout();
            int w=(int)stage.ActualWidth,h=(int)stage.ActualHeight;
            InfoPanelTests.Marker(shell,new Point(w/2,h/2),expected);
            var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            bitmap.Render(stage);
            var pixel=new byte[4];
            bitmap.CopyPixels(new Int32Rect(w/2,h/2,1,1),pixel,4,0);
            if(pixel[3]!=255 || Math.Abs(pixel[0]-expected)>8)
                throw new Exception("Zoomed pan ("+x+", "+y+") expected "+expected+", got "+BitConverter.ToString(pixel));
        }
    }
}
