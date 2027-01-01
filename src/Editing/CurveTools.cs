using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // Graph coordinates are fixed at 0..255. WPF maps pointer coordinates
        // back through the Viewbox, including when the inspector is resized.
        sealed class CurveGraph : FrameworkElement
        {
            public Point[] Points;
            public int Selected,Channel;
            public int[][] Histogram;
            public static readonly Brush[] Colors={Light,Ink("#FF747B"),Ink("#49DCA1"),Ink("#769FFF")};
            static readonly Pen rule=Stroke("#32343B",1),reference=Stroke("#53575F",1),outline=Stroke("#16171A",1.5);
            static readonly Brush area=Ink("#41454E"), background=Ink("#191A1E");

            static Pen Stroke(string color,double width)
            {
                var pen=new Pen(Ink(color),width);
                pen.Freeze();
                return pen;
            }

            public CurveGraph()
            {
                Width=Height=255;
                Cursor=Cursors.Cross;
            }

            public int PointAt(Point p)
            {
                int nearest=-1;
                double distance=10;
                for(int i=0;i<Points.Length;i++)
                {
                    double d=(Points[i]-p).Length;
                    if(d<distance) { nearest=i; distance=d; }
                }
                return nearest;
            }

            void DrawDistribution(DrawingContext dc)
            {
                if(Histogram==null) return;
                var heights=new double[Histogram[0].Length];
                for(int i=0;i<heights.Length;i++)
                    heights[i]=Math.Pow(Channel==0?Histogram.Sum(c=>c[i]):Histogram[Channel-1][i],.52);
                double scale=236/Math.Max(1,heights.Max());
                var shape=new StreamGeometry();
                using(var path=shape.Open())
                {
                    path.BeginFigure(new Point(0,255),true,true);
                    for(int i=0;i<heights.Length;i++)
                        path.LineTo(new Point(i*255.0/(heights.Length-1),255-heights[i]*scale),false,false);
                    path.LineTo(new Point(255,255),false,false);
                }
                dc.DrawGeometry(area,null,shape);
            }

            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawRectangle(background,rule,new Rect(0,0,255,255));
                DrawDistribution(dc);
                for(double i=63.75;i<255;i+=63.75)
                {
                    dc.DrawLine(rule,new Point(i,0),new Point(i,255));
                    dc.DrawLine(rule,new Point(0,i),new Point(255,i));
                }
                dc.DrawLine(reference,new Point(0,255),new Point(255,0));
                if(Points==null) return;
                var curve=new StreamGeometry();
                using(var line=curve.Open())
                {
                    line.BeginFigure(new Point(0,255-Points[0].Y),false,false);
                    for(int x=1;x<=255;x++)
                        line.LineTo(new Point(x,255-Adjustments.CurveValue(Points,x)),true,true);
                }
                dc.DrawGeometry(null,new Pen(Colors[Channel],2),curve);
                for(int i=0;i<Points.Length;i++)
                {
                    bool selected=i==Selected;
                    double radius=selected?5.5:4.5;
                    dc.DrawEllipse(selected?Gold:Colors[Channel],outline,
                        new Point(Points[i].X,255-Points[i].Y),radius,radius);
                }
            }
        }

        static TextBox CurveField(Panel host,string title)
        {
            var row=new DockPanel { Margin=new Thickness(1,0,4,0) };
            var field=new TextBox { MaxLength=3,Padding=new Thickness(1),Width=40,Height=25,TextAlignment=TextAlignment.Center };
            Dock(row,field,System.Windows.Controls.Dock.Right);
            row.Children.Add(Text(title,12));
            host.Children.Add(row);
            return field;
        }

        void BuildCurves(StackPanel host)
        {
            var channels=new UniformGrid { Rows=1 };
            host.Children.Add(channels);
            var graph=new CurveGraph();
            var hint=L.T("Добавьте точку щелчком или перетащите её. Правая кнопка удаляет точку.");
            NameColorControl(graph,"CurvesGraph",hint);
            host.Children.Add(new Viewbox { Child=graph,MaxWidth=340,Margin=new Thickness(7,14,7,14) });
            var fields=new UniformGrid { Rows=1 };
            var input=CurveField(fields,L.T("Вход"));
            var output=CurveField(fields,L.T("Выход"));
            NameColorControl(input,"CurveInput",L.T("Вход"));
            NameColorControl(output,"CurveOutput",L.T("Выход"));
            host.Children.Add(fields);
            var actions=new DockPanel { Margin=new Thickness(0,10,0,0) };
            var remove=new Button { Content="−" };
            NameColorControl(remove,"CurveRemove",L.T("Удалить точку"));
            remove.Margin=new Thickness(6,0,0,0);
            Dock(actions,remove,System.Windows.Controls.Dock.Right);
            var presets=new UniformGrid { Rows=1 };
            actions.Children.Add(presets);
            host.Children.Add(actions);
            var help=Text(hint,12,Muted);
            help.TextWrapping=TextWrapping.Wrap;
            help.Margin=new Thickness(0,10,0,0);
            host.Children.Add(help);

            int previousChannel=-1;
            Action refresh=delegate
            {
                var edits=CurrentEdits;
                graph.Points=edits.Curves[graph.Channel];
                graph.Histogram=shownHistogram;
                graph.Selected=Math.Min(graph.Points.Length-1,graph.Selected);
                graph.InvalidateVisual();
                var point=graph.Points[graph.Selected];
                if(!input.IsKeyboardFocused) input.Text=point.X.ToString("0");
                if(!output.IsKeyboardFocused) output.Text=point.Y.ToString("0");
                remove.IsEnabled=input.IsEnabled=graph.Selected>0 && graph.Selected<graph.Points.Length-1;
                input.Opacity=input.IsEnabled?1:.5;
                for(int c=0;c<channels.Children.Count;c++)
                {
                    var button=(Button)channels.Children[c];
                    if(previousChannel!=graph.Channel)
                    {
                        Highlight(button,c==graph.Channel);
                        button.Foreground=CurveGraph.Colors[c];
                    }
                    button.Content=(c==0?"RGB":"RGB".Substring(c-1,1))+(edits.CurveChanged(c)?" •":"");
                }
                previousChannel=graph.Channel;
            };
            var names=new[]{"RGB",L.T("Красный"),L.T("Зелёный"),L.T("Синий")};
            for(int i=0;i<4;i++)
            {
                int c=i;
                var button=Btn("",delegate { Keyboard.Focus(Win); graph.Channel=c; graph.Selected=0; refresh(); });
                NameColorControl(button,"CurveChannel"+c,names[c]);
                button.Padding=new Thickness(2);
                channels.Children.Add(button);
            }
            refresh();
            editRefresh.Add(refresh);
            Action<Point[]> set=points=>ChangeEdits(e=>e.Curves[graph.Channel]=points);
            var linear=Btn(L.T("Линейная"),()=>set(new[]{new Point(0,0),new Point(255,255)}));
            var contrast=Btn(L.T("S-кривая"),()=>set(new[]{new Point(0,0),new Point(64,49),new Point(191,206),new Point(255,255)}));
            NameColorControl(linear,"CurveLinear",L.T("Линейная"));
            NameColorControl(contrast,"CurveContrast",L.T("S-кривая"));
            linear.Padding=contrast.Padding=new Thickness(2);
            contrast.Margin=new Thickness(6,0,0,0);
            presets.Children.Add(linear);
            presets.Children.Add(contrast);
            Action erase=delegate
            {
                if(graph.Selected>0 && graph.Selected<graph.Points.Length-1)
                    set(graph.Points.Where((p,i)=>i!=graph.Selected).ToArray());
            };
            remove.Click+=delegate { erase(); };

            Action<Point> move=delegate(Point p)
            {
                int i=graph.Selected;
                var points=graph.Points.ToArray();
                double x=points[i].X;
                if(i>0 && i<points.Length-1)
                {
                    double low=Math.Floor(points[i-1].X)+1,high=Math.Ceiling(points[i+1].X)-1;
                    if(low<=high) x=Math.Max(low,Math.Min(high,Math.Round(p.X)));
                }
                Point next=new Point(x,Math.Max(0,Math.Min(255,Math.Round(p.Y))));
                if(points[i]==next) return;
                points[i]=next;
                set(points);
            };
            foreach(var field in new[]{input,output})
            {
                Frame target=null;
                field.GotKeyboardFocus+=delegate { target=current; field.SelectAll(); };
                field.PreviewKeyDown+=(s,e)=>
                {
                    if(e.Key!=Key.Enter && e.Key!=Key.Escape) return;
                    if(e.Key==Key.Escape) target=null;
                    e.Handled=true;
                    Keyboard.Focus(Win);
                };
                field.LostKeyboardFocus+=delegate
                {
                    if(target!=null && target==current)
                    {
                        var point=graph.Points[graph.Selected];
                        int value;
                        if(int.TryParse(field.Text,out value) && value>=0 && value<=255)
                            move(field==input?new Point(value,point.Y):new Point(point.X,value));
                        else Note(L.F("Введите значение от {0} до {1}.",0,255));
                    }
                    refresh();
                };
            }
            Func<MouseEventArgs,Point> position=e=>
            {
                var p=e.GetPosition(graph);
                return new Point(Math.Round(p.X),255-Math.Round(p.Y));
            };
            Frame dragging=null;
            graph.MouseLeftButtonDown+=(s,e)=>
            {
                Keyboard.Focus(Win);
                e.Handled=true;
                var p=position(e);
                int index=graph.PointAt(p);
                if(index>=0) { graph.Selected=index; refresh(); }
                else
                {
                    if(graph.Points.Length>=16 || p.X<=0 || p.X>=255) return;
                    graph.Selected=Array.FindIndex(graph.Points,q=>q.X>=p.X);
                    if(graph.Points[graph.Selected].X==p.X) move(p);
                    else
                    {
                        var points=graph.Points.ToList();
                        points.Insert(graph.Selected,new Point(p.X,Math.Max(0,Math.Min(255,p.Y))));
                        set(points.ToArray());
                    }
                }
                dragging=current;
                graph.CaptureMouse();
            };
            graph.MouseMove+=(s,e)=>
            {
                if(graph.IsMouseCaptured && dragging==current && e.LeftButton==MouseButtonState.Pressed)
                    move(position(e));
            };
            graph.MouseLeftButtonUp+=delegate { graph.ReleaseMouseCapture(); };
            graph.MouseRightButtonDown+=(s,e)=>
            {
                int index=graph.PointAt(position(e));
                if(index>0 && index<graph.Points.Length-1) { graph.Selected=index; erase(); }
                e.Handled=true;
            };
            BuildParametricCurve(host);
        }

        void BuildParametricCurve(StackPanel host)
        {
            host.Children.Add(SeparatorLine());
            var panel=new StackPanel { Visibility=Visibility.Collapsed };
            var caption=L.T("Параметрическая кривая");
            var arrow=Text("\uE76C",11,Muted);
            arrow.FontFamily=new FontFamily("Segoe MDL2 Assets");
            arrow.Margin=new Thickness(0,0,6,0);
            var mark=new Border { Width=6,Height=6,CornerRadius=new CornerRadius(3),Background=Gold,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,0,0) };
            var label=new DockPanel();
            Dock(label,arrow);
            Dock(label,mark,System.Windows.Controls.Dock.Right);
            label.Children.Add(Text(caption,12));
            var expand=Btn("",delegate
            {
                bool open=panel.Visibility!=Visibility.Visible;
                panel.Visibility=open?Visibility.Visible:Visibility.Collapsed;
                arrow.Text=open?"\uE70D":"\uE76C";
            });
            NameColorControl(expand,"ParametricCurve",caption);
            expand.Content=label;
            expand.Padding=new Thickness(4,3,4,3);
            expand.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            expand.Background=Brushes.Transparent;
            host.Children.Add(expand);
            host.Children.Add(panel);
            string[] keys={"ParametricHighlights","ParametricLights","ParametricDarks","ParametricShadows",
                "ParametricShadowSplit","ParametricMidtoneSplit","ParametricHighlightSplit"};
            string[] titles={L.T("Светлые области"),L.T("Светлые тона"),L.T("Тёмные тона"),L.T("Тени"),
                L.T("Граница теней"),L.T("Граница средних тонов"),L.T("Граница светов")};
            for(int i=0;i<keys.Length;i++)
            {
                if(i==4) AdjustmentLabel(panel,L.T("Границы диапазонов"));
                EditSlider(panel,keys[i],titles[i]);
            }
            editRefresh.Add(delegate { mark.Visibility=keys.Any(CurrentEdits.Changed)?Visibility.Visible:Visibility.Collapsed; });
        }
    }
}
