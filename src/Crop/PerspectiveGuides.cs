using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        bool guideDragging;
        int movingGuide;
        Point guideStart,guideEnd;
        static readonly Brush VerticalGuide=Ink("#5AE2F0");

        Point RotateGuide(Point point,double angle)
        {
            double x=cropArea.X+cropArea.Width/2,y=cropArea.Y+cropArea.Height/2;
            var m=System.Windows.Media.Matrix.Identity;
            m.RotateAt(angle,x,y);
            return m.Transform(point);
        }

        // The user edits a line on the currently displayed pixels. The solver
        // always receives endpoints on the original, upright photograph.
        bool GuideSource(Point screen,out Point source)
        {
            Point point=RotateGuide(screen,-draft.Angle);
            var uv=new Point((point.X-cropArea.X)/cropArea.Width,(point.Y-cropArea.Y)/cropArea.Height);
            source=uv;
            if(!(uv.X>=0 && uv.X<=1 && uv.Y>=0 && uv.Y<=1)) return false;
            return displayedWarp==null || displayedWarp.Map.Inverse(uv,out source);
        }

        internal Point GuideScreen(double x,double y)
        {
            var uv=new Point(x,y);
            if(displayedWarp!=null) displayedWarp.Map.Forward(uv,out uv);
            return RotateGuide(new Point(cropArea.Left+uv.X*cropArea.Width,cropArea.Top+uv.Y*cropArea.Height),draft.Angle);
        }

        int GuideAt(Point at,bool includeSegment)
        {
            var lines=draft.Perspective.Lines;
            for(int i=lines.Length-1;i>=0;i--)
            {
                var line=lines[i];
                var a=GuideScreen(line.X1,line.Y1);
                var b=GuideScreen(line.X2,line.Y2);
                if((at-a).Length<=11 || (at-b).Length<=11) return i;
                var v=b-a;
                if(!includeSegment || v.LengthSquared<1) continue;
                double t=Math.Max(0,Math.Min(1,Vector.Multiply(at-a,v)/v.LengthSquared));
                if((at-(a+t*v)).Length<=7) return i;
            }
            return -1;
        }

        void GuidePoint(Point p,Brush color)
        {
            var dot=new Ellipse { Fill=color,Stroke=Brushes.Black,StrokeThickness=1.5 };
            Locate(dot,p.X-5,p.Y-5,10,10);
            guides.Children.Add(dot);
        }
        void AlignmentLine(Point start,Point end,bool vertical)
        {
            var color=vertical?VerticalGuide:Gold;
            Guide(start.X,start.Y,end.X,end.Y,Brushes.Black,3.5);
            Guide(start.X,start.Y,end.X,end.Y,color,1.8);
            GuidePoint(start,color); GuidePoint(end,color);
        }
        void DrawAlignmentGuides()
        {
            var lines=draft.Perspective.Lines;
            for(int i=0;i<lines.Length;i++)
            {
                if(guideDragging && i==movingGuide) continue;
                var g=lines[i];
                AlignmentLine(GuideScreen(g.X1,g.Y1),GuideScreen(g.X2,g.Y2),g.Vertical);
            }
            if(!guideDragging) return;
            Point a=GuideScreen(guideStart.X,guideStart.Y),b=GuideScreen(guideEnd.X,guideEnd.Y);
            AlignmentLine(a,b,VerticalLine());
            // Magnify a patch of the actual displayed bitmap, without copying
            // the full-resolution image on each mouse move.
            var image=Q<Image>("CropPicture");
            if(image.ActualWidth<1 || image.ActualHeight<1) return;
            Point localPoint=surface.TranslatePoint(b,image);
            var loupe=new ImageBrush(image.Source) { Stretch=Stretch.Fill,
                Viewbox=new Rect((localPoint.X-16)/image.ActualWidth,(localPoint.Y-16)/image.ActualHeight,
                    32/image.ActualWidth,32/image.ActualHeight) };
            double x=b.X<surface.ActualWidth/2?surface.ActualWidth-68:68,y=68;
            var lens=new Ellipse { Fill=loupe, Stroke=Brushes.White,StrokeThickness=1.5,
                RenderTransformOrigin=new Point(.5,.5),RenderTransform=image.RenderTransform };
            Locate(lens,x-50,y-50,100,100);
            guides.Children.Add(lens);
            Guide(x-12,y,x+12,y,Brushes.Black,3); Guide(x,y-12,x,y+12,Brushes.Black,3);
            Guide(x-12,y,x+12,y,Brushes.White,1); Guide(x,y-12,x,y+12,Brushes.White,1);
        }

        bool VerticalLine()
        {
            return Math.Abs(guideEnd.Y-guideStart.Y)*cropArea.Height>
                Math.Abs(guideEnd.X-guideStart.X)*cropArea.Width;
        }

        internal void BeginGuideDrag(Point point)
        {
            if(detecting) return;
            var lines=draft.Perspective.Lines;
            movingGuide=GuideAt(point,false);
            if(movingGuide<0 && !GuideSource(point,out guideEnd)) return;
            if(movingGuide<0 && lines.Length==4)
            {
                Note(L.T("Уже есть четыре линии. Перетяните конец линии или удалите её правой кнопкой."));
                return;
            }
            if(movingGuide<0) guideStart=guideEnd;
            else
            {
                var g=lines[movingGuide];
                bool first=(point-GuideScreen(g.X1,g.Y1)).Length<(point-GuideScreen(g.X2,g.Y2)).Length;
                guideStart=first?new Point(g.X2,g.Y2):new Point(g.X1,g.Y1);
                guideEnd=first?new Point(g.X1,g.Y1):new Point(g.X2,g.Y2);
            }
            guideDragging=true;
            surface.CaptureMouse();
            DrawCrop();
        }
        void MoveGuide(Point point)
        {
            Point source;
            if(GuideSource(point,out source)) guideEnd=source;
            DrawCrop();
        }
        void EndGuideDrag()
        {
            if(!guideDragging) return;
            guideDragging=false;
            surface.ReleaseMouseCapture();
            DrawCrop();
        }
        internal void FinishGuideDrag(Point point)
        {
            MoveGuide(point);
            EndGuideDrag();
            var delta=guideEnd-guideStart;
            if(Math.Abs(delta.X)*cropArea.Width<12 && Math.Abs(delta.Y)*cropArea.Height<12) return;
            var lines=draft.Perspective.Lines.ToList();
            var line=new GuideLine(guideStart.X,guideStart.Y,guideEnd.X,guideEnd.Y,VerticalLine());
            if(movingGuide<0) lines.Add(line);
            else lines[movingGuide]=line;
            SetAlignmentGuides(lines.ToArray());
        }
        void RemoveLine(int index)
        {
            if(!Guiding || index<0) return;
            EndGuideDrag();
            SetAlignmentGuides(draft.Perspective.Lines.Where((line,i)=>i!=index).ToArray());
        }
        void SetAlignmentGuides(GuideLine[] lines)
        {
            var p=draft.Perspective.Copy();
            p.ClearAlignment();
            p.Mode=PerspectiveMode.Guided;
            p.Lines=lines;
            if(!p.Valid || (lines.Length>=2 && !Upright.Guided(lines,cropArea.Width,cropArea.Height,p)))
            {
                Note(L.T("Выберите разнесённые линии, не более двух на каждую ось."));
                return;
            }
            draft.Perspective=p;
            Show("Notice",false);
            PerspectiveChanged();
        }
    }
}
