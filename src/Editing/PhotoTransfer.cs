using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // Independent of the file clipboard and of the camera recipe in Develop.
        Adjustments copiedPhotoEdits;
        string copiedPhotoPath;
        internal bool ApplyingPhotoEdits { get; private set; }

        bool CanTransferEdits
        {
            get { return Editing && !Cropping && !busy && !readingImageSave && !readingFolder &&
                !ApplyingPhotoEdits && !PastingAdjustments && !deleting; }
        }
        bool CanApplyEditPreset
        {
            get { return CanTransferEdits && (CanAdjust || strip.SelectedItems.Count>1); }
        }
        bool PhotoEditSource(Frame frame)
        {
            return frame!=null && string.Equals(frame.FilePath,copiedPhotoPath,StringComparison.OrdinalIgnoreCase);
        }

        void UpdatePhotoTransfer(int count)
        {
            int targets=copiedPhotoEdits==null || count<2?0:strip.SelectedItems.Cast<Frame>().Count(f=>!PhotoEditSource(f));
            T("PastePhotoCaption").Text=count>1 && targets!=0?L.F("Вставить ({0})",targets):L.T("Вставить");
            B("PastePhotoEdits").ToolTip=copiedPhotoEdits==null?L.T("Сначала скопируйте настройки снимка"):
                L.F("Заменить фотокоррекции настройками из «{0}» без изменения геометрии · Ctrl+Shift+V",Path.GetFileName(copiedPhotoPath));
        }

        Adjustments PhotoEditsForCopy(Frame source)
        {
            if(source==current) return CanAdjust?CurrentEdits:null;
            if(source==null) return null;
            return CropStore.Read(source).Edits;
        }

        void CopyPhotoEdits(Frame source)
        {
            if(!CanTransferEdits || source==null) return;
            try
            {
                var edits=PhotoEditsForCopy(source);
                if(edits==null || edits.IsEmpty) { Note(L.T("У снимка нет фотокоррекций для копирования.")); return; }
                copiedPhotoEdits=edits.Copy();
                copiedPhotoPath=source.FilePath;
                UpdatePhotoTransfer(strip.SelectedItems.Count);
                UpdateAdjustmentPanel();
                Note(L.F("Настройки скопированы   ·   {0}",source.Name));
            }
            catch(Exception e) { Note(e.Message); }
        }

        void PastePhotoEdits(Frame[] selection)
        {
            if(!CanTransferEdits) return;
            var snapshot=copiedPhotoEdits;
            if(snapshot==null) { Note(L.T("Сначала скопируйте настройки снимка")); return; }
            var targets=selection.Where(f=>!PhotoEditSource(f)).ToArray();
            if(targets.Length==0) { Note(L.T("Выберите другие кадры для вставки.")); return; }
            ApplyToPhotos(targets,prior=>snapshot.Copy(),L.T("Вставка настроек"));
        }

        void AddPhotoEditActions(ContextMenu menu,Style style,Frame source,Frame[] selection)
        {
            bool available=false;
            try
            {
                var edits=PhotoEditsForCopy(source);
                available=edits!=null && !edits.IsEmpty;
            }
            catch(Exception e) { Note(e.Message); }
            var copy=new MenuItem { Name="CopyPhotoEdits",Header=L.T("Копировать настройки"),Icon="\uE8C8",
                InputGestureText="Ctrl+Shift+C",Style=style,IsEnabled=CanTransferEdits && available };
            int targets=copiedPhotoEdits==null?0:selection.Count(f=>!PhotoEditSource(f));
            var paste=new MenuItem { Name="PastePhotoEdits",Icon="\uE77F",InputGestureText="Ctrl+Shift+V",Style=style,
                Header=targets>1?L.F("Вставить настройки ({0})",targets):L.T("Вставить настройки"),
                IsEnabled=CanTransferEdits && copiedPhotoEdits!=null && targets!=0 };
            int request=folderRequest;
            copy.Click+=delegate
            {
                menu.IsOpen=false;
                if(copy.IsEnabled && request==folderRequest) CopyPhotoEdits(source);
            };
            paste.Click+=delegate
            {
                menu.IsOpen=false;
                if(paste.IsEnabled && request==folderRequest) PastePhotoEdits(selection);
            };
            menu.Items.Add(copy);
            menu.Items.Add(paste);
        }

        sealed class PhotoEditResult
        {
            public readonly Dictionary<Frame,Adjustments> Previous=new Dictionary<Frame,Adjustments>();
            public readonly List<string> Errors=new List<string>();
            public string Summary;
        }

        async void ApplyToPhotos(Frame[] targets,Func<Adjustments,Adjustments> change,string title,string[] skipped=null)
        {
            var result=await WritePhotoEdits(targets,(frame,old)=>change(old),title,true);
            if(result==null) return;
            if(result.Previous.Count!=0) RememberAdjustment(new AdjustmentStep { Group=result.Previous });
            FinishPhotoEdits(result,skipped);
        }

        // Snapshot the targets once. Read each photo's own draft, including
        // off-screen RAWs, without decoding or writing any image pixels.
        async Task<PhotoEditResult> WritePhotoEdits(Frame[] targets,Func<Frame,Adjustments,Adjustments> change,
            string title,bool cancellable)
        {
            if(!CanTransferEdits || targets.Length==0 || !CommitAdjustments()) return null;
            CancelEditPicker();
            var result=new PhotoEditResult();
            var saved=new Dictionary<Frame,Crop>();
            var bar=Q<ProgressBar>("OperationProgress");
            int processed=0;
            ApplyingPhotoEdits=true;
            try
            {
                Show("BatchShield",true);
                Show("StatusBar",true);
                Busy(true,cancellable && targets.Length>1);
                bar.IsIndeterminate=false;
                bar.Maximum=targets.Length;
                Activity(title);
                IProgress<int> progress=new Progress<int>(n=>
                {
                    if(!ApplyingPhotoEdits) return;
                    bar.Value=n;
                    Activity(title+"   ·   "+n+" / "+targets.Length);
                });
                await Task.Run(delegate
                {
                    var timer=Stopwatch.StartNew();
                    foreach(var frame in targets)
                    {
                        if(stop && cancellable) break;
                        try
                        {
                            var crop=CropStore.Read(frame);
                            var previous=crop.Edits;
                            var next=change(frame,previous);
                            if(!previous.Same(next))
                            {
                                crop.Edits=next;
                                CropStore.Save(frame,crop);
                                result.Previous.Add(frame,previous);
                                saved.Add(frame,crop);
                            }
                        }
                        catch(Exception e) { result.Errors.Add(frame.Name+"  ·  "+e.Message); }
                        processed++;
                        if(timer.ElapsedMilliseconds>=80) { progress.Report(processed); timer.Restart(); }
                    }
                });
            }
            catch(Exception e) { result.Errors.Add(e.Message); }
            finally
            {
                // Invalidate only committed frames. SetCrop also updates a
                // neighbour whose preview was still being prefetched.
                foreach(var pair in saved)
                {
                    pair.Key.ShowDraft(pair.Value.ChangesPixels);
                    cache.SetCrop(pair.Key,pair.Value);
                    pair.Key.Queue.Invalidate(pair.Key);
                }
                if(current!=null && saved.ContainsKey(current))
                {
                    ClearCropCache();
                    RefreshImage();
                }
                bar.Value=0;
                bar.IsIndeterminate=true;
                Show("BatchShield",false);
                Show("StatusBar",!fullscreen);
                ApplyingPhotoEdits=false;
                Busy(false,false);
            }
            result.Summary=title+"  ·  "+L.F("Изменено кадров  ·  {0} из {1}",saved.Count,targets.Length);
            if(processed<targets.Length) result.Summary=L.T("Остановлено")+"  ·  "+result.Summary;
            if(result.Errors.Count!=0) result.Summary+="  ·  "+L.F("Ошибок  ·  {0}",result.Errors.Count);
            return result;
        }

        void FinishPhotoEdits(PhotoEditResult result,string[] skipped=null)
        {
            UpdateAdjustmentPanel();
            T("Status").Text=result.Summary;
            T("Status").ToolTip=result.Errors.Count==0?null:string.Join("\n",result.Errors);
            string message=result.Summary;
            if(result.Errors.Count!=0) message+="\n"+result.Errors[0];
            PresetResult(message,skipped);
            Note(message);
        }
    }
}
