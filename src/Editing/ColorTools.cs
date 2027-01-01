using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        void NameColorControl(FrameworkElement element,string name,string caption)
        {
            element.Name=name;
            element.ToolTip=caption;
            AutomationProperties.SetName(element,caption);
            Win.RegisterName(name,element);
        }

        static Color SpectrumColor(double hue,double saturation)
        {
            double h=hue/60;
            double r=Math.Abs(h-3)-1,g=2-Math.Abs(h-2),b=2-Math.Abs(h-4);
            return Color.FromRgb(SpectrumByte(r,saturation),SpectrumByte(g,saturation),SpectrumByte(b,saturation));
        }

        static byte SpectrumByte(double value,double saturation)
        {
            return (byte)Math.Round(255*(1-saturation*Math.Max(0,Math.Min(1,1-value))));
        }

        void BuildMixer(StackPanel host)
        {
            var tabs=new UniformGrid { Rows=1,Margin=new Thickness(0,0,0,9) };
            var mix=new StackPanel();
            var point=new StackPanel();
            host.Children.Add(tabs);
            host.Children.Add(mix);
            host.Children.Add(point);
            var mixTab=new Button { Content=L.T("Смешение"),Padding=new Thickness(1,4,1,4) };
            var pointTab=new Button { Content=L.T("Цвет точки"),Padding=mixTab.Padding };
            NameColorControl(mixTab,"MixBands",L.T("Смешение"));
            NameColorControl(pointTab,"MixPoint",L.T("Цвет точки"));
            tabs.Children.Add(mixTab);
            tabs.Children.Add(pointTab);
            Action<bool> show=sample=>
            {
                Highlight(mixTab,!sample);
                Highlight(pointTab,sample);
                mix.Visibility=sample?Visibility.Collapsed:Visibility.Visible;
                point.Visibility=sample?Visibility.Visible:Visibility.Collapsed;
            };
            mixTab.Click+=delegate { CancelEditPicker(); show(false); };
            pointTab.Click+=delegate { show(true); };
            show(false);

            var bands=new UniformGrid { Rows=1,Margin=new Thickness(0,1,0,9) };
            mix.Children.Add(bands);
            var hues=new[]{"#FF625C","#FFA441","#F9DD51","#59D673","#44DADB","#597FFF","#A979FF","#F066D7"};
            var names=new[]{L.T("Красный"),L.T("Оранжевый"),L.T("Жёлтый"),L.T("Зелёный"),
                L.T("Бирюзовый"),L.T("Синий"),L.T("Фиолетовый"),L.T("Пурпурный")};
            int selected=0;
            Action update=null;
            for(int i=0;i<names.Length;i++)
            {
                int band=i;
                var button=Btn("",delegate { selected=band; update(); });
                NameColorControl(button,"MixBand"+i,names[i]);
                Highlight(button,false);
                var chip=new Ellipse { Width=15,Height=15,Fill=Ink(hues[i]) };
                var mark=new Ellipse { Width=5,Height=5,Fill=Gold,Margin=new Thickness(0,3,0,0) };
                button.Content=new StackPanel { Children={chip,mark} };
                button.Padding=new Thickness(1,5,1,1);
                button.HorizontalContentAlignment=HorizontalAlignment.Center;
                bands.Children.Add(button);
                var panel=new StackPanel { Visibility=Visibility.Collapsed };
                mix.Children.Add(panel);
                EditSlider(panel,"Hue"+i,L.T("Цветовой тон"));
                EditSlider(panel,"Sat"+i,L.T("Насыщенность"));
                EditSlider(panel,"Lum"+i,L.T("Светимость"));
                update+=delegate
                {
                    var visible=selected==band?Visibility.Visible:Visibility.Collapsed;
                    if(panel.Visibility!=visible)
                    {
                        Highlight(button,selected==band);
                        panel.Visibility=visible;
                    }
                    var a=CurrentEdits;
                    mark.Visibility=a.Changed("Hue"+band) || a.Changed("Sat"+band) || a.Changed("Lum"+band)?
                        Visibility.Visible:Visibility.Hidden;
                };
            }
            update();
            editRefresh.Add(update);

            var pickRow=new DockPanel { Margin=new Thickness(0,4,0,9) };
            var swatch=new Border { Width=34,Margin=new Thickness(0,0,8,0),CornerRadius=new CornerRadius(4) };
            Dock(pickRow,swatch);
            var pick=Btn(L.T("Выбрать на снимке"),delegate
            {
                PickEditColor(color=>
                {
                    var rgb=System.Drawing.Color.FromArgb(color.R,color.G,color.B);
                    if(rgb.GetSaturation()==0) { Note(L.T("Выберите цветной участок снимка.")); return; }
                    ChangeEdits(a=>a["PointHue"]=Math.Round(rgb.GetHue()));
                });
            });
            NameColorControl(pick,"MixPointPick",L.T("Выбрать на снимке"));
            pick.Padding=new Thickness(2);
            pickRow.Children.Add(pick);
            point.Children.Add(pickRow);
            editRefresh.Add(delegate { swatch.Background=new SolidColorBrush(SpectrumColor(CurrentEdits["PointHue"],.8)); });
            EditSlider(point,"PointHue",L.T("Тон образца, °"));
            EditSlider(point,"PointRange",L.T("Диапазон оттенков"));
            point.Children.Add(SeparatorLine());
            EditSlider(point,"PointShift",L.T("Сдвиг тона"));
            EditSlider(point,"PointSat",L.T("Насыщенность"));
            EditSlider(point,"PointLum",L.T("Светимость"));
        }

        // All three wheels use the same frozen disc. A drag moves only the
        // marker, with angle measured counterclockwise from red at the right.
        static BitmapSource disc;
        static double WheelAngle(double x,double y)
        {
            return (Math.Atan2(y,x)*180/Math.PI+360)%360;
        }
        static BitmapSource ColorDisc()
        {
            if(disc!=null) return disc;
            const int size=240;
            byte[] data=new byte[size*size*4];
            for(int i=0;i<size*size;i++)
            {
                double x=(i%size+.5)*2/size-1,y=1-(i/size+.5)*2/size;
                double r=Math.Sqrt(x*x+y*y);
                if(r>1) continue;
                var color=SpectrumColor(WheelAngle(x,y),r);
                data[4*i]=color.B; data[4*i+1]=color.G; data[4*i+2]=color.R; data[4*i+3]=255;
            }
            disc=BitmapSource.Create(size,size,96,96,PixelFormats.Bgra32,null,data,4*size);
            disc.Freeze();
            return disc;
        }

        void BuildGrading(StackPanel host)
        {
            var wheels=new Grid();
            wheels.ColumnDefinitions.Add(new ColumnDefinition());
            wheels.ColumnDefinitions.Add(new ColumnDefinition());
            wheels.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            wheels.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            host.Children.Add(wheels);
            var names=new[]{L.T("Тени"),L.T("Средние тона"),L.T("Светлые области")};
            int selected=1;
            Action refresh=null;
            var global=Btn(L.T("Весь снимок"),delegate { selected=3; refresh(); });
            NameColorControl(global,"GradeZone3",L.T("Весь снимок"));
            global.Margin=new Thickness(0,4,0,0);
            global.FontSize=12;
            global.MinHeight=25;
            global.Padding=new Thickness(4,2,4,2);
            host.Children.Add(global);
            for(int i=0;i<names.Length;i++)
            {
                int band=i;
                string hue="GradeHue"+i,sat="GradeSat"+i;
                var group=new StackPanel { HorizontalAlignment=HorizontalAlignment.Stretch,MaxWidth=128 };
                Grid.SetColumn(group,i==2?1:0);
                Grid.SetColumnSpan(group,i==1?2:1);
                Grid.SetRow(group,i==1?0:1);
                wheels.Children.Add(group);
                var title=Btn(names[i],delegate { selected=band; refresh(); });
                NameColorControl(title,"GradeZone"+i,names[i]);
                Highlight(title,false);
                title.FontSize=11; title.MinHeight=21; title.Padding=new Thickness(0);
                group.Children.Add(title);
                var wheel=new Canvas { Width=120,Height=120,Cursor=Cursors.Cross,Background=Brushes.Transparent };
                NameColorControl(wheel,"GradeWheel"+i,names[i]);
                wheel.ToolTip=L.T("Перетащите точку, чтобы задать тон и насыщенность. Двойной щелчок сбрасывает цвет.");
                var image=new Image { Source=ColorDisc(),Width=104,Height=104,IsHitTestVisible=false };
                Canvas.SetLeft(image,8);
                Canvas.SetTop(image,8);
                wheel.Children.Add(image);
                var marker=new Ellipse { Width=13,Height=13,Stroke=Ink("#17181C"),StrokeThickness=2,IsHitTestVisible=false };
                var dot=new Ellipse { Width=9,Height=9,Stroke=Brushes.White,StrokeThickness=2,IsHitTestVisible=false };
                wheel.Children.Add(marker);
                wheel.Children.Add(dot);
                group.Children.Add(new Viewbox { Child=wheel });
                var panel=new StackPanel { Visibility=Visibility.Collapsed,Margin=new Thickness(0,6,0,0) };
                host.Children.Add(panel);
                EditSlider(panel,hue,L.T("Цветовой тон, °"));
                EditSlider(panel,sat,L.T("Насыщенность"));
                EditSlider(panel,"GradeLum"+i,L.T("Светимость"));
                refresh+=delegate
                {
                    var a=CurrentEdits;
                    double angle=a[hue]*Math.PI/180,r=52*a[sat]/100;
                    double x=60+r*Math.Cos(angle),y=60-r*Math.Sin(angle);
                    Canvas.SetLeft(marker,x-6.5); Canvas.SetTop(marker,y-6.5);
                    Canvas.SetLeft(dot,x-4.5); Canvas.SetTop(dot,y-4.5);
                    var visible=selected==band?Visibility.Visible:Visibility.Collapsed;
                    if(panel.Visibility!=visible)
                    {
                        Highlight(title,selected==band);
                        panel.Visibility=visible;
                    }
                };
                Action<Point> move=p=>
                {
                    double x=p.X-60,y=60-p.Y;
                    double amount=Math.Min(100,Math.Round(Math.Sqrt(x*x+y*y)*100/52));
                    ChangeEdits(a=>
                    {
                        if(amount>0) a[hue]=Math.Round(WheelAngle(x,y));
                        a[sat]=amount;
                    });
                };
                Frame dragging=null;
                wheel.MouseLeftButtonDown+=(s,e)=>
                {
                    Keyboard.Focus(Win);
                    e.Handled=true;
                    selected=band;
                    refresh();
                    if(e.ClickCount==2) { ChangeEdits(a=>a[hue]=a[sat]=0); return; }
                    dragging=current;
                    wheel.CaptureMouse();
                    move(e.GetPosition(wheel));
                };
                wheel.MouseMove+=(s,e)=>
                {
                    if(wheel.IsMouseCaptured && dragging==current && e.LeftButton==MouseButtonState.Pressed)
                        move(e.GetPosition(wheel));
                };
                wheel.MouseLeftButtonUp+=delegate { wheel.ReleaseMouseCapture(); };
            }
            var globalPanel=new StackPanel { Margin=new Thickness(0,6,0,0) };
            host.Children.Add(globalPanel);
            EditSlider(globalPanel,"GradeHue3",L.T("Цветовой тон, °"));
            EditSlider(globalPanel,"GradeSat3",L.T("Насыщенность"));
            EditSlider(globalPanel,"GradeLum3",L.T("Светимость"));
            refresh+=delegate
            {
                var a=CurrentEdits;
                bool changed=a.Changed("GradeHue3") || a.Changed("GradeSat3") || a.Changed("GradeLum3");
                global.Content=L.T("Весь снимок")+(changed?"  •":"");
                var visible=selected==3?Visibility.Visible:Visibility.Collapsed;
                if(globalPanel.Visibility!=visible)
                {
                    Highlight(global,selected==3);
                    globalPanel.Visibility=visible;
                }
            };
            refresh();
            editRefresh.Add(refresh);
            host.Children.Add(SeparatorLine());
            EditSlider(host,"Blending",L.T("Смешивание"));
            EditSlider(host,"Balance",L.T("Баланс"));
        }
    }
}
