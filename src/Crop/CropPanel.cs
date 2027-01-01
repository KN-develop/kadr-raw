using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        static readonly string[] Aspects={"","original","1:1","3:2","4:3","5:4","7:5","16:9","2:1","2:3","3:4","4:5","5:7","9:16","1:2","custom"};
        Crop draft,angleStart,aspectStart;
        bool Cropping { get { return draft!=null; } }
        bool cropSync,straighten;
        ComboBox aspect,gridMode;
        Canvas surface,guides;
        Slider angleSlider;
        TextBox degrees,customW,customH;
        BitmapSource CropSource { get { return comparing?local.Image:adjustedCropSource??ViewerProof??local.Image; } }

        void SetCropControls()
        {
            surface=Q<Canvas>("CropSurface"); guides=Q<Canvas>("CropGuides");
            aspect=Q<ComboBox>("CropAspect"); gridMode=Q<ComboBox>("CropGrid");
            angleSlider=Q<Slider>("CropAngle"); degrees=Q<TextBox>("CropDegrees");
            customW=Q<TextBox>("CropWidth"); customH=Q<TextBox>("CropHeight");
            SetPerspectiveControls();
            aspect.ItemsSource=new[]{L.T("Свободные"),L.T("Исходные"),L.T("1 : 1   ·   Квадрат"),"3 : 2","4 : 3","5 : 4","7 : 5","16 : 9",
                "2 : 1","2 : 3","3 : 4","4 : 5","5 : 7","9 : 16","1 : 2",L.T("Свои пропорции…")};
            gridMode.ItemsSource=new[]{L.T("Правило третей"),L.T("Сетка"),L.T("Диагонали"),L.T("Без сетки")};
            gridMode.SelectedIndex=0;
            gridMode.SelectionChanged+=delegate { DrawCrop(); };
            aspect.SelectionChanged+=delegate
            {
                if(cropSync || !Cropping || aspect.SelectedIndex<0) return;
                string key=Aspects[aspect.SelectedIndex];
                Show("CropCustom",key=="custom");
                if(key!="custom") ChangeAspect(key);
                else SetCustomRatio();
            };
            angleSlider.ValueChanged+=delegate
            {
                if(!cropSync && Cropping) ChangeAngle(angleSlider.Value);
            };
            angleSlider.LostMouseCapture+=delegate { DrawCrop(); };
            degrees.LostKeyboardFocus+=delegate { if(Cropping && !cropSync) ReadAngle(); };
            Click("CropButton",OpenCrop);
            Click("SaveImage",SaveImage);
            Click("RevertImage",RevertImage);
            Click("CropCancel",CloseCrop);
            Click("CropApply",ApplyCrop);
            Click("CropSetRatio",delegate { SetCustomRatio(); });
            Click("CropReset",delegate
            {
                var reset=new Crop { Edits=draft.Edits.Copy() };
                reset.Perspective=RetainedPerspective(draft,reset);
                draft=reset; SetStraighten(false); SyncCrop();
            });
            Click("CropSwap",SwapAspect);
            Click("CropLock",ToggleCropLock);
            Click("CropLeft",delegate { RotateCrop(false); });
            Click("CropRight",delegate { RotateCrop(true); });
            Click("CropFlipX",delegate { MirrorCrop(true); });
            Click("CropFlipY",delegate { MirrorCrop(false); });
            Click("CropStraighten",delegate { SetStraighten(!straighten); });
            surface.SizeChanged+=delegate { DrawCrop(); };
            Q<Image>("CropPicture").SizeChanged+=delegate { RefreshHistogramPoint(); };
            surface.MouseLeftButtonDown+=CropDown;
            surface.MouseMove+=(sender,e)=>CropMove(e.GetPosition(surface));
            surface.MouseLeftButtonUp+=CropUp;
            surface.LostMouseCapture+=delegate { dragCrop=null; guideDragging=false; DrawCrop(); };
        }

        void UpdateCropButton()
        {
            var b=B("CropButton");
            b.IsEnabled=current!=null && local!=null && local.Image!=null && !readingImageSave &&
                (!busy || runningProof!=null);
            bool applied=b.IsEnabled && local.Crop.HasFraming;
            b.Foreground=applied?Gold:Light;
            b.ToolTip=applied?L.T("Изменить сохранённое кадрирование · C"):L.T("Кадрировать и выровнять снимок · C");
            var geometry=B("PerspectiveButton");
            geometry.IsEnabled=b.IsEnabled;
            geometry.Foreground=b.IsEnabled && !local.Crop.Perspective.IsIdentity?Gold:Light;
            Show("GeometryPanel",!Cropping && (Editing || current!=null));
            Show("GeometryShortcuts",!Editing);
            Show("PhotoTransfer",Editing);
            Q<DockPanel>("ImageSaveActions").Margin=new Thickness(0,Editing?0:8,0,2);
            Q<Border>("GeometryPanel").Padding=Editing?new Thickness(14,3,14,9):new Thickness(15,10,15,0);
            Show("ImageSaveActions",Editing || ImageEdited);
            if(!Cropping && Editing)
                T("Keys").Text=L.T("Пробел  Сравнить      Ctrl+Z  Отменить      Ctrl+S  Сохранить");
            else if(!Cropping && !edit)
                T("Keys").Text=ImageEdited?L.T("C  Кадрирование      P  Перспектива      Ctrl+S  Сохранить"):CullKeys;
            B("SaveImage").Content=current!=null && current.IsRaw?L.T("Сохранить JPEG…"):L.T("Сохранить");
            B("RevertImage").IsEnabled=B("SaveImage").IsEnabled=CanSaveImage;
            UpdateAdjustmentPanel();
            UpdateImageInspector();
        }
        void OpenCrop()
        {
            if(Cropping || !B("CropButton").IsEnabled) return;
            if(!CommitAdjustments()) return;
            CancelEditPicker();
            if(local.CropError!=null) { Note(local.CropError); return; }
            if(fullscreen) Fullscreen();
            draft=local.Crop.Copy();
            PrepareCropColors();
            Show("Notice",false);
            Show("CropSurface",true); Show("CropPanel",true); Show("CropActions",true);
            Show("OptionsScroll",false); Show("ExportPanel",false); Show("DeletePanel",false);
            Q<ScrollViewer>("CropPanel").ScrollToHome();
            SetPerspectiveTab(false); SyncCrop(); UpdateBars();
            T("Keys").Text=L.T("C  Кадрирование      P  Перспектива      O  Сетка      Enter  Применить      Esc  Отмена");
            surface.Focus();
        }
        void CloseCrop()
        {
            if(!Cropping) return;
            CancelAlignment();
            ResetWarp();
            guideDragging=false;
            draft=angleStart=aspectStart=dragCrop=null;
            adjustedCropSource=null;
            adjustedCropHistogram=null;
            surface.ReleaseMouseCapture();
            Q<Image>("CropPicture").Source=null;
            guides.Children.Clear();
            Show("CropSurface",false); Show("CropPanel",false); Show("CropActions",false);
            Show("OptionsScroll",!Editing); Show("ExportPanel",edit); Show("DeletePanel",!edit && !Editing);
            DrawHistogram();
            T("Keys").Text=edit?EditorKeys:CullKeys;
            UpdateBars();
            if(Win.IsActive) Keyboard.Focus(Win);
        }
        void ApplyCrop()
        {
            if(!Cropping || detecting) return;
            CommitPerspectiveField();
            if(!ReadAngle()) return;
            if(aspect.SelectedIndex==Aspects.Length-1 && !SetCustomRatio()) return;
            if(!CropGeometry.Contains(draft,cropArea.Width,cropArea.Height))
            { Note(L.T("Рамка выходит за границы кадра.")); return; }
            var next=draft.Copy();
            if(next.Perspective.Mode==PerspectiveMode.Guided && next.Perspective.Lines.Length<2)
            {
                if(next.Perspective.Lines.Length==1)
                { Note(L.T("Добавьте вторую направляющую или уберите первую.")); return; }
                next.Perspective.ClearAlignment();
            }
            try { CropStore.Save(current,next); }
            catch(Exception e) { Error(L.T("Не удалось сохранить кадрирование. ")+e.Message); return; }
            CloseCrop();
            ShowSavedCrop(current,next);
            Note(!next.HasFraming && next.Perspective.IsIdentity?L.T("Геометрия сброшена"):current.IsRaf?
                L.T("Геометрия сохранена   ·   ")+current.Name:L.T("Правки применены. Для записи в файл нажмите «Сохранить»."));
        }
        void ShowSavedCrop(Frame frame,Crop crop)
        {
            frame.ShowDraft(crop.ChangesPixels);
            cache.SetCrop(frame,crop);
            frame.Queue.Invalidate(frame);
            if(frame!=current) return;
            ClearCropCache(); UpdateCropButton(); Zoom(0);
        }
        void SetStraighten(bool enabled)
        {
            straighten=enabled;
            Highlight(B("CropStraighten"),enabled);
            surface.Cursor=enabled?Cursors.Cross:Cursors.Arrow;
            RefreshCropCursor();
            T("CropTip").Text=enabled?L.T("Проведите линию вдоль горизонта или вертикали. Esc отменяет инструмент."):
                L.T("Тяните за углы или стороны рамки. Внутри — перемещение, снаружи — поворот. Alt меняет размер от центра. Двойной щелчок применяет рамку.");
        }
        static bool DecimalValue(string text,out double value)
        {
            return double.TryParse(text.Trim().Replace(',','.').Replace('−','-'),NumberStyles.AllowDecimalPoint |
                NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out value) && !double.IsNaN(value) && !double.IsInfinity(value);
        }
        bool ReadAngle()
        {
            double a;
            if(!DecimalValue(degrees.Text,out a) || Math.Abs(a)>45)
            { Note(L.T("Введите угол от −45° до +45°.")); return false; }
            if(Math.Abs(a-draft.Angle)>.0001) ChangeAngle(a);
            return true;
        }
        void ChangeAngle(double value)
        {
            aspectStart=null;
            if(angleStart==null) angleStart=draft.Copy();
            draft=angleStart.Copy();
            draft.Angle=Math.Round(Math.Max(-45,Math.Min(45,value)),1);
            CropGeometry.Fit(draft,cropArea.Width,cropArea.Height,AspectRatio());
            SyncAngle(); DrawCrop();
        }
        void SyncAngle()
        {
            cropSync=true;
            angleSlider.Value=draft.Angle;
            degrees.Text=draft.Angle.ToString("0.#",CultureInfo.CurrentCulture);
            cropSync=false;
        }
        static double Ratio(string key)
        {
            var parts=key.Split(':');
            double w,h;
            return parts.Length==2 && DecimalValue(parts[0],out w) && DecimalValue(parts[1],out h) &&
                w>0 && h>0 && w/h>=.02 && w/h<=50 ? w/h : 0;
        }
        double AspectRatio()
        {
            if(draft.Aspect=="original") return cropArea.Width/Math.Max(.001,cropArea.Height);
            return Ratio(draft.Aspect);
        }
        bool SetCustomRatio()
        {
            string key=customW.Text.Trim().Replace(',','.')+":"+customH.Text.Trim().Replace(',','.');
            if(Ratio(key)==0) { Note(L.T("Укажите две положительные стороны в пределах от 1:50 до 50:1.")); return false; }
            if(key!=draft.Aspect) ChangeAspect(key);
            return true;
        }
        void ChangeAspect(string key)
        {
            angleStart=null;
            // Repeatedly trying ratios must not shrink the image at each click.
            if(key=="") aspectStart=null;
            else if(aspectStart==null) aspectStart=draft.Copy();
            else draft=aspectStart.Copy();
            draft.Aspect=key;
            if(key!="") CropGeometry.Fit(draft,cropArea.Width,cropArea.Height,AspectRatio());
            ShowLock();
            DrawCrop();
        }
        void ShowLock()
        {
            bool locked=draft.Aspect!="";
            Q<TextBlock>("CropLockIcon").Text=locked?"\uE72E":"\uE785";
            B("CropLock").ToolTip=locked?L.T("Освободить пропорции · Alt+A"):L.T("Зафиксировать пропорции · Alt+A");
            Highlight(B("CropLock"),locked);
        }
        void ToggleCropLock()
        {
            if(draft.Aspect!="") draft.Aspect="";
            else
            {
                double ratio=draft.Width*cropArea.Width/(draft.Height*cropArea.Height);
                draft.Aspect=Math.Abs(ratio-cropArea.Width/cropArea.Height)<.00001?"original":
                    ratio.ToString("0.#####",CultureInfo.InvariantCulture)+":1";
            }
            SyncCrop();
        }
        void SyncCrop()
        {
            angleStart=aspectStart=null;
            cropSync=true;
            int n=Array.IndexOf(Aspects,draft.Aspect);
            if(n<0 && Ratio(draft.Aspect)==0) { n=0; draft.Aspect=""; }
            if(n<0)
            {
                string[] parts=draft.Aspect.Split(':');
                customW.Text=parts[0]; customH.Text=parts[1];
            }
            aspect.SelectedIndex=n<0?Aspects.Length-1:n;
            Show("CropCustom",n<0);
            Highlight(B("CropFlipX"),draft.FlipX); Highlight(B("CropFlipY"),draft.FlipY);
            ShowLock(); SyncAngle(); SyncPerspective(); DrawCrop();
        }
        void SwapAspect()
        {
            if(AspectRatio()==1) return;
            double w=cropArea.Width,h=cropArea.Height;
            double width=draft.Width*w,height=draft.Height*h;
            double scale=Math.Min(1,Math.Min(w/height,h/width));
            double cx=draft.Left+draft.Width/2,cy=draft.Top+draft.Height/2;
            draft.Width=scale*height/w; draft.Height=scale*width/h;
            draft.Left=cx-draft.Width/2; draft.Top=cy-draft.Height/2;
            if(draft.Aspect=="original") draft.Aspect=(w>h?"2:3":"3:2");
            else if(draft.Aspect!="") { var p=draft.Aspect.Split(':'); draft.Aspect=p[1]+":"+p[0]; }
            CropGeometry.Fit(draft,w,h,AspectRatio()); SyncCrop();
        }
        void RotateCrop(bool right)
        {
            var old=draft.Copy();
            draft.Turns=(old.Turns+(right?1:3))%4;
            draft.FlipX=old.FlipY; draft.FlipY=old.FlipX;
            draft.Perspective.Turn(right);
            draft.Top=right?old.Left:Math.Max(0,1-old.Left-old.Width);
            draft.Left=right?Math.Max(0,1-old.Top-old.Height):old.Top;
            draft.Width=old.Height; draft.Height=old.Width;
            if(draft.Aspect.Contains(":")) { var p=draft.Aspect.Split(':'); draft.Aspect=p[1]+":"+p[0]; }
            SyncCrop();
        }
        void MirrorCrop(bool horizontal)
        {
            if(horizontal) { draft.FlipX=!draft.FlipX; draft.Left=Math.Max(0,1-draft.Left-draft.Width); }
            else { draft.FlipY=!draft.FlipY; draft.Top=Math.Max(0,1-draft.Top-draft.Height); }
            draft.Perspective.Mirror(horizontal);
            draft.Angle=-draft.Angle; SyncCrop();
        }
        void CropKey(KeyEventArgs e)
        {
            if(aspect.IsDropDownOpen || gridMode.IsDropDownOpen) return;
            if(e.Key==Key.Escape)
            {
                if(guideDragging) EndGuideDrag();
                else if(straighten) SetStraighten(false);
                else CloseCrop();
            }
            else if(e.Key==Key.Enter)
            {
                if(e.IsRepeat) { e.Handled=true; return; }
                if(CommitPerspectiveField()) surface.Focus();
                else if(Keyboard.FocusedElement==degrees) { if(ReadAngle()) surface.Focus(); }
                else if(Keyboard.FocusedElement==customW || Keyboard.FocusedElement==customH)
                { if(SetCustomRatio()) surface.Focus(); }
                else ApplyCrop();
            }
            else if(Keyboard.FocusedElement is TextBox) return;
            else if(Guiding && (e.Key==Key.Back || e.Key==Key.Delete)) RemoveLine(draft.Perspective.Lines.Length-1);
            else if(e.Key==Key.P && !e.IsRepeat) SetPerspectiveTab(true);
            else if(e.Key==Key.C && perspectiveTab && !e.IsRepeat) SetPerspectiveTab(false);
            else if(e.Key==Key.System && e.SystemKey==Key.A && Keyboard.Modifiers==ModifierKeys.Alt && !e.IsRepeat) ToggleCropLock();
            else if(e.Key==Key.X && !e.IsRepeat) SwapAspect();
            else if(e.Key==Key.O && !e.IsRepeat) gridMode.SelectedIndex=(gridMode.SelectedIndex+1)%gridMode.Items.Count;
            else if(e.Key==Key.Space) Compare(true);
            else if(e.Key==Key.C && !e.IsRepeat) ApplyCrop();
            else if(e.Key==Key.Left || e.Key==Key.Right || e.Key==Key.Up || e.Key==Key.Down)
            {
                int step=(Keyboard.Modifiers&ModifierKeys.Shift)!=0?10:1;
                angleStart=aspectStart=null;
                CropGeometry.Move(draft,cropArea.Width,cropArea.Height,
                    e.Key==Key.Left?-step:e.Key==Key.Right?step:0,e.Key==Key.Up?-step:e.Key==Key.Down?step:0);
                DrawCrop();
            }
            else return;
            e.Handled=true;
        }
    }
}
