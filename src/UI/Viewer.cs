using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Interop;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        Grid stage;
        Image picture;
        DisplayFrame local;
        BitmapSource proof, detail;
        bool comparing, fullscreen, deleteOnRelease;
        double zoom, panX, panY;
        Frame zoomOwner;
        Size zoomPixels;
        readonly TranslateTransform imageOffset=new TranslateTransform();
        Point anchor;
        WindowState before;
        int detailRequest;
        void SetViewer()
        {
            // Focus stays out of the filmstrip so image navigation shortcuts keep
            // working. WPF's default ListBoxItem click depends on acquiring focus.
            strip.PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs e)
            {
                if(e.ChangedButton!=MouseButton.Left && e.ChangedButton!=MouseButton.Right) return;
                var hit=e.OriginalSource as DependencyObject;
                if(hit==null) return;
                var card=ItemsControl.ContainerFromElement(strip,hit) as ListBoxItem;
                if(card==null) return; // Padding, gap between cards or scroll bar
                int pos=strip.ItemContainerGenerator.IndexFromContainer(card);
                if(pos<0 || pos>=visible.Count) return;
                e.Handled=true;
                if(e.ChangedButton==MouseButton.Right) return; // Preserve the selection for the context menu.
                var modifiers=Keyboard.Modifiers;
                var checkbox=card.Template.FindName("picked",card) as Border;
                if(checkbox!=null && (hit==checkbox || checkbox.IsAncestorOf(hit)))
                    modifiers|=ModifierKeys.Control;
                SelectCard(pos,modifiers);
            };
            strip.PreviewMouseUp+=StripMenu;
            stage.PreviewMouseUp+=ViewerMenu;
            picture.RenderTransform=imageOffset;
            picture.SizeChanged+=delegate { RefreshHistogramPoint(); };
            stage.SizeChanged+=delegate { Scale(); };
            stage.MouseWheel+=delegate(object s,MouseWheelEventArgs e)
            {
                if(Cropping || picture.Source==null) return;
                double from=zoom==0?FitScale():zoom;
                var point=e.GetPosition(stage);
                double next=Math.Max(FitScale(), Math.Min(8,from*(e.Delta>0?1.27:1/1.27)));
                var center=new Point(stage.ActualWidth/2,stage.ActualHeight/2);
                panX+=(point.X-center.X-panX)*(1-next/from); panY+=(point.Y-center.Y-panY)*(1-next/from);
                Zoom(next<=FitScale()?0:next);
            };
            stage.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e)
            {
                if(Cropping || picture.Source==null) return;
                if(editPicker!=null) { SampleEditColor(e.GetPosition(picture)); e.Handled=true; return; }
                if(e.ClickCount==2) { Zoom(zoom==0?1:0); return; }
                if(zoom==0) return;
                var pos=e.GetPosition(stage);
                anchor=new Point(pos.X-panX,pos.Y-panY);
                stage.CaptureMouse();
            };
            stage.MouseMove+=delegate(object s,MouseEventArgs e)
            {
                if(!stage.IsMouseCaptured) { RefreshHistogramPoint(); return; }
                var p=e.GetPosition(stage);
                Pan(p.X-anchor.X,p.Y-anchor.Y);
            };
            stage.MouseLeave+=delegate { HideHistogramPoint(); };
            stage.MouseLeftButtonUp+=delegate { stage.ReleaseMouseCapture(); };
            Q<Canvas>("Histogram").SizeChanged+=delegate { DrawHistogram(); };
        }
        void DisplaySelection(int pos,bool scroll=true,bool refresh=false)
        {
            // Never apply a held Delete to a different photo or group.
            deleteOnRelease=false;
            int dir=pos<index?-1:1;
            index=pos;
            var target=pos<0?null:visible[pos];
            if(scroll && target!=null) strip.ScrollIntoView(target);
            bool changed=target!=current || refresh;
            if(changed || target==null)
            {
                LeaveAdjustmentFrame();
                CloseCrop();
                ClearCropCache();
                zoomOwner=null;
                if(current!=null) current.SetCurrent(false);
                if(target!=null) target.SetCurrent(true);
                detailRequest++; local=null; detail=null; ClearProof();
                picture.Source=null; Show("Picture",false); Show("Badge",false);
                DisplayInfo();
            }
            current=target;
            if(changed && edit) ArrangeViewerBar();
            Q<Border>("RafWarning").DataContext=current;
            if(changed || target==null)
            {
                revision++; ReadFileSettings();
                if(edit) OpenFrameEditor();
            }
            if(current!=null)
            {
                State.LastFile=current.Name;
                if(changed) Dirty();
            }
            Show("Landing",current==null);
            if(current==null) ShowEmptyViewer();
            UpdateBars();
            cache.Request(visible,index,dir);
        }
        void ShowEmptyViewer()
        {
            // Restoring window chrome changes WindowState. If a batch emptied
            // the strip in the background, defer that until the user returns.
            if(fullscreen && Win.IsActive) Fullscreen();
            T("Invite").Text=HasFilters?L.T("Нет подходящих кадров"):string.IsNullOrEmpty(State.Folder)?L.T("Откройте съёмку"):L.T("В папке нет снимков");
            T("Hint").Text=HasFilters?L.T("Измените тип файла или выберите другие метки."):
                edit?L.T("Перетащите сюда папку или файлы RAF, JPEG, PNG, BMP, TIFF"):L.F("Перетащите сюда папку или снимки ({0}, JPEG, PNG, BMP, TIFF)",Frame.RawFormats);
            B("Start").Content=HasFilters?L.T("Сбросить фильтры"):L.T("Выбрать папку");
            if(edit && frames.Count==0 && hiddenRaws!=null && hiddenRaws.Length>0)
            {
                T("Invite").Text=L.T("В папке нет снимков для конвертации");
                T("Hint").Text=L.F("Для просмотра файлов {0} перейдите в «Отбор» (F2).",Frame.CullFormats);
            }
            if(visible.Count>0)
            {
                T("Invite").Text=L.T("Выберите кадр");
                T("Hint").Text=L.T("Ctrl + щелчок — отдельные снимки, Shift + щелчок — диапазон.");
                B("Start").Content=L.T("Выбрать первый кадр");
            }
        }
        void Display(Frame f,DisplayFrame data)
        {
            if(f!=current) return;
            bool fresh=local!=data;
            local=data;
            if(pendingAdjustments.ContainsKey(f)) data.Crop=pendingAdjustments[f];
            f.ShowDraft(data.Crop.ChangesPixels);
            if(readingSettings) { ReadFileSettings(); if(edit) Sync(); }
            if(fresh && data.CropError!=null) Note(L.T("Кадрирование недоступно. ")+data.CropError);
            UpdateCropButton();
            DisplayInfo();
            if(data.Image==null && ViewerProof==null)
            {
                T("Invite").Text=L.T("Превью недоступно"); T("Hint").Text=data.Error;
                B("Start").Content=L.T("Открыть папку"); Show("Landing",true);
                return;
            }
            RefreshImage();
            if(zoom>0 && detail==null) Detail();
        }
        void DisplayInfo()
        {
            var info=local==null?new PhotoInfo():local.Info;
            var ex=string.Join("  ·  ",new[]{info.Focal,info.Aperture,info.Shutter,info.Iso}.Where(x=>!string.IsNullOrEmpty(x)));
            T("ExposureInfo").Text=ex==""?"—":ex;
            SetInfoValue("InfoFocal",info.Focal);
            SetInfoValue("InfoAperture",info.Aperture);
            SetInfoValue("InfoShutter",info.Shutter);
            SetInfoValue("InfoIso",info.Iso);
            var rows=new[]{info.Camera,info.Lens,info.Dimensions,info.Date};
            for(int i=0;i<rows.Length;i++) { metadata[i].Text=rows[i]==""?"—":rows[i]; metadata[i].ToolTip=rows[i]; }
            if(local==null || local.Image==null) DrawHistogram();
        }
        void Compare(bool original)
        {
            // A first automatic proof may arrive while Space is already down.
            if(comparing==original || (original && (current==null || (!Editing && !current.IsRaf)))) return;
            comparing=original; RefreshImage();
        }
        // Local RAW saves use the file's own preview, even if a camera proof
        // from Convert is still in memory or arrives during an edit.
        BitmapSource ViewerProof { get { return Editing?null:proof; } }
        void RefreshImage()
        {
            if(current==null) return;
            bool result=ViewerProof!=null && (!comparing || (detail==null && (local==null || local.Image==null)));
            var img = result ? proof : (zoom>0 && detail!=null ? detail : local==null?null:local.Image);
            if(Cropping) DrawCrop();
            if(!ShowImage(img)) return;
            Show("Picture",img!=null); Show("Badge",img!=null);
            if(img==null)
            {
                if(local!=null && local.Error!=null) Show("Landing",true);
                return;
            }
            Show("Landing",false);
            UpdateProofBadge();
            Scale();
        }
        double PixelRatio()
        {
            var src=PresentationSource.FromVisual(Win);
            return src==null?1:src.CompositionTarget.TransformToDevice.M11;
        }
        // Freeze the pixel grid for a zoom session, not the bitmap being drawn.
        // Decode completion, Space and USB replacements must only change pixels,
        // never the viewing rectangle or the limits used by Pan.
        Size ViewPixels()
        {
            if(zoom>0 && zoomOwner==current && zoomPixels.Width>0) return zoomPixels;
            var img=ViewerProof ?? detail ?? shownSource ?? (BitmapSource)picture.Source;
            var size=new Size(img.PixelWidth,img.PixelHeight);
            if(ViewerProof==null && local!=null && local.Info.PreviewWidth>0 && local.Info.PreviewHeight>0)
                size=new Size(local.Info.PreviewWidth,local.Info.PreviewHeight);
            size=CropPixels(size);
            if(zoom>0) { zoomOwner=current; zoomPixels=size; }
            return size;
        }
        double FitScale()
        {
            if(picture.Source==null || stage.ActualWidth<=1 || stage.ActualHeight<=1) return 1;
            var size=ViewPixels();
            return Math.Min(stage.ActualWidth/size.Width,stage.ActualHeight/size.Height)*PixelRatio();
        }
        // The Canvas lets the entire image participate in rendering. A Grid cell
        // alone clips an oversized Image to its slot before the translation.
        internal void Pan(double x,double y)
        {
            double left=(stage.ActualWidth-picture.Width)/2;
            double top=(stage.ActualHeight-picture.Height)/2;
            double mx=Math.Max(0,-left), my=Math.Max(0,-top);
            panX=Math.Min(mx,Math.Max(-mx,x)); panY=Math.Min(my,Math.Max(-my,y));
            imageOffset.X=left+panX;
            imageOffset.Y=top+panY;
            RefreshHistogramPoint();
        }
        void Scale()
        {
            if(picture.Source==null) return;
            var size=ViewPixels();
            double factor=(zoom==0?FitScale():zoom)/PixelRatio();
            picture.Width=size.Width*factor; picture.Height=size.Height*factor;
            Pan(panX,panY);
            stage.Cursor=editPicker!=null?Cursors.Cross:zoom>0?Cursors.Hand:Cursors.Arrow;
            B("Fit").Foreground=zoom==0?Gold:Muted;
            B("Actual").Foreground=zoom>0?Gold:Muted;
            B("Actual").Content=zoom==0?"100%":Math.Round(zoom*100)+"%";
        }
        void Zoom(double factor)
        {
            zoom=factor;
            if(zoom==0) { panX=panY=0; zoomOwner=null; detail=null; detailRequest++; }
            RefreshImage();
            if(zoom>0 && detail==null && local!=null) Detail();
        }
        bool detailLoading;
        async void Detail()
        {
            if(current==null || zoom==0 || detailLoading) return;
            if(local!=null && local.Image!=null && local.Image.PixelWidth==local.Info.PreviewWidth &&
                local.Image.PixelHeight==local.Info.PreviewHeight) { detail=local.Image; return; }
            detailLoading=true;
            int request=++detailRequest;
            var f=current;
            try
            {
                var image=await Task.Run(()=>Preview.Decode(f.FilePath,0));
                if(request!=detailRequest || current!=f || zoom==0) return;
                detail=image; RefreshImage();
            }
            catch { if(request==detailRequest) Note(L.T("Доступно только уменьшенное превью.")); }
            finally
            {
                detailLoading=false;
                if(request!=detailRequest && local!=null && detail==null && zoom>0) Detail();
            }
        }
        void Fullscreen()
        {
            if(!fullscreen && current==null) return;
            if(!fullscreen) RememberWindowLayout();
            fullscreen=!fullscreen;
            if(fullscreen)
            {
                before=Win.WindowState; Win.WindowState=WindowState.Normal;
                Win.WindowStyle=WindowStyle.None; Win.ResizeMode=ResizeMode.NoResize;
                Win.WindowState=WindowState.Maximized;
            }
            else
            {
                Win.WindowState=WindowState.Normal; Win.WindowStyle=WindowStyle.SingleBorderWindow;
                Win.ResizeMode=ResizeMode.CanResize; Win.WindowState=before;
            }
            foreach(string name in new[]{"Header","Toolbar","ViewerBar","StatusBar"}) Show(name,!fullscreen);
            UpdatePanels();
            UpdateStripVisibility();
            UpdateSelectionActions();
            RefreshImage();
        }
        void OnKey(object sender,KeyEventArgs e)
        {
            if(e.Key!=Key.Delete) deleteOnRelease=false;
            if(deleting || ApplyingPhotoEdits)
            {
                if(e.Key==Key.Escape) StopAfterFrame();
                if(e.Key!=Key.System) e.Handled=true;
                return;
            }
            if(Cropping)
            {
                if(Keyboard.Modifiers!=ModifierKeys.Control || (e.Key!=Key.C && e.Key!=Key.V)) CropKey(e);
                return;
            }
            if(Keyboard.FocusedElement is TextBox) return;
            if(Editing && e.Key==Key.Escape && editPicker!=null) { CancelEditPicker(); e.Handled=true; return; }
            if(Editing && Keyboard.FocusedElement is Slider && Keyboard.Modifiers==ModifierKeys.None &&
                (e.Key==Key.Left || e.Key==Key.Right || e.Key==Key.Home || e.Key==Key.End)) return;
            var combo=Keyboard.FocusedElement as ComboBox;
            if((combo!=null && combo.IsDropDownOpen) || Keyboard.FocusedElement is ComboBoxItem) return;
            if(FileShortcut(e.Key,Keyboard.Modifiers,e.IsRepeat)) { e.Handled=true; return; }
            bool raw=edit && current!=null && current.IsRaf && !busy;
            if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Shift)
            {
                if(raw && !e.IsRepeat) RequestProof(false);
                e.Handled=true;
                return;
            }
            if((Keyboard.Modifiers&ModifierKeys.Shift)!=0 && (Keyboard.Modifiers&ModifierKeys.Alt)==0 && visible.Count>0)
            {
                int pos;
                int edge=edit?selectionEnd:index;
                if(e.Key==Key.Left) pos=Math.Max(0,edge-1);
                else if(e.Key==Key.Right) pos=Math.Min(visible.Count-1,edge+1);
                else if(e.Key==Key.Home) pos=0;
                else if(e.Key==Key.End) pos=visible.Count-1;
                else return;
                SelectCard(pos,Keyboard.Modifiers); e.Handled=true; return;
            }
            bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
            if(Keyboard.Modifiers!=ModifierKeys.None && !ctrl) return;
            int digit=e.Key>=Key.D0 && e.Key<=Key.D9?(int)e.Key-(int)Key.D0:-1;
            if(digit>=0 && Array.IndexOf(Frame.Keys,digit)>=0)
            {
                if(!e.IsRepeat) Mark(Array.IndexOf(Frame.Keys,digit));
            }
            else if(ctrl)
            {
                if(e.Key==Key.O) Choose();
                else if(e.Key==Key.A && !e.IsRepeat) SelectAllVisible();
                else if(e.Key==Key.D && !e.IsRepeat) Select(-1);
                else if(Editing && (e.Key==Key.Z || e.Key==Key.Y)) UndoAdjustment(e.Key==Key.Y);
                else if(e.Key==Key.Z) Undo();
                else if(e.Key==Key.E && edit && B("Export").IsEnabled && !e.IsRepeat) Export(false);
                else if(e.Key==Key.S && CanSaveImage && !e.IsRepeat) SaveImage();
                else if(e.Key==Key.S && edit && editor.IsEnabled && !busy && !e.IsRepeat) SaveNamed();
                else return;
            }
            else switch(e.Key)
            {
                case Key.Left: Move(-1); break;
                case Key.Right: Move(1); break;
                case Key.Home: if(visible.Count>0) Select(0); break;
                case Key.End: if(visible.Count>0) Select(visible.Count-1); break;
                case Key.F1: Help(); break;
                case Key.F2: Mode(WorkspaceMode.Cull); break;
                case Key.F3: Mode(WorkspaceMode.Convert); break;
                case Key.F4: Mode(WorkspaceMode.Editing); break;
                case Key.F11: Fullscreen(); break;
                case Key.Z: Zoom(zoom==0?1:0); break;
                case Key.C: if(!e.IsRepeat && B("CropButton").IsEnabled) OpenCrop(); break;
                case Key.P: if(!e.IsRepeat && B("PerspectiveButton").IsEnabled) OpenPerspective(); break;
                case Key.NumPad0: Zoom(0); break;
                case Key.Space: Compare(true); break;
                // Confirmation or the shell's Recycle Bin can consume the key-up
                // in a nested message loop, making the next press look repeated.
                case Key.Delete:
                    if(!e.IsRepeat) deleteOnRelease=CanDeletePhotos && current!=null &&
                        (!edit || strip.SelectedItems.Cast<Frame>().Any(f=>f.IsJpeg));
                    break;
                case Key.Enter: if(edit && B("Export").IsEnabled && !e.IsRepeat) Export(false); break;
                case Key.Escape: if(fullscreen) Fullscreen(); else if(strip.SelectedItems.Count>1) Select(index); else if(zoom>0) Zoom(0); else if(HasFilters) Filter(-1); break;
                default: return;
            }
            e.Handled=true;
        }
    }
}
