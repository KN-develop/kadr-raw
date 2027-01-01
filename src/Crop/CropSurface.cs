using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static readonly Cursor[] rotationCursors=new Cursor[8];
        internal static Cursor CropRotateCursor(int step)
        {
            if(rotationCursors[step]==null)
            {
                string name=step==0?"Rotate.cur":"Rotate"+(step*45)+".cur";
                using(var stream=typeof(Shell).Assembly.GetManifestResourceStream(name))
                    rotationCursors[step]=new Cursor(stream,true);
            }
            return rotationCursors[step];
        }

        void SetRotationCursor(Rect r,Point p)
        {
            double w=r.Width/2,h=r.Height/2;
            double x=p.X-r.Left-w,y=p.Y-r.Top-h;
            if((x==0 && y==0) || w<=0 || h<=0) return;
            // Normalize to the frame, extending all edges equally up to the pointer.
            // This keeps corners diagonal even on very wide or tall crops.
            double margin=Math.Max(0,Math.Max(Math.Abs(x)-w,Math.Abs(y)-h));
            double angle=Math.Atan2(y/(h+margin),x/(w+margin));
            // Screen angles increase clockwise. The unrotated arrow is at the top right.
            int step=1+(int)Math.Round(angle*4/Math.PI);
            surface.Cursor=CropRotateCursor((step+8)%8);
        }

        Rect cropArea;
        Crop dragCrop;
        enum CropTool { Move, Resize, Rotate, Level }
        CropTool dragTool;
        Point dragStart,dragEnd;
        int handleX,handleY;
        Rect CropRect()
        {
            return new Rect(cropArea.Left+draft.Left*cropArea.Width,cropArea.Top+draft.Top*cropArea.Height,
                draft.Width*cropArea.Width,draft.Height*cropArea.Height);
        }
        static void Locate(FrameworkElement element,double left,double top,double width,double height)
        {
            Canvas.SetLeft(element,left); Canvas.SetTop(element,top);
            element.Width=width; element.Height=height;
        }
        void Guide(double x1,double y1,double x2,double y2,Brush color,double thickness)
        {
            guides.Children.Add(new Line{X1=x1,Y1=y1,X2=x2,Y2=y2,Stroke=color,StrokeThickness=thickness});
        }
        void DrawCrop()
        {
            if(!Cropping || surface.ActualWidth<48 || surface.ActualHeight<48) return;
            double w=surface.ActualWidth,h=surface.ActualHeight;
            var source=CropSource;
            bool turn=draft.Turns%2!=0;
            // Use the physical aspect, independent of rounded decoder thumbnails.
            double sw=local.Info.PreviewWidth,sh=local.Info.PreviewHeight;
            if(sw<=0 || sh<=0) { sw=source.PixelWidth; sh=source.PixelHeight; }
            double scale=Math.Min((w-44)/(turn?sh:sw),(h-44)/(turn?sw:sh));
            sw*=scale; sh*=scale;
            double cw=turn?sh:sw,ch=turn?sw:sh;
            cropArea=new Rect((w-cw)/2,(h-ch)/2,cw,ch);
            var image=Q<Image>("CropPicture");
            if(!guideDragging) displayedWarp=PreviewWarp(source);
            var pixels=displayedWarp==null?source:displayedWarp.Image;
            bool sourceChanged=image.Source!=pixels;
            image.Source=pixels;
            var m=System.Windows.Media.Matrix.Identity;
            if(displayedWarp==null)
            {
                Locate(image,(w-sw)/2,(h-sh)/2,sw,sh);
                m.Rotate(draft.Turns*90); m.Scale(draft.FlipX?-1:1,draft.FlipY?-1:1);
            }
            else Locate(image,cropArea.X,cropArea.Y,cw,ch);
            m.Rotate(draft.Angle);
            image.RenderTransform=new MatrixTransform(m);
            if(sourceChanged) DrawHistogram();
            else RefreshHistogramPoint();
            RefreshCropCursor();
            Rect r=CropRect();
            guides.Children.Clear();
            var mask=new GeometryGroup { FillRule=FillRule.EvenOdd };
            mask.Children.Add(new RectangleGeometry(new Rect(0,0,w,h)));
            mask.Children.Add(new RectangleGeometry(r));
            guides.Children.Add(new Path{Data=mask,Fill=Ink("#A508090B")});
            var lines=new GeometryGroup();
            int grid=gridMode.SelectedIndex;
            if((dragCrop!=null && dragTool==CropTool.Rotate) || angleSlider.IsMouseCaptureWithin ||
                Q<StackPanel>("PerspectiveSliders").IsMouseCaptureWithin) grid=1;
            if(grid==0 || grid==1)
            {
                int n=grid==0?3:9;
                for(int i=1;i<n;i++)
                {
                    double x=r.X+r.Width*i/n,y=r.Y+r.Height*i/n;
                    lines.Children.Add(new LineGeometry(new Point(x,r.Top),new Point(x,r.Bottom)));
                    lines.Children.Add(new LineGeometry(new Point(r.Left,y),new Point(r.Right,y)));
                }
            }
            if(grid==2)
            {
                lines.Children.Add(new LineGeometry(r.TopLeft,r.BottomRight));
                lines.Children.Add(new LineGeometry(r.BottomLeft,r.TopRight));
            }
            guides.Children.Add(new Path { Data=lines,Stroke=Ink("#55000000"),StrokeThickness=1.8 });
            guides.Children.Add(new Path { Data=lines,Stroke=Ink("#CFFFFFFF"),StrokeThickness=.85 });
            guides.Children.Add(new Path{Data=new RectangleGeometry(r),Stroke=Ink("#E6FFFFFF"),StrokeThickness=1.3});
            if(Guiding) DrawAlignmentGuides();
            else for(int i=-1;i<=1;i++)
            for(int j=-1;j<=1;j++)
            {
                if(i==0 && j==0) continue;
                double x=r.Left+r.Width*(i+1)/2,y=r.Top+r.Height*(j+1)/2;
                double a=i==0?22:8,b=j==0?22:8;
                var grip=new Rectangle { Fill=Brushes.White, Stroke=Ink("#B0202020"), StrokeThickness=1,RadiusX=1,RadiusY=1 };
                Locate(grip,x-a/2,y-b/2,a,b); guides.Children.Add(grip);
            }
            if(dragCrop!=null && dragTool==CropTool.Level)
            {
                Guide(dragStart.X,dragStart.Y,dragEnd.X,dragEnd.Y,Brushes.Black,3);
                Guide(dragStart.X,dragStart.Y,dragEnd.X,dragEnd.Y,Gold,1.8);
            }
            int width=current.IsRaf?local.Info.Width:local.Info.PreviewWidth;
            int height=current.IsRaf?local.Info.Height:local.Info.PreviewHeight;
            if(width<=0 || height<=0) { T("CropSize").Text=""; return; }
            int outputW=Math.Max(1,(int)Math.Round((turn?height:width)*draft.Width,MidpointRounding.AwayFromZero));
            int outputH=Math.Max(1,(int)Math.Round((turn?width:height)*draft.Height,MidpointRounding.AwayFromZero));
            T("CropSize").Text=L.F("{0} × {1} пикс.   ·   {2:0.#} Мп",outputW,outputH,(long)outputW*outputH/1000000.0);
        }
        void RefreshCropCursor()
        {
            // The frame can move under a stationary mouse. Keep the active drag tool until release.
            if(dragCrop==null && surface.IsMouseOver) HitCrop(Mouse.GetPosition(surface));
        }
        CropTool HitCrop(Point p)
        {
            var r=CropRect();
            if(Guiding)
            {
                surface.Cursor=GuideAt(p,false)>=0?Cursors.SizeAll:Cursors.Cross;
                return CropTool.Level;
            }
            if(straighten) { surface.Cursor=Cursors.Cross; return CropTool.Level; }
            double grab=Math.Min(10,Math.Min(r.Width,r.Height)/3);
            if(p.X>=r.Left-grab && p.X<=r.Right+grab && p.Y>=r.Top-grab && p.Y<=r.Bottom+grab)
            {
                handleX=p.X<=r.Left+grab?-1:p.X>=r.Right-grab?1:0;
                handleY=p.Y<=r.Top+grab?-1:p.Y>=r.Bottom-grab?1:0;
                if(handleX==0 && handleY==0) { surface.Cursor=Cursors.SizeAll; return CropTool.Move; }
                surface.Cursor=handleX==0?Cursors.SizeNS:handleY==0?Cursors.SizeWE:
                    handleX==handleY?Cursors.SizeNWSE:Cursors.SizeNESW;
                return CropTool.Resize;
            }
            SetRotationCursor(r,p); return CropTool.Rotate;
        }
        void CropDown(object sender,MouseButtonEventArgs e)
        {
            if(!Cropping) return;
            e.Handled=true;
            surface.Focus();
            if(Guiding) { BeginGuideDrag(e.GetPosition(surface)); return; }
            dragStart=dragEnd=e.GetPosition(surface);
            dragTool=HitCrop(dragStart);
            if(e.ClickCount==2 && dragTool==CropTool.Move) { ApplyCrop(); return; }
            angleStart=aspectStart=null; dragCrop=draft.Copy(); surface.CaptureMouse();
        }
        void UpdateDrag(Point p)
        {
            dragEnd=p;
            double dx=p.X-dragStart.X,dy=p.Y-dragStart.Y,w=cropArea.Width,h=cropArea.Height;
            draft=dragCrop.Copy();
            if(dragTool==CropTool.Move) CropGeometry.Move(draft,w,h,dx,dy);
            else if(dragTool==CropTool.Resize)
            {
                double ratio=AspectRatio();
                if(ratio==0 && (Keyboard.Modifiers&ModifierKeys.Shift)!=0) ratio=draft.Width*w/(draft.Height*h);
                CropGeometry.Resize(draft,w,h,handleX,handleY,dx,dy,ratio,(Keyboard.Modifiers&ModifierKeys.Alt)!=0);
            }
            else if(dragTool==CropTool.Rotate)
            {
                var center=new Point(surface.ActualWidth/2,surface.ActualHeight/2);
                ChangeAngle(dragCrop.Angle+Vector.AngleBetween(dragStart-center,p-center));
                SetRotationCursor(CropRect(),p);
                return;
            }
            DrawCrop();
        }
        internal void CropMove(Point p)
        {
            if(!Cropping) return;
            if(guideDragging) MoveGuide(p);
            else if(dragCrop==null) HitCrop(p);
            else UpdateDrag(p);
        }
        void CropUp(object sender,MouseButtonEventArgs e)
        {
            if(guideDragging)
            {
                e.Handled=true;
                FinishGuideDrag(e.GetPosition(surface));
                return;
            }
            if(!Cropping || dragCrop==null) return;
            e.Handled=true;
            UpdateDrag(e.GetPosition(surface));
            if(dragTool==CropTool.Level)
            {
                Vector line=dragEnd-dragStart;
                if(line.Length>=6)
                {
                    double offset=Math.Atan2(line.Y,line.X)*180/Math.PI;
                    offset-=90*Math.Round(offset/90);
                    ChangeAngle(draft.Angle-offset);
                }
                SetStraighten(false);
            }
            surface.ReleaseMouseCapture();
        }
    }
}
