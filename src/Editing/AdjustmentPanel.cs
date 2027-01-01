using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        sealed class EditTool
        {
            public string Name,Title;
            public Button Button;
            public Ellipse Mark;
            public StackPanel Body;
            public bool Changed;
        }

        readonly List<EditTool> editTools=new List<EditTool>();
        readonly List<Action> editRefresh=new List<Action>();
        string activeTool="Basic";
        List<string> sectionKeys;
        bool syncingAdjustments;

        void SetAdjustmentControls()
        {
            editTools.Clear();
            editRefresh.Clear();
            Click("EditPresets",()=>ChooseEditTool(activeTool=="Presets"?"Basic":"Presets"));
            Click("UndoAdjustment",()=>UndoAdjustment(false));
            Click("RedoAdjustment",()=>UndoAdjustment(true));
            Click("CopyPhotoEdits",()=>CopyPhotoEdits(current));
            Click("PastePhotoEdits",()=>PastePhotoEdits(SelectedFrames()));
            HoldEditButton(B("CompareEdits"),Compare);
            Q<Border>("EditRail").SizeChanged+=delegate { FitEditRail(); };
            var root=Q<Grid>("Root");
            root.PreviewMouseDown+=delegate
            {
                if(!Editing || Cropping) return;
                var focused=Keyboard.FocusedElement;
                var field=focused as TextBox;
                if(field!=null && !field.IsMouseOver) Keyboard.Focus(Win);
                var slider=focused as Slider;
                if(slider!=null && !slider.IsMouseOver) Keyboard.Focus(Win);
                editGesture=false;
            };
            root.PreviewMouseUp+=delegate { EndAdjustmentGesture(); };
            root.LostMouseCapture+=delegate { if(Mouse.LeftButton!=MouseButtonState.Pressed) EndAdjustmentGesture(); };
        }

        void FitEditRail()
        {
            if(editTools.Count==0) return;
            double height=Q<Border>("EditRail").ActualHeight;
            double size=Math.Max(23,Math.Min(35,Math.Floor((height-14)/editTools.Count)-2));
            foreach(var tool in editTools) tool.Button.Height=size;
        }

        void EndAdjustmentGesture()
        {
            if(!editGesture) return;
            editGesture=false;
            cropCache.Clear();
            RefreshImage();
        }

        static void HoldEditButton(Button button,Action<bool> hold)
        {
            button.PreviewMouseLeftButtonDown+=(sender,e)=>
            {
                if(button.CaptureMouse()) hold(true);
                e.Handled=true;
            };
            button.PreviewMouseLeftButtonUp+=(sender,e)=> { button.ReleaseMouseCapture(); e.Handled=true; };
            button.LostMouseCapture+=delegate { hold(false); };
        }

        void EnsureAdjustmentTools()
        {
            if(editTools.Count!=0) return;
            var basic=AddEditTool("Basic",L.T("Свет, цвет и эффекты"),
                "M1,4 H5 M9,4 H19 M1,10 H12 M16,10 H19 M1,16 H7 M11,16 H19 M5,4 A2,2 0 1 1 9,4 A2,2 0 1 1 5,4 M12,10 A2,2 0 1 1 16,10 A2,2 0 1 1 12,10 M7,16 A2,2 0 1 1 11,16 A2,2 0 1 1 7,16");
            EditSection(basic,"Light",L.T("Свет"),BuildLight);
            EditSection(basic,"Color",L.T("Цвет"),BuildColor);
            EditSection(basic,"Effects",L.T("Эффекты"),BuildEffects);
            var geometry=AddEditTool("Geometry",L.T("Кадрирование и перспектива"),
                "M1,5 H15 V19 M5,1 V15 H19 M18,6 Q18,2 14,2 M2,14 Q2,18 6,18");
            editRefresh.Add(delegate { geometry.Changed=local!=null && (local.Crop.HasFraming || !local.Crop.Perspective.IsDefault); });
            SingleTool("Curves",L.T("Кривая"),"M2,2 V18 H18 M2,17 C15,17 5,3 18,3",BuildCurves);
            SingleTool("Mixer",L.T("Смешение цветов"),
                "M10,1 A9,9 0 1 1 9.99,1 M10,1 V10 L2.3,14.5 M10,10 L17.7,14.5 M16.3,3.7 L10,10",BuildMixer);
            SingleTool("Grading",L.T("Цветокоррекция"),
                "M10,1 A4.6,4.6 0 1 1 9.99,1 M5.5,9.5 A4.6,4.6 0 1 1 5.49,9.5 M14.5,9.5 A4.6,4.6 0 1 1 14.49,9.5",BuildGrading);
            SingleTool("Details",L.T("Детализация"),"M10,1 L19,18 H1 Z M10,6 V17 M13,11 V17 M16,16 V17",BuildDetails);
            SingleTool("Optics",L.T("Оптика"),
                "M10,1 A9,9 0 1 1 9.99,1 M10,5 A5,5 0 1 1 9.99,5 M7.5,10 Q7.5,7.5 10,7.5",BuildOptics);
            SingleTool("Blur",L.T("Размытие"),"M10,1 C8,5 3,9 3,13 A7,7 0 0 0 17,13 C17,9 12,5 10,1 Z M6,13 Q6,16 9,16",BuildBlur);
            SingleTool("Calibration",L.T("Калибровка"),"M2,18 V8 H6 V18 Z M8,18 V2 H12 V18 Z M14,18 V5 H18 V18 Z",BuildCalibration);
            var presets=AddEditTool("Presets",L.T("Пресеты"),"M2,2 H15 V14 H2 Z M5,17 H18 V5 M4,12 L8,7 11,10 13,8");
            BuildEditPresets(presets.Body);
        }

        void SingleTool(string name,string title,string icon,Action<StackPanel> build)
        {
            EditSection(AddEditTool(name,title,icon),name,title,build);
        }

        EditTool AddEditTool(string name,string title,string icon)
        {
            var tool=new EditTool { Name=name,Title=title,Body=new StackPanel() };
            var button=Btn("",()=>ChooseEditTool(name),title);
            tool.Button=button;
            button.Name="Tool"+name;
            Win.RegisterName(button.Name,button);
            AutomationProperties.SetName(button,title);
            button.Height=35; button.MinHeight=23; button.Margin=new Thickness(3,1,3,1);
            button.Padding=new Thickness(0);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.VerticalContentAlignment=VerticalAlignment.Stretch;
            var box=new Grid { Height=23 };
            var glyph=new Path { Data=Geometry.Parse(icon), StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Width=20,Height=20 };
            glyph.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){Source=button});
            tool.Mark=new Ellipse { Width=7,Height=7,Fill=Gold,Stroke=Ink("#191A1D"),StrokeThickness=1,
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,-1,1,0) };
            Win.RegisterName(button.Name+"Mark",tool.Mark);
            box.Children.Add(glyph);
            box.Children.Add(tool.Mark);
            button.Content=box;
            Q<StackPanel>("EditTools").Children.Add(button);
            Q<StackPanel>("AdjustmentSections").Children.Add(tool.Body);
            editTools.Add(tool);
            return tool;
        }

        void ChooseEditTool(string name)
        {
            CancelEditPicker();
            if(name=="Geometry")
            {
                if(!Cropping) OpenCrop();
                return;
            }
            if(Cropping)
            {
                ApplyCrop();
                if(Cropping) return;
            }
            activeTool=name;
            if(name=="Presets") LoadEditPresets();
            RefreshAdjustmentTools();
            Q<ScrollViewer>("AdjustmentScroll").ScrollToHome();
        }

        void UpdateAdjustmentPanel()
        {
            Show("AdjustmentPane",Editing && !Cropping);
            if(!Editing || editTools.Count==0) return;
            foreach(var tool in editTools) if(tool.Name!="Presets") tool.Body.IsEnabled=CanAdjust;
            B("ToolGeometry").IsEnabled=B("CropButton").IsEnabled && local!=null && local.CropError==null;
            B("UndoAdjustment").IsEnabled=CanRestoreAdjustment(editUndo);
            B("RedoAdjustment").IsEnabled=CanRestoreAdjustment(editRedo);
            B("CopyPhotoEdits").IsEnabled=CanTransferEdits && CanAdjust && !CurrentEdits.IsEmpty;
            B("PastePhotoEdits").IsEnabled=CanTransferEdits && copiedPhotoEdits!=null &&
                (strip.SelectedItems.Count>1 || (CanAdjust && !PhotoEditSource(current)));
            B("CompareEdits").IsEnabled=CanAdjust && CurrentEdits.ChangesPixels;
            RefreshAdjustmentTools();
        }

        void RefreshAdjustmentTools()
        {
            if(syncingAdjustments) return;
            syncingAdjustments=true;
            try
            {
                foreach(var tool in editTools) tool.Changed=false;
                Highlight(B("EditPresets"),activeTool=="Presets");
                foreach(var refresh in editRefresh) refresh();
                foreach(var tool in editTools)
                {
                    bool selected=tool.Name==(Cropping?"Geometry":activeTool);
                    tool.Body.Visibility=selected?Visibility.Visible:Visibility.Collapsed;
                    Highlight(tool.Button,selected);
                    tool.Mark.Visibility=tool.Changed?Visibility.Visible:Visibility.Collapsed;
                    string hint=tool.Changed?L.F("{0}   ·   Есть изменения",tool.Title):tool.Title;
                    tool.Button.ToolTip=hint;
                    AutomationProperties.SetName(tool.Button,hint);
                }
            }
            finally { syncingAdjustments=false; }
        }

        void EditSection(EditTool tool,string name,string title,Action<StackPanel> build)
        {
            var header=new DockPanel { Margin=new Thickness(7,4,8,2) };
            var content=new StackPanel { Margin=new Thickness(15,3,15,12) };
            var expand=Btn("",()=> {
                content.Visibility=content.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
                RefreshAdjustmentTools();
            });
            var caption=new StackPanel { Orientation=Orientation.Horizontal };
            var arrow=Text("",11,Muted);
            arrow.FontFamily=new FontFamily("Segoe MDL2 Assets");
            arrow.Margin=new Thickness(0,0,9,0);
            caption.Children.Add(arrow);
            var label=Text(title,14);
            label.FontWeight=FontWeights.SemiBold;
            caption.Children.Add(label);
            expand.Content=caption;
            expand.HorizontalContentAlignment=HorizontalAlignment.Left;
            expand.Padding=new Thickness(6,4,2,4);
            expand.Background=Brushes.Transparent;
            var keys=new List<string>();
            sectionKeys=keys;
            build(content);
            sectionKeys=null;
            bool curves=name=="Curves";
            Action<Adjustments> clear=a=>
            {
                foreach(var key in keys) a[key]=Adjustments.Default(key);
                if(curves) a.Curves=new Adjustments().Curves;
            };
            var reset=Btn("\uE72C",()=>ChangeEdits(clear),L.T("Сбросить раздел"));
            var eye=Btn("\uE7B3",delegate {},L.T("Удерживайте, чтобы отключить этот раздел"));
            HoldEditButton(eye,held=>
            {
                previewEdits=held?CurrentEdits.Copy():null;
                if(held) clear(previewEdits);
                RefreshImage();
            });
            foreach(var button in new[]{eye,reset})
            {
                button.Name=(button==reset?"Reset":"View")+name;
                Win.RegisterName(button.Name,button);
                AutomationProperties.SetName(button,(string)button.ToolTip);
                button.Style=(Style)Win.FindResource("flat");
                button.FontFamily=new FontFamily("Segoe MDL2 Assets");
                button.FontSize=15; button.Padding=new Thickness(5,3,5,3);
                Dock(header,button,System.Windows.Controls.Dock.Right);
            }
            header.Children.Add(expand);
            tool.Body.Children.Add(header);
            tool.Body.Children.Add(content);
            tool.Body.Children.Add(new Border { Background=Ink("#151619"),Height=2 });
            editRefresh.Add(delegate
            {
                var a=CurrentEdits;
                bool changed=keys.Any(a.Changed) || (curves && Enumerable.Range(0,4).Any(a.CurveChanged));
                tool.Changed|=changed;
                arrow.Text=content.Visibility==Visibility.Visible?"\uE70D":"\uE76C";
                reset.IsEnabled=eye.IsEnabled=changed;
                eye.Foreground=changed?Gold:Muted;
            });
        }
    }
}
