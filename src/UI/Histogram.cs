using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        readonly Point[] histogramEdge=new Point[128];
        readonly byte[] sampleBgr=new byte[3];
        BitmapSource histogramBitmap;
        Ellipse histogramPoint;

        void DrawHistogram()
        {
            histogramPoint=null;
            histogramBitmap=null;
            bool info=edit || Editing;
            if(fullscreen || (info && State.InfoCollapsed)) return;
            var canvas=Q<Canvas>(info?"InfoHistogram":"Histogram"); canvas.Children.Clear();
            double w=canvas.ActualWidth,h=canvas.ActualHeight;
            // The crop editor shows the whole frame, including areas outside the saved crop.
            bool rendered=proof!=null && (Cropping?CropSource:shownSource)==proof;
            var hist=Cropping?(displayedWarp!=null?displayedWarp.Histogram:rendered?proofHistogram:
                adjustedCropSource!=null && !comparing?adjustedCropHistogram:local.Hist):shownHistogram;
            Show(info?"InfoNoData":"NoData",hist==null);
            if(info) T("HistogramSource").Text=hist==null || current==null?"":rendered?L.T("Предпросмотр"):current.PreviewTitle;
            if(w<=0 || h<=0) return;
            for(int i=1;i<4;i++) canvas.Children.Add(new Line{X1=w*i/4,X2=w*i/4,Y2=h,Stroke=Ink("#2B2D31")});
            if(hist==null) return;
            double top=hist.Max(c=>Math.Pow(c.Max(),.52));
            string[] colors={"#FF686F","#49DCA1","#6C93FF"};
            for(int c=0;c<3;c++)
            {
                var poly=new Polygon{Fill=Ink("#59"+colors[c].Substring(1)),Stroke=Ink(colors[c]),StrokeThickness=.75};
                poly.Points.Add(new Point(0,h));
                for(int i=0;i<histogramEdge.Length;i++)
                {
                    var point=new Point(w*i/(histogramEdge.Length-1),h-Math.Pow(hist[c][i],.52)*(h-4)/Math.Max(1,top));
                    poly.Points.Add(point);
                    if(c==0 || point.Y<histogramEdge[i].Y) histogramEdge[i]=point;
                }
                poly.Points.Add(new Point(w,h)); canvas.Children.Add(poly);
            }
            histogramPoint=new Ellipse { Width=10,Height=10,Fill=Brushes.White,Stroke=Ink("#101114"),
                StrokeThickness=1.5,IsHitTestVisible=false,Visibility=Visibility.Hidden };
            canvas.Children.Add(histogramPoint);
            RefreshHistogramPoint();
        }

        void HideHistogramPoint()
        {
            if(histogramPoint!=null) histogramPoint.Visibility=Visibility.Hidden;
        }

        void RefreshHistogramPoint()
        {
            if(histogramPoint==null) return;
            if(Cropping?surface.IsMouseOver:picture.IsMouseOver || stage.IsMouseCaptured)
                SampleHistogram(Mouse.GetPosition(stage));
            else HideHistogramPoint();
        }

        internal void SampleHistogram(Point position)
        {
            if(histogramPoint==null) return;
            var image=Cropping?Q<Image>("CropPicture"):picture;
            var source=image.Source as BitmapSource;
            // WPF inverts pan, rotation, and flips when translating to the image.
            var p=stage.TranslatePoint(position,image);
            double w=image.ActualWidth,h=image.ActualHeight;
            if(source==null || !image.IsVisible || position.X<0 || position.Y<0 ||
                position.X>=stage.ActualWidth || position.Y>=stage.ActualHeight ||
                p.X<0 || p.Y<0 || p.X>=w || p.Y>=h)
            {
                HideHistogramPoint();
                return;
            }
            if(histogramBitmap==null)
                histogramBitmap=source.Format==PixelFormats.Bgr24?source:
                    new FormatConvertedBitmap(source,PixelFormats.Bgr24,null,0);
            int x=Math.Min(source.PixelWidth-1,(int)(p.X*source.PixelWidth/w));
            int y=Math.Min(source.PixelHeight-1,(int)(p.Y*source.PixelHeight/h));
            histogramBitmap.CopyPixels(new Int32Rect(x,y,1,1),sampleBgr,3,0);
            // Rec. 709 luma, grouped in pairs just like the RGB histogram.
            int luma=(2126*sampleBgr[2]+7152*sampleBgr[1]+722*sampleBgr[0]+5000)/10000;
            var point=histogramEdge[luma>>1];
            var canvas=(Canvas)histogramPoint.Parent;
            double d=histogramPoint.Width;
            Canvas.SetLeft(histogramPoint,Math.Max(0,Math.Min(canvas.ActualWidth-d,point.X-d/2)));
            Canvas.SetTop(histogramPoint,Math.Max(0,Math.Min(canvas.ActualHeight-d,point.Y-d/2)));
            histogramPoint.Visibility=Visibility.Visible;
        }
    }
}
