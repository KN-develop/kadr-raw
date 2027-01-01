using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        bool perspectiveTab,updatingPerspective,detecting;
        int alignmentRequest;
        Action loadPerspectiveSliders;
        readonly Dictionary<TextBox,Action> perspectiveEdits=new Dictionary<TextBox,Action>();
        bool Guiding { get { return Cropping && perspectiveTab && draft.Perspective.Mode==PerspectiveMode.Guided; } }
        bool BeforePerspective { get { return Q<CheckBox>("PerspectiveBefore").IsChecked==true; } }

        bool CommitPerspectiveField()
        {
            var box=Keyboard.FocusedElement as TextBox;
            Action read;
            if(box==null || !perspectiveEdits.TryGetValue(box,out read)) return false;
            read();
            return true;
        }

        void SetPerspectiveControls()
        {
            alignmentRequest++; detecting=false;
            perspectiveEdits.Clear();
            loadPerspectiveSliders=null;
            Click("PerspectiveButton",OpenPerspective);
            Click("FramingTab",()=>SetPerspectiveTab(false));
            Click("PerspectiveTab",()=>SetPerspectiveTab(true));
            Click("PerspectiveReset",delegate
            {
                EndGuideDrag();
                CancelAlignment();
                draft.Perspective=new Perspective();
                PerspectiveChanged();
            });
            Click("RemoveGuide",()=>RemoveLine(draft.Perspective.Lines.Length-1));
            foreach(PerspectiveMode mode in Enum.GetValues(typeof(PerspectiveMode)))
                Click("Upright"+mode,()=>Align(mode));
            Q<CheckBox>("ConstrainPerspective").Click+=delegate
            {
                draft.Perspective.Constrain=Q<CheckBox>("ConstrainPerspective").IsChecked==true;
                PerspectiveChanged();
            };
            Q<CheckBox>("PerspectiveBefore").Click+=delegate { DrawCrop(); };
            PerspectiveSlider("Vertical",L.T("Вертикаль"),p=>p.Vertical,(p,v)=>p.Vertical=v);
            PerspectiveSlider("Horizontal",L.T("Горизонталь"),p=>p.Horizontal,(p,v)=>p.Horizontal=v);
            PerspectiveSlider("Rotate",L.T("Поворот, °"),p=>p.Rotate,(p,v)=>p.Rotate=v,-10,10,.1);
            PerspectiveSlider("Aspect",L.T("Пропорции"),p=>p.Aspect,(p,v)=>p.Aspect=v);
            PerspectiveSlider("Scale",L.T("Масштаб, %"),p=>p.Scale,(p,v)=>p.Scale=v,50,150);
            PerspectiveSlider("OffsetX",L.T("Сдвиг X"),p=>p.OffsetX,(p,v)=>p.OffsetX=v);
            PerspectiveSlider("OffsetY",L.T("Сдвиг Y"),p=>p.OffsetY,(p,v)=>p.OffsetY=v);
            PerspectiveSlider("Projection",L.T("Проекция"),p=>p.Projection,(p,v)=>p.Projection=v,0,100);
            surface.MouseRightButtonDown+=delegate(object sender,MouseButtonEventArgs e)
            {
                if(!Guiding || guideDragging) return;
                int line=GuideAt(e.GetPosition(surface),true);
                if(line>=0) RemoveLine(line);
                e.Handled=true;
            };
        }

        void PerspectiveSlider(string name,string title,Func<Perspective,double> get,Action<Perspective,double> set,
            double min=-100,double max=100,double step=1)
        {
            var row=new DockPanel { Margin=new Thickness(0,2,0,2) };
            string tip=name=="Projection"?L.T("Сжать растянутые края широкоугольного снимка"):
                name=="Scale"?L.T("При обрезке пустых краёв масштаб ограничен размером кадра."):
                L.T("Двойной щелчок возвращает исходное значение.");
            var label=Text(title,12);
            label.Width=83; label.ToolTip=tip;
            var number=new TextBox { Width=48, Height=25, MaxLength=7, TextAlignment=TextAlignment.Center,
                Padding=new Thickness(2,1,2,1), Margin=new Thickness(6,0,0,0), ToolTip=tip };
            var slider=new Slider { Minimum=min,Maximum=max,TickFrequency=step,IsSnapToTickEnabled=true,
                SmallChange=step, LargeChange=step*10, IsMoveToPointEnabled=true, VerticalAlignment=VerticalAlignment.Center,
                Foreground=Gold, Focusable=false, ToolTip=tip };
            slider.Name="Perspective"+name; number.Name=slider.Name+"Value";
            Win.RegisterName(slider.Name,slider); Win.RegisterName(number.Name,number);
            AutomationProperties.SetName(slider,title); AutomationProperties.SetName(number,title);
            Dock(row,label); Dock(row,number,System.Windows.Controls.Dock.Right);
            row.Children.Add(slider);
            Q<StackPanel>("PerspectiveSliders").Children.Add(row);
            double initial=get(new Perspective());
            Action load=delegate
            {
                double value=get(draft.Perspective);
                slider.Value=value;
                number.Text=value.ToString("0.##",CultureInfo.CurrentCulture);
                label.Foreground=value==initial?Light:Gold;
            };
            loadPerspectiveSliders+=load;
            slider.ValueChanged+=delegate
            {
                if(!Cropping || updatingPerspective) return;
                set(draft.Perspective,slider.Value);
                PerspectiveChanged();
            };
            slider.LostMouseCapture+=delegate { DrawCrop(); };
            slider.PreviewMouseDoubleClick+=delegate(object sender,MouseButtonEventArgs e)
            { e.Handled=true; slider.Value=initial; };
            label.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e)
            { if(e.ClickCount==2) slider.Value=initial; };
            Action read=delegate
            {
                if(!Cropping || updatingPerspective) return;
                double value;
                if(!DecimalValue(number.Text,out value) || value<min || value>max)
                    Note(L.F("Введите значение от {0} до {1}.",min,max));
                else slider.Value=Math.Round(value/step,MidpointRounding.AwayFromZero)*step;
                SyncPerspective();
            };
            perspectiveEdits.Add(number,read);
            number.LostKeyboardFocus+=delegate { read(); };
        }

        void OpenPerspective()
        {
            OpenCrop();
            if(Cropping) SetPerspectiveTab(true);
        }
        void SetPerspectiveTab(bool selected)
        {
            CommitPerspectiveField();
            EndGuideDrag();
            CancelAlignment();
            perspectiveTab=selected;
            Q<CheckBox>("PerspectiveBefore").IsChecked=false;
            Show("FramingTools",!selected); Show("PerspectiveTools",selected);
            Highlight(B("FramingTab"),!selected); Highlight(B("PerspectiveTab"),selected);
            Q<ScrollViewer>("CropPanel").ScrollToHome();
            SetStraighten(false);
            SyncPerspective();
            DrawCrop();
            surface.Focus();
        }

        void SyncPerspective()
        {
            if(!Cropping) return;
            updatingPerspective=true;
            var p=draft.Perspective;
            loadPerspectiveSliders();
            foreach(PerspectiveMode mode in Enum.GetValues(typeof(PerspectiveMode)))
                Highlight(B("Upright"+mode),mode==p.Mode);
            Q<CheckBox>("ConstrainPerspective").IsChecked=p.Constrain;
            Show("GuideTools",Guiding);
            B("RemoveGuide").IsEnabled=p.Lines.Length>0;
            T("LineCount").Text=L.F("Линий — {0} из 4",p.Lines.Length);
            T("GuideHint").Text=p.Lines.Length<2?
                L.T("Проведите две линии по краям здания или вдоль горизонта. Ось определяется по направлению."):
                L.T("Перетаскивайте концы линий. Правая кнопка удаляет линию. Можно задать по две линии на каждую ось.");
            Show("CropTip",!perspectiveTab);
            surface.Cursor=Guiding || straighten?Cursors.Cross:Cursors.Arrow;
            updatingPerspective=false;
        }
        void PerspectiveChanged()
        {
            angleStart=aspectStart=null;
            Q<CheckBox>("PerspectiveBefore").IsChecked=false;
            SyncPerspective();
            DrawCrop();
        }
        void AlignmentStatus(string text)
        {
            T("AlignmentStatus").Text=text;
            Show("AlignmentStatus",!string.IsNullOrEmpty(text));
        }
        void CancelAlignment()
        {
            alignmentRequest++; detecting=false;
            B("CropApply").IsEnabled=true;
            AlignmentStatus("");
        }
        async void Align(PerspectiveMode mode)
        {
            if(!Cropping) return;
            EndGuideDrag();
            CancelAlignment();
            surface.Focus();
            if(mode==PerspectiveMode.Off || mode==PerspectiveMode.Guided)
            {
                if(mode!=PerspectiveMode.Guided || !Guiding) draft.Perspective.ClearAlignment();
                draft.Perspective.Mode=mode;
                PerspectiveChanged();
                return;
            }
            int request=alignmentRequest;
            var crop=draft.Copy();
            var source=CropSource;
            var fit=new Perspective();
            detecting=true;
            B("CropApply").IsEnabled=false;
            AlignmentStatus(L.T("Поиск линий на снимке…"));
            try
            {
                bool found=await Task.Run(()=>Upright.Detect(CropRenderer.Orthogonal(source,crop),mode,fit));
                if(request!=alignmentRequest || !Cropping) return;
                if(!found || !fit.Valid)
                {
                    AlignmentStatus(L.T("Не хватает чётких линий. Попробуйте режим «По линиям»."));
                    return;
                }
                var p=draft.Perspective;
                p.ClearAlignment();
                p.Mode=mode; p.A=fit.A; p.B=fit.B; p.P=fit.P; p.Q=fit.Q;
                AlignmentStatus("");
                PerspectiveChanged();
            }
            catch(Exception e)
            {
                if(request==alignmentRequest) AlignmentStatus(L.T("Не удалось выровнять снимок. ")+e.Message);
            }
            finally
            {
                if(request==alignmentRequest) { detecting=false; B("CropApply").IsEnabled=true; }
            }
        }
    }
}
