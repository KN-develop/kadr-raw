using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        bool readingImageSave;
        bool ImageEdited
        {
            get { return current!=null && (!current.IsRaf || Editing) && local!=null && local.Image!=null && local.Crop.ChangesPixels; }
        }
        bool CanSaveImage
        {
            get { return ImageEdited && !Cropping && !readingImageSave && !readingFolder &&
                !busy && !deleting && !PastingAdjustments; }
        }

        void UpdateImageInspector()
        {
            bool raster=edit && current!=null && current.IsRaster;
            bool linked=raster && SourceFor(current)!=null && strip.SelectedItems.Count==1;
            bool batch=raster && fileFilter!=FileFilter.Raster && rawTotals.Where((n,i)=>n>0 && MatchesLabel(i)).Any();
            Show("ImagePane",raster);
            Show("EditPane",edit && !raster);
            Show("ExportPanel",edit && !Cropping && (!raster || linked || batch));
            Show("AutoProof",!raster);
            Show("DevelopActions",!raster);
            Show("ProofActions",!raster || batch);
            Show("Proof",!raster);
            Show("CheckIntegrity",rafCount>0);
            Q<Image>("OriginalPhoto").Source=raster && local!=null?local.Image:null;
            if(!raster) return;
            T("OriginalName").Text=current.Name;
            T("OriginalName").ToolTip=current.FilePath;
            T("OriginalSize").Text=current.PreviewTitle+(local==null?"":"   ·   "+local.Info.Dimensions);
            Show("ImageChanges",ImageEdited);
            if(ImageEdited)
            {
                var size=CropPixels(new Size(local.Info.PreviewWidth,local.Info.PreviewHeight));
                T("EditedSize").Text=L.F("{0} × {1} пикс.   ·   {2:0.#} Мп",size.Width,size.Height,size.Width*size.Height/1000000.0);
            }
        }

        void RevertImage()
        {
            if(!CanSaveImage || !CommitAdjustments()) return;
            var reset=new Crop();
            try { CropStore.Save(current,reset); }
            catch(Exception e) { Error(L.T("Не удалось убрать правки. ")+e.Message); return; }
            ClearAdjustmentHistory();
            ShowSavedCrop(current,reset);
            Note(L.T("Правки сброшены"));
        }

        async void SaveImage()
        {
            if(!CanSaveImage || !CommitAdjustments()) return;
            var frame=current;
            var crop=local.Crop;
            bool allowRafPreview=Editing;
            string suggestion;
            bool canReplace;
            readingImageSave=true;
            UpdateCropButton();
            try
            {
                var options=await Task.Run(()=>new {
                    Path=EditedImage.NextPath(frame,allowRafPreview),Replace=EditedImage.CanReplace(frame,crop)
                });
                suggestion=options.Path;
                canReplace=options.Replace;
            }
            catch(Exception e) { if(Win.IsVisible && frame==current) Error(e.Message); return; }
            finally { readingImageSave=false; UpdateCropButton(); }
            if(!Win.IsVisible || !CanSaveImage || current!=frame || local.Crop!=crop) return;

            var panel=new StackPanel { Margin=new Thickness(22,18,22,18) };
            var dialog=Dialog(L.T("Сохранить изображение"),panel,450);
            dialog.Name="SaveImageDialog";
            panel.Children.Add(Text(L.T("Как сохранить изменения?"),18));
            var title=Text(frame.Name,14,Gold);
            title.Margin=new Thickness(0,7,0,9); title.ToolTip=frame.FilePath;
            panel.Children.Add(title);
            string hint=frame.IsRaw?
                L.F("Будет сохранён JPEG из доступного изображения {0} × {1}. Исходный RAW останется без изменений.",
                    local.Info.PreviewWidth,local.Info.PreviewHeight):
                canReplace?L.T("Копия сохранит исходный файл. При замене вернуть прежнее изображение в программе нельзя."):
                L.T("Для этого файла доступно только создание копии. Оригинал останется без изменений.");
            if(frame.Kind=="TIF" || frame.Kind=="TIFF")
                hint+=" "+L.T("В копию TIFF попадёт только первая страница.");
            if(canReplace) hint+=" "+(frame.IsJpeg?
                L.T("JPEG будет перекодирован. Часть дополнительных метаданных может не сохраниться."):
                L.T("Часть дополнительных метаданных может не сохраниться."));
            var detail=Text(hint,13,Muted);
            detail.TextWrapping=TextWrapping.Wrap; detail.Margin=new Thickness(0,0,0,16);
            panel.Children.Add(detail);
            var actions=new StackPanel();
            var copy=new Button { Name="SaveImageCopy", Content=L.T("Создать копию"),
                IsDefault=true, Style=(Style)Win.FindResource("accent"), Padding=new Thickness(10,9,10,9) };
            actions.Children.Add(copy);
            var name=Text(Path.GetFileName(suggestion),12,Muted);
            name.ToolTip=suggestion; name.Name="CopyFilename";
            name.HorizontalAlignment=HorizontalAlignment.Center; name.Margin=new Thickness(0,5,0,10);
            actions.Children.Add(name);
            var replace=new Button { Name="ReplaceImage",Content=L.T("Заменить оригинал"),Foreground=Ink("#FFBCB7"),
                Padding=new Thickness(10,9,10,9),Visibility=canReplace?Visibility.Visible:Visibility.Collapsed,
                IsEnabled=canReplace };
            actions.Children.Add(replace);
            var cancel=Btn(L.T("Отмена"),()=>dialog.Close());
            cancel.Name="CancelImageSave"; cancel.IsCancel=true; cancel.Margin=new Thickness(0,7,0,0);
            cancel.Style=(Style)Win.FindResource("flat");
            actions.Children.Add(cancel); panel.Children.Add(actions);
            var progress=new ProgressBar { Height=4,Foreground=Gold,IsIndeterminate=true,
                Visibility=Visibility.Collapsed,Margin=new Thickness(0,10,0,0) };
            panel.Children.Add(progress);

            bool saving=false;
            string saved=null,cleanupError=null;
            dialog.Closing+=delegate(object sender,CancelEventArgs e) { e.Cancel=saving; };
            RoutedEventHandler save=async delegate(object sender,RoutedEventArgs args)
            {
                bool overwrite=sender==replace;
                if(saving || (overwrite && !canReplace)) return;
                saving=true; actions.IsEnabled=false;
                progress.Visibility=Visibility.Visible;
                try
                {
                    saved=await Task.Run(()=>EditedImage.Save(frame,crop,overwrite,allowRafPreview));
                    // RAF geometry and local corrections are also used by
                    // camera exports. Saving a preview copy must retain them.
                    if(!frame.IsRaf)
                    {
                        try { CropStore.ClearDraft(frame); }
                        catch(Exception ex) { cleanupError=ex.Message; }
                    }
                }
                catch(Exception e)
                {
                    detail.Text=L.T("Не удалось сохранить изображение. ")+e.Message;
                    detail.Foreground=Ink("#FFBCB7");
                }
                finally
                {
                    saving=false; actions.IsEnabled=true;
                    progress.Visibility=Visibility.Collapsed;
                }
                if(saved!=null) dialog.DialogResult=true;
            };
            copy.Click+=save;
            replace.Click+=save;
            if(dialog.ShowDialog()!=true || saved==null) return;

            try
            {
                frame.ShowDraft(false);
                if(string.Equals(saved,frame.FilePath,StringComparison.OrdinalIgnoreCase))
                {
                    // Keep the frame identity for its label, history, pair and selection.
                    // Both the display cache and the zoom view held pre-save pixels.
                    var written=new FileInfo(saved);
                    frame.Length=written.Length; frame.WriteUtcTicks=written.LastWriteTimeUtc.Ticks;
                    cache.Invalidate(frame);
                    frame.Queue.Invalidate(frame);
                    zoom=panX=panY=0;
                    DisplaySelection(index,false,true);
                }
                else
                {
                    if(!frame.IsRaf) ShowSavedCrop(frame,new Crop());
                    IncludeCopies(new[]{saved});
                }
                Note(L.F("Сохранён {0}",Path.GetFileName(saved)));
            }
            catch(Exception e) { Error(L.F("Файл сохранён. Откройте папку заново.\n{0}\n{1}",saved,e.Message)); }
            if(cleanupError!=null) Error(L.T("Файл сохранён. Не удалось убрать черновик. ")+cleanupError);
        }
    }
}
